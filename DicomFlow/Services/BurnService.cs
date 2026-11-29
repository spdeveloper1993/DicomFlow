using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DicomFlow.Models;
using FellowOakDicom;
using FellowOakDicom.Media;

namespace DicomFlow.Services;

public enum BurnOutput { Disc, IsoFile, Folder }

/// <summary>A CD/DVD writer found by Windows (IMAPI2).</summary>
public record DiscRecorder(string Id, string Name, string Drive)
{
    public override string ToString() => $"{Drive}  {Name}";
}

/// <summary>What to put on the disc and where to write it.</summary>
public class BurnJob
{
    public PacsNode Source { get; init; } = new();
    public string RetrieveMethod { get; init; } = TransferService.CMove;
    public List<QueryResult> Studies { get; init; } = new();
    /// <summary>Studies already on this PC (files / folders): written as they are, no PACS retrieve.</summary>
    public List<StudyItem> LocalStudies { get; init; } = new();
    public BurnOutput Output { get; init; } = BurnOutput.Disc;
    /// <summary>Disc: recorder id. ISO: target .iso file. Folder: target folder (e.g. a USB stick).</summary>
    public string Target { get; init; } = "";
    public string VolumeLabel { get; init; } = "DICOM";
    public bool Eject { get; init; } = true;
    /// <summary>
    /// true (default): write every object as Explicit VR Little Endian, uncompressed - the DICOM General Purpose
    /// CD-R / DVD interchange profiles (PS3.11 STD-GEN-CD, STD-GEN-DVD-RAM), readable by every DICOM viewer.
    /// false: keep the PACS' transfer syntax (smaller disc, e.g. JPEG; viewer must support it).
    /// </summary>
    public bool Uncompressed { get; init; } = true;
}

public enum BurnStage { Retrieving, Preparing, Writing, Done }

public record BurnProgress(BurnStage Stage, int StudyIndex, int StudyCount, int Done, int Total, string Text);

public record BurnResult(bool Success, string Message, int Studies, int Objects, long Bytes);

/// <summary>Summary of a prepared disc layout.</summary>
/// <param name="Converted">objects converted to Explicit VR Little Endian (uncompressed) for the general-purpose profile</param>
/// <param name="KeptOriginal">objects that could not be converted (no decoder, e.g. video) and were copied unchanged</param>
public record DiscLayout(int Patients, int Studies, int Objects, long Bytes, int Converted = 0, int KeptOriginal = 0);

/// <summary>
/// DICOM CD/DVD Burn: retrieves studies (images, Structured Reports, ...) from a PACS, builds a DICOM media layout
/// (DICOMDIR + DICOM\... with ISO 9660-safe names + README.TXT) and writes it to a CD/DVD (Windows IMAPI2), an ISO
/// image file or a folder. All temporary files are deleted afterwards.
/// </summary>
public class BurnService
{
    private readonly AppSettings _settings;
    private readonly TransferService _transfer;

    public BurnService(AppSettings settings)
    {
        _settings = settings;
        _transfer = new TransferService(settings);
    }

    public static string TempRoot => Path.Combine(AppSettings.DataDir, "Burn");

    public const long CdCapacity = 700L * 1024 * 1024;

    // ------------------------------------------------------------------ whole job

    public async Task<BurnResult> RunAsync(BurnJob job, IProgress<BurnProgress>? progress, CancellationToken ct)
    {
        bool local = job.LocalStudies.Count > 0;
        if (job.Studies.Count == 0 && !local) return new BurnResult(false, "No studies selected.", 0, 0, 0);
        var work = Path.Combine(TempRoot, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}");
        var retrieveRoot = Path.Combine(work, "retrieve");
        var discRoot = Path.Combine(work, "disc");
        AppLog.Info(local
            ? $"CD/DVD Burn: {job.LocalStudies.Count} studies from files on this PC -> {job.Output} '{job.Target}', temp folder {work}."
            : $"CD/DVD Burn: {job.Studies.Count} studies from {job.Source} ({job.RetrieveMethod}) -> {job.Output} '{job.Target}', temp folder {work}.");
        try
        {
            // ---- 1. retrieve every selected study completely (images + reports)
            var folders = new List<string>();
            for (int i = 0; !local && i < job.Studies.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var study = job.Studies[i];
                int index = i + 1;
                var folder = Path.Combine(retrieveRoot, index.ToString("D3"));
                var p = new Progress<TransferProgress>(t => progress?.Report(new BurnProgress(BurnStage.Retrieving, index, job.Studies.Count,
                    t.Done, t.Total, $"Study {index}/{job.Studies.Count}: retrieving {t.Done}{(t.Total > 0 ? "/" + t.Total : "")} objects")));
                var r = await _transfer.RetrieveStudyAsync(job.Source, job.RetrieveMethod, study, folder, p, ct);
                if (!r.Success)
                    return Fail($"{study.PatientName}, {DicomUtil.FormatDate(study.StudyDate)} {study.StudyDescription}: {r.Message}");
                folders.Add(folder);
            }

            // ---- 2. DICOM media layout + DICOMDIR + README
            int count = local ? job.LocalStudies.Count : job.Studies.Count;
            progress?.Report(new BurnProgress(BurnStage.Preparing, count, count, 0, 0, "Preparing disc contents (DICOMDIR)..."));
            var layout = await Task.Run(() => local
                ? BuildDiscLayout(job.LocalStudies, discRoot, job.VolumeLabel, ct, job.Uncompressed)
                : BuildDiscLayout(folders, discRoot, job.VolumeLabel, ct, job.Uncompressed), ct);
            CacheService.DeleteCache(retrieveRoot); // halve the temporary disk space before writing
            AppLog.Info($"Disc layout: {layout.Patients} patients, {layout.Studies} studies, {layout.Objects} objects, {layout.Bytes / 1048576.0:F1} MB" +
                        (job.Uncompressed ? $", {layout.Converted} converted to Explicit VR Little Endian, {layout.KeptOriginal} kept unchanged." : ", original transfer syntaxes kept."));

            // ---- 3. write
            ct.ThrowIfCancellationRequested();
            void Writing(int pct, string text) => progress?.Report(new BurnProgress(BurnStage.Writing, job.Studies.Count, job.Studies.Count, pct, 100, text));
            switch (job.Output)
            {
                case BurnOutput.Folder:
                    await Task.Run(() => CopyTree(discRoot, job.Target, ct, Writing), ct);
                    break;
                case BurnOutput.IsoFile:
                    Writing(0, "Creating ISO disc image...");
                    await Task.Run(() => CreateIso(discRoot, job.Target, job.VolumeLabel), ct);
                    break;
                default:
                    await Task.Run(() => BurnToDisc(discRoot, job.Target, job.VolumeLabel, job.Eject, Writing), ct);
                    break;
            }

            var where = job.Output switch
            {
                BurnOutput.Folder => $"copied to {job.Target}",
                BurnOutput.IsoFile => $"saved as {job.Target}",
                _ => "burned to disc"
            };
            AppLog.Info($"CD/DVD Burn finished: {layout.Studies} studies, {layout.Objects} objects {where}.");
            progress?.Report(new BurnProgress(BurnStage.Done, job.Studies.Count, job.Studies.Count, 100, 100, "Done"));
            var note = layout.KeptOriginal > 0
                ? $" {layout.KeptOriginal} object(s) could not be decompressed and were written unchanged."
                : "";
            return new BurnResult(true, $"{layout.Studies} studies ({layout.Objects} objects, {layout.Bytes / 1048576.0:F0} MB) {where}.{note}",
                layout.Studies, layout.Objects, layout.Bytes);
        }
        finally
        {
            CacheService.DeleteCache(work); // always: success, error or cancel
        }
    }

    private static BurnResult Fail(string message)
    {
        AppLog.Error("CD/DVD Burn: " + message);
        return new BurnResult(false, message, 0, 0, 0);
    }

    // ------------------------------------------------------------------ DICOM media layout

    /// <summary>
    /// Copies the retrieved objects into <paramref name="discRoot"/> as DICOM\Pnnnnnnn\Snnnnnnn\Ennnnnnn\Innnnnnn
    /// (ISO 9660 / DICOM File-ID rules: max 8 characters, A-Z 0-9 _) and writes DICOMDIR and README.TXT.
    /// </summary>
    public static DiscLayout BuildDiscLayout(IEnumerable<string> retrievedFolders, string discRoot, string volumeLabel, CancellationToken ct,
        bool uncompressed = true)
    {
        var studies = retrievedFolders.SelectMany(f => DicomScanner.Scan(f, null, null, ct)).ToList();
        return BuildDiscLayout(studies, discRoot, volumeLabel, ct, uncompressed);
    }

    /// <summary>Writes the given studies (any source: retrieved, folder, CD) as a DICOM file-set with DICOMDIR.</summary>
    public static DiscLayout BuildDiscLayout(IEnumerable<StudyItem> source, string discRoot, string volumeLabel, CancellationToken ct,
        bool uncompressed = true)
    {
        Directory.CreateDirectory(discRoot);
        // the same study found in several folders is merged; every object is written once (SOP Instance UID)
        var studies = new List<StudyItem>();
        foreach (var st in source)
        {
            var existing = studies.FirstOrDefault(s => s.StudyInstanceUid == st.StudyInstanceUid);
            if (existing == null) studies.Add(st);
            else if (!ReferenceEquals(existing, st)) existing.MergeFrom(st);
        }

        var dicomDir = new DicomDirectory();
        int objects = 0, converted = 0, keptOriginal = 0;
        long bytes = 0;
        var patients = studies.GroupBy(s => (s.OrigPatientId, s.OrigPatientName)).ToList();
        var readme = new StringBuilder();
        readme.AppendLine("DICOM images and reports");
        readme.AppendLine(new string('=', 60));
        readme.AppendLine($"Created {DateTime.Now:yyyy-MM-dd HH:mm} with Dicom Flow (developed by SP).");
        readme.AppendLine("Open the disc with a DICOM viewer (it reads the DICOMDIR file), or import it into a PACS.");
        readme.AppendLine();

        int p = 0;
        foreach (var patient in patients)
        {
            p++;
            readme.AppendLine($"Patient: {patient.Key.OrigPatientName.Replace('^', ' ').Trim()}   ID: {patient.Key.OrigPatientId}");
            int s = 0;
            foreach (var study in patient.OrderBy(x => x.StudyDate))
            {
                s++;
                readme.AppendLine($"  Study: {DicomUtil.FormatDate(study.StudyDate)}  {study.ModalityText}  {study.StudyDescription}" +
                                  $"  Accession {study.OrigAccession}  ({study.ImageCount} objects)");
                int e = 0;
                foreach (var series in study.Series)
                {
                    e++;
                    int i = 0;
                    foreach (var inst in series.Ordered)
                    {
                        ct.ThrowIfCancellationRequested();
                        i++;
                        var fileId = new[] { "DICOM", $"P{p:D7}", $"S{s:D7}", $"E{e:D7}", $"I{i:D7}" };
                        var target = Path.Combine(discRoot, Path.Combine(fileId));
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        switch (WriteDiscFile(inst.Path, target, uncompressed))
                        {
                            case DiscFileResult.Converted: converted++; break;
                            case DiscFileResult.KeptOriginal: keptOriginal++; break;
                        }
                        bytes += new FileInfo(target).Length;
                        dicomDir.AddFile(DicomFile.Open(target, FileReadOption.SkipLargeTags), string.Join("\\", fileId)); // header only, no open file
                        objects++;
                    }
                }
            }
            readme.AppendLine();
        }

        FixRecordTypes(dicomDir, discRoot);
        dicomDir.Dataset.AddOrUpdate(DicomTag.FileSetID, VolumeId(volumeLabel));
        var dicomDirPath = Path.Combine(discRoot, "DICOMDIR");
        dicomDir.Save(dicomDirPath);
        bytes += new FileInfo(dicomDirPath).Length;
        File.WriteAllText(Path.Combine(discRoot, "README.TXT"), readme.ToString().Replace("\n", "\r\n"), Encoding.ASCII);
        return new DiscLayout(patients.Count, studies.Count, objects, bytes, converted, keptOriginal);
    }

    private enum DiscFileResult { Copied, Converted, KeptOriginal }

    /// <summary>
    /// Writes one object to the disc folder. For the general-purpose profile anything that is not Explicit VR Little
    /// Endian (Implicit VR, Big Endian, Deflate, JPEG, JPEG-LS, JPEG 2000, RLE ...) is converted to it; lossy images
    /// keep their Lossy Image Compression (0028,2110) = 01 history. Objects without a decoder (e.g. MPEG / HEVC video)
    /// are copied unchanged so the disc stays complete.
    /// </summary>
    private static DiscFileResult WriteDiscFile(string source, string target, bool uncompressed)
    {
        if (!uncompressed)
        {
            File.Copy(source, target, overwrite: true);
            return DiscFileResult.Copied;
        }
        var file = DicomFile.Open(source, FileReadOption.ReadAll);
        var syntax = file.FileMetaInfo.TransferSyntax ?? file.Dataset.InternalTransferSyntax;
        if (syntax == DicomTransferSyntax.ExplicitVRLittleEndian)
        {
            File.Copy(source, target, overwrite: true);
            return DiscFileResult.Copied;
        }
        try
        {
            var converted = new FellowOakDicom.Imaging.Codec.DicomTranscoder(file.Dataset.InternalTransferSyntax, DicomTransferSyntax.ExplicitVRLittleEndian)
                .Transcode(file);
            converted.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
            converted.Save(target);
            return DiscFileResult.Converted;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Disc: could not convert {Path.GetFileName(source)} ({syntax.UID.Name}) to Explicit VR Little Endian, copied unchanged: {ex.Message}");
            File.Copy(source, target, overwrite: true);
            return DiscFileResult.KeptOriginal;
        }
    }

    /// <summary>
    /// fo-dicom files every object as an IMAGE record; DICOM viewers expect the proper record type for
    /// reports and other non-image objects (SR DOCUMENT, KEY OBJECT DOC, PRESENTATION, ENCAP DOC, ...).
    /// </summary>
    private static void FixRecordTypes(DicomDirectory dir, string discRoot)
    {
        foreach (var patient in dir.RootDirectoryRecordCollection)
        foreach (var study in patient.LowerLevelDirectoryRecordCollection)
        foreach (var series in study.LowerLevelDirectoryRecordCollection)
        foreach (var record in series.LowerLevelDirectoryRecordCollection)
        {
            var sopClass = record.GetSingleValueOrDefault(DicomTag.ReferencedSOPClassUIDInFile, "");
            if (sopClass.Length == 0) continue;
            var uid = DicomUID.Parse(sopClass);
            string? type =
                uid == DicomUID.KeyObjectSelectionDocumentStorage ? "KEY OBJECT DOC" :
                uid.StorageCategory == DicomStorageCategory.StructuredReport || uid.Name.Contains(" SR", StringComparison.Ordinal) ? "SR DOCUMENT" :
                uid.StorageCategory == DicomStorageCategory.PresentationState || uid.Name.Contains("Presentation State", StringComparison.Ordinal) ? "PRESENTATION" :
                uid.StorageCategory == DicomStorageCategory.Document || uid.Name.Contains("Encapsulated", StringComparison.Ordinal) ? "ENCAP DOC" :
                uid.StorageCategory == DicomStorageCategory.Waveform ? "WAVEFORM" :
                uid.StorageCategory == DicomStorageCategory.Image ? null : // keep IMAGE
                uid.StorageCategory is DicomStorageCategory.None or DicomStorageCategory.Private ? "PRIVATE" : null;
            if (type == null) continue;
            record.AddOrUpdate(DicomTag.DirectoryRecordType, type);
            if (type == "PRIVATE") record.AddOrUpdate(DicomTag.PrivateRecordUID, sopClass); // required for PRIVATE records

            if (type is "SR DOCUMENT" or "KEY OBJECT DOC")
            {
                // keys DICOM viewers use to list the report: copy from the file when present
                var fileIds = record.GetValues<string>(DicomTag.ReferencedFileID);
                var path = Path.Combine(discRoot, Path.Combine(fileIds));
                DicomDataset? ds = null;
                try { if (File.Exists(path)) ds = DicomFile.Open(path, FileReadOption.SkipLargeTags).Dataset; } catch { }
                foreach (var tag in new[] { DicomTag.ContentDate, DicomTag.ContentTime, DicomTag.CompletionFlag, DicomTag.VerificationFlag })
                    if (!record.Contains(tag)) record.AddOrUpdate(tag, ds != null ? DicomUtil.Get(ds, tag) : "");
                if (!record.Contains(DicomTag.ConceptNameCodeSequence))
                {
                    if (ds != null && ds.TryGetSequence(DicomTag.ConceptNameCodeSequence, out var seq))
                        record.AddOrUpdate(new DicomSequence(DicomTag.ConceptNameCodeSequence, seq.Items.ToArray()));
                    else
                        record.AddOrUpdate(new DicomSequence(DicomTag.ConceptNameCodeSequence));
                }
            }
        }
    }

    /// <summary>Volume / File-set ID: upper case A-Z 0-9 _ , max 16 characters (CD-safe).</summary>
    public static string VolumeId(string label)
    {
        var id = new string((label ?? "").ToUpperInvariant().Select(ch => ch is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ch : '_').ToArray()).Trim('_');
        if (id.Length == 0) id = "DICOM";
        return id.Length > 16 ? id[..16] : id;
    }

    // ------------------------------------------------------------------ outputs

    private static void CopyTree(string source, string target, CancellationToken ct, Action<int, string> progress)
    {
        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
        for (int i = 0; i < files.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var dest = Path.Combine(target, Path.GetRelativePath(source, files[i]));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(files[i], dest, overwrite: true);
            if (i % 20 == 0 || i == files.Length - 1)
                progress((i + 1) * 100 / files.Length, $"Copying to {target}... {i + 1}/{files.Length} files");
        }
    }

    // IMAPI2 (Windows built-in CD/DVD burning). Constants from imapi2.h / imapi2fs.h.
    private const int FsiFileSystemIso9660 = 1, FsiFileSystemJoliet = 2, FsiFileSystemUdf = 4;

    /// <summary>Writable CD/DVD drives on this PC. Empty when there are none (or IMAPI2 is unavailable).</summary>
    public static List<DiscRecorder> GetRecorders()
    {
        var list = new List<DiscRecorder>();
        try
        {
            dynamic master = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscMaster2")!)!;
            if (!(bool)master.IsSupportedEnvironment) return list;
            foreach (string id in master)
            {
                dynamic rec = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2")!)!;
                rec.InitializeDiscRecorder(id);
                string drive = string.Join(",", (object[])rec.VolumePathNames);
                list.Add(new DiscRecorder(id, $"{((string)rec.VendorId).Trim()} {((string)rec.ProductId).Trim()}".Trim(), drive));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not list CD/DVD writers: " + ex.Message);
        }
        return list;
    }

    /// <summary>Describes the disc in a writer: blank / appendable / not writable, and free space.</summary>
    public static (bool Writable, long FreeBytes, string Text) GetMediaInfo(string recorderId)
    {
        try
        {
            dynamic rec = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2")!)!;
            rec.InitializeDiscRecorder(recorderId);
            dynamic data = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2Data")!)!;
            if (!(bool)data.IsRecorderSupported(rec)) return (false, 0, "This drive cannot write discs.");
            if (!(bool)data.IsCurrentMediaSupported(rec)) return (false, 0, "No writable disc in the drive.");
            data.Recorder = rec;
            long free = (long)(int)data.FreeSectorsOnMedia * 2048;
            bool blank = (bool)data.MediaHeuristicallyBlank;
            return (free > 0, free, $"{(blank ? "Blank" : "Appendable")} disc, {free / 1048576} MB free");
        }
        catch (COMException ex)
        {
            return (false, 0, "No writable disc in the drive (" + ex.Message.Trim() + ")");
        }
        catch (Exception ex)
        {
            return (false, 0, ex.Message);
        }
    }

    private static dynamic CreateFileSystemImage(string discRoot, string volumeLabel)
    {
        dynamic fsi = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2FS.MsftFileSystemImage")!)!;
        fsi.FileSystemsToCreate = FsiFileSystemIso9660 | FsiFileSystemJoliet | FsiFileSystemUdf;
        fsi.VolumeName = VolumeId(volumeLabel);
        return fsi;
    }

    /// <summary>Writes the disc contents as an ISO 9660 + Joliet + UDF image file (can be burned later with Windows).</summary>
    public static void CreateIso(string discRoot, string isoPath, string volumeLabel)
    {
        dynamic? fsi = null, rootDir = null, result = null;
        object? imageStream = null;
        IntPtr read = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            fsi = CreateFileSystemImage(discRoot, volumeLabel);
            long bytes = Directory.GetFiles(discRoot, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            fsi.FreeMediaBlocks = (int)Math.Min(int.MaxValue, bytes / 2048 + 65536); // room for file system structures
            rootDir = fsi.Root;
            rootDir.AddTree(discRoot, false);
            result = fsi.CreateResultImage();
            imageStream = result.ImageStream;
            var stream = (IStream)imageStream!;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(isoPath))!);
            using var output = File.Create(isoPath);
            var buffer = new byte[1 << 20];
            while (true)
            {
                stream.Read(buffer, buffer.Length, read);
                int n = Marshal.ReadInt32(read);
                if (n <= 0) break;
                output.Write(buffer, 0, n);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(read);
            // IMAPI keeps the source files open until its COM objects are released: release them now so the
            // temporary disc folder can be deleted straight away.
            ReleaseCom(imageStream, result, rootDir, fsi);
        }
    }

    /// <summary>Releases IMAPI COM objects (and the file handles they hold) deterministically.</summary>
    private static void ReleaseCom(params object?[] objects)
    {
        foreach (var o in objects)
        {
            try
            {
                if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
            }
            catch
            {
                // already released
            }
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    /// <summary>Burns the disc contents with Windows IMAPI2 (CD-R/RW, DVD+/-R/RW, BD-R).</summary>
    private static void BurnToDisc(string discRoot, string recorderId, string volumeLabel, bool eject, Action<int, string> progress)
    {
        dynamic rec = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2")!)!;
        rec.InitializeDiscRecorder(recorderId);
        dynamic data = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2Data")!)!;
        if (!(bool)data.IsCurrentMediaSupported(rec))
            throw new InvalidOperationException("There is no writable CD/DVD in the drive.");
        data.Recorder = rec;
        data.ClientName = "Dicom Flow";

        dynamic? fsi = null, rootDir = null, result = null;
        object? imageStream = null;
        try
        {
            fsi = CreateFileSystemImage(discRoot, volumeLabel);
            fsi.ChooseImageDefaults(rec);
            rootDir = fsi.Root;
            rootDir.AddTree(discRoot, false);
            long free = (long)(int)data.FreeSectorsOnMedia;
            result = fsi.CreateResultImage();
            long total = (long)(int)result.TotalBlocks;
            if (total > free)
                throw new InvalidOperationException($"The data ({total * 2048 / 1048576} MB) does not fit on the disc ({free * 2048 / 1048576} MB free). Use a DVD, fewer studies, or save an ISO / copy to a folder.");

            progress(0, $"Writing {total * 2048 / 1048576} MB to the disc - do not remove it...");
            imageStream = result.ImageStream;
            rec.AcquireExclusiveAccess(true, "Dicom Flow");
            try
            {
                data.Write(imageStream); // blocks until the disc is written and finalised
            }
            finally
            {
                try { rec.ReleaseExclusiveAccess(); } catch { }
            }
            progress(100, "Disc written.");
            if (eject)
            {
                try { rec.EjectMedia(); } catch { /* some drives cannot eject by software */ }
            }
        }
        finally
        {
            ReleaseCom(imageStream, result, rootDir, fsi, data, rec);
        }
    }
}
