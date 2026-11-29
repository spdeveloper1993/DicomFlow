using DicomFlow.Models;
using FellowOakDicom;

namespace DicomFlow.Services;

/// <summary>Recursively scans a folder for DICOM instances and groups them into studies.</summary>
public static class DicomScanner
{
    public static List<StudyItem> Scan(string root, string? cacheDir, IProgress<string>? progress, CancellationToken ct)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return ScanFiles(Directory.EnumerateFiles(root, "*", options), root, cacheDir, progress, ct);
    }

    /// <summary>Scans the given files (e.g. picked one by one); non-DICOM files are skipped.</summary>
    public static List<StudyItem> ScanFiles(IEnumerable<string> files, string root, string? cacheDir, IProgress<string>? progress, CancellationToken ct)
    {
        var studies = new Dictionary<string, StudyItem>();
        int checkedFiles = 0, images = 0, duplicates = 0;

        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            checkedFiles++;
            if (checkedFiles % 25 == 0)
                progress?.Report($"Scanning... {checkedFiles} files checked, {images} DICOM images found");

            if (DicomUtil.ShouldSkip(path)) continue;

            DicomFile file;
            try
            {
                file = DicomFile.Open(path, FileReadOption.SkipLargeTags);
            }
            catch
            {
                continue; // not DICOM
            }

            if (file.FileMetaInfo != null &&
                file.FileMetaInfo.TryGetSingleValue(DicomTag.MediaStorageSOPClassUID, out DicomUID sopClass) &&
                sopClass == DicomUID.MediaStorageDirectoryStorage)
                continue; // DICOMDIR

            var ds = file.Dataset;
            var studyUid = DicomUtil.Get(ds, DicomTag.StudyInstanceUID);
            var sopUid = DicomUtil.Get(ds, DicomTag.SOPInstanceUID);
            if (studyUid.Length == 0 || sopUid.Length == 0) continue;

            if (!studies.TryGetValue(studyUid, out var st))
            {
                st = new StudyItem
                {
                    StudyInstanceUid = studyUid,
                    OrigPatientId = DicomUtil.Get(ds, DicomTag.PatientID),
                    OrigPatientName = DicomUtil.Get(ds, DicomTag.PatientName),
                    OrigAccession = DicomUtil.Get(ds, DicomTag.AccessionNumber),
                    PatientBirthDate = DicomUtil.Get(ds, DicomTag.PatientBirthDate),
                    PatientSex = DicomUtil.Get(ds, DicomTag.PatientSex),
                    StudyDate = DicomUtil.Get(ds, DicomTag.StudyDate),
                    StudyTime = DicomUtil.Get(ds, DicomTag.StudyTime),
                    StudyId = DicomUtil.Get(ds, DicomTag.StudyID),
                    StudyDescription = DicomUtil.Get(ds, DicomTag.StudyDescription),
                    SourcePath = root,
                    CacheDir = cacheDir
                };
                studies[studyUid] = st;
            }

            var seriesUid = DicomUtil.Get(ds, DicomTag.SeriesInstanceUID);
            var series = st.GetOrAddSeries(seriesUid, () => new SeriesItem
            {
                SeriesInstanceUid = seriesUid,
                SeriesNumber = DicomUtil.Get(ds, DicomTag.SeriesNumber),
                Description = DicomUtil.Get(ds, DicomTag.SeriesDescription),
                Modality = DicomUtil.Get(ds, DicomTag.Modality),
                SeriesDate = DicomUtil.Get(ds, DicomTag.SeriesDate),
                SeriesTime = DicomUtil.Get(ds, DicomTag.SeriesTime)
            });

            int.TryParse(DicomUtil.Get(ds, DicomTag.InstanceNumber), out var instanceNumber);
            int.TryParse(DicomUtil.Get(ds, DicomTag.NumberOfFrames), out var frames);
            bool hasPixels = ds.Contains(DicomTag.Rows) && ds.Contains(DicomTag.Columns);

            if (!st.AddInstance(series, new InstanceInfo(path, sopUid, instanceNumber, hasPixels ? Math.Max(1, frames) : 0)))
            {
                duplicates++;
                continue;
            }
            images++;
        }

        AppLog.Info($"Scanned '{root}': {checkedFiles} files, {images} DICOM images in {studies.Count} studies" +
                    (duplicates > 0 ? $", {duplicates} duplicate instances skipped" : "") + ".");
        return studies.Values.ToList();
    }
}
