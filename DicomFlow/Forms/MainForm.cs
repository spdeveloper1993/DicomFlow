using DicomFlow.Controls;
using DicomFlow.Models;
using DicomFlow.Services;
using FellowOakDicom;
using static DicomFlow.Controls.UiKit;

namespace DicomFlow.Forms;

/// <summary>
/// Dicom Flow 2 main window ("Flow" layout): navigation rail on the left switches between workspaces
/// (Upload, Transfer, Burn; Query and Settings open as dialogs), a header with the PACS and sign-in status,
/// and an activity drawer + status bar at the bottom. The Upload workspace shows the loaded studies as cards,
/// the image viewer in the centre and the patient editor / DICOM tags on the right.
/// </summary>
public class MainForm : Form
{
    private AppSettings _settings = AppSettings.Load();
    private readonly FeatureFlags _features = FeatureFlags.Load();
    private readonly List<StudyItem> _studies = new();
    private readonly string? _startupFolder;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _refreshing;

    // Studies the tag editor applies to (selected card(s)).
    private List<StudyItem> _editTargets = new();
    private StudyItem? _viewStudy;
    private string _loadedId = "", _loadedName = "", _loadedAcc = "", _loadedDob = "";

    // ---- Frame: rail, header, workspaces, activity drawer, status bar
    private readonly Panel _rail = new() { Dock = DockStyle.Left, Width = 76 };
    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 60, Padding = new Padding(20, 0, 14, 0) };
    private readonly Label _lblWorkspace = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 14F), Location = new Point(20, 7) };
    private readonly Label _lblWorkspaceInfo = new() { AutoSize = true, ForeColor = Color.DimGray, Location = new Point(22, 35) };
    private readonly PillLabel _pillRole = new() { Clickable = true };
    private readonly Button _btnTheme = new() { Width = 34, Height = 30, FlatStyle = FlatStyle.Flat, TabStop = true, AccessibleName = "Theme" };
    private readonly Button _btnHelp = new() { Width = 34, Height = 30, FlatStyle = FlatStyle.Flat, TabStop = true, AccessibleName = "About Dicom Flow" };
    private readonly Panel _host = new() { Dock = DockStyle.Fill };
    private readonly Panel _uploadPage = new() { Dock = DockStyle.Fill };
    private readonly Panel _transferPage = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _burnPage = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _downloadPage = new() { Dock = DockStyle.Fill, Visible = false };
    private DownloadForm? _downloadForm;
    private TransferForm? _transferForm;
    private BurnForm? _burnForm;
    private RailButton _railUpload = null!, _railTransfer = null!, _railBurn = null!, _railDownload = null!, _railSettings = null!;
    private readonly List<RailButton> _workspaceButtons = new();

    private readonly Panel _drawer = new() { Dock = DockStyle.Bottom, Height = 30 };
    private readonly Panel _drawerBar = new() { Dock = DockStyle.Top, Height = 30, Cursor = Cursors.Hand };
    private readonly Label _lblLastLog = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, ForeColor = Color.DimGray, Cursor = Cursors.Hand };
    private bool _drawerOpen;

    private readonly Panel _statusBar = new() { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(12, 0, 12, 0) };
    private readonly Label _lblStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "Ready" };
    private readonly FlowProgressBar _progress = new() { Dock = DockStyle.Right, Width = 240, Visible = false, Margin = new Padding(0, 10, 0, 10) };
    private readonly Label _lblProgress = new() { Dock = DockStyle.Right, AutoSize = true, Visible = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI Semibold", 9F), Padding = new Padding(8, 6, 8, 0) };
    private readonly Label _lblTarget = new() { Dock = DockStyle.Right, AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(14, 6, 0, 0) };
    private readonly Label _lblZoom = new() { Dock = DockStyle.Right, AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(14, 6, 0, 0) };

    // ---- Upload workspace
    private readonly Button _btnOpenFolder = new() { Text = "Open folder", Height = 34, TextImageRelation = TextImageRelation.ImageBeforeText };
    private readonly Button _btnImportCd = new() { Text = "Import CD/DVD", Height = 34, TextImageRelation = TextImageRelation.ImageBeforeText };
    private readonly StudyCardList _cards = new() { Dock = DockStyle.Fill };
    private TextBox _txtBrowserSearch = null!;
    private readonly Label _lblBrowserSummary = new() { Dock = DockStyle.Fill, ForeColor = Color.DimGray, Padding = new Padding(2, 4, 0, 0) };
    private readonly Button _btnSend = new() { Text = "Send to PACS", Dock = DockStyle.Fill, TextImageRelation = TextImageRelation.ImageBeforeText };
    private readonly Button _btnCancel = new() { Text = "Cancel", Dock = DockStyle.Right, Width = 86, Enabled = false };
    private readonly List<Control> _busyControls = new();

    private readonly SwitchPanel _centerTabs = new() { Dock = DockStyle.Fill };
    private readonly ImageViewer _viewer = new() { Dock = DockStyle.Fill };
    private readonly TrackBar _slider = new() { Dock = DockStyle.Bottom, TickStyle = TickStyle.None, AutoSize = false, Height = 26, Minimum = 0, Maximum = 0, Enabled = false };
    private readonly DataGridView _grid = new();
    private readonly ToolStrip _tsImage = new() { GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(18, 18), Padding = new Padding(8, 3, 8, 3), Tag = ViewerStripTag };
    private ToolStripButton _tbPlay = null!, _tbToolWl = null!, _tbToolPan = null!, _tbToolZoom = null!;
    private readonly ToolStripComboBox _cboWindow = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 170 };
    private readonly TrackBar _fps = new() { Minimum = 1, Maximum = 30, Value = 10, TickStyle = TickStyle.None, AutoSize = false, Height = 24, Width = 90 };
    private readonly ToolStripLabel _lblFps = new("10 fps");

    // ---- Patient editor / DICOM tags (right)
    private TextBox _txtTagSearch = null!;
    private readonly SwitchPanel _tagTabs = new() { Dock = DockStyle.Fill };
    private readonly ListView _lvInfo = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, BorderStyle = BorderStyle.None };
    private readonly ListView _lvAll = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
    private readonly FlowGroup _grpEdit = new() { Text = "Correct patient details", Dock = DockStyle.Top, Height = 350, Padding = new Padding(10, 8, 10, 8) };
    private readonly Label _lblOrigId = MakeValueLabel(), _lblOrigName = MakeValueLabel(), _lblOrigAcc = MakeValueLabel(), _lblOrigDob = MakeValueLabel();
    private readonly TextBox _txtNewId = new() { Name = "txtNewId", AccessibleName = "New Patient ID", Dock = DockStyle.Fill, MaxLength = 64 };
    private readonly TextBox _txtNewName = new() { Name = "txtNewName", AccessibleName = "New Patient Name", Dock = DockStyle.Fill, MaxLength = 320 };
    private readonly TextBox _txtNewAcc = new() { Name = "txtNewAcc", AccessibleName = "New Accession Number", Dock = DockStyle.Fill, MaxLength = 16 };
    private readonly TextBox _txtNewDob = new() { Name = "txtNewDob", AccessibleName = "New Birth Date", Dock = DockStyle.Fill, MaxLength = 10, PlaceholderText = "YYYY-MM-DD" };
    private readonly Label _lblEditTarget = new() { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(300, 0) };
    private readonly RadioButton _rbTargetSelected = new() { Text = "Selected", AutoSize = true, Checked = true };
    private readonly RadioButton _rbTargetTicked = new() { Text = "All ticked studies", AutoSize = true };
    private readonly Label _lblAccAuto = new() { AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Left };

    // ---- Activity log
    private readonly TextBox _txtLog = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 8.5F), BackColor = SystemColors.Window, WordWrap = false, BorderStyle = BorderStyle.None
    };

    public MainForm(string? startupFolder = null)
    {
        _startupFolder = startupFolder;
        var prefs = UserPrefs.Load();
        UiKit.SetTheme(FlowTheme.Find(prefs.Theme) ?? (prefs.DarkTheme ? FlowTheme.FlowDark : FlowTheme.FlowLight));
        BuildUi();
        ApplyFeatures();
        ApplyTheme();
        AppLog.Message += OnLogMessage;
        AdminSession.Changed += OnAdminChanged;
        FormClosed += (_, _) =>
        {
            AppLog.Message -= OnLogMessage;
            AdminSession.Changed -= OnAdminChanged;
        };
    }

    private static Label MakeValueLabel() => new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.FromArgb(90, 90, 90), MaximumSize = new Size(116, 0), AutoEllipsis = true
    };

    private static string Version => Application.ProductVersion.Split('+')[0];

    #region UI construction

    private void BuildUi()
    {
        Text = "Dicom Flow";
        Font = new Font("Segoe UI", 9F);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1500, 920);
        Size = new Size(Math.Min(1500, area.Width - 20), Math.Min(920, area.Height - 20));
        MinimumSize = new Size(Math.Min(1100, area.Width), Math.Min(660, area.Height));
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized; // imaging work: use the whole screen
        KeyPreview = true;

        BuildRail();
        BuildHeader();
        BuildStatusAndDrawer();
        BuildUploadWorkspace();

        _host.Controls.Add(_uploadPage);
        _host.Controls.Add(_transferPage);
        _host.Controls.Add(_burnPage);
        _host.Controls.Add(_downloadPage);

        // Docking order: the last control added is docked first (outermost).
        Controls.Add(_host);
        Controls.Add(_drawer);
        Controls.Add(_header);
        Controls.Add(_rail);
        Controls.Add(_statusBar);

        UpdateTargetLabel();
        UpdateRolePill();
        LoadEditor();
        RefreshTagLists();
        RefreshCards();
        UpdateSummary();
        ShowWorkspace(_railUpload);
    }

    private void BuildRail()
    {
        var logo = new Panel { Dock = DockStyle.Top, Height = 70 };
        logo.Paint += (_, e) =>
        {
            e.Graphics.Clear(Rail);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var ring = new SolidBrush(RailAccent);
            using var path = Rounded(new RectangleF(18, 14, 40, 40), 12);
            e.Graphics.FillPath(ring, path);
            using var font = new Font("Segoe UI Black", 13F);
            TextRenderer.DrawText(e.Graphics, "DF", font, new Rectangle(18, 14, 40, 40), Rail,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };

        _railUpload = new RailButton("Upload", IcoUpload, "Upload: load DICOM from a folder or CD/DVD, correct and send to PACS (Ctrl+1)");
        _railTransfer = new RailButton("Transfer", IcoTransfer, "DICOM Transfer: copy studies from one PACS to another (Ctrl+T)");
        _railBurn = new RailButton("Burn", IcoDisc, "DICOM CD/DVD Burn: studies from a PACS or from files on this PC to a disc, ISO or USB stick (Ctrl+B)");
        _railDownload = new RailButton("Download", IcoDownload, "DICOM Download: save studies with their reports from a PACS to a folder (Ctrl+L)");
        _railSettings = new RailButton("Settings", IcoSettings, "PACS configuration and settings - administrators can change them (Ctrl+,)");
        var railAbout = new RailButton("About", IcoInfo, "About Dicom Flow (F1)") { Dock = DockStyle.Bottom };
        _railSettings.Dock = DockStyle.Bottom;

        _railUpload.Click += (_, _) => ShowWorkspace(_railUpload);
        _railTransfer.Click += (_, _) => ShowWorkspace(_railTransfer);
        _railBurn.Click += (_, _) => ShowWorkspace(_railBurn);
        _railDownload.Click += (_, _) => ShowWorkspace(_railDownload);
        _railSettings.Click += (_, _) => OpenSettings();
        railAbout.Click += (_, _) => ShowAbout();
        _workspaceButtons.AddRange(new[] { _railUpload, _railTransfer, _railBurn, _railDownload });

        // Dock=Top controls stack in reverse add order.
        _rail.Controls.Add(_railDownload);
        _rail.Controls.Add(_railBurn);
        _rail.Controls.Add(_railTransfer);
        _rail.Controls.Add(_railUpload);
        _rail.Controls.Add(logo);
        _rail.Controls.Add(_railSettings);
        _rail.Controls.Add(railAbout);
    }

    private void BuildHeader()
    {
        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 15, 0, 0)
        };
        SetGlyph(_btnHelp, IcoHelp, Tone.Text);
        SetGlyph(_btnTheme, IcoTheme, Tone.Text);
        _btnHelp.FlatAppearance.BorderSize = 0;
        _btnTheme.FlatAppearance.BorderSize = 0;
        _btnHelp.Click += (_, _) => ShowAbout();
        _btnTheme.Click += (_, _) => ShowThemeMenu();
        var tips = new ToolTip();
        tips.SetToolTip(_btnHelp, "About Dicom Flow (F1)");
        tips.SetToolTip(_btnTheme, "Theme (Ctrl+Shift+D: next theme)");
        tips.SetToolTip(_pillRole, "Sign in as administrator to change the PACS configuration and settings");
        _pillRole.Margin = new Padding(6, 0, 0, 0);
        _pillRole.Click += (_, _) => RoleClicked();
        right.Controls.AddRange(new Control[] { _btnHelp, _btnTheme, _pillRole });

        var titles = new Panel { Dock = DockStyle.Fill };
        _lblWorkspace.Location = new Point(0, 7);
        _lblWorkspaceInfo.Location = new Point(2, 35);
        titles.Controls.Add(_lblWorkspace);
        titles.Controls.Add(_lblWorkspaceInfo);
        _header.Controls.Add(titles);
        _header.Controls.Add(right);
        _header.Paint += (_, e) =>
        {
            using var pen = new Pen(ChromeDark);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
    }

    private void BuildStatusAndDrawer()
    {
        _statusBar.Controls.Add(_lblStatus);
        _statusBar.Controls.Add(_lblProgress);
        _statusBar.Controls.Add(_progress);
        _statusBar.Controls.Add(_lblZoom);
        _statusBar.Controls.Add(_lblTarget);
        _statusBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ChromeDark);
            e.Graphics.DrawLine(pen, 0, 0, _statusBar.Width, 0);
        };

        var title = new Label
        {
            Dock = DockStyle.Left, Width = 70, TextAlign = ContentAlignment.MiddleLeft, Text = "Activity",
            Font = new Font("Segoe UI Semibold", 9F), Padding = new Padding(0, 0, 0, 0), Cursor = Cursors.Hand
        };
        var activityIcon = new PictureBox { Dock = DockStyle.Left, Width = 34, SizeMode = PictureBoxSizeMode.CenterImage, Name = "drawerIcon", Cursor = Cursors.Hand };
        activityIcon.Click += (_, _) => SetDrawer(!_drawerOpen);
        var chevron = new PictureBox { Dock = DockStyle.Right, Width = 30, SizeMode = PictureBoxSizeMode.CenterImage, Cursor = Cursors.Hand };
        void Toggle() => SetDrawer(!_drawerOpen);
        foreach (var c in new Control[] { _drawerBar, title, _lblLastLog, chevron }) c.Click += (_, _) => Toggle();
        var logFolder = new LinkLabel { Text = "Open log folder", Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(0, 8, 10, 0) };
        logFolder.LinkClicked += (_, _) => OpenExplorer(AppLog.LogDir);
        _drawerBar.Controls.Add(_lblLastLog);
        _drawerBar.Controls.Add(title);
        _drawerBar.Controls.Add(activityIcon);
        _drawerBar.Controls.Add(logFolder);
        _drawerBar.Controls.Add(chevron);
        _drawerBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ChromeDark);
            e.Graphics.DrawLine(pen, 0, 0, _drawerBar.Width, 0);
        };
        chevron.Paint += (_, e) => e.Graphics.DrawImage(Glyph(_drawerOpen ? IcoChevronDown : IcoChevronUp, SubtleText, 14), 8, 8);

        var logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 4, 4), BackColor = SystemColors.Window };
        logPanel.Controls.Add(_txtLog);
        _drawer.Controls.Add(logPanel);
        _drawer.Controls.Add(_drawerBar);
    }

    private void SetDrawer(bool open)
    {
        _drawerOpen = open;
        _drawer.Height = open ? 190 : 30;
        _drawerBar.Invalidate(true);
    }

    private void BuildUploadWorkspace()
    {
        // ---- left: studies
        var left = new Panel { Dock = DockStyle.Left, Width = 320 };
        var actions = new TableLayoutPanel { Dock = DockStyle.Top, Height = 52, ColumnCount = 2, Padding = new Padding(10, 10, 10, 4) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _btnOpenFolder.Dock = _btnImportCd.Dock = DockStyle.Fill;
        _btnOpenFolder.Margin = new Padding(0, 0, 4, 0);
        _btnImportCd.Margin = new Padding(4, 0, 0, 0);
        SetGlyph(_btnOpenFolder, IcoFolder, Tone.Accent, 18);
        SetGlyph(_btnImportCd, IcoDisc, Tone.Accent, 18);
        _btnOpenFolder.Click += async (_, _) => await OpenFolderAsync();
        _btnImportCd.Click += async (_, _) => await ImportCdAsync();
        actions.Controls.Add(_btnOpenFolder, 0, 0);
        actions.Controls.Add(_btnImportCd, 1, 0);
        _busyControls.AddRange(new Control[] { _btnOpenFolder, _btnImportCd });

        _cards.SelectionChanged += (_, _) => OnCardSelection();
        _cards.CheckChanged += (_, _) => { RefreshGrid(); UpdateSummary(); LoadEditor(); };
        _cards.DeleteRequested += (_, _) => RemoveStudies(_cards.SelectedStudies.ToList());
        _cards.DoubleClick += (_, _) => _viewer.Focus();

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(12, 2, 10, 6) };
        var links = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 24, WrapContents = false, Margin = new Padding(0) };
        LinkLabel Link(string text, Action a)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 2, 12, 0) };
            l.LinkClicked += (_, _) => a();
            return l;
        }
        var lnkAll = Link("Tick all", () => SetAllChecked(true));
        var lnkNone = Link("Untick all", () => SetAllChecked(false));
        var lnkRemove = Link("Remove", () => RemoveStudies(_cards.SelectedStudies.ToList()));
        var lnkClear = Link("Clear", () => RemoveStudies(_studies.ToList()));
        var linkTips = new ToolTip();
        linkTips.SetToolTip(lnkRemove, "Remove the selected studies from the list (Delete)");
        linkTips.SetToolTip(lnkClear, "Remove all studies from the list");
        links.Controls.AddRange(new Control[] { lnkAll, lnkNone, lnkRemove, lnkClear });
        _busyControls.AddRange(new Control[] { lnkRemove, lnkClear });
        footer.Controls.Add(_lblBrowserSummary);
        footer.Controls.Add(links);

        left.Controls.Add(_cards);
        left.Controls.Add(SearchBox(out _txtBrowserSearch, RefreshCards));
        _txtBrowserSearch.PlaceholderText = "Search name, ID, accession...";
        left.Controls.Add(Header("Studies"));
        left.Controls.Add(actions);
        left.Controls.Add(footer);

        // ---- centre: viewer / table
        BuildImageToolbar();
        var imagePage = new Panel { BackColor = Color.Black };
        _slider.BackColor = Color.Black;
        _slider.Scroll += (_, _) => { if (!_refreshing) _viewer.ShowIndex(_slider.Value); };
        _viewer.ImageChanged += (_, _) => OnViewerImageChanged();
        _viewer.ViewChanged += (_, _) => OnViewerViewChanged();
        imagePage.Controls.Add(_viewer);
        imagePage.Controls.Add(_slider);
        imagePage.Controls.Add(_tsImage);
        _tsImage.Dock = DockStyle.Top;

        var studiesPage = new Panel { Padding = new Padding(8) };
        BuildGrid();
        studiesPage.Controls.Add(_grid);
        _centerTabs.AddPage("Viewer", IcoImage, imagePage);
        _centerTabs.AddPage("Study table", IcoTable, studiesPage);
        var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 0) };
        center.Controls.Add(_centerTabs);

        // ---- right: patient editor + tags, send bar
        var right = new Panel { Dock = DockStyle.Right, Width = 390 };
        BuildTagPanel();
        var sendBar = new Panel { Dock = DockStyle.Bottom, Height = 66, Padding = new Padding(12, 12, 12, 12) };
        MakePrimary(_btnSend);
        SetGlyph(_btnSend, IcoSend, Tone.OnAccent, 18);
        _btnSend.Font = new Font("Segoe UI Semibold", 10.5F);
        _btnSend.Click += async (_, _) => await SendCheckedAsync();
        _btnCancel.Click += (_, _) => { _cts?.Cancel(); _btnCancel.Enabled = false; };
        _btnCancel.Margin = new Padding(8, 0, 0, 0);
        var gap = new Panel { Dock = DockStyle.Right, Width = 8 };
        sendBar.Controls.Add(_btnSend);
        sendBar.Controls.Add(gap);
        sendBar.Controls.Add(_btnCancel);
        _busyControls.Add(_btnSend);
        right.Controls.Add(_tagTabs);
        right.Controls.Add(SearchBox(out _txtTagSearch, RefreshTagLists));
        _txtTagSearch.PlaceholderText = "Search tags...";
        right.Controls.Add(Header("Patient and DICOM tags"));
        right.Controls.Add(sendBar);

        var splitLeft = new Splitter { Dock = DockStyle.Left, Width = 4, MinSize = 240, MinExtra = 400 };
        var splitRight = new Splitter { Dock = DockStyle.Right, Width = 4, MinSize = 300, MinExtra = 400 };
        _uploadPage.Controls.Add(center);
        _uploadPage.Controls.Add(splitRight);
        _uploadPage.Controls.Add(right);
        _uploadPage.Controls.Add(splitLeft);
        _uploadPage.Controls.Add(left);
    }

    private ToolStripButton Btn(string? text, int glyph, string tip, Action onClick, Tone tone = Tone.Text)
    {
        var b = new ToolStripButton(text)
        {
            ToolTipText = tip,
            DisplayStyle = text == null ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText
        };
        SetGlyph(b, glyph, tone, 18);
        b.Click += (_, _) => onClick();
        return b;
    }

    private void BuildImageToolbar()
    {
        _tbToolWl = Btn(null, IcoContrast, "Window / Level tool (left drag). Right-drag always adjusts W/L.", () => SetTool(ViewerTool.WindowLevel));
        _tbToolPan = Btn(null, IcoPan, "Pan tool (left drag). Middle-drag always pans.", () => SetTool(ViewerTool.Pan));
        _tbToolZoom = Btn(null, IcoZoomIn, "Zoom tool (left drag up/down). Ctrl+wheel also zooms.", () => SetTool(ViewerTool.Zoom));
        _tbToolWl.Checked = true;
        _tbPlay = Btn(null, IcoPlay, "Play / stop cine (Ctrl+P)", TogglePlay, Tone.Accent);

        _fps.ValueChanged += (_, _) => { _viewer.FramesPerSecond = _fps.Value; _lblFps.Text = $"{_fps.Value} fps"; };
        _viewer.FramesPerSecond = _fps.Value;

        _cboWindow.Items.AddRange(new object[] { "Default (from image)", "CT Abdomen 40/400", "CT Lung -600/1500", "CT Bone 400/1800", "CT Brain 40/80", "CT Mediastinum 50/350", "CT Liver 60/160" });
        _cboWindow.SelectedIndex = 0;
        _cboWindow.SelectedIndexChanged += (_, _) => ApplyWindowPreset();

        _tsImage.Items.AddRange(new ToolStripItem[]
        {
            _tbToolWl, _tbToolPan, _tbToolZoom, new ToolStripSeparator(),
            Btn(null, IcoFit, "Fit to window (Ctrl+0, double-click image)", _viewer.FitToWindow),
            Btn(null, IcoActual, "Actual size 1:1 (Ctrl+1 in the viewer)", _viewer.ActualSize),
            Btn(null, IcoZoomIn, "Zoom in (Ctrl++)", () => _viewer.ZoomBy(1.25f)),
            Btn(null, IcoZoomOut, "Zoom out (Ctrl+-)", () => _viewer.ZoomBy(0.8f)),
            new ToolStripSeparator(),
            Btn(null, IcoReset, "Reset window / level (Ctrl+R)", ResetWindow),
            Btn(null, IcoInvert, "Invert (Ctrl+I)", _viewer.ToggleInvert),
            new ToolStripSeparator(),
            Btn(null, IcoPrev, "Previous image (wheel up / arrow)", () => _viewer.Navigate(-1)),
            _tbPlay,
            Btn(null, IcoNext, "Next image (wheel down / arrow)", () => _viewer.Navigate(1)),
            new ToolStripControlHost(_fps) { AutoSize = false, Width = 90 },
            _lblFps,
            new ToolStripSeparator(),
            _cboWindow
        });
    }

    private void BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.None;
        _grid.ShowCellToolTips = true;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;

        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Send", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 50 });
        foreach (var (header, weight) in new[]
                 {
                     ("Status", 14), ("Patient Name", 18), ("Patient ID", 11), ("Accession", 10), ("Study Date", 9),
                     ("Modality", 7), ("Study Description", 18), ("Series", 6), ("Images", 6), ("Source", 14)
                 })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, ReadOnly = true });

        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 0) return;
            if (_grid.Rows[e.RowIndex].Tag is StudyItem st)
            {
                st.Checked = _grid.Rows[e.RowIndex].Cells[0].Value is true;
                _cards.Invalidate();
                UpdateSummary();
                LoadEditor();
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is StudyItem st)
            {
                SelectStudy(st);
                _centerTabs.SelectedIndex = 0;
            }
        };
    }

    private void BuildTagPanel()
    {
        // Patient tab: editor + key tags
        _lvInfo.Columns.Add("Tag", 125);
        _lvInfo.Columns.Add("Value", 190);
        _lvInfo.ShowItemToolTips = true;

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Label Hdr(string s) => new() { Text = s, AutoSize = true, ForeColor = Color.DimGray, Font = new Font("Segoe UI Semibold", 8.25F), Padding = new Padding(0, 2, 0, 2) };
        Label Fld(string s) => new() { Text = s, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 5, 4, 5) };
        var targetRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        targetRow.Controls.AddRange(new Control[] { new Label { Text = "Apply to:", AutoSize = true, Padding = new Padding(0, 5, 2, 0) }, _rbTargetSelected, _rbTargetTicked });
        _rbTargetSelected.CheckedChanged += (_, _) => LoadEditor();
        _rbTargetTicked.CheckedChanged += (_, _) => LoadEditor();
        t.Controls.Add(targetRow, 0, 0);
        t.SetColumnSpan(targetRow, 3);

        t.Controls.Add(Hdr(""), 0, 1);
        t.Controls.Add(Hdr("ORIGINAL"), 1, 1);
        t.Controls.Add(Hdr("NEW VALUE"), 2, 1);
        t.Controls.Add(Fld("Patient ID"), 0, 2);
        t.Controls.Add(_lblOrigId, 1, 2);
        t.Controls.Add(_txtNewId, 2, 2);
        t.Controls.Add(Fld("Name"), 0, 3);
        t.Controls.Add(_lblOrigName, 1, 3);
        t.Controls.Add(_txtNewName, 2, 3);
        t.Controls.Add(Fld("Birth date"), 0, 4);
        t.Controls.Add(_lblOrigDob, 1, 4);
        t.Controls.Add(_txtNewDob, 2, 4);
        t.Controls.Add(Fld("Accession"), 0, 5);
        t.Controls.Add(_lblOrigAcc, 1, 5);
        t.Controls.Add(_txtNewAcc, 2, 5);
        t.Controls.Add(_lblAccAuto, 2, 6);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0) };
        var btnQuery = new Button { Text = "Find in PACS / MWL", AutoSize = true, TextImageRelation = TextImageRelation.ImageBeforeText };
        var btnApply = new Button { Text = "Apply", AutoSize = true, TextImageRelation = TextImageRelation.ImageBeforeText };
        var btnReset = new Button { Text = "Reset", AutoSize = true, TextImageRelation = TextImageRelation.ImageBeforeText };
        SetGlyph(btnQuery, IcoSearch, Tone.Accent);
        SetGlyph(btnApply, IcoCheck, Tone.Good);
        SetGlyph(btnReset, IcoReset, Tone.Text);
        btnQuery.Click += (_, _) => QueryPacs();
        btnApply.Click += (_, _) => ApplyEditorChanges();
        btnReset.Click += (_, _) => ResetSelected();
        buttons.Controls.AddRange(new Control[] { btnApply, btnQuery, btnReset });
        t.Controls.Add(buttons, 0, 7);
        t.SetColumnSpan(buttons, 3);
        t.Controls.Add(_lblEditTarget, 0, 8);
        t.SetColumnSpan(_lblEditTarget, 3);
        _grpEdit.Controls.Add(t);

        foreach (var tb in new[] { _txtNewId, _txtNewName, _txtNewDob, _txtNewAcc })
            tb.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyEditorChanges(); }
            };

        var infoPage = new Panel { BackColor = SystemColors.Window, Padding = new Padding(0, 4, 0, 0) };
        infoPage.Controls.Add(_lvInfo);
        infoPage.Controls.Add(_grpEdit);

        _lvAll.Columns.Add("Tag", 90);
        _lvAll.Columns.Add("Description", 150);
        _lvAll.Columns.Add("VR", 34);
        _lvAll.Columns.Add("Value", 220);
        _lvAll.ShowItemToolTips = true;
        var allPage = new Panel { BackColor = SystemColors.Window };
        allPage.Controls.Add(_lvAll);

        _tagTabs.AddPage("Patient", IcoPerson, infoPage);
        _tagTabs.AddPage("All tags", IcoTag, allPage);
    }

    /// <summary>Applies the Flow theme to the whole window, including the embedded workspaces.</summary>
    private void ApplyTheme()
    {
        UiKit.Apply(this);
        _rail.BackColor = Rail;
        foreach (Control c in _rail.Controls) c.Invalidate();
        _header.BackColor = Window;
        _lblWorkspace.ForeColor = HeaderText;
        _lblWorkspace.BackColor = _lblWorkspaceInfo.BackColor = Window;
        _lblWorkspaceInfo.ForeColor = SubtleText;
        foreach (var b in new[] { _btnHelp, _btnTheme })
        {
            b.BackColor = Window;
            b.FlatAppearance.MouseOverBackColor = ButtonHover;
        }
        SetGlyph(_btnTheme, IcoPalette, Tone.Text);
        _statusBar.BackColor = Window;
        foreach (Control c in _statusBar.Controls) c.BackColor = Window;
        _drawerBar.BackColor = Window;
        foreach (Control c in _drawerBar.Controls) c.BackColor = Window;
        _lblLastLog.ForeColor = SubtleText;
        if (_drawerBar.Controls["drawerIcon"] is PictureBox drawerIcon) drawerIcon.Image = Glyph(IcoHistory, SubtleText, 16);
        _drawer.BackColor = Window;
        _host.BackColor = Chrome;
        _cards.BackColor = Chrome;
        _pillRole.Invalidate();
        _header.Invalidate(true);
        _statusBar.Invalidate();
    }

    #endregion

    #region Workspaces, header, sign-in

    private void ShowWorkspace(RailButton button)
    {
        if (button == _railUpload && !_features.Upload) return;
        Panel page;
        string title, info;
        if (button == _railTransfer)
        {
            if (!_features.Transfer) return;
            if (_settings.Nodes.Count < 2)
            {
                MessageBox.Show(this, "DICOM Transfer needs at least two PACS nodes (source and destination). An administrator can add them in Settings.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_transferForm == null)
            {
                _transferForm = new TransferForm(_settings);
                _transferForm.Embed();
                _transferPage.Controls.Add(_transferForm);
                _transferForm.Show();
            }
            page = _transferPage;
            title = "DICOM Transfer";
            info = "Copy studies, including their reports, from one PACS to another";
        }
        else if (button == _railBurn)
        {
            if (!_features.Burn) return;
            if (_burnForm == null)
            {
                _burnForm = new BurnForm(_settings);
                _burnForm.Embed();
                _burnPage.Controls.Add(_burnForm);
                _burnForm.Show();
            }
            page = _burnPage;
            title = "DICOM CD/DVD Burn";
            info = "Write studies from a PACS (with their reports) or from files on this PC to a DICOM disc, ISO image or USB stick";
        }
        else if (button == _railDownload)
        {
            if (!_features.Download) return;
            if (_settings.Nodes.Count < 1)
            {
                MessageBox.Show(this, "DICOM Download needs the PACS to retrieve the studies from. An administrator can add it in Settings.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_downloadForm == null)
            {
                _downloadForm = new DownloadForm(_settings);
                _downloadForm.Embed();
                _downloadPage.Controls.Add(_downloadForm);
                _downloadForm.Show();
            }
            page = _downloadPage;
            title = "DICOM Download";
            info = "Save studies - images and reports - from a PACS to a folder on this PC";
        }
        else
        {
            page = _uploadPage;
            title = "DICOM Upload";
            info = "Load from a folder or CD/DVD, check and correct the patient details, then send to PACS";
        }

        foreach (Control p in _host.Controls) p.Visible = p == page;
        foreach (var b in _workspaceButtons) b.Selected = b == button;
        _lblWorkspace.Text = title;
        _lblWorkspaceInfo.Text = info;
    }

    /// <summary>Embedded workspaces keep the settings they were created with: rebuild them after a change.</summary>
    private void ResetWorkspaces()
    {
        bool transferShown = _transferPage.Visible, burnShown = _burnPage.Visible, downloadShown = _downloadPage.Visible;
        if (_downloadForm is { IsBusy: false })
        {
            _downloadPage.Controls.Remove(_downloadForm);
            _downloadForm.Dispose();
            _downloadForm = null;
        }
        if (_transferForm is { IsBusy: false })
        {
            _transferPage.Controls.Remove(_transferForm);
            _transferForm.Dispose();
            _transferForm = null;
        }
        if (_burnForm is { IsBusy: false })
        {
            _burnPage.Controls.Remove(_burnForm);
            _burnForm.Dispose();
            _burnForm = null;
        }
        if (transferShown && _transferForm == null) ShowWorkspace(_railTransfer);
        else if (burnShown && _burnForm == null) ShowWorkspace(_railBurn);
        else if (downloadShown && _downloadForm == null) ShowWorkspace(_railDownload);
        else if ((transferShown && _transferForm == null) || (burnShown && _burnForm == null)) ShowWorkspace(_railUpload);
    }

    private void UpdateRolePill()
    {
        bool admin = AdminSession.IsAdmin;
        _pillRole.Glyph = admin ? IcoAdmin : IcoLock;
        _pillRole.BackColorSource = () => AdminSession.IsAdmin ? AccentSoft : Chrome;
        _pillRole.ForeColorSource = () => AdminSession.IsAdmin ? Accent : SubtleText;
        _pillRole.Text = admin ? "Administrator" : "User - view only";
        _railSettings.Invalidate();
    }

    private void RoleClicked()
    {
        if (!AdminSession.IsAdmin)
        {
            LoginForm.EnsureAdmin(this, "Administrators can change the PACS configuration and settings.");
            return;
        }
        if (MessageBox.Show(this, $"You are signed in as administrator ({AdminSession.UserName}).\n\nSign out now?", "Dicom Flow",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            AdminSession.SignOut();
    }

    private void OnAdminChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            UpdateRolePill();
            _pillRole.Invalidate();
        });
    }

    private void ShowAbout()
    {
        MessageBox.Show(this,
            $"Dicom Flow {Version}\nDeveloped by SP\nOpen-source software - MIT License (see LICENSE.txt and THIRD-PARTY-NOTICES.md in the program folder).\nUses fo-dicom and fo-dicom.Codecs (MS-PL).\nNot a medical device - the viewer is not for diagnosis.\n\nInstalled features: {_features}\n\n" +
            "Upload DICOM images from a folder or CD/DVD to PACS with patient reconciliation from PACS / Modality Worklist " +
            "queries and automatic accession numbers; DICOM Transfer between PACS; DICOM CD/DVD burning; DICOM Download to a folder.\n\n" +
            $"Dicom Flow AE Title: {_settings.LocalAETitle}   Port: {_settings.LocalPort}\n" +
            $"Signed in: {(AdminSession.IsAdmin ? "administrator" : "user (settings are view only)")}\n\n" +
            "Viewer: mouse wheel = next/previous image, right-drag = window/level, middle-drag = pan, Ctrl+wheel = zoom, double-click = fit.\n" +
            "Shortcuts: Ctrl+O open folder, Ctrl+D import CD, Ctrl+F find in PACS / MWL, Ctrl+Enter send, Ctrl+T transfer, Ctrl+B burn, Ctrl+L download, Ctrl+, settings, Ctrl+Shift+D next theme.",
            "About Dicom Flow", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Action? action = keyData switch
        {
            Keys.Control | Keys.O => async () => await OpenFolderAsync(),
            Keys.Control | Keys.D => async () => await ImportCdAsync(),
            Keys.Control | Keys.F => QueryPacs,
            Keys.Control | Keys.Enter => async () => await SendCheckedAsync(),
            Keys.Control | Keys.T => () => ShowWorkspace(_railTransfer),
            Keys.Control | Keys.B => () => ShowWorkspace(_railBurn),
            Keys.Control | Keys.L => () => ShowWorkspace(_railDownload),
            Keys.Control | Keys.Shift | Keys.D => () => SetTheme(FlowTheme.All[(FlowTheme.All.ToList().IndexOf(UiKit.Theme) + 1) % FlowTheme.All.Count]),
            Keys.Control | Keys.Oemcomma => OpenSettings,
            Keys.F1 => ShowAbout,
            Keys.F2 => () => _centerTabs.SelectedIndex = 0,
            Keys.F3 => () => _centerTabs.SelectedIndex = 1,
            _ => null
        };
        if (action == null && _uploadPage.Visible)
        {
            action = keyData switch
            {
                Keys.Control | Keys.D0 => _viewer.FitToWindow,
                Keys.Control | Keys.D1 => _viewer.ActualSize,
                Keys.Control | Keys.Oemplus => () => _viewer.ZoomBy(1.25f),
                Keys.Control | Keys.OemMinus => () => _viewer.ZoomBy(0.8f),
                Keys.Control | Keys.R => ResetWindow,
                Keys.Control | Keys.I => _viewer.ToggleInvert,
                Keys.Control | Keys.P => TogglePlay,
                _ => null
            };
        }
        if (action == null) return base.ProcessCmdKey(ref msg, keyData);
        action();
        return true;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        foreach (var note in _settings.LoadNotes)
            if (note.StartsWith("ERROR")) AppLog.Error(note[7..]); else AppLog.Info(note);
        AppLog.Info($"Dicom Flow {Version} started. Shared configuration (all users): {AppSettings.SettingsPath}");
        if (_settings.Nodes.Count == 0)
            AppLog.Warn("No PACS configured yet. An administrator can add it in Settings.");
        ReportLeftoverCaches();
        Task.Run(() => CacheService.CleanupStaleWorkFolders(TimeSpan.FromHours(1)));
        ApplyListener();
    }

    private void ApplyListener()
    {
        if (_settings.ListenForEcho)
            DicomListener.Start(_settings.LocalPort, _settings.LocalAETitle);
        else
            DicomListener.Stop();
        UpdateTargetLabel();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AppLog.Info($"Features: {_features} ({_features.Source}).");
        if (_startupFolder != null && _features.Upload)
            await LoadSourceAsync(Path.GetFullPath(_startupFolder), null);
        else if (!_features.Upload)
        {
            if (_features.Transfer && _settings.Nodes.Count >= 2) ShowWorkspace(_railTransfer);
            else if (_features.Burn) ShowWorkspace(_railBurn);
            else if (_features.Download && _settings.Nodes.Count >= 1) ShowWorkspace(_railDownload);
        }
    }

    /// <summary>Shows only the parts of the program the installer enabled (setup feature selection).</summary>
    private void ApplyFeatures()
    {
        _railUpload.Visible = _features.Upload;
        _railTransfer.Visible = _features.Transfer;
        _railBurn.Visible = _features.Burn;
        _railDownload.Visible = _features.Download;
        if (!_features.Query)
            foreach (var b in AllControls(_grpEdit).OfType<Button>().Where(b => b.Text.StartsWith("Find in PACS"))) b.Visible = false;

        if (!_features.Upload)
        {
            // No Upload workspace: show nothing until OnShown opens Transfer or Burn.
            _uploadPage.Visible = false;
            _lblWorkspace.Text = "Welcome";
            _lblWorkspaceInfo.Text = "Ask an administrator to configure the PACS in Settings.";
        }
        Text = _features.IsAll ? $"Dicom Flow {Version}" : $"Dicom Flow {Version} - {_features}";
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in AllControls(c)) yield return child;
        }
    }

    #endregion

    #region Logging / status helpers

    private void OnLogMessage(string line)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(() =>
        {
            if (_txtLog.TextLength > 500_000) _txtLog.Clear();
            _txtLog.AppendText(line + Environment.NewLine);
            _lblLastLog.Text = line.Length > 20 && line[4] == '-' ? line[11..] : line; // without the date
            _lblLastLog.ForeColor = line.Contains("[ERROR]") ? Bad : line.Contains("[WARN]") ? Changed : SubtleText;
        });
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        foreach (var c in _busyControls) c.Enabled = !busy;
        _grpEdit.Enabled = !busy && _editTargets.Count > 0;
        _grid.Columns[0].ReadOnly = busy;
        _btnCancel.Enabled = busy;
        _progress.Visible = busy;
        _lblProgress.Visible = busy;
        if (!busy) _lblProgress.Text = "";
        if (message != null) _lblStatus.Text = message;
        if (!busy) _progress.Style = ProgressBarStyle.Continuous;
    }

    private void UpdateTargetLabel()
    {
        _lblTarget.Text = (_settings.Nodes.Count == 0 ? "PACS not configured   ·   " : $"PACS {_settings.StoreNode?.Name}   ·   ") +
                          (_settings.WorklistNode != null ? $"MWL {_settings.WorklistNode.Name}   ·   " : "") +
                          $"AE {_settings.LocalAETitle}:{_settings.LocalPort}" + (DicomListener.IsRunning ? " (listening)" : "");
    }

    private void UpdateSummary()
    {
        var chk = _studies.Where(s => s.Checked).ToList();
        _lblBrowserSummary.Text = _studies.Count == 0
            ? "No studies loaded."
            : $"{_studies.Count} studies · {_studies.Sum(s => s.ImageCount)} images · {_studies.Count(s => s.IsModified)} edited\n" +
              $"{chk.Count} ticked for sending ({chk.Sum(s => s.ImageCount)} images)";
        _btnSend.Text = chk.Count > 0 ? $"Send {chk.Count} to PACS" : "Send to PACS";
    }

    private void ReportLeftoverCaches()
    {
        try
        {
            if (!Directory.Exists(_settings.CacheRootPath)) return;
            var dirs = Directory.GetDirectories(_settings.CacheRootPath);
            if (dirs.Length > 0)
                AppLog.Info($"{dirs.Length} CD import(s) from earlier sessions remain in the cache ({_settings.CacheRootPath}). " +
                            "Load them with 'Open folder' or clear them in Settings.");
        }
        catch
        {
            // ignore
        }
    }

    private static void OpenExplorer(string dir)
    {
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    #endregion

    #region Study cards

    private bool MatchesFilter(StudyItem st)
    {
        var q = _txtBrowserSearch?.Text.Trim() ?? "";
        if (q.Length == 0) return true;
        return new[] { st.PatientName, st.PatientId, st.Accession, st.StudyDescription, st.OrigPatientName, st.OrigPatientId, st.ModalityText }
            .Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshCards()
    {
        _cards.EmptyText = _studies.Count == 0
            ? "No studies loaded yet.\nOpen a folder or import a CD/DVD to start."
            : "No study matches the search.";
        _cards.SetStudies(_studies.Where(MatchesFilter)
            .OrderBy(s => s.PatientName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(s => s.StudyDate));
    }

    private void OnCardSelection()
    {
        var selected = _cards.SelectedStudies.ToList();
        _editTargets = selected;
        var study = selected.LastOrDefault();
        var series = _cards.SelectedSeries;
        if (study == null)
        {
            _viewStudy = null;
            _viewer.Clear();
        }
        else
        {
            if (series == null || !study.Series.Contains(series))
                series = study.Series.FirstOrDefault(s => s.Instances.Any(i => i.Frames > 0)) ?? study.Series.FirstOrDefault();
            _viewStudy = study;
            if (series != null) _viewer.ShowSeries(study, series);
            else _viewer.Clear();
        }
        LoadEditor();
    }

    private void SelectStudy(StudyItem st)
    {
        _cards.Select(st);
        OnCardSelection();
    }

    private void SetAllChecked(bool value)
    {
        if (_busy) return;
        foreach (var st in _studies) st.Checked = value;
        RefreshAll();
    }

    #endregion

    #region Study table

    private void RefreshGrid()
    {
        _refreshing = true;
        try
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            foreach (var st in _studies)
            {
                var row = new DataGridViewRow { Tag = st };
                row.CreateCells(_grid);
                FillRow(row, st);
                _grid.Rows.Add(row);
            }
            _grid.ClearSelection();
            _grid.ResumeLayout();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void UpdateStudyDisplay(StudyItem st)
    {
        foreach (DataGridViewRow row in _grid.Rows)
            if (ReferenceEquals(row.Tag, st))
            {
                _refreshing = true;
                try { FillRow(row, st); } finally { _refreshing = false; }
                break;
            }
        _cards.RefreshStudy(st);
        UpdateSummary();
    }

    private static void FillRow(DataGridViewRow row, StudyItem st)
    {
        row.Cells[0].Value = st.Checked;
        row.Cells[1].Value = st.Status;
        row.Cells[2].Value = st.PatientName;
        row.Cells[3].Value = st.PatientId;
        row.Cells[4].Value = st.Accession;
        row.Cells[5].Value = DicomUtil.FormatDate(st.StudyDate);
        row.Cells[6].Value = st.ModalityText;
        row.Cells[7].Value = st.StudyDescription;
        row.Cells[8].Value = st.SeriesCount;
        row.Cells[9].Value = st.ImageCount;
        row.Cells[10].Value = st.CacheDir != null ? $"CD (cache) - {st.SourcePath}" : st.SourcePath;

        MarkCell(row.Cells[2], st.NewPatientName != null, st.OrigPatientName);
        MarkCell(row.Cells[3], st.NewPatientId != null, st.OrigPatientId);
        MarkCell(row.Cells[4], st.NewAccession != null, st.OrigAccession);

        row.Cells[1].Style.BackColor = st.IsSent ? SentBack
            : st.Status.StartsWith("Failed") || st.Status.StartsWith("Partial") ? FailedBack
            : Color.Empty;
    }

    private static void MarkCell(DataGridViewCell cell, bool modified, string original)
    {
        cell.Style.BackColor = modified ? ModifiedBack : Color.Empty;
        cell.ToolTipText = modified ? $"Original: {original}" : "";
    }

    private void RefreshAll()
    {
        RefreshCards();
        RefreshGrid();
        UpdateSummary();
        LoadEditor();
        RefreshTagLists();
        _viewer.RefreshOverlay();
    }

    #endregion

    #region Viewer + tags panel

    private void OnViewerImageChanged()
    {
        _refreshing = true;
        try
        {
            _slider.Enabled = _viewer.Count > 1;
            _slider.Maximum = Math.Max(0, _viewer.Count - 1);
            if (_viewer.CurrentIndex >= 0) _slider.Value = Math.Clamp(_viewer.CurrentIndex, 0, _slider.Maximum);
        }
        finally
        {
            _refreshing = false;
        }
        RefreshTagLists();
    }

    private void OnViewerViewChanged()
    {
        _lblZoom.Text = _viewer.Count > 0 ? $"Zoom {_viewer.ZoomPercent:0}%" : "";
        SetGlyph(_tbPlay, _viewer.IsPlaying ? IcoPause : IcoPlay, Tone.Accent, 18);
        _lblStatus.Text = _viewer.Count > 0 && !_busy
            ? $"Image {_viewer.CurrentIndex + 1} of {_viewer.Count}   ·   WL {_viewer.WindowCenter:0} / WW {_viewer.WindowWidth:0}"
            : _lblStatus.Text;
    }

    private void ShowThemeMenu()
    {
        using var form = new ThemeForm(SetTheme);
        form.ShowDialog(this);
    }

    /// <summary>Switches the colour theme and remembers the choice (per Windows user).</summary>
    private void SetTheme(FlowTheme theme)
    {
        if (UiKit.Theme == theme) return;
        SuspendLayout();
        UiKit.SetTheme(theme);
        ApplyTheme();
        RefreshAll(); // grid / tag colours are set per item
        OnViewerViewChanged();
        ResumeLayout(true);
        Refresh();

        try
        {
            var prefs = UserPrefs.Load(); // reload: other windows may have saved their choices meanwhile
            prefs.Theme = theme.Name;
            prefs.DarkTheme = theme.IsDark;
            prefs.Save();
        }
        catch (Exception ex) { AppLog.Error($"Could not save preferences: {ex.Message}"); }
        AppLog.Info($"Theme '{theme.Name}' selected.");
    }

    private void SetTool(ViewerTool tool)
    {
        _viewer.Tool = tool;
        _tbToolWl.Checked = tool == ViewerTool.WindowLevel;
        _tbToolPan.Checked = tool == ViewerTool.Pan;
        _tbToolZoom.Checked = tool == ViewerTool.Zoom;
    }

    private void TogglePlay()
    {
        if (_viewer.IsPlaying) _viewer.Stop();
        else _viewer.Play();
        _viewer.Focus();
    }

    private void ResetWindow()
    {
        _cboWindow.SelectedIndex = 0;
        _viewer.ResetWindow();
    }

    private void ApplyWindowPreset()
    {
        var parts = _cboWindow.SelectedItem?.ToString()?.Split(' ').Last().Split('/');
        if (_cboWindow.SelectedIndex <= 0 || parts == null || parts.Length != 2)
            _viewer.ResetWindow();
        else if (double.TryParse(parts[0], out var c) && double.TryParse(parts[1], out var w))
            _viewer.SetWindow(c, w);
        _viewer.Focus();
    }

    private void RefreshTagLists()
    {
        var q = _txtTagSearch?.Text.Trim() ?? "";
        bool Match(params string[] values) => q.Length == 0 || values.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase));

        var ds = _viewer.CurrentDataset;
        var st = _viewStudy;
        string V(DicomTag tag, string fallback = "") => ds != null ? DicomUtil.Get(ds, tag) : fallback;

        // ---- Patient info
        _lvInfo.BeginUpdate();
        _lvInfo.Items.Clear();
        _lvInfo.Groups.Clear();
        if (st != null || ds != null)
        {
            var groups = new (string Group, (string Name, string Value)[] Rows)[]
            {
                ("Patient", new[]
                {
                    ("Patient Name", V(DicomTag.PatientName, st?.OrigPatientName ?? "")),
                    ("Patient ID", V(DicomTag.PatientID, st?.OrigPatientId ?? "")),
                    ("Birth Date", DicomUtil.FormatDate(V(DicomTag.PatientBirthDate, st?.PatientBirthDate ?? ""))),
                    ("Sex", V(DicomTag.PatientSex, st?.PatientSex ?? "")),
                    ("Age", V(DicomTag.PatientAge)),
                    ("Weight", V(DicomTag.PatientWeight)),
                    ("Address", V(DicomTag.PatientAddress)),
                    ("Other Patient IDs", V(new DicomTag(0x0010, 0x1000)))
                }),
                ("Study", new[]
                {
                    ("Accession Number", V(DicomTag.AccessionNumber, st?.OrigAccession ?? "")),
                    ("Study Date", DicomUtil.FormatDate(V(DicomTag.StudyDate, st?.StudyDate ?? ""))),
                    ("Study Time", V(DicomTag.StudyTime, st?.StudyTime ?? "")),
                    ("Study ID", V(DicomTag.StudyID, st?.StudyId ?? "")),
                    ("Modality", V(DicomTag.Modality, st?.ModalityText ?? "")),
                    ("Study Description", V(DicomTag.StudyDescription, st?.StudyDescription ?? "")),
                    ("Referring Physician", V(DicomTag.ReferringPhysicianName)),
                    ("Institution", V(DicomTag.InstitutionName))
                }),
                ("Series", new[]
                {
                    ("Series Number", V(DicomTag.SeriesNumber)),
                    ("Series Date", DicomUtil.FormatDate(V(DicomTag.SeriesDate))),
                    ("Series Time", V(DicomTag.SeriesTime)),
                    ("Series Description", V(DicomTag.SeriesDescription)),
                    ("Body Part", V(DicomTag.BodyPartExamined))
                }),
                ("Image", new[]
                {
                    ("Instance Number", V(DicomTag.InstanceNumber)),
                    ("Size", ds != null ? $"{V(DicomTag.Columns)} x {V(DicomTag.Rows)}" : ""),
                    ("Photometric", V(DicomTag.PhotometricInterpretation)),
                    ("Transfer Syntax", ds != null ? ds.InternalTransferSyntax.UID.Name : ""),
                    ("File", _viewer.CurrentFile ?? "")
                })
            };

            // Section rows (ListView group headings cannot be recoloured).
            _lvInfo.ShowGroups = false;
            foreach (var (groupName, rows) in groups)
            {
                if (rows.Any(r => Match(r.Name, r.Value)))
                    _lvInfo.Items.Add(new ListViewItem(new[] { groupName.ToUpperInvariant(), "" })
                    {
                        ForeColor = Accent, Font = new Font("Segoe UI Semibold", 8.25F)
                    });
                foreach (var (name, value) in rows)
                {
                    if (!Match(name, value)) continue;
                    var item = new ListViewItem(new[] { name, value }) { ToolTipText = value };
                    if (st != null && ((name == "Patient Name" && st.NewPatientName != null) ||
                                       (name == "Patient ID" && st.NewPatientId != null) ||
                                       (name == "Accession Number" && st.NewAccession != null) ||
                                       (name == "Birth Date" && st.NewBirthDate != null)))
                    {
                        var newValue = name switch
                        {
                            "Patient Name" => st.PatientName,
                            "Patient ID" => st.PatientId,
                            "Birth Date" => DicomUtil.FormatDate(st.BirthDate),
                            _ => st.Accession
                        };
                        item.SubItems[1].Text = $"{value}  ->  {newValue}";
                        item.ForeColor = Changed;
                        item.ToolTipText = "Will be sent with the new value";
                    }
                    _lvInfo.Items.Add(item);
                }
            }
        }
        _lvInfo.EndUpdate();

        // ---- All tags
        _lvAll.BeginUpdate();
        _lvAll.Items.Clear();
        if (ds != null)
        {
            var items = new List<ListViewItem>();
            AddDataset(items, ds, 0, Match);
            _lvAll.Items.AddRange(items.ToArray());
        }
        _lvAll.EndUpdate();
    }

    private static void AddDataset(List<ListViewItem> items, DicomDataset ds, int depth, Func<string[], bool> match)
    {
        var indent = new string(' ', depth * 3);
        foreach (var item in ds)
        {
            var tag = item.Tag;
            var name = tag.DictionaryEntry.Name;
            string value;
            if (item is DicomSequence seq)
            {
                value = $"<sequence: {seq.Items.Count} item(s)>";
            }
            else if (tag == DicomTag.PixelData || item.ValueRepresentation.IsString == false &&
                     item is DicomElement { Buffer.Size: > 256 })
            {
                value = item is DicomElement e ? $"<binary data, {e.Buffer.Size:N0} bytes>" : "<binary>";
            }
            else
            {
                try { value = ds.GetString(tag); }
                catch
                {
                    try { value = string.Join("\\", ds.GetValues<string>(tag)); }
                    catch { value = "<binary>"; }
                }
            }
            if (value.Length > 300) value = value[..300] + "...";

            var tagText = $"{indent}({tag.Group:X4},{tag.Element:X4})";
            if (match(new[] { tagText, name, value }))
                items.Add(new ListViewItem(new[] { tagText, name, item.ValueRepresentation.Code, value }) { ToolTipText = value });

            if (item is DicomSequence s && depth < 4)
                foreach (var child in s.Items)
                    AddDataset(items, child, depth + 1, match);
        }
    }

    #endregion

    #region Loading sources (folder / CD)

    private async Task OpenFolderAsync()
    {
        if (!_features.Upload || _busy) return;
        ShowWorkspace(_railUpload);
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select the folder containing DICOM images (subfolders are included)",
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var path = Path.GetFullPath(dlg.SelectedPath);
        // A folder inside the cache (e.g. left over from an earlier session) is treated as a CD cache.
        string? cacheDir = null;
        var cacheRoot = Path.GetFullPath(_settings.CacheRootPath).TrimEnd('\\') + "\\";
        if (path.StartsWith(cacheRoot, StringComparison.OrdinalIgnoreCase))
        {
            var rel = path[cacheRoot.Length..].Split('\\')[0];
            if (rel.Length > 0) cacheDir = Path.Combine(cacheRoot, rel);
        }

        await LoadSourceAsync(path, cacheDir);
    }

    private async Task<int> LoadSourceAsync(string path, string? cacheDir)
    {
        SetBusy(true, "Scanning for DICOM images...");
        _progress.Style = ProgressBarStyle.Marquee;
        _cts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<string>(m => _lblStatus.Text = m);
            var found = await Task.Run(() => DicomScanner.Scan(path, cacheDir, prog, _cts.Token));

            StudyItem? first = null;
            foreach (var st in found)
            {
                var existing = _studies.FirstOrDefault(s => s.StudyInstanceUid == st.StudyInstanceUid);
                if (existing == null)
                {
                    _studies.Add(st);
                    first ??= st;
                }
                else
                {
                    var added = existing.MergeFrom(st);
                    AppLog.Info($"Study {st.StudyInstanceUid} already loaded - {added} new images merged.");
                    first ??= existing;
                }
            }
            EnsureAutoAccessions();
            RefreshAll();
            if (first != null)
            {
                SelectStudy(first);
                _centerTabs.SelectedIndex = 0;
            }

            if (found.Count == 0)
                MessageBox.Show(this, $"No DICOM images were found in:\n{path}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _lblStatus.Text = $"Loaded {found.Count} studies ({found.Sum(s => s.ImageCount)} images) from {path}";
            return found.Count;
        }
        catch (OperationCanceledException)
        {
            AppLog.Warn("Scan cancelled.");
            _lblStatus.Text = "Scan cancelled.";
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Scan of '{path}' failed: {ex.Message}");
            MessageBox.Show(this, $"Could not read '{path}':\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 0;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ImportCdAsync()
    {
        if (!_features.Upload || _busy) return;
        ShowWorkspace(_railUpload);
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom && d.IsReady).ToList();
        string? source;

        if (drives.Count == 1)
        {
            var d = drives[0];
            var answer = MessageBox.Show(this,
                $"Import disc in drive {d.Name} (\"{d.VolumeLabel}\")?\n\nThe disc is copied to a temporary local cache first, " +
                "then you can review/update the patient tags and send it to PACS.\n\nChoose 'No' to pick a specific folder on the disc.",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            source = answer == DialogResult.Yes ? d.RootDirectory.FullName : BrowseForDiscFolder(d.RootDirectory.FullName);
        }
        else if (drives.Count > 1)
        {
            source = BrowseForDiscFolder(drives[0].RootDirectory.FullName);
        }
        else
        {
            if (MessageBox.Show(this,
                    "No CD/DVD with a disc was detected.\n\nDo you want to browse to the disc contents manually " +
                    "(e.g. a USB drive or a mounted ISO)? It will be copied to the local cache.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            source = BrowseForDiscFolder(null);
        }
        if (source == null) return;

        var cacheDir = Path.Combine(Path.GetFullPath(_settings.CacheRootPath), $"CD_{DateTime.Now:yyyyMMdd_HHmmss}");

        SetBusy(true, "Copying disc to local cache...");
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Maximum = 100;
        _progress.Value = 0;
        _cts = new CancellationTokenSource();
        bool copied = false;
        try
        {
            var prog = new Progress<(int Percent, string Message)>(p =>
            {
                _progress.Value = Math.Clamp(p.Percent, 0, 100);
                _lblProgress.Text = $"{Math.Clamp(p.Percent, 0, 100)} %";
                _lblStatus.Text = p.Message;
            });
            var result = await CacheService.CopyToCacheAsync(source, cacheDir, prog, _cts.Token);
            copied = true;
            if (result.Failed > 0)
                MessageBox.Show(this,
                    $"{result.Failed} file(s) could not be read from the disc (see the activity log). " +
                    "The disc may be damaged; the readable images will still be loaded.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            AppLog.Warn("CD import cancelled.");
            _lblStatus.Text = "CD import cancelled.";
        }
        catch (Exception ex)
        {
            AppLog.Error($"CD import failed: {ex.Message}");
            MessageBox.Show(this, $"CD import failed:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }

        if (!copied)
        {
            CacheService.DeleteCache(cacheDir);
            return;
        }

        var studies = await LoadSourceAsync(cacheDir, cacheDir);
        if (studies == 0 || !_studies.Any(s => s.CacheDir == cacheDir))
            CacheService.DeleteCache(cacheDir);
        else
            AppLog.Info($"CD '{source}' cached in '{cacheDir}'. The disc can now be removed.");
    }

    private string? BrowseForDiscFolder(string? initial)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select the CD/DVD drive or the folder on the disc containing the DICOM images",
            UseDescriptionForTitle = true
        };
        if (initial != null) dlg.InitialDirectory = initial;
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedPath : null;
    }

    private void RemoveStudies(List<StudyItem> list)
    {
        if (list.Count == 0 || _busy) return;
        var unsent = list.Count(s => !s.IsSent);
        if (unsent > 0 && MessageBox.Show(this,
                $"Remove {list.Count} study(ies) from the list? {unsent} of them have not been sent.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (_viewStudy != null && list.Contains(_viewStudy))
        {
            _viewStudy = null;
            _viewer.Clear();
        }
        foreach (var st in list) _studies.Remove(st);
        _editTargets.RemoveAll(list.Contains);
        CleanupUnusedCaches(list.Select(s => s.CacheDir));
        RefreshAll();
    }

    /// <summary>Deletes cache folders that are no longer referenced by any loaded study.</summary>
    private void CleanupUnusedCaches(IEnumerable<string?> candidates)
    {
        foreach (var dir in candidates.Where(d => d != null).Distinct())
            if (!_studies.Any(s => s.CacheDir == dir))
                CacheService.DeleteCache(dir!);
    }

    #endregion

    #region Tag editing

    /// <summary>Studies the editor applies to: the selected card(s), or every ticked (not yet sent) study.</summary>
    private List<StudyItem> EditTargets() => _rbTargetTicked.Checked
        ? _studies.Where(s => s.Checked && !s.IsSent).ToList()
        : _editTargets.Where(_studies.Contains).ToList();

    /// <summary>Gives every unsent study without a generated accession a new number.</summary>
    private void EnsureAutoAccessions()
    {
        if (!_settings.AutoAccession) return;
        foreach (var st in _studies.Where(s => !s.AutoAccession && !s.IsSent))
            if (!AssignAccession(st, "assigned")) return;
    }

    /// <summary>
    /// Generates a new accession from the study's current (possibly edited) patient name.
    /// Old numbers are never re-used: they stay in the local history.
    /// </summary>
    private bool AssignAccession(StudyItem st, string reason)
    {
        try
        {
            var old = st.NewAccession;
            st.NewAccession = AccessionService.Generate(st.PatientName);
            st.AutoAccession = true;
            if (st.Status == "Ready") st.Status = "Modified";
            AppLog.Info($"Accession {st.NewAccession} {reason} for study {st.StudyInstanceUid} " +
                        $"[{st.PatientName} / {st.PatientId}] (original '{st.OrigAccession}'" + (old != null ? $", previous '{old}'" : "") + ").");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Could not generate accession number: {ex.Message}");
            MessageBox.Show(this, $"Could not generate accession number:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    /// <summary>True when the generated accession no longer starts with "I" + the patient name's first character.</summary>
    private static bool NeedsNewAccession(StudyItem st) =>
        st.NewAccession == null || !st.NewAccession.StartsWith(AccessionService.Stem(st.PatientName), StringComparison.Ordinal);

    private void LoadEditor()
    {
        bool auto = _settings.AutoAccession;
        _txtNewAcc.ReadOnly = auto;
        _txtNewAcc.TabStop = !auto;
        _lblAccAuto.Text = auto ? "(automatic)" : "";
        _rbTargetTicked.Text = $"All ticked ({_studies.Count(s => s.Checked && !s.IsSent)})";
        _rbTargetSelected.Text = "Selected";

        var sel = EditTargets();
        _grpEdit.Enabled = !_busy && sel.Count > 0;
        if (sel.Count == 0)
        {
            _lblOrigId.Text = _lblOrigName.Text = _lblOrigAcc.Text = _lblOrigDob.Text = "";
            _txtNewId.Text = _txtNewName.Text = _txtNewAcc.Text = _txtNewDob.Text = "";
            _loadedId = _loadedName = _loadedAcc = _loadedDob = "";
            _lblEditTarget.Text = _rbTargetTicked.Checked
                ? "Tick the studies to update on the left."
                : "Select a study on the left (Ctrl+click to select several).";
            return;
        }

        var st = sel[0];
        _lblOrigId.Text = st.OrigPatientId;
        _lblOrigName.Text = st.OrigPatientName;
        _lblOrigAcc.Text = st.OrigAccession;
        _lblOrigDob.Text = DicomUtil.FormatDate(st.PatientBirthDate);
        _txtNewId.Text = _loadedId = st.PatientId;
        _txtNewName.Text = _loadedName = st.PatientName;
        _txtNewAcc.Text = _loadedAcc = st.Accession;
        _txtNewDob.Text = _loadedDob = DicomUtil.FormatDate(st.BirthDate);

        int patients = sel.Select(s => s.OrigPatientId).Distinct().Count();
        if (sel.Count > 1)
        {
            // Show the shared value, or leave the box empty when the studies differ.
            if (sel.Select(s => s.PatientId).Distinct().Count() > 1) _txtNewId.Text = _loadedId = "";
            if (sel.Select(s => s.PatientName).Distinct().Count() > 1) _txtNewName.Text = _loadedName = "";
            if (sel.Select(s => s.Accession).Distinct().Count() > 1) _txtNewAcc.Text = _loadedAcc = "";
            if (sel.Select(s => s.BirthDate).Distinct().Count() > 1) _txtNewDob.Text = _loadedDob = "";
            _lblOrigId.Text = sel.Select(s => s.OrigPatientId).Distinct().Count() > 1 ? "(various)" : st.OrigPatientId;
            _lblOrigName.Text = sel.Select(s => s.OrigPatientName).Distinct().Count() > 1 ? "(various)" : st.OrigPatientName;
            _lblOrigAcc.Text = sel.Select(s => s.OrigAccession).Distinct().Count() > 1 ? "(various)" : st.OrigAccession;
            _lblOrigDob.Text = sel.Select(s => s.PatientBirthDate).Distinct().Count() > 1 ? "(various)" : DicomUtil.FormatDate(st.PatientBirthDate);
        }

        _lblEditTarget.Text = sel.Count == 1
            ? $"Applies to this study ({st.ImageCount} images). Source files are not modified; values are applied when sending."
            : $"Applies to {sel.Count} studies of {patients} patient(s) - only the fields you change." +
              (_settings.AutoAccession ? " Each study keeps its own accession number." : "");
    }

    private static string? ValidateValue(string label, string value, int max)
    {
        if (value.Contains('\\')) return $"{label} must not contain a backslash (\\).";
        if (value.Length > max) return $"{label} must be at most {max} characters.";
        return null;
    }

    private void ApplyEditorChanges()
    {
        var sel = EditTargets();
        if (sel.Count == 0) return;

        string id = _txtNewId.Text.Trim(), name = _txtNewName.Text.Trim(), acc = _txtNewAcc.Text.Trim(), dobText = _txtNewDob.Text.Trim();
        bool chId = id != _loadedId, chName = name != _loadedName, chAcc = acc != _loadedAcc && !_settings.AutoAccession, chDob = dobText != _loadedDob;
        var dob = chDob ? DicomUtil.ParseBirthDate(dobText) : null;
        if (!chId && !chName && !chAcc && !chDob)
        {
            _lblStatus.Text = "No changes to apply.";
            return;
        }

        var error = (chId && id.Length == 0 ? "Patient ID cannot be empty." : null)
                    ?? ValidateValue("Patient ID", id, 64)
                    ?? ValidateValue("Accession number", acc, 16)
                    ?? (chDob && dob == null ? $"Birth date '{dobText}' is not a valid date. Use YYYY-MM-DD (e.g. 1970-01-31)." : null)
                    ?? (name.Contains('\\') ? "Patient name must not contain a backslash (\\)." : null)
                    ?? (name.Split('^').Any(p => p.Length > 64) ? "Each patient name component must be at most 64 characters." : null);
        if (error != null)
        {
            MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        int distinctPatients = sel.Select(s => s.OrigPatientId).Distinct().Count();
        if (chId && distinctPatients > 1 && MessageBox.Show(this,
                $"Assign Patient ID '{id}'" + (chName ? $" and name '{name}'" : "") + (chDob ? $", birth date '{DicomUtil.FormatDate(dob!)}'" : "") +
                $" to {sel.Count} studies from {distinctPatients} different patients?\n\n" +
                string.Join("\n", sel.Select(s => $"- {s.OrigPatientName} ({s.OrigPatientId}), {DicomUtil.FormatDate(s.StudyDate)} {s.StudyDescription}").Take(15)) +
                (sel.Count > 15 ? $"\n- ... and {sel.Count - 15} more" : ""),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        if (chAcc && sel.Count > 1 && MessageBox.Show(this,
                $"Apply the same accession number '{acc}' to {sel.Count} studies?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        foreach (var st in sel)
        {
            var changes = new List<string>();
            if (chId)
            {
                st.NewPatientId = id == st.OrigPatientId ? null : id;
                changes.Add($"PatientID '{st.OrigPatientId}' -> '{st.PatientId}'");
            }
            if (chName)
            {
                st.NewPatientName = name == st.OrigPatientName ? null : name;
                changes.Add($"PatientName '{st.OrigPatientName}' -> '{st.PatientName}'");
            }
            if (chAcc)
            {
                st.NewAccession = acc == st.OrigAccession ? null : acc;
                changes.Add($"Accession '{st.OrigAccession}' -> '{st.Accession}'");
            }
            if (chDob)
            {
                st.NewBirthDate = dob == st.PatientBirthDate ? null : dob;
                changes.Add($"BirthDate '{st.PatientBirthDate}' -> '{st.BirthDate}'");
            }
            if (!st.IsSent) st.Status = st.IsModified ? "Modified" : "Ready";
            AppLog.Info($"Tag update staged for study {st.StudyInstanceUid}: {string.Join(", ", changes)}");

            // The generated accession starts with the patient name's first character: refresh it when that changes.
            if (_settings.AutoAccession && chName && !st.IsSent && NeedsNewAccession(st))
                AssignAccession(st, "re-generated (patient name changed)");
        }

        RefreshAll();
        _lblStatus.Text = $"Changes applied to {sel.Count} study(ies). They will be written when sending to PACS.";
    }

    private void ResetSelected()
    {
        foreach (var st in EditTargets().Where(s => s.IsModified))
        {
            bool patientChanged = st.NewPatientId != null || st.NewPatientName != null;
            st.NewPatientId = st.NewPatientName = st.NewBirthDate = null;
            if (!st.AutoAccession) st.NewAccession = null;
            else if (patientChanged && !st.IsSent && NeedsNewAccession(st)) AssignAccession(st, "re-generated (patient reset)");
            if (!st.IsSent) st.Status = st.IsModified ? "Modified" : "Ready";
            AppLog.Info($"Tag changes reset for study {st.StudyInstanceUid}.");
        }
        RefreshAll();
    }

    private void QueryPacs()
    {
        if (!_features.Query) return;
        ShowWorkspace(_railUpload);
        var pacs = _settings.Nodes.Count > 0 ? _settings.QueryNode : null;
        var mwl = _settings.WorklistNode;
        if (pacs == null && mwl == null)
        {
            MessageBox.Show(this, "No PACS is configured yet. An administrator can add it in Settings.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var targets = EditTargets();
        if (targets.Count == 0)
        {
            MessageBox.Show(this, "Select (or tick) the studies to update on the left first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new QueryForm(_settings, pacs, mwl, targets.FirstOrDefault(), allowAccession: !_settings.AutoAccession);
        if (form.ShowDialog(this) != DialogResult.OK || form.SelectedResult == null) return;

        var r = form.SelectedResult;
        _txtNewId.Text = r.PatientId;
        _txtNewName.Text = r.PatientName;
        if (r.BirthDate.Length > 0) _txtNewDob.Text = DicomUtil.FormatDate(r.BirthDate);
        if (form.UseAccession) _txtNewAcc.Text = r.Accession;
        AppLog.Info($"{(form.FromWorklist ? "Worklist" : "PACS")} match selected: {r.PatientName} / {r.PatientId} / DOB {DicomUtil.FormatDate(r.BirthDate)}" +
                    (form.UseAccession ? $" / Acc {r.Accession}" : ""));
        ApplyEditorChanges();
    }

    #endregion

    #region Sending

    private async Task SendCheckedAsync()
    {
        if (!_features.Upload || _busy) return;
        ShowWorkspace(_railUpload);
        var node = _settings.StoreNode;
        if (node == null)
        {
            MessageBox.Show(this, "No PACS is configured yet. An administrator can add it in Settings.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var list = _studies.Where(s => s.Checked).ToList();
        if (list.Count == 0)
        {
            MessageBox.Show(this, "Tick the studies you want to send (the box on each study card).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        int total = list.Sum(s => s.ImageCount);
        int modified = list.Count(s => s.IsModified);
        if (MessageBox.Show(this,
                $"Send {list.Count} study(ies) ({total} images) to\n{node}?\n\n" +
                $"{modified} study(ies) have updated Patient ID / Name / Birth Date / Accession.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        SetBusy(true, "Sending to PACS...");
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Maximum = Math.Max(1, total);
        _progress.Value = 0;
        _cts = new CancellationTokenSource();

        int done = 0, okStudies = 0, failedStudies = 0, studyIndex = 0, studyDone = 0;
        StudyItem? current = null;
        var lastStudyUpdate = DateTime.MinValue;
        var prog = new Progress<int>(n =>
        {
            done += n;
            studyDone += n;
            _progress.Value = Math.Min(_progress.Maximum, done);
            int pct = total == 0 ? 100 : (int)(done * 100L / total);
            _lblProgress.Text = $"Study {studyIndex}/{list.Count}  ·  {done}/{total} images  ·  {pct} %";
            _lblStatus.Text = $"Sending to {node.Name}...";
            // per-study progress on the cards / table (throttled)
            if (current != null && current.Status.StartsWith("Sending") && (DateTime.Now - lastStudyUpdate).TotalMilliseconds > 250)
            {
                lastStudyUpdate = DateTime.Now;
                current.Status = $"Sending {Math.Min(studyDone, current.ImageCount)}/{current.ImageCount}";
                UpdateStudyDisplay(current);
            }
        });

        var svc = new PacsService(_settings);
        AppLog.Info($"Sending {list.Count} studies ({total} images) to {node}.");
        try
        {
            foreach (var st in list)
            {
                studyIndex++;
                studyDone = 0;
                current = st;
                st.Status = "Sending...";
                UpdateStudyDisplay(st);
                AppLog.Info($"Sending study {st.StudyInstanceUid} [{st.PatientName} / {st.PatientId} / Acc {st.Accession}], {st.ImageCount} images" +
                            (st.IsModified ? $" (modified; original ID '{st.OrigPatientId}', name '{st.OrigPatientName}', acc '{st.OrigAccession}')" : ""));
                try
                {
                    var r = await svc.SendStudyAsync(node, st, prog, _cts.Token);
                    current = null; // late progress updates must not overwrite the final status
                    if (r.Failed == 0 && r.Error == null)
                    {
                        st.Status = $"Sent ({r.Sent} images)";
                        st.IsSent = true;
                        st.Checked = false;
                        okStudies++;
                        AppLog.Info($"Study {st.StudyInstanceUid} sent successfully ({r.Sent} images).");
                    }
                    else
                    {
                        st.Status = r.Error != null && r.Sent == 0
                            ? $"Failed: {r.Error}"
                            : $"Partial: {r.Sent} sent, {r.Failed} failed";
                        failedStudies++;
                        AppLog.Error($"Study {st.StudyInstanceUid}: {st.Status}");
                    }
                }
                catch (OperationCanceledException)
                {
                    st.Status = "Cancelled";
                    UpdateStudyDisplay(st);
                    AppLog.Warn("Sending cancelled by user.");
                    break;
                }
                catch (Exception ex)
                {
                    st.Status = $"Failed: {ex.Message}";
                    failedStudies++;
                    AppLog.Error($"Study {st.StudyInstanceUid} failed: {ex.Message}");
                }
                UpdateStudyDisplay(st);
            }
        }
        finally
        {
            SetBusy(false, $"Done: {okStudies} sent, {failedStudies} failed.");
        }

        // Remove the temporary CD cache once everything from that disc has been sent.
        if (_settings.DeleteCacheAfterUpload)
        {
            foreach (var group in _studies.Where(s => s.CacheDir != null).GroupBy(s => s.CacheDir!).ToList())
            {
                if (!group.All(s => s.IsSent)) continue;
                if (_viewStudy != null && group.Contains(_viewStudy))
                {
                    _viewStudy = null;
                    _viewer.Clear();
                }
                if (CacheService.DeleteCache(group.Key))
                    foreach (var s in group)
                    {
                        s.CacheDir = null;
                        s.SourcePath = "(CD cache cleared)";
                    }
            }
        }
        RefreshAll();

        MessageBox.Show(this,
            $"Finished sending to {node.Name}.\n\nStudies sent: {okStudies}\nStudies failed: {failedStudies}" +
            (failedStudies > 0 ? "\n\nSee the activity log for details. Failed studies stay ticked so you can retry." : ""),
            Text, MessageBoxButtons.OK, failedStudies > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    #endregion

    #region Settings / closing

    private void OpenSettings()
    {
        if (_busy) return;
        // The configuration is shared by all users: start from the latest saved version, not from memory.
        if (File.Exists(AppSettings.SettingsPath)) _settings = AppSettings.Load();
        var inUse = _studies.Where(s => s.CacheDir != null).Select(s => Path.GetFullPath(s.CacheDir!));
        using var form = new SettingsForm(_settings.Clone(), inUse);
        if (form.ShowDialog(this) != DialogResult.OK || !AdminSession.IsAdmin)
        {
            UpdateTargetLabel();
            return;
        }

        _settings = form.Result;
        try
        {
            _settings.Save();
            AppLog.Info($"Shared settings saved by the administrator ({AppSettings.SettingsPath}). Local AE '{_settings.LocalAETitle}', store to {_settings.StoreNode}, " +
                        $"query {_settings.QueryNode}, worklist {_settings.WorklistNode?.ToString() ?? "(not used)"}.");
        }
        catch (Exception ex)
        {
            AppLog.Error($"Could not save settings: {ex.Message}");
            MessageBox.Show(this,
                $"The settings could not be saved to the shared configuration folder:\n{AppSettings.ConfigDir}\n\n{ex.Message}\n\n" +
                "Reinstall Dicom Flow with the setup, or give the Users group 'Modify' permission on that folder. " +
                "The changes apply to this session only.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        ApplyListener();
        EnsureAutoAccessions();
        ResetWorkspaces();
        RefreshAll();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        bool workspaceBusy = _transferForm?.IsBusy == true || _burnForm?.IsBusy == true || _downloadForm?.IsBusy == true;
        if ((_busy || workspaceBusy) && MessageBox.Show(this, "An operation is in progress. Cancel it and exit?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        _cts?.Cancel();
        _transferForm?.CancelWork();
        _burnForm?.CancelWork();
        _downloadForm?.CancelWork();

        var caches = _studies.Where(s => s.CacheDir != null).Select(s => s.CacheDir!).Distinct().ToList();
        if (caches.Count > 0)
        {
            var unsent = _studies.Count(s => s.CacheDir != null && !s.IsSent);
            var answer = MessageBox.Show(this,
                $"{caches.Count} CD import(s) are still in the temporary cache" +
                (unsent > 0 ? $" ({unsent} study(ies) not sent yet)" : "") +
                ".\n\nDelete the cached files now?\n(Choose 'No' to keep them and load them later with 'Open folder'.)",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (answer == DialogResult.Yes)
            {
                _viewer.Clear();
                foreach (var c in caches) CacheService.DeleteCache(c);
            }
        }

        AdminSession.SignOut("signed out (Dicom Flow closed)");
        DicomListener.Stop();
        AppLog.Info("Dicom Flow closed.");
        base.OnFormClosing(e);
    }

    #endregion
}
