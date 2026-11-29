using DicomFlow.Models;
using FellowOakDicom;
using FellowOakDicom.Network;
using FellowOakDicom.Network.Client;

namespace DicomFlow.Services;

/// <summary>A study returned by a PACS C-FIND.</summary>
public class QueryResult
{
    public string PatientName { get; init; } = "";
    public string PatientId { get; init; } = "";
    public string BirthDate { get; init; } = "";
    public string Sex { get; init; } = "";
    public string Accession { get; init; } = "";
    public string StudyDate { get; init; } = "";
    public string StudyDescription { get; init; } = "";
    public string Modalities { get; init; } = "";
    public string Images { get; init; } = "";
    public string StudyInstanceUid { get; init; } = "";

    /// <summary>SOP Classes in Study (0008,0062) when the PACS returns it: tells which object types (images, SR, ...) to accept.</summary>
    public IReadOnlyList<string> SopClasses { get; init; } = Array.Empty<string>();

    public static QueryResult From(DicomDataset ds) => new()
    {
        SopClasses = ds.TryGetValues<string>(DicomTag.SOPClassesInStudy, out var sopClasses) && sopClasses != null
            ? sopClasses.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToArray()
            : Array.Empty<string>(),
        PatientName = DicomUtil.Get(ds, DicomTag.PatientName),
        PatientId = DicomUtil.Get(ds, DicomTag.PatientID),
        BirthDate = DicomUtil.Get(ds, DicomTag.PatientBirthDate),
        Sex = DicomUtil.Get(ds, DicomTag.PatientSex),
        Accession = DicomUtil.Get(ds, DicomTag.AccessionNumber),
        StudyDate = DicomUtil.Get(ds, DicomTag.StudyDate),
        StudyDescription = DicomUtil.Get(ds, DicomTag.StudyDescription),
        Modalities = DicomUtil.Get(ds, DicomTag.ModalitiesInStudy).Replace('\\', '/'),
        Images = DicomUtil.Get(ds, DicomTag.NumberOfStudyRelatedInstances),
        StudyInstanceUid = DicomUtil.Get(ds, DicomTag.StudyInstanceUID)
    };

    /// <summary>Maps a Modality Worklist item (scheduled order) to a result row.</summary>
    public static QueryResult FromWorklist(DicomDataset ds)
    {
        DicomDataset? sps = null;
        if (ds.TryGetSequence(DicomTag.ScheduledProcedureStepSequence, out var seq) && seq.Items.Count > 0)
            sps = seq.Items[0];

        var description = DicomUtil.Get(ds, DicomTag.RequestedProcedureDescription);
        if (description.Length == 0 && sps != null)
            description = DicomUtil.Get(sps, DicomTag.ScheduledProcedureStepDescription);

        return new QueryResult
        {
            PatientName = DicomUtil.Get(ds, DicomTag.PatientName),
            PatientId = DicomUtil.Get(ds, DicomTag.PatientID),
            BirthDate = DicomUtil.Get(ds, DicomTag.PatientBirthDate),
            Sex = DicomUtil.Get(ds, DicomTag.PatientSex),
            Accession = DicomUtil.Get(ds, DicomTag.AccessionNumber),
            StudyDate = sps != null ? DicomUtil.Get(sps, DicomTag.ScheduledProcedureStepStartDate) : "",
            StudyDescription = description,
            Modalities = sps != null ? DicomUtil.Get(sps, DicomTag.Modality) : "",
            StudyInstanceUid = DicomUtil.Get(ds, DicomTag.StudyInstanceUID)
        };
    }
}

public record SendResult(int Sent, int Failed, string? Error);

/// <summary>DICOM network operations: C-ECHO, C-FIND (study root) and C-STORE.</summary>
public class PacsService
{
    private const int MaxFilesPerAssociation = 100;
    private const long MaxBytesPerAssociation = 300L * 1024 * 1024;

    private readonly AppSettings _settings;

    public PacsService(AppSettings settings) => _settings = settings;

    private IDicomClient CreateClient(PacsNode node)
    {
        var client = DicomClientFactory.Create(node.Host, node.Port, false, _settings.LocalAETitle, node.AETitle);
        client.ClientOptions.AssociationRequestTimeoutInMs = _settings.TimeoutSeconds * 1000;
        client.NegotiateAsyncOps();
        return client;
    }

    public async Task<(bool Ok, string Message)> EchoAsync(PacsNode node, CancellationToken ct = default)
    {
        try
        {
            DicomStatus? status = null;
            var request = new DicomCEchoRequest { OnResponseReceived = (_, rsp) => status = rsp.Status };
            var client = CreateClient(node);
            await client.AddRequestAsync(request);
            await client.SendAsync(ct);

            if (status?.State == DicomState.Success)
                return (true, $"C-ECHO to {node} succeeded.");
            return (false, $"C-ECHO to {node} returned: {status?.ToString() ?? "no response"}");
        }
        catch (Exception ex)
        {
            return (false, $"C-ECHO to {node} failed: {ex.Message}");
        }
    }

    /// <summary>Study-root C-FIND at STUDY level. Wildcards (*, ?) are supported by most PACS.</summary>
    public async Task<List<QueryResult>> FindStudiesAsync(PacsNode node, string patientId, string patientName,
        string accession, DateTime? birthDate, DateTime? studyFrom, DateTime? studyTo, CancellationToken ct)
    {
        var request = new DicomCFindRequest(DicomQueryRetrieveLevel.Study);
        var ds = request.Dataset;

        ds.AddOrUpdate(DicomTag.PatientID, patientId);
        ds.AddOrUpdate(DicomTag.PatientName, patientName);
        ds.AddOrUpdate(DicomTag.AccessionNumber, accession);
        if (birthDate.HasValue)
            ds.AddOrUpdate(DicomTag.PatientBirthDate, birthDate.Value.ToString("yyyyMMdd"));
        else
            ds.AddOrUpdate(DicomTag.PatientBirthDate, "");

        if (studyFrom.HasValue || studyTo.HasValue)
        {
            var from = (studyFrom ?? new DateTime(1900, 1, 1)).Date;
            var to = (studyTo ?? DateTime.Today).Date;
            ds.AddOrUpdate(DicomTag.StudyDate, $"{from:yyyyMMdd}-{to:yyyyMMdd}");
        }
        else
        {
            ds.AddOrUpdate(DicomTag.StudyDate, "");
        }

        // Return keys
        ds.AddOrUpdate(DicomTag.PatientSex, "");
        ds.AddOrUpdate(DicomTag.StudyTime, "");
        ds.AddOrUpdate(DicomTag.StudyDescription, "");
        ds.AddOrUpdate(DicomTag.ModalitiesInStudy, "");
        ds.AddOrUpdate(DicomTag.StudyInstanceUID, "");
        ds.AddOrUpdate(DicomTag.NumberOfStudyRelatedInstances, "");
        ds.AddOrUpdate(DicomTag.SOPClassesInStudy, ""); // optional return key: object types in the study (images, SR, ...)

        var results = new List<QueryResult>();
        DicomStatus? final = null;
        request.OnResponseReceived = (_, rsp) =>
        {
            if (rsp.Status.State == DicomState.Pending && rsp.HasDataset)
            {
                lock (results) results.Add(QueryResult.From(rsp.Dataset));
            }
            else
            {
                final = rsp.Status;
            }
        };

        var client = CreateClient(node);
        await client.AddRequestAsync(request);
        await client.SendAsync(ct);

        if (final != null && final.State == DicomState.Failure)
            throw new InvalidOperationException($"PACS returned status {final}.");

        AppLog.Info($"C-FIND on {node}: ID='{patientId}' Name='{patientName}' Acc='{accession}' -> {results.Count} studies.");
        return results;
    }

    /// <summary>A series of a study as reported by the PACS (series-level C-FIND).</summary>
    public record SeriesInfo(string SeriesInstanceUid, string Modality, string Description, string Number, int Instances);

    /// <summary>Lists the series of a study with their object counts (images, SR, ...). Count is -1 when not returned.</summary>
    public async Task<List<SeriesInfo>> FindSeriesAsync(PacsNode node, string studyInstanceUid, CancellationToken ct)
    {
        var request = new DicomCFindRequest(DicomQueryRetrieveLevel.Series);
        var ds = request.Dataset;
        ds.AddOrUpdate(DicomTag.StudyInstanceUID, studyInstanceUid);
        ds.AddOrUpdate(DicomTag.SeriesInstanceUID, "");
        ds.AddOrUpdate(DicomTag.Modality, "");
        ds.AddOrUpdate(DicomTag.SeriesDescription, "");
        ds.AddOrUpdate(DicomTag.SeriesNumber, "");
        ds.AddOrUpdate(DicomTag.NumberOfSeriesRelatedInstances, "");

        var series = new List<SeriesInfo>();
        DicomStatus? final = null;
        request.OnResponseReceived = (_, rsp) =>
        {
            if (rsp.Status.State == DicomState.Pending && rsp.HasDataset)
            {
                var d = rsp.Dataset;
                var count = int.TryParse(DicomUtil.Get(d, DicomTag.NumberOfSeriesRelatedInstances), out var n) ? n : -1;
                lock (series)
                    series.Add(new SeriesInfo(DicomUtil.Get(d, DicomTag.SeriesInstanceUID), DicomUtil.Get(d, DicomTag.Modality),
                        DicomUtil.Get(d, DicomTag.SeriesDescription), DicomUtil.Get(d, DicomTag.SeriesNumber), count));
            }
            else final = rsp.Status;
        };
        var client = CreateClient(node);
        await client.AddRequestAsync(request);
        await client.SendAsync(ct);
        if (final != null && final.State == DicomState.Failure)
            throw new InvalidOperationException($"PACS returned status {final}.");
        return series;
    }

    /// <summary>
    /// Modality Worklist C-FIND (scheduled orders, usually from the RIS). Returns accession numbers for
    /// examinations that are not yet in the PACS.
    /// </summary>
    public async Task<List<QueryResult>> FindWorklistAsync(PacsNode node, string patientId, string patientName,
        string accession, string modality, DateTime? scheduledFrom, DateTime? scheduledTo, CancellationToken ct)
    {
        var request = new DicomCFindRequest(DicomUID.ModalityWorklistInformationModelFind);
        var ds = request.Dataset;

        ds.AddOrUpdate(DicomTag.PatientID, patientId);
        ds.AddOrUpdate(DicomTag.PatientName, patientName);
        ds.AddOrUpdate(DicomTag.AccessionNumber, accession);
        ds.AddOrUpdate(DicomTag.PatientBirthDate, "");
        ds.AddOrUpdate(DicomTag.PatientSex, "");
        ds.AddOrUpdate(DicomTag.StudyInstanceUID, "");
        ds.AddOrUpdate(DicomTag.RequestedProcedureID, "");
        ds.AddOrUpdate(DicomTag.RequestedProcedureDescription, "");
        ds.AddOrUpdate(DicomTag.ReferringPhysicianName, "");

        var sps = new DicomDataset
        {
            { DicomTag.Modality, modality },
            { DicomTag.ScheduledStationAETitle, "" },
            { DicomTag.ScheduledProcedureStepStartTime, "" },
            { DicomTag.ScheduledProcedureStepDescription, "" },
            { DicomTag.ScheduledProcedureStepID, "" }
        };
        if (scheduledFrom.HasValue || scheduledTo.HasValue)
        {
            var from = (scheduledFrom ?? new DateTime(1900, 1, 1)).Date;
            var to = (scheduledTo ?? DateTime.Today.AddYears(1)).Date;
            sps.AddOrUpdate(DicomTag.ScheduledProcedureStepStartDate, $"{from:yyyyMMdd}-{to:yyyyMMdd}");
        }
        else
        {
            sps.AddOrUpdate(DicomTag.ScheduledProcedureStepStartDate, "");
        }
        ds.AddOrUpdate(new DicomSequence(DicomTag.ScheduledProcedureStepSequence, sps));

        var results = new List<QueryResult>();
        DicomStatus? final = null;
        request.OnResponseReceived = (_, rsp) =>
        {
            if (rsp.Status.State == DicomState.Pending && rsp.HasDataset)
            {
                lock (results) results.Add(QueryResult.FromWorklist(rsp.Dataset));
            }
            else
            {
                final = rsp.Status;
            }
        };

        var client = CreateClient(node);
        await client.AddRequestAsync(request);
        await client.SendAsync(ct);

        if (final != null && final.State == DicomState.Failure)
            throw new InvalidOperationException($"Worklist returned status {final}.");

        AppLog.Info($"MWL C-FIND on {node}: ID='{patientId}' Name='{patientName}' Acc='{accession}' Modality='{modality}' -> {results.Count} orders.");
        return results;
    }

    /// <summary>Sends all instances of a study, applying the tag overrides in memory (source files are not modified).</summary>
    public async Task<SendResult> SendStudyAsync(PacsNode node, StudyItem study, IProgress<int>? progress,
        CancellationToken ct)
    {
        var files = study.Files;
        int sent = 0, failed = 0, processed = 0;
        string? fatal = null;

        foreach (var batch in MakeBatches(files))
        {
            ct.ThrowIfCancellationRequested();
            var client = CreateClient(node);
            int added = 0, responded = 0;

            foreach (var path in batch)
            {
                DicomFile file;
                try
                {
                    file = await DicomFile.OpenAsync(path, FileReadOption.ReadAll);
                    DicomUtil.ApplyEdits(file.Dataset, study, _settings.KeepOriginalPatientId);
                }
                catch (Exception ex)
                {
                    failed++;
                    AppLog.Error($"Cannot prepare '{path}': {DicomUtil.Explain(ex)}");
                    progress?.Report(1);
                    continue;
                }

                var name = Path.GetFileName(path);
                var request = new DicomCStoreRequest(file);
                request.OnResponseReceived = (_, rsp) =>
                {
                    Interlocked.Increment(ref responded);
                    if (rsp.Status.State is DicomState.Success or DicomState.Warning)
                    {
                        Interlocked.Increment(ref sent);
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                        AppLog.Error($"C-STORE of '{name}' rejected: {rsp.Status}");
                    }
                    progress?.Report(1);
                };
                await client.AddRequestAsync(request);
                added++;
            }

            processed += batch.Count;
            if (added == 0) continue;

            try
            {
                await client.SendAsync(ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                fatal = DicomUtil.Explain(ex);
                AppLog.Error($"Association with {node} failed: {fatal}");
            }

            int missing = added - responded;
            if (missing > 0)
            {
                failed += missing;
                progress?.Report(missing);
            }

            if (fatal != null)
            {
                int remaining = files.Count - processed;
                failed += remaining;
                progress?.Report(remaining);
                break;
            }
        }

        return new SendResult(sent, failed, fatal);
    }

    private static IEnumerable<List<string>> MakeBatches(IReadOnlyList<string> files)
    {
        var batch = new List<string>();
        long bytes = 0;
        foreach (var f in files)
        {
            long len = 0;
            try { len = new FileInfo(f).Length; } catch { /* missing file handled on open */ }

            if (batch.Count > 0 && (batch.Count >= MaxFilesPerAssociation || bytes + len > MaxBytesPerAssociation))
            {
                yield return batch;
                batch = new List<string>();
                bytes = 0;
            }
            batch.Add(f);
            bytes += len;
        }
        if (batch.Count > 0) yield return batch;
    }
}
