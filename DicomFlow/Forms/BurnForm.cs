using DicomFlow.Controls;
using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>
/// DICOM CD/DVD Burn: find studies on a PACS (Patient ID or Accession Number) and retrieve them with their reports, or
/// pick DICOM files / folders on this PC, and write a DICOM disc (DICOMDIR) to a CD/DVD writer, an ISO image file or a
/// folder / USB stick.
/// </summary>
public class BurnForm : Form
{
    private readonly AppSettings _settings;
    private List<QueryResult> _results = new();
    private List<DiscRecorder> _recorders = new();
    private CancellationTokenSource? _cts;
    private bool _busy;

    private readonly ComboBox _cboSource = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _cboMethod = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly RadioButton _rbPatientId = new() { Text = "Patient ID", AutoSize = true, Checked = true };
    private readonly RadioButton _rbAccession = new() { Text = "Accession Number", AutoSize = true };
    private readonly TextBox _txtSearch = new() { Width = 280, MaxLength = 64, AccessibleName = "Search value" };
    private readonly Button _btnSearch = new() { Text = "Search", AutoSize = true };
    private readonly DataGridView _grid = new();

    // source: PACS or files on this PC
    private readonly RadioButton _rbFromPacs = new() { Text = "PACS", AutoSize = true, Checked = true };
    private readonly RadioButton _rbFromFiles = new() { Text = "Files / folders on this PC", AutoSize = true };
    private readonly Button _btnAddFolder = new() { Text = "Add folder...", AutoSize = true };
    private readonly Button _btnAddFiles = new() { Text = "Add files...", AutoSize = true };
    private readonly Button _btnClearLocal = new() { Text = "Clear list", AutoSize = true };
    private readonly Label _lblLocal = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(8, 7, 0, 0) };
    private FlowLayoutPanel _rowPacs = null!, _rowSearch = null!, _rowLocal = null!;
    private readonly List<StudyItem> _local = new();

    private readonly RadioButton _rbDisc = new() { Text = "Burn to CD/DVD:", AutoSize = true, Checked = true };
    private readonly ComboBox _cboDrive = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Button _btnRefresh = new() { Text = "Refresh", AutoSize = true };
    private readonly Label _lblMedia = new() { AutoSize = true, Padding = new Padding(4, 6, 0, 0), ForeColor = SystemColors.GrayText };
    private readonly RadioButton _rbIso = new() { Text = "Save ISO disc image:", AutoSize = true };
    private readonly TextBox _txtIso = new() { Width = 420 };
    private readonly Button _btnIso = new() { Text = "Browse...", AutoSize = true };
    private readonly RadioButton _rbFolder = new() { Text = "Copy to folder / USB stick:", AutoSize = true };
    private readonly TextBox _txtFolder = new() { Width = 420 };
    private readonly Button _btnFolder = new() { Text = "Browse...", AutoSize = true };
    private readonly TextBox _txtLabel = new() { Width = 160, MaxLength = 16 };
    private readonly CheckBox _chkEject = new() { Text = "Eject disc when finished", AutoSize = true, Checked = true };
    private readonly CheckBox _chkUncompressed = new()
    {
        Text = "Uncompressed (DICOM general-purpose CD/DVD profile - opens in every DICOM viewer)", AutoSize = true, Checked = true
    };

    private readonly Button _btnStart = new() { Text = "Create Disc", AutoSize = true, Enabled = false };
    private readonly Button _btnCancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly Button _btnClose = new() { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly ProgressBar _progress = new() { Width = 260, Height = 18, Visible = false };
    private readonly Label _lblProgress = new() { AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Padding = new Padding(6, 3, 0, 0) };
    private readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(0, 3, 0, 0) };

    private const int ColCheck = 0, ColStatus = 1;

    public BurnForm(AppSettings settings)
    {
        _settings = settings;
        BuildUi();
        LoadChoices();
        UiKit.Apply(this);
        bool drivesLoaded = false;
        VisibleChanged += (_, _) =>
        {
            if (!Visible || drivesLoaded) return;
            drivesLoaded = true;
            BeginInvoke(RefreshDrives); // after the window is on screen (IMAPI can take a moment)
        };
    }

    /// <summary>True while a search / transfer is running.</summary>
    public bool IsBusy => _busy;

    /// <summary>Cancels the running operation (used when Dicom Flow closes).</summary>
    public void CancelWork() => _cts?.Cancel();

    /// <summary>Shows the window as a workspace inside the main window (no frame, no Close button).</summary>
    public void Embed()
    {
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        Dock = DockStyle.Fill;
        ShowInTaskbar = false;
        _btnClose.Visible = false;
        AcceptButton = null;
        CancelButton = null;
        _txtSearch.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await SearchAsync();
        };
    }

    private void BuildUi()
    {
        Text = "Dicom Flow - DICOM CD/DVD Burn";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1280, 780);
        MinimumSize = new Size(1000, 600);
        ShowInTaskbar = false;
        MinimizeBox = false;

        static Label L(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        FlowLayoutPanel Row() => new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 2) };

        // ---- source + search
        var top = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 0) };
        var sourceRow = Row();
        sourceRow.Controls.AddRange(new Control[] { new Label { Text = "Source:", AutoSize = true, Padding = new Padding(0, 6, 6, 0), Font = new Font(Font, FontStyle.Bold) },
            _rbFromPacs, _rbFromFiles });
        _rbFromPacs.CheckedChanged += (_, _) => SourceChanged();
        _rowLocal = Row();
        _rowLocal.Controls.AddRange(new Control[] { _btnAddFolder, _btnAddFiles, _btnClearLocal, _lblLocal });
        UiKit.SetGlyph(_btnAddFolder, UiKit.IcoFolder, Tone.Accent);
        UiKit.SetGlyph(_btnAddFiles, UiKit.IcoImage, Tone.Accent);
        _btnAddFolder.TextImageRelation = _btnAddFiles.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnAddFolder.Click += async (_, _) => await AddLocalAsync(folder: true);
        _btnAddFiles.Click += async (_, _) => await AddLocalAsync(folder: false);
        _btnClearLocal.Click += (_, _) => { if (_busy) return; _local.Clear(); ShowLocal(); };
        _lblLocal.Text = "Add a folder (e.g. a CD, a USB stick or an export folder) or DICOM files; all studies found are listed below.";
        _rowLocal.Visible = false;
        var src = Row();
        _rowPacs = src;
        src.Controls.AddRange(new Control[] { L("From PACS:"), _cboSource, L("   Retrieve with:"), _cboMethod,
            new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(8, 6, 0, 0),
                Text = "Images and reports (Structured Reports, key objects, PDF ...) of each study are put on the disc." } });
        _cboMethod.Items.AddRange(new object[] { TransferService.CMove, TransferService.CGet });

        var search = Row();
        _rowSearch = search;
        search.Controls.AddRange(new Control[] { L("Search by:"), _rbPatientId, _rbAccession, _txtSearch, _btnSearch });
        _btnSearch.Margin = new Padding(8, 2, 3, 3);
        UiKit.SetGlyph(_btnSearch, UiKit.IcoSearch, Tone.Accent);
        _btnSearch.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnSearch.Click += async (_, _) => await SearchAsync();
        _rbPatientId.CheckedChanged += (_, _) => _txtSearch.PlaceholderText = _rbPatientId.Checked ? "Patient ID (all studies of the patient)" : "Accession number";
        _txtSearch.PlaceholderText = "Patient ID (all studies of the patient)";
        top.Controls.Add(_rowLocal);
        top.Controls.Add(search);
        top.Controls.Add(src);
        top.Controls.Add(sourceRow);

        // ---- results
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.ShowCellToolTips = true;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "On disc", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 72 });
        foreach (var (header, weight) in new[]
                 {
                     ("Status", 16), ("Patient Name", 15), ("Patient ID", 10), ("Birth Date", 8), ("Accession", 10), ("Study Date", 8),
                     ("Modality", 6), ("Study Description", 15), ("Objects", 5), ("Study Instance UID", 26)
                 })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, ReadOnly = true });
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => { if (e.ColumnIndex == ColCheck) UpdateButtons(); };
        var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 6) };
        gridPanel.Controls.Add(_grid);

        // ---- output
        var output = new FlowGroup { Text = "Write to", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 4, 10, 6) };
        var outRows = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var disc = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        disc.Controls.AddRange(new Control[] { _rbDisc, _cboDrive, _btnRefresh, _lblMedia });
        var isoRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        isoRow.Controls.AddRange(new Control[] { _rbIso, _txtIso, _btnIso });
        var folderRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        folderRow.Controls.AddRange(new Control[] { _rbFolder, _txtFolder, _btnFolder });
        var labelRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        labelRow.Controls.AddRange(new Control[] { L("Disc label:"), _txtLabel, new Label { Width = 20 }, _chkEject, new Label { Width = 20 }, _chkUncompressed });
        new ToolTip().SetToolTip(_chkUncompressed,
            "On: every image and report is written as Explicit VR Little Endian (DICOM PS3.11 STD-GEN-CD / STD-GEN-DVD).\n" +
            "Off: images are written exactly as stored on the PACS (e.g. JPEG compressed) - smaller, but older viewers may not open them.");
        outRows.Controls.AddRange(new Control[] { disc, isoRow, folderRow, labelRow });
        output.Controls.Add(outRows);
        var outputs = new[] { _rbDisc, _rbIso, _rbFolder };
        foreach (var rb in outputs)
        {
            rb.Width = 215;
            rb.AutoSize = false;
            // the three choices sit in different rows (panels), so keep them mutually exclusive here
            rb.CheckedChanged += (_, _) =>
            {
                if (rb.Checked) foreach (var other in outputs.Where(o => o != rb)) other.Checked = false;
                UpdateButtons();
            };
        }
        _btnRefresh.Click += (_, _) => RefreshDrives();
        _cboDrive.SelectedIndexChanged += (_, _) => UpdateMediaInfo();
        _btnIso.Click += (_, _) =>
        {
            using var dlg = new SaveFileDialog { Filter = "ISO disc image (*.iso)|*.iso", FileName = Path.GetFileName(_txtIso.Text) };
            if (dlg.ShowDialog(this) == DialogResult.OK) { _txtIso.Text = dlg.FileName; _rbIso.Checked = true; }
        };
        _btnFolder.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Folder or USB stick for the DICOM disc contents", UseDescriptionForTitle = true };
            if (dlg.ShowDialog(this) == DialogResult.OK) { _txtFolder.Text = dlg.SelectedPath; _rbFolder.Checked = true; }
        };
        _txtLabel.Text = "DICOM_" + DateTime.Now.ToString("yyyyMMdd");
        _txtIso.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"DICOM_{DateTime.Now:yyyyMMdd_HHmm}.iso");

        // ---- bottom bar
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(10, 6, 10, 10) };
        var left = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        var lnkAll = new LinkLabel { Text = "Select all", AutoSize = true, Padding = new Padding(0, 6, 6, 0) };
        var lnkNone = new LinkLabel { Text = "Select none", AutoSize = true, Padding = new Padding(0, 6, 12, 0) };
        lnkAll.LinkClicked += (_, _) => SetAllChecked(true);
        lnkNone.LinkClicked += (_, _) => SetAllChecked(false);
        left.Controls.AddRange(new Control[] { lnkAll, lnkNone, _progress, _lblProgress, _lblStatus });
        _progress.Margin = new Padding(0, 6, 0, 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        UiKit.MakePrimary(_btnStart);
        UiKit.SetGlyph(_btnStart, UiKit.IcoDisc, Tone.Good);
        _btnStart.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnStart.Font = new Font(Font, FontStyle.Bold);
        _btnStart.Click += async (_, _) => await StartAsync();
        _btnCancel.Click += (_, _) => { _cts?.Cancel(); _btnCancel.Enabled = false; _lblStatus.Text = "Cancelling..."; };
        buttons.Controls.AddRange(new Control[] { _btnClose, _btnCancel, _btnStart });
        bottom.Controls.Add(left);
        bottom.Controls.Add(buttons);

        AcceptButton = _btnSearch;
        CancelButton = _btnClose;
        Controls.Add(gridPanel);
        Controls.Add(output);
        Controls.Add(bottom);
        Controls.Add(top);

        FormClosing += (_, e) =>
        {
            if (!_busy) return;
            if (MessageBox.Show(this, "A disc is being created. Cancel it and close?\n(A disc that is already being written cannot be stopped.)", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
            _cts?.Cancel();
        };
    }

    private void LoadChoices()
    {
        var names = _settings.Nodes.Select(n => n.Name).ToArray();
        _cboSource.Items.AddRange(names);
        var prefs = UserPrefs.Load();
        var pick = prefs.BurnSourceNodeName ?? prefs.TransferSourceNodeName ?? _settings.QueryNodeName;
        _cboSource.SelectedItem = pick != null && names.Contains(pick) ? pick : names.FirstOrDefault();
        if (names.Length == 0) { _rbFromFiles.Checked = true; _rbFromPacs.Enabled = false; }
        _cboMethod.SelectedItem = (prefs.BurnRetrieveMethod ?? prefs.TransferRetrieveMethod ?? _settings.TransferRetrieveMethod) == TransferService.CGet
            ? TransferService.CGet : TransferService.CMove;
    }

    private void RefreshDrives()
    {
        _recorders = BurnService.GetRecorders();
        _cboDrive.Items.Clear();
        foreach (var r in _recorders) _cboDrive.Items.Add(r);
        if (_recorders.Count > 0)
        {
            _cboDrive.SelectedIndex = 0;
            _rbDisc.Enabled = _cboDrive.Enabled = true;
        }
        else
        {
            _lblMedia.Text = "No CD/DVD writer found on this PC - save an ISO image or copy to a folder / USB stick.";
            _rbDisc.Enabled = _cboDrive.Enabled = false;
            if (_rbDisc.Checked) _rbIso.Checked = true;
        }
        UpdateButtons();
    }

    private void UpdateMediaInfo()
    {
        if (_cboDrive.SelectedItem is not DiscRecorder r) return;
        _lblMedia.Text = "Checking disc...";
        _lblMedia.Refresh();
        _lblMedia.Text = BurnService.GetMediaInfo(r.Id).Text;
    }

    private void SetAllChecked(bool value)
    {
        if (_busy) return;
        foreach (DataGridViewRow row in _grid.Rows) row.Cells[ColCheck].Value = value;
        UpdateButtons();
    }

    private List<DataGridViewRow> CheckedRows() =>
        _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[ColCheck].Value is true && (r.Tag is QueryResult || r.Tag is StudyItem)).ToList();

    private void UpdateButtons()
    {
        int n = CheckedRows().Count;
        _btnStart.Enabled = !_busy && n > 0;
        var verb = _rbDisc.Checked ? "Burn" : _rbIso.Checked ? "Create ISO" : "Copy";
        _btnStart.Text = n > 0 ? $"{verb} ({n} stud{(n == 1 ? "y" : "ies")})" : verb;
        _chkEject.Enabled = _rbDisc.Checked;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var c in new Control[] { _btnSearch, _cboSource, _cboMethod, _rbPatientId, _rbAccession, _txtSearch, _rbDisc, _rbIso, _rbFolder,
                     _rbFromPacs, _rbFromFiles, _btnAddFolder, _btnAddFiles, _btnClearLocal,
                     _cboDrive, _btnRefresh, _txtIso, _btnIso, _txtFolder, _btnFolder, _txtLabel, _chkEject, _chkUncompressed })
            c.Enabled = !busy;
        if (!busy && _recorders.Count == 0) _rbDisc.Enabled = _cboDrive.Enabled = false;
        _btnCancel.Enabled = busy;
        _grid.Columns[ColCheck].ReadOnly = busy;
        _progress.Visible = busy;
        if (!busy) _lblProgress.Text = "";
        UpdateButtons();
    }

    private async Task SearchAsync()
    {
        if (_busy) return;
        var source = _settings.Nodes.FirstOrDefault(n => n.Name == _cboSource.SelectedItem as string);
        var value = _txtSearch.Text.Trim();
        if (source == null)
        {
            MessageBox.Show(this, "No PACS is configured yet. An administrator can add it in Settings - or burn files from this PC (Source: Files / folders).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (value.Length == 0)
        {
            MessageBox.Show(this, $"Enter the {(_rbPatientId.Checked ? "Patient ID" : "Accession Number")} to search for.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _txtSearch.Focus();
            return;
        }

        SetBusy(true);
        _progress.Style = ProgressBarStyle.Marquee;
        _lblStatus.Text = $"Searching {source.Name}...";
        _grid.Rows.Clear();
        _cts = new CancellationTokenSource();
        try
        {
            var svc = new TransferService(_settings);
            var results = _rbPatientId.Checked ? await svc.FindAsync(source, value, "", _cts.Token) : await svc.FindAsync(source, "", value, _cts.Token);
            _results = results.OrderByDescending(r => r.StudyDate).ThenBy(r => r.Accession).ToList();
            foreach (var r in _results)
            {
                int i = _grid.Rows.Add(_results.Count == 1 || _rbAccession.Checked, "", r.PatientName, r.PatientId, DicomUtil.FormatDate(r.BirthDate),
                    r.Accession, DicomUtil.FormatDate(r.StudyDate), r.Modalities, r.StudyDescription, r.Images, r.StudyInstanceUid);
                _grid.Rows[i].Tag = r;
            }
            _lblStatus.Text = _results.Count == 0 ? $"No studies found on {source.Name}." :
                $"{_results.Count} stud{(_results.Count == 1 ? "y" : "ies")} found. Tick the studies to put on the disc.";
        }
        catch (OperationCanceledException) { _lblStatus.Text = "Search cancelled."; }
        catch (Exception ex)
        {
            _lblStatus.Text = "Search failed.";
            AppLog.Error($"Burn search on {source} failed: {ex.Message}");
            MessageBox.Show(this, $"Search on {source.Name} failed:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetBusy(false);
        }
    }

    private async Task StartAsync()
    {
        bool fromFiles = _rbFromFiles.Checked;
        var source = _settings.Nodes.FirstOrDefault(n => n.Name == _cboSource.SelectedItem as string);
        var rows = CheckedRows();
        if ((source == null && !fromFiles) || rows.Count == 0) return;

        BurnOutput output;
        string target;
        if (_rbDisc.Checked)
        {
            if (_cboDrive.SelectedItem is not DiscRecorder rec) return;
            var media = BurnService.GetMediaInfo(rec.Id);
            _lblMedia.Text = media.Text;
            if (!media.Writable)
            {
                MessageBox.Show(this, $"{media.Text}\n\nInsert a blank CD or DVD into {rec.Drive} and try again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            output = BurnOutput.Disc;
            target = rec.Id;
        }
        else if (_rbIso.Checked)
        {
            output = BurnOutput.IsoFile;
            target = _txtIso.Text.Trim();
            if (target.Length == 0 || !target.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Choose a file name ending in .iso.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (File.Exists(target) && MessageBox.Show(this, $"{target} exists. Replace it?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
        }
        else
        {
            output = BurnOutput.Folder;
            target = _txtFolder.Text.Trim();
            if (target.Length == 0)
            {
                MessageBox.Show(this, "Choose the target folder or USB stick.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() &&
                MessageBox.Show(this, $"{target} is not empty. Existing files with the same names (DICOMDIR, DICOM, README.TXT) are replaced. Continue?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
        }

        int objects = rows.Sum(r => r.Tag is StudyItem si ? si.ImageCount : int.TryParse(((QueryResult)r.Tag!).Images, out var n) ? n : 0);
        if (MessageBox.Show(this,
                $"Put {rows.Count} stud{(rows.Count == 1 ? "y" : "ies")}" + (objects > 0 ? $" ({objects} objects: images and reports)" : "") +
                (fromFiles ? " from this PC on " : $" from {source!.Name} on ") + (output == BurnOutput.Disc ? "the CD/DVD" : output == BurnOutput.IsoFile ? "an ISO disc image" : "the folder") + "?",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        if (!fromFiles) try
        {
            var prefs = UserPrefs.Load();
            prefs.BurnSourceNodeName = source!.Name;
            prefs.BurnRetrieveMethod = _cboMethod.SelectedItem as string;
            prefs.Save();
        }
        catch (Exception ex) { AppLog.Warn($"Could not save burn choices: {ex.Message}"); }

        var job = new BurnJob
        {
            Source = source ?? new PacsNode(), RetrieveMethod = _cboMethod.SelectedItem as string ?? TransferService.CMove,
            Studies = fromFiles ? new List<QueryResult>() : rows.Select(r => (QueryResult)r.Tag!).ToList(),
            LocalStudies = fromFiles ? rows.Select(r => (StudyItem)r.Tag!).ToList() : new List<StudyItem>(),
            Output = output, Target = target, VolumeLabel = _txtLabel.Text, Eject = _chkEject.Checked,
            Uncompressed = _chkUncompressed.Checked
        };
        foreach (var row in rows) SetRowStatus(row, "Waiting", null);

        SetBusy(true);
        _cts = new CancellationTokenSource();
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Maximum = 100;
        var progress = new Progress<BurnProgress>(p =>
        {
            _lblProgress.Text = p.Text;
            switch (p.Stage)
            {
                case BurnStage.Retrieving:
                    var row = rows[Math.Clamp(p.StudyIndex - 1, 0, rows.Count - 1)];
                    SetRowStatus(row, $"Retrieving {p.Done}{(p.Total > 0 ? "/" + p.Total : "")}", null);
                    for (int i = 0; i < p.StudyIndex - 1 && i < rows.Count; i++) SetRowStatus(rows[i], "Retrieved", true);
                    int studyPart = p.Total > 0 ? p.Done * 100 / p.Total : 0;
                    _progress.Style = ProgressBarStyle.Continuous;
                    _progress.Value = Math.Clamp(((p.StudyIndex - 1) * 100 + studyPart) * 70 / (rows.Count * 100), 0, 70); // 0-70 %: retrieving
                    break;
                case BurnStage.Preparing:
                    foreach (var r in rows) SetRowStatus(r, fromFiles ? "Preparing" : "Retrieved", true);
                    _progress.Value = 72;
                    break;
                case BurnStage.Writing:
                    if (p.Done == 0 && output == BurnOutput.Disc) _progress.Style = ProgressBarStyle.Marquee; // IMAPI writes in one call
                    else _progress.Value = Math.Clamp(72 + p.Done * 28 / 100, 72, 100);
                    break;
                case BurnStage.Done:
                    _progress.Style = ProgressBarStyle.Continuous;
                    _progress.Value = 100;
                    break;
            }
        });

        BurnResult result;
        try
        {
            result = await new BurnService(_settings).RunAsync(job, progress, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            result = new BurnResult(false, "Cancelled - temporary files deleted.", 0, 0, 0);
        }
        catch (Exception ex)
        {
            AppLog.Error("CD/DVD Burn failed: " + ex.Message);
            result = new BurnResult(false, DicomUtil.Explain(ex), 0, 0, 0);
        }
        finally
        {
            SetBusy(false);
        }

        foreach (var row in rows) SetRowStatus(row, result.Success ? (output == BurnOutput.Disc ? "On disc" : "Written") : "Not written", result.Success);
        _lblStatus.Text = result.Message;
        if (result.Success)
        {
            foreach (var row in rows) row.Cells[ColCheck].Value = false;
            MessageBox.Show(this, "Finished: " + result.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            MessageBox.Show(this, "The disc was not created:\n\n" + result.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SourceChanged()
    {
        bool pacs = _rbFromPacs.Checked;
        _rowPacs.Visible = _rowSearch.Visible = pacs;
        _rowLocal.Visible = !pacs;
        _grid.Rows.Clear();
        if (!pacs) ShowLocal();
        else _lblStatus.Text = "";
        UpdateButtons();
    }

    /// <summary>Adds a folder (recursively) or picked files from this PC; the DICOM studies found are listed.</summary>
    private async Task AddLocalAsync(bool folder)
    {
        if (_busy) return;
        List<string> files;
        string root;
        if (folder)
        {
            using var dlg = new FolderBrowserDialog { Description = "Folder with DICOM files (subfolders are included)", UseDescriptionForTitle = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            root = dlg.SelectedPath;
            files = new List<string>();
        }
        else
        {
            using var dlg = new OpenFileDialog { Title = "DICOM files", Multiselect = true, Filter = "All files (*.*)|*.*|DICOM files (*.dcm)|*.dcm" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            files = dlg.FileNames.ToList();
            root = Path.GetDirectoryName(files[0]) ?? "";
        }
        await AddLocalAsync(root, folder ? null : files);
    }

    /// <summary>Scans a folder (files == null) or the given files and lists the studies found.</summary>
    public async Task AddLocalAsync(string root, IReadOnlyList<string>? files)
    {
        if (_busy) return;
        if (!_rbFromFiles.Checked) _rbFromFiles.Checked = true;
        SetBusy(true);
        _progress.Style = ProgressBarStyle.Marquee;
        _lblStatus.Text = $"Scanning {root}...";
        _cts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<string>(m => _lblStatus.Text = m);
            var found = await Task.Run(() => files == null
                ? DicomScanner.Scan(root, null, prog, _cts.Token)
                : DicomScanner.ScanFiles(files, root, null, prog, _cts.Token));
            int added = 0;
            foreach (var st in found)
            {
                var existing = _local.FirstOrDefault(s => s.StudyInstanceUid == st.StudyInstanceUid);
                if (existing == null) { _local.Add(st); added++; }
                else existing.MergeFrom(st);
            }
            ShowLocal();
            _lblStatus.Text = found.Count == 0 ? $"No DICOM files found in {root}." : $"{found.Count} stud{(found.Count == 1 ? "y" : "ies")} found ({added} new).";
        }
        catch (OperationCanceledException) { _lblStatus.Text = "Scan cancelled."; }
        catch (Exception ex)
        {
            AppLog.Error($"Burn: scanning {root} failed: {ex.Message}");
            MessageBox.Show(this, $"Could not read {root}:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetBusy(false);
        }
    }

    private void ShowLocal()
    {
        var ticked = _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is StudyItem && r.Cells[ColCheck].Value is true)
            .Select(r => (StudyItem)r.Tag!).ToHashSet();
        var listed = _grid.Rows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<StudyItem>().ToHashSet();
        _grid.Rows.Clear();
        foreach (var st in _local.OrderBy(s => s.PatientName).ThenByDescending(s => s.StudyDate))
        {
            bool tick = !listed.Contains(st) || ticked.Contains(st); // new studies start ticked
            int i = _grid.Rows.Add(tick, "", st.PatientName, st.PatientId, DicomUtil.FormatDate(st.PatientBirthDate),
                st.Accession, DicomUtil.FormatDate(st.StudyDate), st.ModalityText, st.StudyDescription, st.ImageCount, st.StudyInstanceUid);
            _grid.Rows[i].Tag = st;
            _grid.Rows[i].Cells[ColStatus].ToolTipText = st.SourcePath;
        }
        _lblLocal.Text = _local.Count == 0
            ? "Add a folder (e.g. a CD, a USB stick or an export folder) or DICOM files; all studies found are listed below."
            : $"{_local.Count} stud{(_local.Count == 1 ? "y" : "ies")}, {_local.Sum(s => s.ImageCount)} objects from this PC. Files are written as they are (nothing is sent to a PACS).";
        UpdateButtons();
    }

    private static void SetRowStatus(DataGridViewRow row, string text, bool? success)
    {
        row.Cells[ColStatus].Value = text;
        row.Cells[ColStatus].ToolTipText = text;
        row.Cells[ColStatus].Style.BackColor = success switch { true => UiKit.SentBack, false => UiKit.FailedBack, _ => Color.Empty };
    }
}
