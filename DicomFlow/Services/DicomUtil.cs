using DicomFlow.Models;
using FellowOakDicom;

namespace DicomFlow.Services;

public static class DicomUtil
{
    /// <summary>
    /// Other Patient IDs (0010,1000) - retired in the standard (replaced by the Other Patient IDs Sequence) but still
    /// read by many PACS, so it is written as well for compatibility.
    /// </summary>
    private static readonly DicomTag OtherPatientIds = new(0x0010, 0x1000);

    /// <summary>File types commonly found on CDs that are never DICOM (viewers, autorun, html, ...).</summary>
    private static readonly HashSet<string> SkipExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".txt", ".htm", ".html", ".xml", ".xsl", ".pdf", ".jpg", ".jpeg", ".png", ".gif",
        ".bmp", ".ico", ".inf", ".ini", ".css", ".js", ".zip", ".cab", ".msi", ".bat", ".cmd", ".cfg",
        ".config", ".manifest", ".chm", ".sys", ".ocx", ".log", ".json", ".jar", ".class", ".mp4", ".avi",
        ".lnk", ".url", ".rtf", ".doc", ".docx", ".app", ".dylib", ".so", ".pak", ".ttf", ".svg", ".mui"
    };

    public const string VcRuntimeHint =
        "The image is compressed and the image decoder could not be loaded. Install the 'Microsoft Visual C++ " +
        "2015-2022 Redistributable (x64)' (included in DicomFlow-Setup.exe) and restart Dicom Flow.";

    /// <summary>
    /// User-friendly error text. The native codec library (Dicom.Native.dll, used for JPEG / JPEG-LS / JPEG 2000 /
    /// RLE) needs the Visual C++ runtime; if it is missing, say so instead of showing a DLL load error.
    /// </summary>
    public static string Explain(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException ||
                e.Message.Contains("Dicom.Native", StringComparison.OrdinalIgnoreCase) ||
                e.Message.Contains("vcruntime", StringComparison.OrdinalIgnoreCase) ||
                e.Message.Contains("msvcp140", StringComparison.OrdinalIgnoreCase))
                return VcRuntimeHint + $" (Details: {e.Message})";
        }
        return ex.Message;
    }

    public static bool ShouldSkip(string path)
    {
        var name = Path.GetFileName(path);
        if (name.Equals("DICOMDIR", StringComparison.OrdinalIgnoreCase)) return true;
        return SkipExtensions.Contains(Path.GetExtension(path));
    }

    public static string Get(DicomDataset ds, DicomTag tag)
    {
        try
        {
            return ds.TryGetString(tag, out var v) ? (v ?? "").Trim() : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>yyyyMMdd -> yyyy-MM-dd (other formats returned unchanged).</summary>
    public static string FormatDate(string da) =>
        da.Length == 8 && da.All(char.IsDigit) ? $"{da[..4]}-{da.Substring(4, 2)}-{da.Substring(6, 2)}" : da;

    /// <summary>Applies the study's Patient ID / Name / Accession overrides to a dataset.</summary>
    public static void ApplyEdits(DicomDataset ds, StudyItem st, bool keepOriginalId)
    {
        var newValues = new[] { st.NewPatientId, st.NewPatientName, st.NewAccession };
        if (newValues.Any(v => v != null && v.Any(c => c > 127)))
        {
            var charset = Get(ds, DicomTag.SpecificCharacterSet);
            if (charset.Length == 0)
            {
                // Non-ASCII characters and no character set declared: use UTF-8 (superset of default repertoire).
                ds.AddOrUpdate(DicomTag.SpecificCharacterSet, "ISO_IR 192");
            }
            else if (!CanEncode(charset, newValues))
            {
                // e.g. a Cyrillic name for a file declared as Latin-1 (ISO_IR 100): the declared character set cannot
                // hold the new value, so the whole object is converted to UTF-8 (PS3.5 6.1).
                ConvertToUtf8(ds);
            }
        }

        if (st.NewPatientId != null)
        {
            var current = Get(ds, DicomTag.PatientID);
            if (keepOriginalId && current.Length > 0 && current != st.NewPatientId)
            {
                var others = new List<string>();
                if (ds.TryGetValues<string>(OtherPatientIds, out var existing) && existing != null)
                    others.AddRange(existing.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (!others.Contains(current)) others.Add(current);
                ds.AddOrUpdate(OtherPatientIds, others.ToArray());
                AddOtherPatientIdItem(ds, current);
            }
            ds.AddOrUpdate(DicomTag.PatientID, st.NewPatientId);
        }

        if (st.NewPatientName != null)
            ds.AddOrUpdate(DicomTag.PatientName, st.NewPatientName);

        if (st.NewAccession != null)
            ds.AddOrUpdate(DicomTag.AccessionNumber, st.NewAccession);

        if (st.NewBirthDate != null)
            ds.AddOrUpdate(DicomTag.PatientBirthDate, st.NewBirthDate);
    }

    /// <summary>
    /// True when every value can be written in the declared Specific Character Set. Only single-byte / single-term
    /// character sets are checked exactly; code extensions (ISO 2022, multiple terms) are treated as "cannot".
    /// </summary>
    private static bool CanEncode(string charset, IEnumerable<string?> values)
    {
        var terms = charset.Split('\\');
        if (terms.Length != 1) return false;
        if (terms[0].Trim() == "ISO_IR 192") return true;
        try
        {
            var enc = (System.Text.Encoding)DicomEncoding.GetEncoding(terms[0].Trim()).Clone();
            enc.EncoderFallback = System.Text.EncoderFallback.ExceptionFallback;
            foreach (var v in values)
                if (!string.IsNullOrEmpty(v)) enc.GetBytes(v);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Re-encodes every character-set dependent text value (SH, LO, ST, LT, UT, UC, PN - also inside sequences)
    /// as UTF-8 and declares Specific Character Set = ISO_IR 192.
    /// </summary>
    public static void ConvertToUtf8(DicomDataset ds)
    {
        var values = new List<(DicomDataset Owner, DicomVR Vr, DicomTag Tag, string[] Values)>();
        void Collect(DicomDataset d)
        {
            foreach (var item in d.ToList())
            {
                if (item is DicomSequence seq)
                    foreach (var child in seq.Items) Collect(child);
                else if (item is DicomStringElement se && se.ValueRepresentation.IsStringEncoded && item.Tag != DicomTag.SpecificCharacterSet)
                    values.Add((d, se.ValueRepresentation, se.Tag, se.Get<string[]>()));
            }
        }
        Collect(ds);
        ds.AddOrUpdate(DicomTag.SpecificCharacterSet, "ISO_IR 192");
        void Declare(DicomDataset d)
        {
            foreach (var seq in d.OfType<DicomSequence>().ToList())
                foreach (var child in seq.Items)
                {
                    if (child.Contains(DicomTag.SpecificCharacterSet)) child.AddOrUpdate(DicomTag.SpecificCharacterSet, "ISO_IR 192");
                    Declare(child);
                }
        }
        Declare(ds);
        foreach (var (owner, vr, tag, vals) in values)
        {
            owner.Remove(tag);
            owner.Add(vr, tag, vals);
        }
    }

    /// <summary>
    /// Records the replaced Patient ID in the Other Patient IDs Sequence (0010,1002) - the current standard attribute
    /// (PS3.3 Patient Module). Each item: Patient ID, Issuer of Patient ID (when the file has one) and
    /// Type of Patient ID = TEXT. Existing items are kept; the same ID / issuer is not added twice.
    /// </summary>
    private static void AddOtherPatientIdItem(DicomDataset ds, string oldId)
    {
        var issuer = Get(ds, DicomTag.IssuerOfPatientID);
        var items = new List<DicomDataset>();
        if (ds.TryGetSequence(DicomTag.OtherPatientIDsSequence, out var seq))
            items.AddRange(seq.Items);
        if (items.Any(i => Get(i, DicomTag.PatientID) == oldId && Get(i, DicomTag.IssuerOfPatientID) == issuer))
            return;

        var item = new DicomDataset { { DicomTag.PatientID, oldId } };
        if (issuer.Length > 0) item.Add(DicomTag.IssuerOfPatientID, issuer);
        // Issuer of Patient ID Qualifiers Sequence carries the assigning authority when present
        if (ds.TryGetSequence(DicomTag.IssuerOfPatientIDQualifiersSequence, out var qualifiers) && qualifiers.Items.Count > 0)
            item.Add(new DicomSequence(DicomTag.IssuerOfPatientIDQualifiersSequence, qualifiers.Items.Select(q => q.Clone()).ToArray()));
        item.Add(DicomTag.TypeOfPatientID, "TEXT");
        items.Add(item);
        ds.AddOrUpdate(new DicomSequence(DicomTag.OtherPatientIDsSequence, items.ToArray()));
    }

    /// <summary>
    /// Parses a birth date typed by the user or returned by a PACS into DICOM DA (yyyyMMdd).
    /// Accepts yyyyMMdd, yyyy-MM-dd, yyyy.MM.dd, yyyy/MM/dd and dd-MM-yyyy / dd.MM.yyyy / dd/MM/yyyy.
    /// Empty input -> "" (clears the tag). Returns null when the text is not a valid date.
    /// </summary>
    public static string? ParseBirthDate(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return "";
        var formats = new[] { "yyyyMMdd", "yyyy-MM-dd", "yyyy.MM.dd", "yyyy/MM/dd", "dd-MM-yyyy", "dd.MM.yyyy", "dd/MM/yyyy" };
        if (DateTime.TryParseExact(text, formats, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) && d.Year >= 1850 && d <= DateTime.Today)
            return d.ToString("yyyyMMdd");
        return null;
    }
}
