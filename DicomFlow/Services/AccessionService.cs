using System.Globalization;
using System.Text;
using DicomFlow.Models;

namespace DicomFlow.Services;

/// <summary>
/// Generates date/time based accession numbers: "I" + first character of the patient name + ddMMyyHHmmss,
/// e.g. SMITH^JOHN on 11 Nov 2026 01:16:05 -> "IS111126011605" (14 chars, within DICOM SH 16).
///
/// Uniqueness: every issued number is recorded in %LocalAppData%\DicomFlow\accession_history.txt (file locked
/// while issuing, so several Dicom Flow windows are safe). If the value for the current second was already
/// issued (e.g. many studies loaded at once), the next free second is used, so a number is never repeated.
/// </summary>
public static class AccessionService
{
    public const string Prefix = "I";
    public const string TimeFormat = "ddMMyyHHmmss";
    public const string Description = "I + first character of patient name + date/time (ddMMyyHHmmss)";

    private static readonly object Sync = new();

    /// <summary>Shared by all Windows users of this PC (installation Config folder).</summary>
    public static string HistoryPath => Path.Combine(AppSettings.ConfigDir, "accession_history.txt");

    /// <summary>Per-user history of earlier versions; merged into the shared history so its numbers stay reserved.</summary>
    private static string LegacyHistoryPath => Path.Combine(AppSettings.DataDir, "accession_history.txt");

    /// <summary>First letter or digit of the patient name (accents removed, upper case); X when there is none.</summary>
    public static char NameChar(string patientName)
    {
        foreach (var c in (patientName ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var u = char.ToUpperInvariant(c);
            if (u is >= 'A' and <= 'Z' or >= '0' and <= '9') return u;
        }
        return 'X';
    }

    public static string Stem(string patientName) => Prefix + NameChar(patientName);

    public static bool IsGenerated(string? accession) =>
        accession != null && accession.Length == 2 + TimeFormat.Length && accession.StartsWith(Prefix) &&
        accession[2..].All(char.IsDigit);

    /// <summary>Generates and records a new accession number that was never issued on this PC.</summary>
    public static string Generate(string patientName, DateTime? now = null)
    {
        var stem = Stem(patientName);
        var t = now ?? DateTime.Now;
        t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, t.Kind); // whole seconds

        lock (Sync)
        {
            Directory.CreateDirectory(AppSettings.ConfigDir);
            using var fs = OpenExclusive();
            var issued = ReadHistory(fs);
            MergeLegacyHistory(fs, issued);

            for (int attempt = 0; attempt < 100_000; attempt++, t = t.AddSeconds(1))
            {
                var candidate = stem + t.ToString(TimeFormat, CultureInfo.InvariantCulture);
                if (issued.Contains(candidate)) continue; // already used: take the next free second

                fs.Seek(0, SeekOrigin.End);
                var line = Encoding.ASCII.GetBytes(candidate + Environment.NewLine);
                fs.Write(line, 0, line.Length);
                fs.Flush(true);
                return candidate;
            }
            throw new InvalidOperationException($"No free accession number found for prefix {stem}.");
        }
    }

    /// <summary>
    /// Appends numbers this user issued with an earlier (per-user) version to the shared history, once;
    /// the legacy file is then renamed so it is not merged again.
    /// </summary>
    private static void MergeLegacyHistory(FileStream fs, HashSet<string> issued)
    {
        try
        {
            if (!File.Exists(LegacyHistoryPath)) return;
            var missing = File.ReadAllLines(LegacyHistoryPath).Select(l => l.Trim())
                .Where(l => l.Length > 0 && issued.Add(l)).ToList();
            if (missing.Count > 0)
            {
                fs.Seek(0, SeekOrigin.End);
                var bytes = Encoding.ASCII.GetBytes(string.Join(Environment.NewLine, missing) + Environment.NewLine);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            File.Move(LegacyHistoryPath, LegacyHistoryPath + ".merged", overwrite: true);
            AppLog.Info($"{missing.Count} accession number(s) from this user's earlier history merged into {HistoryPath}.");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Could not merge earlier accession history: {ex.Message}");
        }
    }

    private static HashSet<string> ReadHistory(FileStream fs)
    {
        fs.Position = 0;
        using var reader = new StreamReader(fs, Encoding.ASCII, false, 4096, leaveOpen: true);
        var set = new HashSet<string>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) != null)
            if (line.Length > 0) set.Add(line.Trim());
        return set;
    }

    private static FileStream OpenExclusive()
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(HistoryPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 100)
            {
                Thread.Sleep(30); // another Dicom Flow instance is issuing a number
            }
        }
    }
}
