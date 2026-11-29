using System.Text;
using DicomFlow.Models;

namespace DicomFlow.Services;

public record DownloadResult(bool Success, string Message, string? Folder, int Objects);

/// <summary>
/// DICOM Download: retrieves complete studies (images, Structured Reports, key objects, PDF ... - everything the
/// PACS holds for the study) with C-MOVE or C-GET and saves them as DICOM files in a folder on this PC:
/// <c>&lt;target&gt;\&lt;Patient name&gt;_&lt;Patient ID&gt;\&lt;Study date&gt;_&lt;Accession or description&gt;\*.dcm</c>.
/// Each study is retrieved into a temporary folder first and only moved to the target when it is complete, so the
/// target never holds a partial study; the temporary folder is always deleted.
/// </summary>
public class DownloadService
{
    private readonly TransferService _transfer;

    public DownloadService(AppSettings settings) => _transfer = new TransferService(settings);

    public static string TempRoot => Path.Combine(AppSettings.DataDir, "Download");

    public async Task<DownloadResult> DownloadStudyAsync(PacsNode source, string method, QueryResult study, string targetRoot,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var temp = Path.Combine(TempRoot, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}");
        try
        {
            var r = await _transfer.RetrieveStudyAsync(source, method, study, temp, progress, ct);
            if (!r.Success)
                return Fail(study, r.Message.Replace("study not complete", "nothing saved"));

            var folder = UniqueFolder(Path.Combine(targetRoot, PatientFolderName(study), StudyFolderName(study)));
            Directory.CreateDirectory(folder);
            var files = Directory.GetFiles(temp, "*", SearchOption.AllDirectories);
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                File.Move(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
            }
            AppLog.Info($"Download: study {study.StudyInstanceUid} [{study.PatientName} / {study.PatientId} / Acc {study.Accession}] " +
                        $"from {source}: {files.Length} objects saved in {folder}.");
            return new DownloadResult(true, $"Saved ({files.Length} objects)", folder, files.Length);
        }
        finally
        {
            CacheService.DeleteCache(temp); // always: success, error or cancel
        }
    }

    private static DownloadResult Fail(QueryResult study, string message)
    {
        AppLog.Error($"Download of study {study.StudyInstanceUid} failed: {message}");
        return new DownloadResult(false, message, null, 0);
    }

    /// <summary>"SMITH JOHN_12345" (file-system safe).</summary>
    public static string PatientFolderName(QueryResult s)
    {
        var name = s.PatientName.Replace('^', ' ').Trim();
        return Safe($"{(name.Length > 0 ? name : "NO NAME")}_{(s.PatientId.Length > 0 ? s.PatientId : "NOID")}");
    }

    /// <summary>"2024-05-20_ACC123" or "2024-05-20_CT CHEST" (file-system safe).</summary>
    public static string StudyFolderName(QueryResult s)
    {
        var date = s.StudyDate.Length == 8 ? DicomUtil.FormatDate(s.StudyDate) : "nodate";
        var tail = s.Accession.Length > 0 ? s.Accession : s.StudyDescription.Length > 0 ? s.StudyDescription : s.StudyInstanceUid;
        return Safe($"{date}_{tail}");
    }

    public static string Safe(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var ch in text) sb.Append(invalid.Contains(ch) || ch < 32 ? '_' : ch);
        var result = sb.ToString().Trim().TrimEnd('.');
        if (result.Length > 80) result = result[..80].TrimEnd();
        return result.Length > 0 ? result : "_";
    }

    /// <summary>The folder itself when it is new or empty, otherwise "folder (2)", "folder (3)", ...</summary>
    private static string UniqueFolder(string folder)
    {
        bool Free(string f) => !Directory.Exists(f) || !Directory.EnumerateFileSystemEntries(f).Any();
        if (Free(folder)) return folder;
        for (int i = 2; ; i++)
        {
            var candidate = $"{folder} ({i})";
            if (Free(candidate)) return candidate;
        }
    }
}
