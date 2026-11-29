using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>
/// Looks up patient / accession details to use when updating tags:
/// PACS (C-FIND on existing studies) or Modality Worklist (C-FIND on scheduled orders).
/// </summary>
public class QueryForm : Form
{
    public QueryResult? SelectedResult { get; private set; }
    public bool UseAccession { get; private set; }
    public bool FromWorklist => _rbMwl.Checked;

    private readonly AppSettings _settings;
    private readonly PacsNode? _pacsNode;
    private readonly PacsNode? _mwlNode;
    private List<QueryResult> _results = new();
    private CancellationTokenSource? _cts;

    private readonly RadioButton _rbPacs = new() { Text = "PACS (existing studies)", AutoSize = true };
    private readonly RadioButton _rbMwl = new() { Text = "Modality Worklist (scheduled orders)", AutoSize = true };
    private readonly TextBox _txtId = new() { Width = 150, MaxLength = 64 };
    private readonly TextBox _txtName = new() { Width = 190 };
    private readonly TextBox _txtAcc = new() { Width = 130, MaxLength = 16 };
    private readonly TextBox _txtModality = new() { Width = 50, MaxLength = 16, CharacterCasing = CharacterCasing.Upper };
    private readonly Label _lblModality = new() { Text = "Modality:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly DateTimePicker _dtDob = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Width = 125 };
    private readonly DateTimePicker _dtFrom = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Width = 125 };
    private readonly DateTimePicker _dtTo = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Width = 125 };
    private readonly Label _lblDateFrom = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Button _btnSearch = new() { Text = "Search", AutoSize = true };
    private readonly DataGridView _grid = new();
    private readonly Label _lblStatus = new() { AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(0, 8, 0, 0) };
    private readonly Button _btnUsePatient = new() { Text = "Use Patient ID + Name + Birth Date", AutoSize = true, Enabled = false };
    private readonly Button _btnUseAll = new() { Text = "Use Patient ID + Name + Birth Date + Accession", AutoSize = true, Enabled = false };

    public QueryForm(AppSettings settings, PacsNode? pacsNode, PacsNode? mwlNode, StudyItem? reference, bool allowAccession = true)
    {
        _settings = settings;
        _pacsNode = pacsNode;
        _mwlNode = mwlNode;
        BuildUi(reference);
        // With auto-generated accession numbers only patient ID + name are taken over.
        _btnUseAll.Visible = allowAccession;
        DicomFlow.Controls.UiKit.MakePrimary(allowAccession ? _btnUseAll : _btnUsePatient);

        if (reference != null)
        {
            // Pre-fill with the family name from the source study - the most common reconciliation search.
            var family = reference.OrigPatientName.Split('^')[0].Trim();
            if (family.Length > 0) _txtName.Text = family + "*";
        }
        _dtDob.Checked = _dtFrom.Checked = _dtTo.Checked = false;

        _rbPacs.Enabled = pacsNode != null;
        _rbMwl.Enabled = mwlNode != null;
        if (mwlNode == null) _rbMwl.Text += " - not configured";
        (pacsNode != null ? _rbPacs : _rbMwl).Checked = true;
        UpdateMode();
        DicomFlow.Controls.UiKit.Apply(this);
    }

    private PacsNode CurrentNode => (_rbMwl.Checked ? _mwlNode : _pacsNode)!;

    private void BuildUi(StudyItem? reference)
    {
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Size = new Size(1150, 660);
        MinimumSize = new Size(950, 500);

        var top = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 0) };
        var refLabel = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, ForeColor = Color.FromArgb(40, 70, 130),
            Padding = new Padding(0, 0, 0, 8),
            Text = reference == null
                ? "Use * as a wildcard (e.g. SMITH*)."
                : $"Source study:  {reference.OrigPatientName}   |   ID: {reference.OrigPatientId}   |   DOB: {DicomUtil.FormatDate(reference.PatientBirthDate)}" +
                  $"   |   Sex: {reference.PatientSex}   |   Accession: {reference.OrigAccession}   |   Study: {DicomUtil.FormatDate(reference.StudyDate)} {reference.StudyDescription}" +
                  "\nUse * as a wildcard (e.g. SMITH*)."
        };

        var source = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 4) };
        source.Controls.Add(new Label { Text = "Search in:", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 5, 6, 0) });
        source.Controls.Add(_rbPacs);
        source.Controls.Add(_rbMwl);
        _rbPacs.CheckedChanged += (_, _) => UpdateMode();
        _rbMwl.CheckedChanged += (_, _) => UpdateMode();

        // Two fixed rows of filters (a wrapping FlowLayoutPanel clips its second row when docked).
        FlowLayoutPanel Row() => new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 2) };
        static Label L(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        var row1 = Row();
        row1.Controls.AddRange(new Control[] { L("Patient ID:"), _txtId, L("Patient Name:"), _txtName, L("Accession:"), _txtAcc, _lblModality, _txtModality });
        var row2 = Row();
        row2.Controls.AddRange(new Control[] { L("Birth Date:"), _dtDob, _lblDateFrom, _dtFrom, L("to:"), _dtTo, _btnSearch });
        _btnSearch.Margin = new Padding(12, 2, 3, 3);
        DicomFlow.Controls.UiKit.SetGlyph(_btnSearch, DicomFlow.Controls.UiKit.IcoSearch, DicomFlow.Controls.Tone.Accent);
        _btnSearch.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnSearch.Click += async (_, _) => await SearchAsync();

        top.Controls.Add(row2);
        top.Controls.Add(row1);
        top.Controls.Add(source);
        top.Controls.Add(refLabel);

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        foreach (var (header, weight) in new[]
                 {
                     ("Patient Name", 22), ("Patient ID", 14), ("Birth Date", 10), ("Sex", 5), ("Accession", 12),
                     ("Study Date", 10), ("Modality", 8), ("Study Description", 22), ("Images", 7), ("Study Instance UID", 30)
                 })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight });
        _grid.SelectionChanged += (_, _) => _btnUsePatient.Enabled = _btnUseAll.Enabled = _grid.SelectedRows.Count > 0;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Choose(_btnUseAll.Visible); };

        var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        gridPanel.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(10, 4, 10, 10) };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft
        };
        var btnCancel = new Button { Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true };
        _btnUseAll.Click += (_, _) => Choose(true);
        _btnUsePatient.Click += (_, _) => Choose(false);
        buttons.Controls.Add(btnCancel);
        buttons.Controls.Add(_btnUseAll);
        buttons.Controls.Add(_btnUsePatient);
        bottom.Controls.Add(buttons);
        bottom.Controls.Add(_lblStatus);

        CancelButton = btnCancel;
        AcceptButton = _btnSearch;

        Controls.Add(gridPanel);
        Controls.Add(bottom);
        Controls.Add(top);

        FormClosing += (_, _) => _cts?.Cancel();
    }

    private void UpdateMode()
    {
        bool mwl = _rbMwl.Checked;
        var node = mwl ? _mwlNode : _pacsNode;
        Text = $"Dicom Flow - Query {(mwl ? "Modality Worklist" : "PACS")}: {node}";
        _btnSearch.Text = mwl ? "Search Worklist" : "Search PACS";
        _lblModality.Visible = _txtModality.Visible = mwl;
        _lblDateFrom.Text = mwl ? "Scheduled from:" : "Study Date from:";
        _grid.Columns[5].HeaderText = mwl ? "Scheduled Date" : "Study Date";
        _grid.Columns[7].HeaderText = mwl ? "Requested Procedure" : "Study Description";
        _grid.Columns[8].Visible = !mwl;
        _grid.Rows.Clear();
        _results.Clear();
        _lblStatus.Text = "";
    }

    private async Task SearchAsync()
    {
        var id = _txtId.Text.Trim();
        var name = _txtName.Text.Trim();
        var acc = _txtAcc.Text.Trim();
        var modality = _rbMwl.Checked ? _txtModality.Text.Trim() : "";
        if (id.Length == 0 && name.Length == 0 && acc.Length == 0 && modality.Length == 0 &&
            !_dtDob.Checked && !_dtFrom.Checked && !_dtTo.Checked)
        {
            MessageBox.Show(this, "Enter at least one search criterion.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (name.Length > 0 && !name.Contains('*') && !name.Contains('?')) name += "*";

        _cts = new CancellationTokenSource();
        _btnSearch.Enabled = false;
        _rbPacs.Enabled = _rbMwl.Enabled = false;
        UseWaitCursor = true;
        _lblStatus.Text = "Searching...";
        _grid.Rows.Clear();
        try
        {
            var svc = new PacsService(_settings);
            DateTime? from = _dtFrom.Checked ? _dtFrom.Value : null, to = _dtTo.Checked ? _dtTo.Value : null;
            var results = _rbMwl.Checked
                ? await svc.FindWorklistAsync(CurrentNode, id, name, acc, modality, from, to, _cts.Token)
                : await svc.FindStudiesAsync(CurrentNode, id, name, acc, _dtDob.Checked ? _dtDob.Value : null, from, to, _cts.Token);

            // Birth date is filtered locally (worklists rarely support it as a matching key).
            if (_dtDob.Checked)
            {
                var dob = _dtDob.Value.ToString("yyyyMMdd");
                results = results.Where(r => r.BirthDate.Length == 0 || r.BirthDate == dob).ToList();
            }

            _results = results.OrderBy(r => r.PatientName).ThenByDescending(r => r.StudyDate).ToList();
            foreach (var r in _results)
                _grid.Rows.Add(r.PatientName, r.PatientId, DicomUtil.FormatDate(r.BirthDate), r.Sex, r.Accession,
                    DicomUtil.FormatDate(r.StudyDate), r.Modalities, r.StudyDescription, r.Images, r.StudyInstanceUid);
            _lblStatus.Text = _results.Count == 0
                ? "No matches found."
                : $"{_results.Count} {(_rbMwl.Checked ? "scheduled orders" : "studies")} found.";
        }
        catch (OperationCanceledException)
        {
            _lblStatus.Text = "Cancelled.";
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "Query failed.";
            AppLog.Error($"C-FIND failed: {ex.Message}");
            MessageBox.Show(this, $"Query failed:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _btnSearch.Enabled = true;
            _rbPacs.Enabled = _pacsNode != null;
            _rbMwl.Enabled = _mwlNode != null;
            UseWaitCursor = false;
        }
    }

    private void Choose(bool withAccession)
    {
        if (_grid.SelectedRows.Count == 0) return;
        var r = _results[_grid.SelectedRows[0].Index];
        if (withAccession && r.Accession.Length == 0 &&
            MessageBox.Show(this, "The selected entry has no accession number. Use patient ID and name only?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        SelectedResult = r;
        UseAccession = withAccession && r.Accession.Length > 0;
        DialogResult = DialogResult.OK;
        Close();
    }
}
