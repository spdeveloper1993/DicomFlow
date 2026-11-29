using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DicomFlow.Controls;

/// <summary>Colour role of an icon glyph; resolved against the current theme.</summary>
public enum Tone { Text, Accent, Good, Bad, Gray, OnAccent, Rail }

/// <summary>
/// Dicom Flow 2 design system ("Flow"): navy navigation rail, teal accent, flat surfaces, in a light and a dark
/// variant. Provides theme-aware colours, icon glyphs from the Windows icon font (re-tinted when the theme
/// changes), panel headers, search boxes, primary buttons and <see cref="Apply"/>, which restyles a whole
/// control tree (every dialog uses it).
/// </summary>
public static class UiKit
{
    /// <summary>The current colour theme.</summary>
    public static FlowTheme Theme { get; private set; } = FlowTheme.FlowLight;

    public static bool Dark => Theme.IsDark;

    private static Icon? _appIcon;

    /// <summary>Dicom Flow window icon (embedded resource).</summary>
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon != null) return _appIcon;
            try
            {
                using var s = typeof(UiKit).Assembly.GetManifestResourceStream("DicomFlow.ico");
                if (s != null) _appIcon = new Icon(s);
            }
            catch
            {
                // no icon - Windows default
            }
            return _appIcon;
        }
    }

    public static void SetTheme(FlowTheme theme) => Theme = theme;

    public static void SetDark(bool dark) => Theme = dark ? FlowTheme.FlowDark : FlowTheme.FlowLight;

    // ---- Palette of the current theme
    public static Color Chrome => Theme.Chrome;
    public static Color ChromeDark => Theme.ChromeDark;
    public static Color HeaderText => Theme.HeaderText;
    public static Color Accent => Theme.Accent;
    public static Color AccentSoft => Theme.AccentSoft;
    public static Color OnAccent => Theme.OnAccent;
    public static Color Good => Theme.Good;
    public static Color Bad => Theme.Bad;
    public static Color Changed => Theme.Changed;
    public static Color Info => Theme.Info;
    public static Color Window => Theme.Window;
    public static Color WindowText => Theme.WindowText;
    public static Color SubtleText => Theme.SubtleText;
    public static Color Surface => Theme.Surface;
    public static Color InputBack => Theme.InputBack;
    public static Color ButtonBack => Theme.ButtonBack;
    public static Color ButtonHover => Theme.ButtonHover;
    public static Color Border => Theme.Border;
    public static Color Selection => Theme.Selection;

    // Navigation rail (always dark)
    public static Color Rail => Theme.Rail;
    public static Color RailHover => Theme.RailHover;
    public static Color RailText => Theme.RailText;
    public static Color RailAccent => Theme.RailAccent;

    // Status backgrounds for grid cells / banners
    public static Color ModifiedBack => Theme.ModifiedBack;
    public static Color SentBack => Theme.SentBack;
    public static Color FailedBack => Theme.FailedBack;
    public static Color ToneColor(Tone tone) => tone switch
    {
        Tone.Accent => Accent,
        Tone.Good => Good,
        Tone.Bad => Bad,
        Tone.Gray => SubtleText,
        Tone.OnAccent => OnAccent,
        Tone.Rail => RailText,
        _ => HeaderText
    };

    // Segoe MDL2 Assets code points
    public const int IcoFolder = 0xE838, IcoDisc = 0xE958, IcoSettings = 0xE713, IcoSearch = 0xE721, IcoSend = 0xE724,
        IcoDelete = 0xE74D, IcoClose = 0xE8BB, IcoPlay = 0xE768, IcoPause = 0xE769, IcoPrev = 0xE76B, IcoNext = 0xE76C,
        IcoZoomIn = 0xE8A3, IcoZoomOut = 0xE71F, IcoPan = 0xE7C2, IcoFit = 0xE9A6, IcoActual = 0xE740, IcoContrast = 0xE793,
        IcoReset = 0xE72C, IcoInvert = 0xE706, IcoInfo = 0xE946, IcoServer = 0xE968, IcoCheck = 0xE73E, IcoList = 0xE762,
        IcoStop = 0xE71A, IcoTag = 0xE8EC, IcoImage = 0xEB9F, IcoTheme = 0xE793, IcoLock = 0xE72E, IcoUnlock = 0xE785,
        IcoUpload = 0xE898, IcoTransfer = 0xE8AB, IcoHelp = 0xE897, IcoPerson = 0xE77B, IcoAdmin = 0xE7EF,
        IcoChevronUp = 0xE70E, IcoChevronDown = 0xE70D, IcoHistory = 0xE81C, IcoTable = 0xE80A, IcoSun = 0xE706, IcoMoon = 0xE708, IcoPalette = 0xE790, IcoDownload = 0xE896;

    private static readonly Dictionary<(int, int, int), Bitmap> Cache = new();

    public static Bitmap Glyph(int code, Color? color = null, int size = 20)
    {
        var c = color ?? HeaderText;
        var key = (code, c.ToArgb(), size);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe MDL2 Assets", size * 0.72f, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(c))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(char.ConvertFromUtf32(code), font, brush, new RectangleF(0, 1, size, size), fmt);
        }
        Cache[key] = bmp;
        return bmp;
    }

    public static Bitmap Glyph(int code, Tone tone, int size = 20) => Glyph(code, ToneColor(tone), size);

    /// <summary>Remembers which glyph an item shows so <see cref="Apply"/> can re-tint it for the theme.</summary>
    private record GlyphInfo(int Code, Tone Tone, int Size);

    private static readonly ConditionalWeakTable<object, GlyphInfo> Glyphs = new();

    public static void SetGlyph(ToolStripItem item, int code, Tone tone, int size = 20)
    {
        Glyphs.AddOrUpdate(item, new GlyphInfo(code, tone, size));
        item.Image = Glyph(code, tone, size);
    }

    public static void SetGlyph(ButtonBase button, int code, Tone tone, int size = 16)
    {
        Glyphs.AddOrUpdate(button, new GlyphInfo(code, tone, size));
        button.Image = Glyph(code, IsPrimary(button) ? Tone.OnAccent : tone, size);
    }

    private static readonly ConditionalWeakTable<ButtonBase, object> PrimaryButtons = new();

    /// <summary>Marks a button as the main action of its view (accent fill).</summary>
    public static void MakePrimary(ButtonBase button)
    {
        PrimaryButtons.AddOrUpdate(button, new object());
        button.Font = new Font(button.Font, FontStyle.Bold);
        button.EnabledChanged += (_, _) => StyleButton(button);
        StyleButton(button);
    }

    private static bool IsPrimary(ButtonBase b) => PrimaryButtons.TryGetValue(b, out _);

    /// <summary>Docked section caption ("Studies", "DICOM tags").</summary>
    public static Panel Header(string text)
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Chrome, Padding = new Padding(10, 0, 0, 0), Tag = HeaderTag };
        panel.Controls.Add(new Label
        {
            Text = text.ToUpperInvariant(), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SubtleText,
            Font = new Font("Segoe UI Semibold", 8.25F, FontStyle.Regular)
        });
        return panel;
    }

    private const string HeaderTag = "ui-header";

    /// <summary>Search box with a clear button, raising <paramref name="onChange"/> as the user types.</summary>
    public static Panel SearchBox(out TextBox box, Action onChange)
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 4, 8, 6) };
        var tb = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Search..." };
        var clear = new Button { Dock = DockStyle.Right, Width = 26, FlatStyle = FlatStyle.Flat, TabStop = false };
        clear.FlatAppearance.BorderSize = 0;
        SetGlyph(clear, IcoClose, Tone.Gray, 14);
        clear.Click += (_, _) => tb.Clear();
        tb.TextChanged += (_, _) => onChange();
        panel.Controls.Add(tb);
        panel.Controls.Add(clear);
        box = tb;
        return panel;
    }

    /// <summary>Rounded rectangle path (cards, pills).</summary>
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    #region Theme application

    private enum Role { Text, Gray, Header, Accent, Window, Chrome, Black, Inherit }

    private static readonly ConditionalWeakTable<Control, StrongBox<Role>> ForeRoles = new();
    private static readonly ConditionalWeakTable<Control, StrongBox<Role>> BackRoles = new();
    private static readonly ConditionalWeakTable<ListView, object> HookedListViews = new();

    private static bool Same(Color a, Color b) => a.ToArgb() == b.ToArgb();
    private static bool Any(Color c, params Color[] options) => options.Any(o => Same(c, o));

    private static Role DetectFore(Color c)
    {
        if (Any(c, Color.DimGray, SystemColors.GrayText, Color.FromArgb(90, 90, 90), Color.FromArgb(70, 70, 70)) || Any(c, FlowTheme.All.Select(x => x.SubtleText).ToArray()))
            return Role.Gray;
        if (Any(c, FlowTheme.All.Select(x => x.HeaderText).Where(h => h != Color.White).ToArray())) return Role.Header;
        if (Any(c, Color.FromArgb(0, 90, 170), Color.FromArgb(40, 70, 130)) || Any(c, FlowTheme.All.Select(x => x.Accent).ToArray())) return Role.Accent;
        return Role.Text;
    }

    private static Role DetectBack(Control c)
    {
        var b = c.BackColor;
        if (Same(b, Color.Black)) return Role.Black;
        if (Any(b, SystemColors.Window, Color.White) || Any(b, FlowTheme.All.Select(x => x.Window).ToArray())) return Role.Window;
        if (Any(b, FlowTheme.All.Select(x => x.Chrome).ToArray())) return Role.Chrome;
        return Role.Inherit;
    }

    private static readonly System.Reflection.MethodInfo? ShouldSerializeBack = typeof(Control).GetMethod(
        "ShouldSerializeBackColor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>True when BackColor was set on the control itself (not inherited from the parent).</summary>
    private static bool IsExplicitBack(Control c) =>
        ShouldSerializeBack != null && (bool)ShouldSerializeBack.Invoke(c, null)!;

    private static Color ForeFor(Role r) => r switch
    {
        Role.Gray => SubtleText,
        Role.Header => HeaderText,
        Role.Accent => Accent,
        _ => WindowText
    };

    /// <summary>Applies the current theme to a form / control tree. Safe to call repeatedly.</summary>
    public static void Apply(Control root)
    {
        if (root is Form form)
        {
            if (AppIcon != null) form.Icon = AppIcon;
            form.BackColor = Chrome;
            form.ForeColor = WindowText;
            if (form.IsHandleCreated) SetDarkTitleBar(form.Handle, Dark);
            else form.HandleCreated += (_, _) => SetDarkTitleBar(form.Handle, Dark);
        }
        ApplyChildren(root);
    }

    private static void ApplyChildren(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            ApplyOne(c);
            if (c is not ImageViewer) ApplyChildren(c);
        }
    }

    private static void StyleButton(ButtonBase b)
    {
        if (b is not Button btn) return;
        btn.FlatStyle = FlatStyle.Flat;
        btn.UseVisualStyleBackColor = false;
        if (IsPrimary(b) && b.Enabled)
        {
            btn.BackColor = Accent;
            btn.ForeColor = OnAccent;
            btn.FlatAppearance.BorderColor = Accent;
            btn.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
            btn.FlatAppearance.MouseDownBackColor = Theme.Selection;
        }
        else
        {
            btn.BackColor = ButtonBack;
            btn.ForeColor = WindowText;
            btn.FlatAppearance.BorderColor = Border;
            btn.FlatAppearance.MouseOverBackColor = ButtonHover;
            btn.FlatAppearance.MouseDownBackColor = AccentSoft;
        }
        btn.FlatAppearance.BorderSize = 1;
        if (btn.Height < 28 && btn.AutoSize) btn.Padding = new Padding(6, 2, 6, 2);
    }

    private static void ApplyOne(Control c)
    {
        // Remember the original colour roles the first time a control is themed.
        var fore = ForeRoles.GetValue(c, x => new StrongBox<Role>(DetectFore(x.ForeColor))).Value;
        var back = BackRoles.GetValue(c, x => new StrongBox<Role>(IsExplicitBack(x) ? DetectBack(x) : Role.Inherit)).Value;

        if (Glyphs.TryGetValue(c, out var gi) && c is ButtonBase bb)
            bb.Image = Glyph(gi.Code, IsPrimary(bb) ? Tone.OnAccent : gi.Tone, gi.Size);

        switch (c)
        {
            case ImageViewer:
                return;

            case IThemedControl themed:
                themed.ApplyTheme();
                return;

            case ToolStrip ts:
                ApplyToolStrip(ts, back);
                return;

            case TextBox tb:
                tb.BackColor = tb.Multiline || !tb.ReadOnly ? (tb.Multiline ? Window : InputBack) : Surface;
                tb.ForeColor = WindowText;
                if (!tb.Multiline) tb.BorderStyle = BorderStyle.FixedSingle;
                SetControlTheme(tb);
                return;

            case ComboBox cb:
                cb.BackColor = InputBack;
                cb.ForeColor = WindowText;
                cb.FlatStyle = FlatStyle.Flat;
                return;

            case NumericUpDown nud:
                nud.BackColor = InputBack;
                nud.ForeColor = WindowText;
                nud.BorderStyle = BorderStyle.FixedSingle;
                return;

            case DateTimePicker dtp:
                dtp.CalendarMonthBackground = InputBack;
                dtp.CalendarForeColor = WindowText;
                return;

            case TreeView tv:
                tv.BackColor = Window;
                tv.ForeColor = WindowText;
                tv.LineColor = SubtleText;
                SetControlTheme(tv);
                return;

            case ListView lv:
                lv.BackColor = Window;
                lv.ForeColor = WindowText;
                HookListView(lv);
                SetControlTheme(lv);
                lv.Invalidate();
                return;

            case DataGridView g:
                ApplyGrid(g);
                return;

            case TrackBar tr:
                tr.BackColor = back == Role.Black ? Color.Black : tr.Parent?.BackColor ?? Chrome;
                return;

            case Button b:
                if (b.FlatStyle == FlatStyle.Flat && b.FlatAppearance.BorderSize == 0 && !IsPrimary(b))
                {
                    b.BackColor = b.Parent?.BackColor ?? Window; // icon-only button (search clear)
                    b.FlatAppearance.MouseOverBackColor = ButtonHover;
                }
                else StyleButton(b);
                return;

            case CheckBox or RadioButton:
                c.ForeColor = WindowText;
                return;

            case GroupBox gb:
                gb.ForeColor = HeaderText;
                if (back == Role.Window) gb.BackColor = Window;
                return;

            case SplitContainer sc:
                sc.BackColor = ChromeDark;
                sc.Panel1.BackColor = Chrome;
                sc.Panel2.BackColor = Chrome;
                return;

            case SwitchPanel sp:
                sp.BackColor = Chrome; // its tool strip and pages are themed by the recursion
                return;

            case LinkLabel ll:
                ll.LinkColor = ll.VisitedLinkColor = Accent;
                ll.ActiveLinkColor = Theme.AccentHover;
                ll.LinkBehavior = LinkBehavior.HoverUnderline;
                return;

            case Label l:
                l.ForeColor = ForeFor(fore);
                if (back == Role.Chrome) l.BackColor = Chrome;
                else if (back == Role.Window) l.BackColor = Window;
                return;

            case Panel p:
                if (Equals(p.Tag, HeaderTag)) { p.BackColor = Chrome; p.Invalidate(); }
                else if (back == Role.Window) p.BackColor = Window;
                else if (back == Role.Chrome) p.BackColor = Chrome;
                return;
        }
    }

    private static void ApplyGrid(DataGridView g)
    {
        g.EnableHeadersVisualStyles = false;
        g.BackgroundColor = Window;
        g.BorderStyle = BorderStyle.None;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.GridColor = ChromeDark;
        g.RowTemplate.Height = Math.Max(g.RowTemplate.Height, 26);
        g.DefaultCellStyle.BackColor = Window;
        g.DefaultCellStyle.ForeColor = WindowText;
        g.DefaultCellStyle.SelectionBackColor = AccentSoft;
        g.DefaultCellStyle.SelectionForeColor = WindowText;
        foreach (var style in new[] { g.ColumnHeadersDefaultCellStyle, g.RowHeadersDefaultCellStyle })
        {
            style.BackColor = Surface;
            style.ForeColor = SubtleText;
            style.SelectionBackColor = Surface;
            style.SelectionForeColor = SubtleText;
            style.Font = new Font("Segoe UI Semibold", 8.5F);
        }
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        g.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = 30;
        foreach (Control child in g.Controls) SetControlTheme(child); // scroll bars
        g.Invalidate();
    }

    private static void HookListView(ListView lv)
    {
        if (HookedListViews.TryGetValue(lv, out _)) return;
        HookedListViews.Add(lv, new object());
        lv.OwnerDraw = true;
        lv.DrawItem += (_, e) => e.DrawDefault = true;
        lv.DrawSubItem += (_, e) => e.DrawDefault = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            using var back = new SolidBrush(Surface);
            using var pen = new Pen(ChromeDark);
            e.Graphics.FillRectangle(back, e.Bounds);
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            using var font = new Font("Segoe UI Semibold", 8.5F);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, font, Rectangle.Inflate(e.Bounds, -6, 0), SubtleText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
    }

    private static readonly ConditionalWeakTable<ComboBox, object> HookedCombos = new();

    /// <summary>Owner-draws a drop-down list so its text area follows the theme (tool strip combos ignore BackColor).</summary>
    private static void HookComboBox(ComboBox cb)
    {
        if (HookedCombos.TryGetValue(cb, out _)) return;
        HookedCombos.Add(cb, new object());
        cb.DrawMode = DrawMode.OwnerDrawFixed;
        cb.DrawItem += (_, e) =>
        {
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            var back = selected ? Selection : InputBack;
            var fore = selected ? Color.White : WindowText;
            using (var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, cb.GetItemText(cb.Items[e.Index]), e.Font ?? cb.Font,
                    Rectangle.Inflate(e.Bounds, -2, 0), fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
    }

    private static void ApplyToolStrip(ToolStrip ts, Role back)
    {
        bool plainWindow = back == Role.Window || Same(ts.BackColor, SystemColors.Window) || FlowTheme.All.Any(x => Same(ts.BackColor, x.Window)) || Same(ts.BackColor, Color.White);
        bool viewer = Equals(ts.Tag, ViewerStripTag);
        ts.RenderMode = ToolStripRenderMode.Professional;
        ts.Renderer = new FlowRenderer(viewer);
        ts.BackColor = viewer ? ViewerChrome : plainWindow ? Window : Chrome;
        ts.ForeColor = viewer ? Color.FromArgb(214, 222, 230) : WindowText;
        foreach (ToolStripItem item in ts.Items) ApplyItem(item, viewer);
    }

    /// <summary>Tag for tool strips that sit on the (always dark) image viewer.</summary>
    public const string ViewerStripTag = "ui-viewer-strip";

    public static Color ViewerChrome => Color.FromArgb(24, 28, 33);

    private static void ApplyItem(ToolStripItem item, bool viewer)
    {
        item.ForeColor = viewer ? Color.FromArgb(214, 222, 230) : WindowText;
        if (Glyphs.TryGetValue(item, out var gi))
            item.Image = viewer && gi.Tone == Tone.Text ? Glyph(gi.Code, Color.FromArgb(214, 222, 230), gi.Size) : Glyph(gi.Code, gi.Tone, gi.Size);
        switch (item)
        {
            case ToolStripComboBox tcb:
                tcb.FlatStyle = FlatStyle.Flat;
                tcb.BackColor = viewer ? Color.FromArgb(38, 44, 52) : InputBack;
                tcb.ForeColor = viewer ? Color.FromArgb(227, 232, 238) : WindowText;
                HookComboBox(tcb.ComboBox);
                tcb.ComboBox.Invalidate();
                break;
            case ToolStripControlHost host:
                host.Control.BackColor = viewer ? ViewerChrome : Chrome;
                break;
            case ToolStripDropDownItem dd:
                dd.DropDown.BackColor = Surface;
                foreach (ToolStripItem child in dd.DropDownItems) ApplyItem(child, false);
                break;
        }
    }

    #endregion

    #region Native dark-mode helpers (title bar, scroll bars)

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? appName, string? idList);

    public static void SetDarkTitleBar(IntPtr handle, bool dark)
    {
        try
        {
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref value, sizeof(int));
            // Windows 11: title bar colour follows the Flow chrome
            int caption = ColorTranslator.ToWin32(Rail);
            DwmSetWindowAttribute(handle, 35 /*DWMWA_CAPTION_COLOR*/, ref caption, sizeof(int));
            int text = ColorTranslator.ToWin32(Color.FromArgb(230, 235, 241));
            DwmSetWindowAttribute(handle, 36 /*DWMWA_TEXT_COLOR*/, ref text, sizeof(int));
        }
        catch
        {
            // older Windows: ignore
        }
    }

    /// <summary>Gives a control's native scroll bars the light or dark Windows style.</summary>
    public static void ThemeNative(Control c) => SetControlTheme(c);

    private static void SetControlTheme(Control c)
    {
        void Set() => SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
        try
        {
            if (c.IsHandleCreated) Set();
            else c.HandleCreated += (_, _) => Set();
        }
        catch
        {
            // ignore
        }
    }

    #endregion

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Scrolls a control back to its left edge.</summary>
    public static void ScrollToLeft(Control c)
    {
        if (c.IsHandleCreated) SendMessage(c.Handle, 0x0114 /*WM_HSCROLL*/, (IntPtr)6 /*SB_LEFT*/, IntPtr.Zero);
    }
}

/// <summary>A control that paints itself from the <see cref="UiKit"/> palette.</summary>
public interface IThemedControl
{
    void ApplyTheme();
}

/// <summary>Flat tool strip renderer in the Flow palette (light, dark, or the dark viewer bar).</summary>
public class FlowRenderer : ToolStripProfessionalRenderer
{
    private readonly bool _viewer;

    public FlowRenderer(bool viewer = false) : base(new FlowColors(viewer))
    {
        _viewer = viewer;
        RoundedEdges = false;
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = _viewer ? Color.FromArgb(214, 222, 230) : UiKit.WindowText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Enabled) e.TextColor = UiKit.SubtleText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        // no 3D border
    }

    private class FlowColors : ProfessionalColorTable
    {
        private readonly bool _viewer;
        public FlowColors(bool viewer) { _viewer = viewer; UseSystemColors = false; }

        private Color Bar => _viewer ? UiKit.ViewerChrome : UiKit.Chrome;
        private Color Menu => UiKit.Surface;
        private Color Hover => _viewer ? Color.FromArgb(48, 55, 64) : UiKit.ButtonHover;
        private Color Press => _viewer ? Color.FromArgb(19, 111, 106) : UiKit.AccentSoft;
        private Color Line => _viewer ? Color.FromArgb(48, 55, 64) : UiKit.ChromeDark;

        public override Color ToolStripGradientBegin => Bar;
        public override Color ToolStripGradientMiddle => Bar;
        public override Color ToolStripGradientEnd => Bar;
        public override Color ToolStripBorder => Bar;
        public override Color ToolStripContentPanelGradientBegin => Bar;
        public override Color ToolStripContentPanelGradientEnd => Bar;
        public override Color ToolStripPanelGradientBegin => Bar;
        public override Color ToolStripPanelGradientEnd => Bar;
        public override Color MenuStripGradientBegin => Bar;
        public override Color MenuStripGradientEnd => Bar;
        public override Color StatusStripGradientBegin => Bar;
        public override Color StatusStripGradientEnd => Bar;
        public override Color ToolStripDropDownBackground => Menu;
        public override Color ImageMarginGradientBegin => Menu;
        public override Color ImageMarginGradientMiddle => Menu;
        public override Color ImageMarginGradientEnd => Menu;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Menu;
        public override Color MenuItemPressedGradientMiddle => Menu;
        public override Color MenuItemPressedGradientEnd => Menu;
        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedHighlightBorder => Hover;
        public override Color ButtonSelectedGradientBegin => Hover;
        public override Color ButtonSelectedGradientMiddle => Hover;
        public override Color ButtonSelectedGradientEnd => Hover;
        public override Color ButtonSelectedBorder => Hover;
        public override Color ButtonPressedGradientBegin => Press;
        public override Color ButtonPressedGradientMiddle => Press;
        public override Color ButtonPressedGradientEnd => Press;
        public override Color ButtonPressedBorder => Press;
        public override Color ButtonCheckedGradientBegin => Press;
        public override Color ButtonCheckedGradientMiddle => Press;
        public override Color ButtonCheckedGradientEnd => Press;
        public override Color ButtonCheckedHighlight => Press;
        public override Color ButtonCheckedHighlightBorder => Press;
        public override Color CheckBackground => Press;
        public override Color CheckSelectedBackground => Press;
        public override Color CheckPressedBackground => Press;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Bar;
        public override Color GripDark => Line;
        public override Color GripLight => Bar;
        public override Color OverflowButtonGradientBegin => Bar;
        public override Color OverflowButtonGradientMiddle => Bar;
        public override Color OverflowButtonGradientEnd => Bar;
    }
}

/// <summary>
/// Theme-able replacement for a TabControl: pages switched by a row of flat tab buttons with an accent underline
/// (TabControl headers cannot be styled in WinForms).
/// </summary>
public class SwitchPanel : Panel
{
    private readonly ToolStrip _strip = new()
    {
        Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(16, 16),
        Padding = new Padding(6, 2, 2, 0), CanOverflow = false, AutoSize = false, Height = 34
    };
    private readonly Panel _host = new() { Dock = DockStyle.Fill };
    private readonly List<(ToolStripButton Button, Control Page)> _pages = new();

    public event EventHandler? SelectedIndexChanged;

    public SwitchPanel()
    {
        Controls.Add(_host);
        Controls.Add(_strip);
        _strip.Paint += (_, e) =>
        {
            using var line = new Pen(UiKit.ChromeDark);
            e.Graphics.DrawLine(line, 0, _strip.Height - 1, _strip.Width, _strip.Height - 1);
            foreach (var (button, _) in _pages.Where(p => p.Button.Checked))
            {
                using var accent = new SolidBrush(UiKit.Accent);
                var b = button.Bounds;
                e.Graphics.FillRectangle(accent, b.Left + 4, _strip.Height - 3, b.Width - 8, 3);
            }
        };
    }

    /// <summary>Puts the tab row at the bottom instead of the top.</summary>
    public bool TabsAtBottom
    {
        set => _strip.Dock = value ? DockStyle.Bottom : DockStyle.Top;
    }

    public void AddPage(string text, int glyph, Control page)
    {
        int index = _pages.Count;
        page.Dock = DockStyle.Fill;
        page.Visible = index == 0;
        _host.Controls.Add(page);

        var button = new ToolStripButton(text)
        {
            Checked = index == 0,
            DisplayStyle = glyph == 0 ? ToolStripItemDisplayStyle.Text : ToolStripItemDisplayStyle.ImageAndText,
            Padding = new Padding(6, 0, 6, 0)
        };
        if (glyph != 0) UiKit.SetGlyph(button, glyph, Tone.Accent, 16);
        button.Click += (_, _) => SelectedIndex = index;
        _strip.Items.Add(button);
        _pages.Add((button, page));
    }

    public int SelectedIndex
    {
        get => _pages.FindIndex(p => p.Page.Visible);
        set
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Page.Visible = i == value;
                _pages[i].Button.Checked = i == value;
            }
            _strip.Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
