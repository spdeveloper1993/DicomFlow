using Microsoft.Win32;

namespace DicomFlow.Models;

/// <summary>
/// Which Dicom Flow features are enabled. The installer writes one value per selected feature to
/// HKLM\SOFTWARE\SP\Dicom Flow\Features (64-bit view):
///   Upload   = 1  DICOM Upload (folder / CD import, viewer, tag editing, send to PACS)
///   Query    = 1  DICOM Upload with Query / Retrieve of patient details (PACS / Modality Worklist lookups)
///   Transfer = 1  DICOM Transfer (PACS to PACS)
///   Burn     = 1  DICOM CD/DVD Burn (from a PACS - with the reports - or from files on this PC)
///   Download = 1  DICOM Download (save studies with their reports from a PACS to a folder)
/// No key (portable exe, development, versions before 1.7) = everything enabled.
/// For testing, the environment variable DICOMFLOW_FEATURES (e.g. "Transfer" or "Upload,Query") overrides it.
/// </summary>
public sealed class FeatureFlags
{
    public const string RegistryKeyPath = @"SOFTWARE\SP\Dicom Flow\Features";

    /// <summary>Folder / CD import, viewing, tag editing and sending (also part of "Upload with Query").</summary>
    public bool Upload { get; init; }

    /// <summary>Query PACS / Modality Worklist for patient details.</summary>
    public bool Query { get; init; }

    /// <summary>DICOM Transfer between PACS.</summary>
    public bool Transfer { get; init; }

    /// <summary>DICOM CD/DVD Burn from a PACS.</summary>
    public bool Burn { get; init; }

    /// <summary>DICOM Download from a PACS to a folder.</summary>
    public bool Download { get; init; }

    /// <summary>Where the selection came from (for the log / About box).</summary>
    public string Source { get; init; } = "default";

    public static FeatureFlags All => new() { Upload = true, Query = true, Transfer = true, Burn = true, Download = true };

    public bool IsAll => Upload && Query && Transfer && Burn && Download;

    public static FeatureFlags Load()
    {
        var env = Environment.GetEnvironmentVariable("DICOMFLOW_FEATURES");
        if (!string.IsNullOrWhiteSpace(env))
            return From(env.Split(',', ';', ' ').Select(s => s.Trim()).Where(s => s.Length > 0), "DICOMFLOW_FEATURES");

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(RegistryKeyPath);
            if (key == null) return All; // not installed by a feature-aware setup
            var names = key.GetValueNames().Where(n => key.GetValue(n) is int v && v != 0);
            return From(names, "installer selection");
        }
        catch
        {
            return All;
        }
    }

    private static FeatureFlags From(IEnumerable<string> names, string source)
    {
        var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        bool query = set.Contains("Query");
        var flags = new FeatureFlags
        {
            Upload = set.Contains("Upload") || query, // "Upload with Query" includes uploading
            Query = query,
            Transfer = set.Contains("Transfer"),
            Burn = set.Contains("Burn"),
            Download = set.Contains("Download"),
            Source = source
        };
        // At least one feature must be enabled (the setup enforces this; protect against a damaged registry key).
        return flags.Upload || flags.Transfer || flags.Burn || flags.Download ? flags : All;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Upload) parts.Add(Query ? "DICOM Upload with Query / Retrieve" : "DICOM Upload");
        if (Transfer) parts.Add("DICOM Transfer");
        if (Burn) parts.Add("DICOM CD/DVD Burn");
        if (Download) parts.Add("DICOM Download");
        return string.Join(", ", parts);
    }
}
