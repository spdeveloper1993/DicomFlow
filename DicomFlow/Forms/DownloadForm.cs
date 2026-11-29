using DicomFlow.Controls;
using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>
/// DICOM Download: find studies on a PACS (Patient ID or Accession Number) and save them - images and reports
/// (Structured Reports, key objects, PDF ...) - as DICOM files in a folder on this PC.
/// </summary>
public class DownloadForm : Form
{
    private readonly AppSettings _settings;
    private List<QueryResult> _results = new();
    private CancellationTokenSource? _cts;
    private bool _busy;

    private readonly ComboBox _cboSource = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _cboMethod = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly Label _lblMethodInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(1100, 0), Padding = new Padding(0, 2, 0, 6), Dock = DockStyle.Top };
    private readonly RadioButton _rbPatientId = new() { Text = "Patient ID", AutoSize = true, Checked = true };
    private readonly RadioButton _rbAccession = new() { Text = "Accession Number", AutoSize = true };
    private readonly TextBox _txtSearch = new() { Width = 280, MaxLength = 64, AccessibleName = "Search value" };
    private readonly Button _btnSearch = new() { Text = "Search", AutoSize = true };
    private readonly DataGridView _grid = new();
    private readonly TextBox _txtFolder = new() { Width = 520, AccessibleName = "Download folder" };
    private readonly Button _btnBrowse = new() { Text = "Browse...", AutoSize = true };
    private readonly Button _btnOpenFolder = new() { Text = "Open folder", AutoSize = true };
    private readonly CheckBox _chkOpen = new() { Text = "Open the folder when finished", AutoSize = true, Checked = true };
    private readonly Button _btnDownload = new() { Text = "Download", AutoSize = true, Enabled = false };
    private readonly Button _btnCancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly Button _btnClose = new() { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly ProgressBar _progress = new() { Width = 260, Height = 18, Visible = false };
    private readonly Label _lblProgress = new() { AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Padding = new Padding(6, 3, 0, 0) };
    private readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(0, 3, 0, 0) };

    private const int ColCheck = 0, ColStatus = 1;

    public DownloadForm(AppSettings settings)
    {
        _settings = settings;
        BuildUi();
        LoadChoices();
        UiKit.Apply(this);
    }

    /// <summary>True while a search / download is running.</summary>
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

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DICOM Downloads");

    private void BuildUi()
    {
        Text = "Dicom Flow - DICOM Download";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1280, 720);
        MinimumSize = new Size(1000, 520);
        ShowInTaskbar = false;
        MinimizeBox = false;

        static Label L(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        FlowLayoutPanel Row() => new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 2) };

        var top = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 0) };
        var src = Row();
        src.Controls.AddRange(new Control[] { L("From PACS:"), _cboSource, L("   Retrieve with:"), _cboMethod });
        _cboMethod.Items.AddRange(new object[] { TransferService.CMove, TransferService.CGet });
        _cboMethod.SelectedIndexChanged += (_, _) => UpdateMethodInfo();

        var search = Row();
        search.Controls.AddRange(new Control[] { L("Search by:"), _rbPatientId, _rbAccession, _txtSearch, _btnSearch });
        _btnSearch.Margin = new Padding(8, 2, 3, 3);
        UiKit.SetGlyph(_btnSearch, UiKit.IcoSearch, Tone.Accent);
        _btnSearch.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnSearch.Click += async (_, _) => await SearchAsync();
        _rbPatientId.CheckedChanged += (_, _) => _txtSearch.PlaceholderText = _rbPatientId.Checked ? "Patient ID (all studies of the patient)" : "Accession number";
        _txtSearch.PlaceholderText = "Patient ID (all studies of the patient)";
        top.Controls.Add(search);
        top.Controls.Add(_lblMethodInfo);
        top.Controls.Add(src);

        // results
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.ShowCellToolTips = true;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Download", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 84 });
        foreach (var (header, weight) in new[]
                 {
                     ("Status", 18), ("Patient Name", 15), ("Patient ID", 10), ("Birth Date", 8), ("Accession", 10), ("Study Date", 8),
                     ("Modality", 6), ("Study Description", 15), ("Objects", 5), ("Study Instance UID", 24)
                 })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, ReadOnly = true });
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => { if (e.ColumnIndex == ColCheck) UpdateButtons(); };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Cells[ColStatus].Tag is string folder && Directory.Exists(folder)) OpenExplorer(folder);
        };
        var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 6) };
        gridPanel.Controls.Add(_grid);

        // target folder
        var output = new FlowGroup { Text = "Save to", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 6, 10, 6) };
        var outRows = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var folderRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        folderRow.Controls.AddRange(new Control[] { L("Folder:"), _txtFolder, _btnBrowse, _btnOpenFolder, new Label { Width = 16 }, _chkOpen });
        _btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Folder for the downloaded studies", UseDescriptionForTitle = true, SelectedPath = _txtFolder.Text };
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtFolder.Text = dlg.SelectedPath;
        };
        _btnOpenFolder.Click += (_, _) =>
        {
            var folder = _txtFolder.Text.Trim();
            if (folder.Length > 0) OpenExplorer(folder);
        };
        var hint = new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(2, 2, 0, 0),
            Text = "Each study is saved as DICOM files in  <folder>\\<Patient name>_<Patient ID>\\<Study date>_<Accession>  - images and reports " +
                   "(Structured Reports, key objects, PDF ...). A study is only saved when it was retrieved completely."
        };
        outRows.Controls.AddRange(new Control[] { folderRow, hint });
        output.Controls.Add(outRows);

        // bottom bar
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(10, 6, 10, 10) };
        var left = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        var lnkAll = new LinkLabel { Text = "Select all", AutoSize = true, Padding = new Padding(0, 6, 6, 0) };
        var lnkNone = new LinkLabel { Text = "Select none", AutoSize = true, Padding = new Padding(0, 6, 12, 0) };
        lnkAll.LinkClicked += (_, _) => SetAllChecked(true);
        lnkNone.LinkClicked += (_, _) => SetAllChecked(false);
        left.Controls.AddRange(new Control[] { lnkAll, lnkNone, _progress, _lblProgress, _lblStatus });
        _progress.Margin = new Padding(0, 6, 0, 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        UiKit.MakePrimary(_btnDownload);
        UiKit.SetGlyph(_btnDownload, UiKit.IcoDownload, Tone.Good);
        _btnDownload.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnDownload.Click += async (_, _) => await DownloadAsync();
        _btnCancel.Click += (_, _) => { _cts?.Cancel(); _btnCancel.Enabled = false; _lblStatus.Text = "Cancelling..."; };
        buttons.Controls.AddRange(new Control[] { _btnClose, _btnCancel, _btnDownload });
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
            if (MessageBox.Show(this, "A download is running. Cancel it and close?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _cts?.Cancel();
        };
    }

    private void LoadChoices()
    {
        var names = _settings.Nodes.Select(n => n.Name).ToArray();
        _cboSource.Items.AddRange(names);
        var prefs = UserPrefs.Load();
        var pick = prefs.DownloadSourceNodeName ?? prefs.TransferSourceNodeName ?? _settings.QueryNodeName;
        _cboSource.SelectedItem = pick != null && names.Contains(pick) ? pick : names.FirstOrDefault();
        _cboMethod.SelectedItem = (prefs.DownloadRetrieveMethod ?? prefs.TransferRetrieveMethod ?? _settings.TransferRetrieveMethod) == TransferService.CGet
            ? TransferService.CGet : TransferService.CMove;
        _txtFolder.Text = prefs.DownloadFolder ?? DefaultFolder;
        UpdateMethodInfo();
    }

    private string Method => _cboMethod.SelectedItem as string ?? TransferService.CMove;

    private void UpdateMethodInfo()
    {
        _lblMethodInfo.Text = Method == TransferService.CGet
            ? "C-GET: the images come back on the same connection - no registration of Dicom Flow on the PACS needed (the PACS must support C-GET)."
            : $"C-MOVE: the PACS sends the images to Dicom Flow (AE '{_settings.LocalAETitle}', IP {DicomListener.LocalAddresses()}, port {_settings.LocalPort}). " +
              "Register this as a move destination on the PACS and allow the port in Windows Firewall.";
    }

    private void SetAllChecked(bool value)
    {
        if (_busy) return;
        foreach (DataGridViewRow row in _grid.Rows) row.Cells[ColCheck].Value = value;
        UpdateButtons();
    }

    private List<DataGridViewRow> CheckedRows() =>
        _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[ColCheck].Value is true && r.Tag is QueryResult).ToList();

    private void UpdateButtons()
    {
        int n = CheckedRows().Count;
        _btnDownload.Enabled = !_busy && n > 0;
        _btnDownload.Text = n > 0 ? $"Download {n} stud{(n == 1 ? "y" : "ies")}" : "Download";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var c in new Control[] { _btnSearch, _cboSource, _cboMethod, _rbPatientId, _rbAccession, _txtSearch, _txtFolder, _btnBrowse })
            c.Enabled = !busy;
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
            MessageBox.Show(this, "No PACS is configured yet. An administrator can add it in Settings.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                $"{_results.Count} stud{(_results.Count == 1 ? "y" : "ies")} found. Tick the studies to download.";
        }
        catch (OperationCanceledException) { _lblStatus.Text = "Search cancelled."; }
        catch (Exception ex)
        {
            _lblStatus.Text = "Search failed.";
            AppLog.Error($"Download search on {source} failed: {ex.Message}");
            MessageBox.Show(this, $"Search on {source.Name} failed:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetBusy(false);
        }
    }

    private async Task DownloadAsync()
    {
        var source = _settings.Nodes.FirstOrDefault(n => n.Name == _cboSource.SelectedItem as string);
        var rows = CheckedRows();
        if (source == null || rows.Count == 0) return;
        var target = _txtFolder.Text.Trim();
        if (target.Length == 0)
        {
            MessageBox.Show(this, "Choose the folder to save the studies in.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Directory.CreateDirectory(target);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"The folder cannot be used:\n{target}\n\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            var prefs = UserPrefs.Load();
            prefs.DownloadSourceNodeName = source.Name;
            prefs.DownloadRetrieveMethod = Method;
            prefs.DownloadFolder = target;
            prefs.Save();
        }
        catch (Exception ex) { AppLog.Warn($"Could not save download choices: {ex.Message}"); }

        SetBusy(true);
        _cts = new CancellationTokenSource();
        int total = rows.Sum(r => int.TryParse(((QueryResult)r.Tag!).Images, out var n) ? n : 0);
        bool known = total > 0 && rows.All(r => int.TryParse(((QueryResult)r.Tag!).Images, out var n) && n > 0);
        _progress.Style = known ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        _progress.Maximum = Math.Max(1, total);
        _progress.Value = 0;
        int ok = 0, failed = 0, index = 0, completed = 0;
        string? lastFolder = null;
        var svc = new DownloadService(_settings);
        AppLog.Info($"DICOM Download: {rows.Count} studies from {source} using {Method} to {target}.");
        try
        {
            foreach (var row in rows)
            {
                index++;
                var study = (QueryResult)row.Tag!;
                int.TryParse(study.Images, out var expected);
                SetRowStatus(row, "Retrieving...", null);
                var p = new Progress<TransferProgress>(t =>
                {
                    var count = t.Total > 0 ? $"{t.Done}/{t.Total}" : $"{t.Done}";
                    SetRowStatus(row, $"Retrieving {count}", null);
                    _lblProgress.Text = $"Study {index}/{rows.Count}  ·  {count} objects";
                    if (known) _progress.Value = Math.Min(_progress.Maximum, completed + t.Done);
                });
                _lblStatus.Text = $"{study.PatientName} - {DicomUtil.FormatDate(study.StudyDate)} {study.StudyDescription}";
                try
                {
                    var r = await svc.DownloadStudyAsync(source, Method, study, target, p, _cts.Token);
                    SetRowStatus(row, r.Success ? $"{r.Message}: {r.Folder}" : r.Message, r.Success);
                    if (r.Success)
                    {
                        ok++;
                        lastFolder = r.Folder;
                        row.Cells[ColStatus].Tag = r.Folder;
                        row.Cells[ColCheck].Value = false;
                    }
                    else failed++;
                }
                catch (OperationCanceledException)
                {
                    SetRowStatus(row, "Cancelled (nothing saved)", false);
                    AppLog.Warn("DICOM Download cancelled by user.");
                    break;
                }
                catch (Exception ex)
                {
                    SetRowStatus(row, "Failed: " + DicomUtil.Explain(ex), false);
                    AppLog.Error($"Download of study {study.StudyInstanceUid} failed: {ex.Message}");
                    failed++;
                }
                completed += expected;
                if (known) _progress.Value = Math.Min(_progress.Maximum, completed);
            }
        }
        finally
        {
            SetBusy(false);
        }

        _lblStatus.Text = $"Finished: {ok} downloaded, {failed} failed.";
        AppLog.Info($"DICOM Download finished: {ok} downloaded, {failed} failed.");
        if (ok > 0 && _chkOpen.Checked) OpenExplorer(ok == 1 && lastFolder != null ? lastFolder : target);
        if (failed > 0)
            MessageBox.Show(this, $"DICOM Download finished.\n\nSaved: {ok}\nFailed: {failed}\n\nSee the Status column and the activity log. Failed studies stay ticked so you can retry.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static void OpenExplorer(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { AppLog.Warn($"Could not open {dir}: {ex.Message}"); }
    }

    private static void SetRowStatus(DataGridViewRow row, string text, bool? success)
    {
        row.Cells[ColStatus].Value = text;
        row.Cells[ColStatus].ToolTipText = text + (success == true ? "\nDouble-click to open the folder." : "");
        row.Cells[ColStatus].Style.BackColor = success switch { true => UiKit.SentBack, false => UiKit.FailedBack, _ => Color.Empty };
    }
}
