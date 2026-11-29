namespace DicomFlow.Models;

/// <summary>One DICOM instance (file) of a series.</summary>
public record InstanceInfo(string Path, string SopInstanceUid, int InstanceNumber, int Frames);

/// <summary>A series inside a study.</summary>
public class SeriesItem
{
    public string SeriesInstanceUid { get; init; } = "";
    public string SeriesNumber { get; set; } = "";
    public string Description { get; set; } = "";
    public string Modality { get; set; } = "";
    public string SeriesDate { get; set; } = "";
    public string SeriesTime { get; set; } = "";
    public List<InstanceInfo> Instances { get; } = new();

    public int FrameCount => Instances.Sum(i => Math.Max(1, i.Frames));

    /// <summary>Instances in display order (Instance Number, then file name).</summary>
    public IEnumerable<InstanceInfo> Ordered =>
        Instances.OrderBy(i => i.InstanceNumber).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase);

    public string DisplayName
    {
        get
        {
            var number = int.TryParse(SeriesNumber, out var n) ? $"#{n} " : "";
            var desc = Description.Length > 0 ? Description : "(no description)";
            return $"{number}{Modality} - {desc}  [{Instances.Count}]";
        }
    }
}

/// <summary>A DICOM study found in a source folder / CD, with optional tag overrides.</summary>
public class StudyItem
{
    public string StudyInstanceUid { get; init; } = "";

    // Values as read from the source files.
    public string OrigPatientId { get; set; } = "";
    public string OrigPatientName { get; set; } = "";
    public string OrigAccession { get; set; } = "";

    public string PatientBirthDate { get; set; } = "";
    public string PatientSex { get; set; } = "";
    public string StudyDate { get; set; } = "";
    public string StudyTime { get; set; } = "";
    public string StudyId { get; set; } = "";
    public string StudyDescription { get; set; } = "";

    private readonly HashSet<string> _sopInstanceUids = new();
    private readonly Dictionary<string, SeriesItem> _series = new();

    public IEnumerable<SeriesItem> Series =>
        _series.Values.OrderBy(s => int.TryParse(s.SeriesNumber, out var n) ? n : int.MaxValue).ThenBy(s => s.Description);

    public IEnumerable<string> SeriesUids => _series.Keys;
    public int SeriesCount => _series.Count;

    public IEnumerable<string> Modalities =>
        _series.Values.Select(s => s.Modality).Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths of the (unique) instances in this study.</summary>
    public IReadOnlyList<string> Files => Series.SelectMany(s => s.Ordered).Select(i => i.Path).ToList();
    public int ImageCount => _sopInstanceUids.Count;

    /// <summary>Returns the series with this UID, creating it if needed.</summary>
    public SeriesItem GetOrAddSeries(string seriesUid, Func<SeriesItem> create)
    {
        if (!_series.TryGetValue(seriesUid, out var s))
            _series[seriesUid] = s = create();
        return s;
    }

    /// <summary>Adds an instance; returns false if the SOP Instance UID is already present.</summary>
    public bool AddInstance(SeriesItem series, InstanceInfo instance)
    {
        if (!_sopInstanceUids.Add(instance.SopInstanceUid)) return false;
        series.Instances.Add(instance);
        return true;
    }

    /// <summary>Folder the study was loaded from.</summary>
    public string SourcePath { get; set; } = "";

    /// <summary>Temporary cache folder (CD imports only).</summary>
    public string? CacheDir { get; set; }

    // Overrides (null = keep original).
    public string? NewPatientId { get; set; }
    public string? NewPatientName { get; set; }
    public string? NewAccession { get; set; }

    /// <summary>New Patient Birth Date (DICOM DA, yyyyMMdd; "" = clear). Null = keep original.</summary>
    public string? NewBirthDate { get; set; }

    /// <summary>True when <see cref="NewAccession"/> was generated automatically (Import_NNNNNN).</summary>
    public bool AutoAccession { get; set; }

    public bool Checked { get; set; } = true;
    public bool IsSent { get; set; }
    public string Status { get; set; } = "Ready";

    public string PatientId => NewPatientId ?? OrigPatientId;
    public string PatientName => NewPatientName ?? OrigPatientName;
    public string Accession => NewAccession ?? OrigAccession;
    public string BirthDate => NewBirthDate ?? PatientBirthDate;

    public bool IsModified => NewPatientId != null || NewPatientName != null || NewAccession != null || NewBirthDate != null;

    public string ModalityText => string.Join("/", Modalities.OrderBy(m => m));

    /// <summary>Adds instances from another scan result of the same study, skipping duplicates.</summary>
    public int MergeFrom(StudyItem other)
    {
        int added = 0;
        foreach (var os in other._series.Values)
        {
            var target = GetOrAddSeries(os.SeriesInstanceUid, () => new SeriesItem
            {
                SeriesInstanceUid = os.SeriesInstanceUid, SeriesNumber = os.SeriesNumber, Description = os.Description,
                Modality = os.Modality, SeriesDate = os.SeriesDate, SeriesTime = os.SeriesTime
            });
            foreach (var inst in os.Instances)
                if (AddInstance(target, inst)) added++;
        }
        return added;
    }
}
