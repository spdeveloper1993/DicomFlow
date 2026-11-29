using DicomFlow.Controls;
using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>
/// DICOM Transfer: find studies on a source PACS (by Patient ID or Accession Number), select them and copy them
/// to a destination PACS. Images are held in a local temporary folder only while a study is being transferred.
/// </summary>
public class TransferForm : Form
{
    private readonly AppSettings _settings;
    private List<QueryResult> _results = new();
    private CancellationTokenSource? _cts;
    private bool _busy;

    private readonly ComboBox _cboSource = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _cboDest = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _cboMethod = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly Label _lblMethodInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(1100, 0), Padding = new Padding(0, 2, 0, 6) };
    private readonly RadioButton _rbPatientId = new() { Text = "Patient ID", AutoSize = true, Checked = true };
    private readonly RadioButton _rbAccession = new() { Text = "Accession Number", AutoSize = true };
    private readonly TextBox _txtSearch = new() { Width = 220, MaxLength = 64, AccessibleName = "Search value" };
    private readonly Button _btnSearch = new() { Text = "Search", AutoSize = true };
    private readonly DataGridView _grid = new();
    private readonly Button _btnTransfer = new() { Text = "Transfer Selected", AutoSize = true, Enabled = false };
    private readonly Button _btnCancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly Button _btnClose = new() { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly ProgressBar _progress = new() { Width = 260, Height = 18, Visible = false };
    private readonly Label _lblProgress = new() { AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Padding = new Padding(6, 3, 0, 0) };
    private readonly Label _lblStatus = new() { AutoSize = true, Padding = new Padding(0, 3, 0, 0) };

    private const int ColCheck = 0, ColStatus = 1;

    public TransferForm(AppSettings settings)
    {
        _settings = settings;
        BuildUi();
        LoadNodes();
        UiKit.Apply(this);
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
        Text = "Dicom Flow - DICOM Transfer (PACS to PACS)";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1280, 720);
        MinimumSize = new Size(1000, 520);
        ShowInTaskbar = false;
        MinimizeBox = false;

        static Label L(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        FlowLayoutPanel Row() => new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 2) };

        var top = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 0) };

        var nodes = Row();
        var arrow = new Label { AutoSize = true, Padding = new Padding(4, 3, 4, 0), Image = UiKit.Glyph(UiKit.IcoNext, Tone.Accent, 16), ImageAlign = ContentAlignment.MiddleCenter, Text = "    " };
        nodes.Controls.AddRange(new Control[] { L("From (source PACS):"), _cboSource, arrow, L("To (destination PACS):"), _cboDest, L("   Retrieve with:"), _cboMethod });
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
        top.Controls.Add(nodes);
        _lblMethodInfo.Dock = DockStyle.Top;

        // Results
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = true;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.ShowCellToolTips = true;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Transfer", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 74 });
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

        // Bottom: selection links, progress, buttons
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(10, 6, 10, 10) };
        var left = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        var lnkAll = new LinkLabel { Text = "Select all", AutoSize = true, Padding = new Padding(0, 6, 6, 0) };
        var lnkNone = new LinkLabel { Text = "Select none", AutoSize = true, Padding = new Padding(0, 6, 12, 0) };
        lnkAll.LinkClicked += (_, _) => SetAllChecked(true);
        lnkNone.LinkClicked += (_, _) => SetAllChecked(false);
        left.Controls.AddRange(new Control[] { lnkAll, lnkNone, _progress, _lblProgress, _lblStatus });
        _progress.Margin = new Padding(0, 6, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft
        };
        UiKit.MakePrimary(_btnTransfer);
        UiKit.SetGlyph(_btnTransfer, UiKit.IcoSend, Tone.Good);
        _btnTransfer.TextImageRelation = TextImageRelation.ImageBeforeText;
        _btnTransfer.Font = new Font(Font, FontStyle.Bold);
        _btnTransfer.Click += async (_, _) => await TransferAsync();
        _btnCancel.Click += (_, _) => { _cts?.Cancel(); _btnCancel.Enabled = false; _lblStatus.Text = "Cancelling..."; };
        buttons.Controls.AddRange(new Control[] { _btnClose, _btnCancel, _btnTransfer });
        bottom.Controls.Add(left);
        bottom.Controls.Add(buttons);

        AcceptButton = _btnSearch;
        CancelButton = _btnClose;

        Controls.Add(gridPanel);
        Controls.Add(bottom);
        Controls.Add(top);

        FormClosing += (_, e) =>
        {
            if (!_busy) return;
            if (MessageBox.Show(this, "A transfer is running. Cancel it and close?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _cts?.Cancel();
        };
    }

    private void LoadNodes()
    {
        var names = _settings.Nodes.Select(n => n.Name).ToArray();
        _cboSource.Items.AddRange(names);
        _cboDest.Items.AddRange(names);
        string? Pick(string? preferred, string? fallback) =>
            preferred != null && names.Contains(preferred) ? preferred : fallback != null && names.Contains(fallback) ? fallback : names.FirstOrDefault();
        var prefs = UserPrefs.Load();
        _cboSource.SelectedItem = Pick(prefs.TransferSourceNodeName ?? _settings.TransferSourceNodeName, _settings.QueryNodeName);
        _cboDest.SelectedItem = Pick(prefs.TransferDestinationNodeName ?? _settings.TransferDestinationNodeName,
            names.FirstOrDefault(n => n != (string?)_cboSource.SelectedItem));
        _cboMethod.SelectedItem = (prefs.TransferRetrieveMethod ?? _settings.TransferRetrieveMethod) == TransferService.CGet ? TransferService.CGet : TransferService.CMove;
        UpdateMethodInfo();
    }

    private PacsNode? Node(ComboBox cbo) => _settings.Nodes.FirstOrDefault(n => n.Name == cbo.SelectedItem as string);
    private string Method => _cboMethod.SelectedItem as string ?? TransferService.CMove;

    private void UpdateMethodInfo()
    {
        _lblMethodInfo.Text = Method == TransferService.CGet
            ? "C-GET: the images come back on the same connection - no registration of Dicom Flow on the source PACS needed (the PACS must support C-GET)."
            : $"C-MOVE: the source PACS sends the images to Dicom Flow (AE '{_settings.LocalAETitle}', IP {DicomListener.LocalAddresses()}, " +
              $"port {_settings.LocalPort}). Register this as a move destination on the source PACS and allow the port in Windows Firewall.";
    }

    private void SetAllChecked(bool value)
    {
        if (_busy) return;
        foreach (DataGridViewRow row in _grid.Rows) row.Cells[ColCheck].Value = value;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int n = _grid.Rows.Cast<DataGridViewRow>().Count(r => r.Cells[ColCheck].Value is true);
        _btnTransfer.Enabled = !_busy && n > 0;
        _btnTransfer.Text = n > 0 ? $"Transfer Selected ({n})" : "Transfer Selected";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _btnSearch.Enabled = _cboSource.Enabled = _cboDest.Enabled = _cboMethod.Enabled = _rbPatientId.Enabled =
            _rbAccession.Enabled = _txtSearch.Enabled = !busy;
        _btnCancel.Enabled = busy;
        _grid.Columns[ColCheck].ReadOnly = busy;
        _progress.Visible = busy;
        if (!busy) _lblProgress.Text = "";
        UpdateButtons();
    }

    private async Task SearchAsync()
    {
        if (_busy) return;
        var source = Node(_cboSource);
        var value = _txtSearch.Text.Trim();
        if (source == null)
        {
            MessageBox.Show(this, "Configure the PACS nodes in Network > PACS Settings first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            var results = _rbPatientId.Checked
                ? await svc.FindAsync(source, value, "", _cts.Token)
                : await svc.FindAsync(source, "", value, _cts.Token);
            _results = results.OrderByDescending(r => r.StudyDate).ThenBy(r => r.Accession).ToList();
            foreach (var r in _results)
            {
                int i = _grid.Rows.Add(_results.Count == 1 || _rbAccession.Checked, "", r.PatientName, r.PatientId,
                    DicomUtil.FormatDate(r.BirthDate), r.Accession, DicomUtil.FormatDate(r.StudyDate), r.Modalities,
                    r.StudyDescription, r.Images, r.StudyInstanceUid);
                _grid.Rows[i].Tag = r;
            }
            _lblStatus.Text = _results.Count == 0
                ? $"No studies found on {source.Name}."
                : $"{_results.Count} stud{(_results.Count == 1 ? "y" : "ies")} found on {source.Name}" +
                  (_rbPatientId.Checked ? $" for Patient ID '{value}'" : $" for accession '{value}'") + ". Tick the studies to transfer.";
        }
        catch (OperationCanceledException)
        {
            _lblStatus.Text = "Search cancelled.";
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "Search failed.";
            AppLog.Error($"Transfer search on {source} failed: {ex.Message}");
            MessageBox.Show(this, $"Search on {source.Name} failed:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetBusy(false);
        }
    }

    private async Task TransferAsync()
    {
        var source = Node(_cboSource);
        var dest = Node(_cboDest);
        if (source == null || dest == null) return;
        if (source.Name == dest.Name ||
            (source.Host == dest.Host && source.Port == dest.Port && string.Equals(source.AETitle, dest.AETitle, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Source and destination PACS are the same. Choose a different destination.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var rows = _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[ColCheck].Value is true && r.Tag is QueryResult).ToList();
        if (rows.Count == 0) return;
        int totalImages = rows.Sum(r => int.TryParse(((QueryResult)r.Tag!).Images, out var n) ? n : 0);
        if (MessageBox.Show(this,
                $"Transfer {rows.Count} stud{(rows.Count == 1 ? "y" : "ies")}" + (totalImages > 0 ? $" ({totalImages} objects: images, reports, ...)" : "") +
                $"\n\nfrom  {source}\nto      {dest}\n\nusing {Method}? The images are kept in a temporary folder only during the transfer.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        // remember the choices for this Windows user (the shared configuration is changed by administrators only)
        try
        {
            var prefs = UserPrefs.Load();
            prefs.TransferSourceNodeName = source.Name;
            prefs.TransferDestinationNodeName = dest.Name;
            prefs.TransferRetrieveMethod = Method;
            prefs.Save();
        }
        catch (Exception ex) { AppLog.Warn($"Could not save transfer choices: {ex.Message}"); }

        SetBusy(true);
        _cts = new CancellationTokenSource();
        var svc = new TransferService(_settings);
        int ok = 0, failed = 0, index = 0;
        // overall progress: each image counts twice (retrieve + send) when the image counts are known
        bool known = totalImages > 0 && rows.All(r => int.TryParse(((QueryResult)r.Tag!).Images, out var n) && n > 0);
        _progress.Style = known ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        _progress.Maximum = Math.Max(1, totalImages * 2);
        _progress.Value = 0;
        int completedUnits = 0;
        AppLog.Info($"DICOM Transfer: {rows.Count} studies from {source} to {dest} using {Method}.");

        try
        {
            foreach (var row in rows)
            {
                index++;
                var study = (QueryResult)row.Tag!;
                int.TryParse(study.Images, out var expected);
                SetRowStatus(row, "Retrieving...", null);
                var rowProgress = new Progress<TransferProgress>(p =>
                {
                    var stage = p.Stage == TransferStage.Retrieving ? "Retrieving" : "Sending";
                    var count = p.Total > 0 ? $"{p.Done}/{p.Total}" : $"{p.Done}";
                    SetRowStatus(row, $"{stage} {count}", null);
                    _lblProgress.Text = $"Study {index}/{rows.Count}  ·  {stage} {count} images";
                    if (known)
                    {
                        int units = completedUnits + (p.Stage == TransferStage.Retrieving ? p.Done : expected + p.Done);
                        _progress.Value = Math.Min(_progress.Maximum, units);
                    }
                });
                _lblStatus.Text = $"{study.PatientName} - {DicomUtil.FormatDate(study.StudyDate)} {study.StudyDescription}";

                try
                {
                    var result = await svc.TransferStudyAsync(source, dest, Method, study, rowProgress, _cts.Token);
                    SetRowStatus(row, result.Message, result.Success);
                    if (result.Success)
                    {
                        ok++;
                        row.Cells[ColCheck].Value = false;
                    }
                    else failed++;
                }
                catch (OperationCanceledException)
                {
                    SetRowStatus(row, "Cancelled (temporary files deleted)", false);
                    AppLog.Warn("DICOM Transfer cancelled by user.");
                    break;
                }
                catch (Exception ex)
                {
                    SetRowStatus(row, "Failed: " + DicomUtil.Explain(ex), false);
                    AppLog.Error($"Transfer of study {study.StudyInstanceUid} failed: {ex.Message}");
                    failed++;
                }
                completedUnits += expected * 2;
                if (known) _progress.Value = Math.Min(_progress.Maximum, completedUnits);
            }
        }
        finally
        {
            SetBusy(false);
        }

        _lblStatus.Text = $"Finished: {ok} transferred, {failed} failed.";
        AppLog.Info($"DICOM Transfer finished: {ok} transferred, {failed} failed.");
        MessageBox.Show(this,
            $"DICOM Transfer finished.\n\nTransferred: {ok}\nFailed: {failed}" +
            (failed > 0 ? "\n\nSee the Status column and the activity log for details. Failed studies stay ticked so you can retry." : ""),
            Text, MessageBoxButtons.OK, failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private void SetRowStatus(DataGridViewRow row, string text, bool? success)
    {
        row.Cells[ColStatus].Value = text;
        row.Cells[ColStatus].ToolTipText = text;
        row.Cells[ColStatus].Style.BackColor = success switch
        {
            true => UiKit.SentBack,
            false => UiKit.FailedBack,
            _ => Color.Empty
        };
    }
}
