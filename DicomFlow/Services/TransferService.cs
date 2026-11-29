using DicomFlow.Models;
using FellowOakDicom;
using FellowOakDicom.Network;
using FellowOakDicom.Network.Client;

namespace DicomFlow.Services;

public enum TransferStage { Retrieving, Sending }

/// <summary>Progress of one study transfer: stage, images done, images expected (0 = unknown).</summary>
public record TransferProgress(TransferStage Stage, int Done, int Total);

public record TransferResult(bool Success, int Retrieved, int Sent, string Message);

/// <summary>Result of retrieving one study into a folder (used by DICOM Transfer and DICOM CD/DVD Burn).</summary>
public record RetrieveResult(bool Success, int Received, string Message);

/// <summary>
/// DICOM Transfer: retrieves a study from a source PACS into a local temporary folder (C-MOVE or C-GET),
/// sends it unchanged to a destination PACS (C-STORE) and always deletes the temporary folder afterwards.
/// </summary>
public class TransferService
{
    public const string CMove = "C-MOVE";
    public const string CGet = "C-GET";

    private readonly AppSettings _settings;
    private readonly PacsService _pacs;

    public TransferService(AppSettings settings)
    {
        _settings = settings;
        _pacs = new PacsService(settings);
    }

    public static string TempRoot => Path.Combine(AppSettings.DataDir, "Transfer");

    /// <summary>Finds studies on the source PACS by Patient ID or Accession Number (study-level C-FIND).</summary>
    public Task<List<QueryResult>> FindAsync(PacsNode source, string patientId, string accession, CancellationToken ct) =>
        _pacs.FindStudiesAsync(source, patientId, "", accession, null, null, null, ct);

    /// <summary>Retrieves, sends and cleans up one study.</summary>
    public async Task<TransferResult> TransferStudyAsync(PacsNode source, PacsNode destination, string method,
        QueryResult study, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var uid = study.StudyInstanceUid;
        if (string.IsNullOrWhiteSpace(uid))
            return new TransferResult(false, 0, 0, "The PACS returned no Study Instance UID for this study.");

        var folder = Path.Combine(TempRoot, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Math.Abs(uid.GetHashCode()):X8}");
        AppLog.Info($"Transfer of study {uid} [{study.PatientName} / {study.PatientId} / Acc {study.Accession}] " +
                    $"from {source} to {destination} ({method}), temp folder {folder}.");
        try
        {
            // ---- 1. retrieve into the temporary folder (complete study or nothing)
            var retrieved = await RetrieveStudyAsync(source, method, study, folder, progress, ct);
            if (!retrieved.Success)
                return Fail(uid, retrieved.Received, 0, retrieved.Message.Replace("study not complete", "study not sent"));
            int received = retrieved.Received;

            // ---- 2. send unchanged to the destination PACS
            ct.ThrowIfCancellationRequested();
            var studies = DicomScanner.Scan(folder, null, null, ct);
            var item = studies.FirstOrDefault(s => s.StudyInstanceUid == uid);
            if (item == null)
                return Fail(uid, received, 0, "The retrieved files could not be read as this study.");

            int sent = 0;
            var sendProgress = new Progress<int>(n =>
            {
                sent += n;
                progress?.Report(new TransferProgress(TransferStage.Sending, sent, item.ImageCount));
            });
            var r = await _pacs.SendStudyAsync(destination, item, sendProgress, ct);
            if (r.Error != null || r.Failed > 0)
                return Fail(uid, received, r.Sent, r.Error != null
                    ? $"Send failed: {r.Error}"
                    : $"Send incomplete: {r.Sent} sent, {r.Failed} failed.");

            AppLog.Info($"Study {uid} transferred: {received} retrieved, {r.Sent} sent to {destination}.");
            return new TransferResult(true, received, r.Sent, $"Transferred ({r.Sent} objects)");
        }
        finally
        {
            // ---- 3. always remove the temporary images (completion, error or cancel)
            CacheService.DeleteCache(folder);
        }
    }

    /// <summary>
    /// Retrieves one complete study (images, Structured Reports, ...) from <paramref name="source"/> into
    /// <paramref name="folder"/> with C-MOVE or C-GET. Fails when the PACS reports failures or fewer objects arrive
    /// than the study contains (the missing series are named). The caller owns / deletes the folder.
    /// </summary>
    public async Task<RetrieveResult> RetrieveStudyAsync(PacsNode source, string method, QueryResult study, string folder,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var uid = study.StudyInstanceUid;
        if (string.IsNullOrWhiteSpace(uid))
            return new RetrieveResult(false, 0, "The PACS returned no Study Instance UID for this study.");

        int.TryParse(study.Images, out var expected);

        // Series list with object counts (images, SR, ...): used when the PACS does not return the study's
        // object count, and to name exactly what is missing after the retrieve.
        List<PacsService.SeriesInfo> series = new();
        try { series = await _pacs.FindSeriesAsync(source, uid, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { AppLog.Warn($"Series query for study {uid} failed ({ex.Message}); continuing without it."); }
        if (series.Count > 0 && series.All(s => s.Instances >= 0))
        {
            int fromSeries = series.Sum(s => s.Instances);
            if (fromSeries > expected) expected = fromSeries;
        }
        if (series.Count > 0)
            AppLog.Info($"Study {uid} on {source.Name}: {series.Count} series - " +
                        string.Join(", ", series.Select(s => $"{s.Modality} '{s.Description}' ({(s.Instances >= 0 ? s.Instances.ToString() : "?")})")));

        Directory.CreateDirectory(folder);
        var (received, failures, error) = method == CGet
            ? await RetrieveWithGetAsync(source, uid, study.SopClasses, folder, expected, progress, ct)
            : await RetrieveWithMoveAsync(source, uid, folder, expected, progress, ct);

        if (error != null)
            return new RetrieveResult(false, received, $"Retrieve failed: {error}");
        if (received == 0)
            return new RetrieveResult(false, 0, "Retrieve failed: the source PACS sent no objects.");
        if (failures > 0)
            return new RetrieveResult(false, received, $"Retrieve incomplete: {failures} object(s) failed at the source PACS - study not complete.");
        if (expected > 0 && received < expected)
            return new RetrieveResult(false, received,
                $"Retrieve incomplete: {received} of {expected} objects received{DescribeMissing(folder, series, ct)} - study not complete.");
        return new RetrieveResult(true, received, $"Retrieved ({received} objects)");
    }

    /// <summary>", missing: SR series 'Report' (1 object), ..." - compares received files per series with the PACS's counts.</summary>
    private static string DescribeMissing(string folder, List<PacsService.SeriesInfo> series, CancellationToken ct)
    {
        if (series.Count == 0) return "";
        try
        {
            var got = DicomScanner.Scan(folder, null, null, ct).SelectMany(s => s.Series)
                .ToDictionary(s => s.SeriesInstanceUid, s => s.Instances.Count);
            var missing = series
                .Select(s => (s, Have: got.TryGetValue(s.SeriesInstanceUid, out var n) ? n : 0))
                .Where(x => x.s.Instances > x.Have)
                .Select(x => $"{(x.s.Modality.Length > 0 ? x.s.Modality : "?")} series '{x.s.Description}' ({x.s.Instances - x.Have} object{(x.s.Instances - x.Have == 1 ? "" : "s")})")
                .ToList();
            return missing.Count == 0 ? "" : ", missing: " + string.Join(", ", missing);
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// Object types (SOP classes) offered for C-GET, at most 126 (DICOM allows 128 presentation contexts per
    /// association; one is the C-GET itself). Order: the study's own SOP classes (if the PACS reported them), then
    /// reports and other non-image objects (Structured Reports, Key Objects, dose reports, presentation states,
    /// PDF / CDA documents, waveforms, RT objects), then images.
    /// </summary>
    internal static List<DicomPresentationContext> BuildRetrieveContexts(IReadOnlyList<string> studySopClasses)
    {
        var syntaxes = new[]
        {
            DicomTransferSyntax.ExplicitVRLittleEndian, DicomTransferSyntax.ImplicitVRLittleEndian,
            DicomTransferSyntax.JPEGProcess14SV1, DicomTransferSyntax.JPEGProcess1, DicomTransferSyntax.JPEGProcess2_4,
            DicomTransferSyntax.JPEGLSLossless, DicomTransferSyntax.JPEG2000Lossless, DicomTransferSyntax.JPEG2000Lossy,
            DicomTransferSyntax.RLELossless, DicomTransferSyntax.DeflatedExplicitVRLittleEndian
        };

        var known = DicomUID.Enumerate().Where(u => u.StorageCategory != DicomStorageCategory.None && !u.IsRetired).ToList();
        static bool IsReportLike(DicomUID u) =>
            u.StorageCategory is DicomStorageCategory.StructuredReport or DicomStorageCategory.Document
                or DicomStorageCategory.PresentationState or DicomStorageCategory.Waveform or DicomStorageCategory.Raw ||
            u.Name.Contains(" SR", StringComparison.Ordinal) || u.Name.Contains("Key Object", StringComparison.Ordinal) ||
            u.Name.Contains("Encapsulated", StringComparison.Ordinal) || u.Name.Contains("Presentation State", StringComparison.Ordinal) ||
            u.Name.StartsWith("RT ", StringComparison.Ordinal) || u.Name.Contains("Segmentation", StringComparison.Ordinal);

        var ordered = new List<string>();
        void Add(string uid) { if (!string.IsNullOrWhiteSpace(uid) && !ordered.Contains(uid)) ordered.Add(uid); }
        foreach (var s in studySopClasses) Add(s);                                                   // exactly what the study contains
        foreach (var u in known.Where(IsReportLike)) Add(u.UID);                                     // SR, KO, dose, PR, PDF, ...
        foreach (var u in known.Where(u => u.StorageCategory == DicomStorageCategory.Image)) Add(u.UID); // images

        return ordered.Take(126)
            .Select((uid, i) =>
            {
                var pc = new DicomPresentationContext((byte)(2 * i + 3), DicomUID.Parse(uid), false, true); // SCP role: we receive
                foreach (var ts in syntaxes) pc.AddTransferSyntax(ts);
                return pc;
            })
            .ToList();
    }

    private static TransferResult Fail(string uid, int retrieved, int sent, string message)
    {
        AppLog.Error($"Transfer of study {uid}: {message}");
        return new TransferResult(false, retrieved, sent, message);
    }

    // ------------------------------------------------------------------ C-MOVE

    /// <summary>
    /// Asks the source PACS to send the study to Dicom Flow's own AE title (C-MOVE); the images arrive on
    /// Dicom Flow's listener port. The PACS must know Dicom Flow's AE title, IP and port.
    /// </summary>
    private async Task<(int Received, int Failures, string? Error)> RetrieveWithMoveAsync(PacsNode source, string uid,
        string folder, int expected, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var listenError = DicomListener.EnsureRunning(_settings.LocalPort, _settings.LocalAETitle, out bool startedHere);
        if (listenError != null)
            return (0, 0, $"Dicom Flow could not listen on port {_settings.LocalPort} for the images ({listenError}).");

        int received = 0, failures = 0, remainingReported = -1;
        DicomStatus? final = null;
        try
        {
            using (DicomListener.ReceiveStudy(uid, folder, () =>
                   {
                       var n = Interlocked.Increment(ref received);
                       progress?.Report(new TransferProgress(TransferStage.Retrieving, n, expected));
                   }))
            {
                var request = new DicomCMoveRequest(_settings.LocalAETitle, uid);
                request.OnResponseReceived = (_, rsp) =>
                {
                    if (rsp.Status.State == DicomState.Pending)
                    {
                        remainingReported = rsp.Remaining;
                    }
                    else
                    {
                        final = rsp.Status;
                        failures = rsp.Failures;
                    }
                };
                var client = CreateClient(source);
                await client.AddRequestAsync(request);
                await client.SendAsync(ct);

                // Stores travel on a separate association: give the last ones a moment to finish.
                for (int i = 0; i < 20 && final?.State == DicomState.Success && expected > 0 && Volatile.Read(ref received) < expected; i++)
                    await Task.Delay(250, ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (received, failures, DicomUtil.Explain(ex));
        }
        finally
        {
            if (startedHere && !_settings.ListenForEcho) DicomListener.Stop();
        }

        if (final == null) return (received, failures, "no final response from the PACS");
        if (final.State == DicomState.Failure || final.State == DicomState.Cancel)
        {
            var hint = final.Code == 0xA801
                ? $" - the PACS does not know Dicom Flow's AE title '{_settings.LocalAETitle}' as a move destination (register AE, this PC's IP and port {_settings.LocalPort} on the PACS, or use C-GET)"
                : "";
            return (received, failures, $"PACS returned {final}{hint}");
        }
        if (final.State == DicomState.Warning && failures == 0 && expected > 0 && received < expected)
            failures = expected - received;
        return (received, failures, null);
    }

    // ------------------------------------------------------------------ C-GET

    /// <summary>Retrieves the study over the same association (C-GET). No PACS registration of Dicom Flow is needed.</summary>
    private async Task<(int Received, int Failures, string? Error)> RetrieveWithGetAsync(PacsNode source, string uid,
        IReadOnlyList<string> studySopClasses, string folder, int expected, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        int received = 0, failures = 0;
        DicomStatus? final = null;
        try
        {
            var client = CreateClient(source);

            // Object types this association can receive (SCP role): the study's own SOP classes, Structured Reports
            // and other non-image objects, then images - see BuildRetrieveContexts.
            client.AdditionalPresentationContexts.AddRange(BuildRetrieveContexts(studySopClasses));

            client.OnCStoreRequest = async storeRequest =>
            {
                try
                {
                    await storeRequest.File.SaveAsync(Path.Combine(folder, storeRequest.SOPInstanceUID.UID + ".dcm"));
                    var n = Interlocked.Increment(ref received);
                    progress?.Report(new TransferProgress(TransferStage.Retrieving, n, expected));
                    return new DicomCStoreResponse(storeRequest, DicomStatus.Success);
                }
                catch (Exception ex)
                {
                    AppLog.Error($"Could not store retrieved image {storeRequest.SOPInstanceUID.UID}: {ex.Message}");
                    return new DicomCStoreResponse(storeRequest, DicomStatus.ProcessingFailure);
                }
            };

            var request = new DicomCGetRequest(uid);
            request.OnResponseReceived = (_, rsp) =>
            {
                if (rsp.Status.State != DicomState.Pending)
                {
                    final = rsp.Status;
                    failures = rsp.Failures;
                }
            };
            await client.AddRequestAsync(request);
            await client.SendAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (received, failures, DicomUtil.Explain(ex));
        }

        if (final == null) return (received, failures, "no final response from the PACS");
        if (final.State == DicomState.Failure || final.State == DicomState.Cancel)
            return (received, failures, $"PACS returned {final}" +
                                        (final.Code == 0x0122 || final.Code == 0x0211 ? " - this PACS may not support C-GET; try C-MOVE" : ""));
        return (received, failures, null);
    }

    private IDicomClient CreateClient(PacsNode node)
    {
        var client = DicomClientFactory.Create(node.Host, node.Port, false, _settings.LocalAETitle, node.AETitle);
        client.ClientOptions.AssociationRequestTimeoutInMs = _settings.TimeoutSeconds * 1000;
        return client;
    }
}
