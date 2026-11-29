using DicomFlow.Controls;
using System.ComponentModel;
using System.Diagnostics;
using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>PACS configuration: local AE, remote nodes, store/query targets, cache options.</summary>
public class SettingsForm : Form
{
    public AppSettings Result { get; }

    private readonly BindingList<PacsNode> _nodes;
    private readonly HashSet<string> _cacheDirsInUse;

    private readonly TextBox _txtLocalAe = new() { Width = 200, MaxLength = 16 };
    private readonly DataGridView _grid = new();
    private readonly ComboBox _cboStore = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly ComboBox _cboQuery = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly ComboBox _cboMwl = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private const string MwlNotUsed = "(not used)";
    private readonly NumericUpDown _numTimeout = new() { Minimum = 5, Maximum = 600, Width = 80 };
    private readonly TextBox _txtCache = new() { Width = 420 };
    private readonly CheckBox _chkDeleteCache = new() { Text = "Delete CD cache automatically after a successful upload", AutoSize = true };
    private readonly CheckBox _chkKeepId = new() { Text = "When Patient ID is changed, keep the original ID in Other Patient IDs Sequence (0010,1002) + (0010,1000)", AutoSize = true };
    private readonly Label _lblCacheSize = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly Button _btnEcho = new() { Text = "Test Connection (C-ECHO)", AutoSize = true };
    private readonly NumericUpDown _numLocalPort = new() { Minimum = 1, Maximum = 65535, Width = 80 };
    private readonly CheckBox _chkListen = new() { Text = "Keep listening on this port (answers C-ECHO; DICOM Transfer with C-MOVE also opens it automatically while retrieving)", AutoSize = true };
    private readonly CheckBox _chkAutoAcc = new() { AutoSize = true };
    private readonly Button _btnRemove = new() { Text = "Remove Selected", AutoSize = true };
    private readonly Button _btnBrowse = new() { Text = "Browse...", AutoSize = true };
    private readonly Button _btnSave = new() { Text = "Save", Width = 100, Height = 30 };
    private readonly Button _btnCancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
    private readonly Panel _banner = new() { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 8, 12, 8) };
    private readonly Label _lblBanner = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _btnUnlock = new() { Text = "Sign in to edit", AutoSize = true, Dock = DockStyle.Right };
    private readonly PictureBox _picBanner = new() { Dock = DockStyle.Left, Width = 28, SizeMode = PictureBoxSizeMode.CenterImage };
    private readonly Label _lblAddHint = new()
    {
        Text = "Add a node by typing in the empty last row.", AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(8, 7, 0, 0)
    };
    private bool _editable;

    public SettingsForm(AppSettings settings, IEnumerable<string> cacheDirsInUse)
    {
        Result = settings;
        _cacheDirsInUse = new HashSet<string>(cacheDirsInUse, StringComparer.OrdinalIgnoreCase);
        _nodes = new BindingList<PacsNode>(settings.Nodes.Select(n => n.Clone()).ToList()) { AllowNew = true };
        _nodes.AddingNew += (_, e) => e.NewObject = new PacsNode { Name = $"PACS{_nodes.Count + 1}", AETitle = "PACS" };

        BuildUi();

        _txtLocalAe.Text = settings.LocalAETitle;
        _numLocalPort.Value = Math.Clamp(settings.LocalPort, 1, 65535);
        _chkListen.Checked = settings.ListenForEcho;
        _chkAutoAcc.Checked = settings.AutoAccession;
        _chkAutoAcc.Text = $"Generate accession numbers: {AccessionService.Description}\n" +
                           $"(e.g. SMITH on 11-Nov-2026 01:16:05 -> IS111126011605; never repeated on this PC)";
        _numTimeout.Value = Math.Clamp(settings.TimeoutSeconds, 5, 600);
        _txtCache.Text = settings.CacheRoot;
        _chkDeleteCache.Checked = settings.DeleteCacheAfterUpload;
        _chkKeepId.Checked = settings.KeepOriginalPatientId;
        RefreshCombos(settings.StoreNodeName, settings.QueryNodeName, settings.WorklistNodeName);
        _nodes.ListChanged += (_, _) => RefreshCombos(_cboStore.SelectedItem as string, _cboQuery.SelectedItem as string,
            _cboMwl.SelectedItem as string);
        DicomFlow.Controls.UiKit.Apply(this);
        SetEditable(AdminSession.IsAdmin);
        UpdateCacheSize();
        AdminSession.Changed += OnAdminChanged;
        FormClosed += (_, _) => AdminSession.Changed -= OnAdminChanged;
    }

    private void OnAdminChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed) BeginInvoke(() => SetEditable(AdminSession.IsAdmin));
    }

    /// <summary>
    /// Administrators edit the shared configuration; everyone else sees it read-only. Test Connection and the
    /// (per-user) cache tools stay available to all users.
    /// </summary>
    private void SetEditable(bool editable)
    {
        _editable = editable;
        foreach (var tb in new[] { _txtLocalAe, _txtCache }) tb.ReadOnly = !editable;
        foreach (var c in new Control[] { _numLocalPort, _chkListen, _cboStore, _cboQuery, _cboMwl, _numTimeout, _chkAutoAcc, _chkKeepId,
                     _chkDeleteCache, _btnRemove, _btnBrowse })
            c.Enabled = editable;
        _grid.ReadOnly = !editable;
        _grid.AllowUserToAddRows = editable;
        _btnSave.Visible = editable;
        _btnCancel.Text = editable ? "Cancel" : "Close";
        AcceptButton = editable ? _btnSave : null;
        _btnUnlock.Visible = !editable;
        _lblBanner.Text = editable
            ? "Signed in as administrator - changes apply to every user of this PC."
            : "View only. PACS configuration and settings can only be changed by an administrator.";
        _banner.BackColor = editable ? DicomFlow.Controls.UiKit.SentBack : DicomFlow.Controls.UiKit.ModifiedBack;
        _lblBanner.ForeColor = DicomFlow.Controls.UiKit.WindowText;
        _picBanner.Image = DicomFlow.Controls.UiKit.Glyph(editable ? DicomFlow.Controls.UiKit.IcoUnlock : DicomFlow.Controls.UiKit.IcoLock,
            editable ? DicomFlow.Controls.Tone.Good : DicomFlow.Controls.Tone.Text, 18);
        _lblAddHint.Visible = editable;
        Text = editable ? "Dicom Flow - PACS Settings (administrator)" : "Dicom Flow - PACS Settings (view only)";
    }

    private void BuildUi()
    {
        Text = "Dicom Flow - PACS Settings";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Size = new Size(820, 820);
        MinimumSize = new Size(760, 760);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12), AutoScroll = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Local AE
        layout.Controls.Add(MakeLabel("Dicom Flow AE Title:"), 0, 0);
        var local = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        var aeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        _txtLocalAe.Width = 160;
        aeRow.Controls.AddRange(new Control[] { _txtLocalAe, MakeLabel("Dicom Flow DICOM Port:"), _numLocalPort });
        local.Controls.Add(aeRow);
        local.Controls.Add(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(3, 0, 0, 2),
            Text = $"Register on the PACS: AE Title + this PC's IP ({DicomListener.LocalAddresses()}) + port."
        });
        local.Controls.Add(_chkListen);
        layout.Controls.Add(local, 1, 0);

        // view-only / administrator banner
        _btnUnlock.Click += (_, _) => LoginForm.EnsureAdmin(this, "Sign in to change the PACS configuration and settings.");
        DicomFlow.Controls.UiKit.SetGlyph(_btnUnlock, DicomFlow.Controls.UiKit.IcoLock, DicomFlow.Controls.Tone.Accent);
        _btnUnlock.TextImageRelation = TextImageRelation.ImageBeforeText;
        _banner.Controls.Add(_lblBanner);
        _banner.Controls.Add(_picBanner);
        _banner.Controls.Add(_btnUnlock);

        // PACS nodes
        var grpNodes = new FlowGroup { Text = "PACS Nodes", Dock = DockStyle.Fill, Height = 230, Padding = new Padding(8) };
        _grid.Dock = DockStyle.Fill;
        _grid.AutoGenerateColumns = false;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersWidth = 28;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", DataPropertyName = nameof(PacsNode.Name), FillWeight = 25 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Called AE Title", DataPropertyName = nameof(PacsNode.AETitle), FillWeight = 25, MaxInputLength = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Host / IP", DataPropertyName = nameof(PacsNode.Host), FillWeight = 35 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Port", DataPropertyName = nameof(PacsNode.Port), FillWeight = 15 });
        _grid.DataSource = _nodes;
        _grid.DataError += (_, e) =>
        {
            e.ThrowException = false;
            MessageBox.Show(this, "Invalid value. Port must be a number between 1 and 65535.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };

        var nodeButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        var btnRemove = _btnRemove;
        btnRemove.Click += (_, _) =>
        {
            if (_grid.CurrentRow?.DataBoundItem is PacsNode n) _nodes.Remove(n);
        };
        _btnEcho.Click += async (_, _) => await TestEchoAsync();
        nodeButtons.Controls.Add(_btnEcho);
        nodeButtons.Controls.Add(btnRemove);
        nodeButtons.Controls.Add(_lblAddHint);

        grpNodes.Controls.Add(_grid);
        grpNodes.Controls.Add(nodeButtons);
        layout.Controls.Add(grpNodes, 0, 1);
        layout.SetColumnSpan(grpNodes, 2);

        layout.Controls.Add(MakeLabel("Send images to (C-STORE):"), 0, 2);
        layout.Controls.Add(_cboStore, 1, 2);
        layout.Controls.Add(MakeLabel("Query patients from (C-FIND):"), 0, 3);
        layout.Controls.Add(_cboQuery, 1, 3);
        layout.Controls.Add(MakeLabel("Modality Worklist (MWL / RIS):"), 0, 4);
        layout.Controls.Add(_cboMwl, 1, 4);
        layout.Controls.Add(MakeLabel("Network timeout (seconds):"), 0, 5);
        layout.Controls.Add(_numTimeout, 1, 5);

        var options = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        options.Controls.Add(_chkAutoAcc);
        options.Controls.Add(_chkKeepId);
        layout.Controls.Add(options, 0, 6);
        layout.SetColumnSpan(options, 2);

        // Cache
        var grpCache = new FlowGroup { Text = "Temporary Cache (CD/DVD import)", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };
        var cacheLayout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var btnBrowse = _btnBrowse;
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Select cache folder", UseDescriptionForTitle = true, SelectedPath = CachePath };
            if (dlg.ShowDialog(this) == DialogResult.OK) { _txtCache.Text = dlg.SelectedPath; UpdateCacheSize(); }
        };
        pathRow.Controls.Add(_txtCache);
        pathRow.Controls.Add(btnBrowse);

        var cacheButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var btnOpen = new Button { Text = "Open Cache Folder", AutoSize = true };
        btnOpen.Click += (_, _) =>
        {
            Directory.CreateDirectory(CachePath);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{CachePath}\"") { UseShellExecute = true });
        };
        var btnClear = new Button { Text = "Clear Cache Now", AutoSize = true };
        btnClear.Click += (_, _) => ClearCache();
        cacheButtons.Controls.Add(btnOpen);
        cacheButtons.Controls.Add(btnClear);
        cacheButtons.Controls.Add(_lblCacheSize);
        _lblCacheSize.Padding = new Padding(6, 7, 0, 0);

        cacheLayout.Controls.Add(pathRow);
        cacheLayout.Controls.Add(_chkDeleteCache);
        cacheLayout.Controls.Add(cacheButtons);
        grpCache.Controls.Add(cacheLayout);
        layout.Controls.Add(grpCache, 0, 7);
        layout.SetColumnSpan(grpCache, 2);

        // OK / Cancel
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12, 0, 12, 12) };
        var btnCancel = _btnCancel;
        var btnOk = _btnSave;
        DicomFlow.Controls.UiKit.MakePrimary(btnOk);
        btnOk.Click += (_, _) => Save();
        buttons.Controls.Add(btnCancel);
        buttons.Controls.Add(btnOk);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        Controls.Add(layout);
        Controls.Add(buttons);
        Controls.Add(_banner);
    }

    private static Label MakeLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 6) };

    private void RefreshCombos(string? store, string? query, string? worklist)
    {
        var names = _nodes.Select(n => n.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToArray();

        _cboMwl.BeginUpdate();
        _cboMwl.Items.Clear();
        _cboMwl.Items.Add(MwlNotUsed);
        _cboMwl.Items.AddRange(names);
        _cboMwl.SelectedItem = worklist != null && names.Contains(worklist) ? worklist : MwlNotUsed;
        _cboMwl.EndUpdate();

        foreach (var (combo, selected) in new[] { (_cboStore, store), (_cboQuery, query) })
        {
            combo.BeginUpdate();
            combo.Items.Clear();
            combo.Items.AddRange(names);
            if (selected != null && names.Contains(selected)) combo.SelectedItem = selected;
            else if (names.Length > 0) combo.SelectedIndex = 0;
            combo.EndUpdate();
        }
    }

    private string? Validate(PacsNode n)
    {
        if (string.IsNullOrWhiteSpace(n.Name)) return "Every PACS node needs a name.";
        if (string.IsNullOrWhiteSpace(n.AETitle) || n.AETitle.Length > 16 || n.AETitle.Contains('\\'))
            return $"'{n.Name}': AE Title must be 1-16 characters without backslash.";
        if (string.IsNullOrWhiteSpace(n.Host)) return $"'{n.Name}': Host is required.";
        if (n.Port is < 1 or > 65535) return $"'{n.Name}': Port must be between 1 and 65535.";
        return null;
    }

    private string? ValidateLocalAe()
    {
        var ae = _txtLocalAe.Text.Trim();
        return ae.Length is 0 or > 16 || ae.Contains('\\') ? "Local AE Title must be 1-16 characters without backslash." : null;
    }

    private async Task TestEchoAsync()
    {
        _grid.EndEdit();
        if (_grid.CurrentRow?.DataBoundItem is not PacsNode node)
        {
            MessageBox.Show(this, "Select a PACS node first.", Text);
            return;
        }
        var error = ValidateLocalAe() ?? Validate(node);
        if (error != null)
        {
            MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var temp = new AppSettings { LocalAETitle = _txtLocalAe.Text.Trim(), TimeoutSeconds = (int)_numTimeout.Value };
        _btnEcho.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var (ok, msg) = await new PacsService(temp).EchoAsync(node);
            AppLog.Info(msg);
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        }
        finally
        {
            _btnEcho.Enabled = true;
            UseWaitCursor = false;
        }
    }

    /// <summary>Cache folder for the current user (the setting may contain %LOCALAPPDATA%).</summary>
    private string CachePath => Environment.ExpandEnvironmentVariables(_txtCache.Text.Trim());

    private void UpdateCacheSize()
    {
        var size = CacheService.GetSize(CachePath);
        _lblCacheSize.Text = $"Current size: {size / 1048576.0:F1} MB";
    }

    private void ClearCache()
    {
        var root = CachePath;
        if (!Directory.Exists(root)) { UpdateCacheSize(); return; }

        var dirs = Directory.GetDirectories(root)
            .Where(d => !_cacheDirsInUse.Contains(Path.GetFullPath(d)))
            .ToList();
        if (dirs.Count == 0)
        {
            MessageBox.Show(this, "Nothing to clear (cache folders of studies currently loaded are kept).", Text);
            return;
        }
        if (MessageBox.Show(this,
                $"Delete {dirs.Count} cached CD import(s)?\nCache folders of studies currently loaded in Dicom Flow are kept.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        foreach (var d in dirs) CacheService.DeleteCache(d);
        UpdateCacheSize();
    }

    private void Save()
    {
        if (!_editable || !LoginForm.EnsureAdmin(this, "Your administrator session ended. Sign in again to save the settings.")) return;
        _grid.EndEdit();
        var error = ValidateLocalAe() ?? _nodes.Select(Validate).FirstOrDefault(e => e != null);
        if (error == null && _nodes.GroupBy(n => n.Name.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            error = "PACS node names must be unique.";
        if (error == null && string.IsNullOrWhiteSpace(_txtCache.Text))
            error = "Cache folder is required.";
        if (error != null)
        {
            MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Result.LocalAETitle = _txtLocalAe.Text.Trim();
        Result.LocalPort = (int)_numLocalPort.Value;
        Result.ListenForEcho = _chkListen.Checked;
        Result.AutoAccession = _chkAutoAcc.Checked;
        Result.Nodes = _nodes.Select(n => new PacsNode
        {
            Name = n.Name.Trim(), AETitle = n.AETitle.Trim(), Host = n.Host.Trim(), Port = n.Port
        }).ToList();
        Result.StoreNodeName = _cboStore.SelectedItem as string;
        Result.QueryNodeName = _cboQuery.SelectedItem as string;
        Result.WorklistNodeName = _cboMwl.SelectedItem as string is { } mwl && mwl != MwlNotUsed ? mwl : null;
        Result.TimeoutSeconds = (int)_numTimeout.Value;
        Result.CacheRoot = _txtCache.Text.Trim();
        Result.DeleteCacheAfterUpload = _chkDeleteCache.Checked;
        Result.KeepOriginalPatientId = _chkKeepId.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }
}
