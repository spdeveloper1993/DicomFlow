using System.Text.Json;
using System.Text.Json.Serialization;

namespace DicomFlow.Models;

/// <summary>A remote DICOM node (PACS).</summary>
public class PacsNode
{
    public string Name { get; set; } = "PACS";
    public string AETitle { get; set; } = "PACS";
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 104;

    public PacsNode Clone() => new() { Name = Name, AETitle = AETitle, Host = Host, Port = Port };

    public override string ToString() => $"{Name} ({AETitle}@{Host}:{Port})";
}

/// <summary>
/// Application settings shared by all Windows users of this PC.
/// Stored as JSON in the installation folder: &lt;install dir&gt;\Config\settings.json
/// (the installer gives the local Users group modify rights on that folder only).
/// </summary>
public class AppSettings
{
    /// <summary>Per-user data (logs, CD cache, personal preferences): %LocalAppData%\DicomFlow.</summary>
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DicomFlow");

    /// <summary>Shared configuration folder next to DicomFlow.exe.</summary>
    public static string ConfigDir => Path.Combine(AppContext.BaseDirectory, "Config");

    public static string SettingsPath => Path.Combine(ConfigDir, "settings.json");

    /// <summary>Location used by Dicom Flow 1.0 - 1.4 (per user); migrated on first start.</summary>
    public static string LegacySettingsPath => Path.Combine(DataDir, "settings.json");

    /// <summary>Default CD cache: per user, so it is stored with the variable, not an expanded path.</summary>
    public const string DefaultCacheRoot = @"%LOCALAPPDATA%\DicomFlow\Cache";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    /// <summary>Calling AE title used by Dicom Flow.</summary>
    public string LocalAETitle { get; set; } = "DICOMFLOW";

    /// <summary>Dicom Flow's own DICOM port (register on the PACS together with the AE title and this PC's IP).</summary>
    public int LocalPort { get; set; } = 11112;

    /// <summary>Listen on <see cref="LocalPort"/> and answer C-ECHO (lets the PACS verify the connection).</summary>
    public bool ListenForEcho { get; set; }

    /// <summary>Give every imported study a new unique, date/time based accession number.</summary>
    public bool AutoAccession { get; set; } = true;

    public List<PacsNode> Nodes { get; set; } = new();

    /// <summary>Name of the node images are sent to (C-STORE).</summary>
    public string? StoreNodeName { get; set; }

    /// <summary>Name of the node patients are queried from (C-FIND).</summary>
    public string? QueryNodeName { get; set; }

    /// <summary>Name of the Modality Worklist (MWL) node, usually the RIS. Null = worklist not used.</summary>
    public string? WorklistNodeName { get; set; }

    /// <summary>Root folder for temporary CD/DVD caches. May contain environment variables.</summary>
    public string CacheRoot { get; set; } = DefaultCacheRoot;

    public bool DeleteCacheAfterUpload { get; set; } = true;

    /// <summary>When the Patient ID is changed, keep the original in the Other Patient IDs Sequence (0010,1002) and, for older PACS, the retired Other Patient IDs (0010,1000).</summary>
    public bool KeepOriginalPatientId { get; set; } = true;

    public int TimeoutSeconds { get; set; } = 30;

    // ---- DICOM Transfer (PACS -> PACS), last used choices
    public string? TransferSourceNodeName { get; set; }
    public string? TransferDestinationNodeName { get; set; }

    /// <summary>"C-MOVE" (source PACS pushes to Dicom Flow's AE/port) or "C-GET" (same connection).</summary>
    public string TransferRetrieveMethod { get; set; } = "C-MOVE";

    /// <summary>Cache folder for the current user (environment variables expanded).</summary>
    [JsonIgnore] public string CacheRootPath => Environment.ExpandEnvironmentVariables(CacheRoot);

    [JsonIgnore] public PacsNode? StoreNode => FindNode(StoreNodeName);
    [JsonIgnore] public PacsNode? QueryNode => FindNode(QueryNodeName);
    [JsonIgnore] public PacsNode? WorklistNode => Nodes.FirstOrDefault(n => n.Name == WorklistNodeName);

    private PacsNode? FindNode(string? name) =>
        Nodes.FirstOrDefault(n => n.Name == name) ?? Nodes.FirstOrDefault();

    /// <summary>Messages from loading (migration, errors) for the activity log.</summary>
    [JsonIgnore] public List<string> LoadNotes { get; } = new();

    public static AppSettings Load()
    {
        if (File.Exists(SettingsPath))
        {
            try
            {
                return JsonSerializer.Deserialize<AppSettings>(ReadShared(SettingsPath), JsonOpts) ?? new AppSettings();
            }
            catch (Exception ex)
            {
                var s = new AppSettings();
                s.LoadNotes.Add($"ERROR: Shared settings file could not be read ({ex.Message}); using defaults: {SettingsPath}");
                return s;
            }
        }

        // First start with the shared configuration: take over the settings of an earlier per-user version.
        if (File.Exists(LegacySettingsPath))
        {
            try
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(LegacySettingsPath), JsonOpts) ?? new AppSettings();
                var legacyDefaultCache = Path.Combine(DataDir, "Cache");
                if (string.Equals(s.CacheRoot.TrimEnd('\\'), legacyDefaultCache, StringComparison.OrdinalIgnoreCase))
                    s.CacheRoot = DefaultCacheRoot; // per-user path -> per-user variable
                try
                {
                    s.Save();
                    s.LoadNotes.Add($"Settings of this user were copied to the shared configuration: {SettingsPath}");
                }
                catch (Exception ex)
                {
                    s.LoadNotes.Add($"ERROR: Could not create the shared configuration ({ex.Message}): {SettingsPath}");
                }
                return s;
            }
            catch
            {
                // unreadable legacy file - ignore
            }
        }
        return new AppSettings();
    }

    /// <summary>Writes the shared settings atomically (other users may be reading them).</summary>
    public void Save()
    {
        Directory.CreateDirectory(ConfigDir);
        var tmp = SettingsPath + "." + Environment.UserName + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOpts), JsonOpts)!;

    private static string ReadShared(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50); // being replaced by another user's save
            }
        }
    }
}

/// <summary>Personal preferences of the current Windows user (%LocalAppData%\DicomFlow\user.json).</summary>
public class UserPrefs
{
    private static string FilePath => Path.Combine(AppSettings.DataDir, "user.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public bool DarkTheme { get; set; }

    /// <summary>Colour theme name (see FlowTheme); DarkTheme is kept for older versions.</summary>
    public string? Theme { get; set; }

    // Last choices in DICOM Transfer / Burn (per user, so normal users never write the shared configuration)
    public string? TransferSourceNodeName { get; set; }
    public string? TransferDestinationNodeName { get; set; }
    public string? TransferRetrieveMethod { get; set; }
    public string? BurnSourceNodeName { get; set; }
    public string? BurnRetrieveMethod { get; set; }
    public string? DownloadSourceNodeName { get; set; }
    public string? DownloadRetrieveMethod { get; set; }
    public string? DownloadFolder { get; set; }

    public static UserPrefs Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UserPrefs>(File.ReadAllText(FilePath), JsonOpts) ?? new UserPrefs();

            // Earlier versions kept the theme in the per-user settings file.
            if (File.Exists(AppSettings.LegacySettingsPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(AppSettings.LegacySettingsPath));
                if (doc.RootElement.TryGetProperty("DarkTheme", out var dark) && dark.ValueKind == JsonValueKind.True)
                    return new UserPrefs { DarkTheme = true };
            }
        }
        catch
        {
            // ignore - defaults
        }
        return new UserPrefs();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpts));
    }
}
