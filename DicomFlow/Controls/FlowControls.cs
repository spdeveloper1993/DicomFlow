using System.Drawing.Drawing2D;
using DicomFlow.Models;
using DicomFlow.Services;

namespace DicomFlow.Controls;

/// <summary>Button of the left navigation rail: glyph above a short caption, accent bar when selected.</summary>
public class RailButton : Control, IThemedControl
{
    private bool _hover, _selected;

    public int Glyph { get; }

    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public RailButton(string text, int glyph, string tip)
    {
        Text = text;
        Glyph = glyph;
        Size = new Size(76, 64);
        Dock = DockStyle.Top;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        new ToolTip().SetToolTip(this, tip);
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiKit.Rail);
        if (_selected || _hover)
        {
            using var back = new SolidBrush(_selected ? UiKit.RailHover : Color.FromArgb(18, 255, 255, 255));
            using var path = UiKit.Rounded(new RectangleF(8, 4, Width - 16, Height - 8), 8);
            g.FillPath(back, path);
        }
        if (_selected)
        {
            using var bar = new SolidBrush(UiKit.RailAccent);
            using var path = UiKit.Rounded(new RectangleF(0, 14, 4, Height - 28), 2);
            g.FillPath(bar, path);
        }
        var color = !Enabled ? Color.FromArgb(90, UiKit.RailText) : _selected ? UiKit.RailAccent : _hover ? Color.White : UiKit.RailText;
        var glyph = UiKit.Glyph(Glyph, color, 24);
        g.DrawImage(glyph, (Width - 24) / 2, 10);
        using var font = new Font(_selected ? "Segoe UI Semibold" : "Segoe UI", 8F);
        TextRenderer.DrawText(g, Text, font, new Rectangle(0, 38, Width, 18), _selected ? Color.White : color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(UiKit.RailAccent) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, 6, 2, Width - 13, Height - 5);
        }
    }
}

/// <summary>Rounded "pill" label for the header bar (PACS status, role).</summary>
public class PillLabel : Control, IThemedControl
{
    private bool _hover;

    public int Glyph { get; set; }
    public Func<Color>? BackColorSource { get; set; }
    public Func<Color>? ForeColorSource { get; set; }
    public bool Clickable { get; set; }

    public PillLabel()
    {
        Height = 30;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = new Font("Segoe UI Semibold", 8.75F);
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        var size = TextRenderer.MeasureText(Text, Font);
        Width = size.Width + (Glyph != 0 ? 44 : 26);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = Clickable; Cursor = Clickable ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiKit.Window);
        var back = BackColorSource?.Invoke() ?? UiKit.Chrome;
        var fore = ForeColorSource?.Invoke() ?? UiKit.WindowText;
        using (var brush = new SolidBrush(back))
        using (var path = UiKit.Rounded(new RectangleF(0.5f, 3.5f, Width - 1, Height - 7), (Height - 7) / 2f))
        {
            g.FillPath(brush, path);
            if (_hover)
            {
                using var pen = new Pen(fore, 1f);
                g.DrawPath(pen, path);
            }
        }
        int x = 12;
        if (Glyph != 0)
        {
            g.DrawImage(UiKit.Glyph(Glyph, fore, 16), x, (Height - 16) / 2);
            x += 20;
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - 8, Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Thin flat progress bar in the accent colour (continuous or marquee).</summary>
public class FlowProgressBar : Control, IThemedControl
{
    private int _value, _maximum = 100, _marqueePos;
    private ProgressBarStyle _style = ProgressBarStyle.Continuous;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };

    public FlowProgressBar()
    {
        Height = 8;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _timer.Tick += (_, _) => { _marqueePos = (_marqueePos + 6) % Math.Max(1, Width + Width / 3); Invalidate(); };
    }

    public void ApplyTheme() => Invalidate();

    public int Maximum { get => _maximum; set { _maximum = Math.Max(1, value); Invalidate(); } }
    public int Value { get => _value; set { _value = Math.Clamp(value, 0, _maximum); Invalidate(); } }

    public ProgressBarStyle Style
    {
        get => _style;
        set
        {
            _style = value;
            _timer.Enabled = value == ProgressBarStyle.Marquee && Visible;
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        _timer.Enabled = _style == ProgressBarStyle.Marquee && Visible;
        base.OnVisibleChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiKit.Chrome);
        var track = new RectangleF(0, (Height - 6) / 2f, Width - 1, 6);
        using (var b = new SolidBrush(UiKit.ChromeDark))
        using (var p = UiKit.Rounded(track, 3))
            g.FillPath(b, p);
        RectangleF fill;
        if (_style == ProgressBarStyle.Marquee)
        {
            float w = Width / 3f;
            fill = RectangleF.Intersect(new RectangleF(_marqueePos - w, track.Y, w, track.Height), track);
        }
        else fill = new RectangleF(track.X, track.Y, track.Width * _value / _maximum, track.Height);
        if (fill.Width < 1) return;
        using (var b = new SolidBrush(UiKit.Accent))
        using (var p = UiKit.Rounded(fill, 3))
            g.FillPath(b, p);
    }
}

/// <summary>
/// The study list of the Upload workspace: one card per study (patient, ID, birth date, study, accession, image
/// count) with a colour stripe for its state and a tick box for sending. The selected card unfolds its series.
/// Ctrl+click selects several studies (edited together); Shift+click selects a range.
/// </summary>
public class StudyCardList : ScrollableControl, IThemedControl
{
    private const int CardHeight = 92, SeriesRow = 24, Gap = 8, Margin_ = 10;

    private List<StudyItem> _studies = new();
    private readonly List<StudyItem> _selected = new();
    private SeriesItem? _series;
    private StudyItem? _anchor;
    private readonly List<(Rectangle Card, StudyItem Study, Rectangle Check, List<(Rectangle Row, SeriesItem Series)> Series)> _layout = new();
    private int _hoverIndex = -1;
    private string _emptyText = "";

    /// <summary>Selection (studies and/or series) changed by the user.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>A study's "send" tick changed.</summary>
    public event EventHandler<StudyItem>? CheckChanged;

    /// <summary>Delete pressed on the selection.</summary>
    public event EventHandler? DeleteRequested;

    public StudyCardList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AutoScroll = true;
        TabStop = true;
        Font = new Font("Segoe UI", 9F);
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "Studies";
    }

    public void ApplyTheme()
    {
        UiKit.ThemeNative(this); // dark / light scroll bar
        Invalidate();
    }

    /// <summary>
    /// Text that follows the scroll offset. TextRenderer (GDI) ignores Graphics.TranslateTransform unless asked to keep
    /// it, which made card text drift away from the card shapes when the list was scrolled.
    /// </summary>
    private static void DrawScrolledText(Graphics g, string text, Font font, Rectangle bounds, Color color, TextFormatFlags flags) =>
        TextRenderer.DrawText(g, text, font, bounds, color,
            flags | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);

    public string EmptyText
    {
        get => _emptyText;
        set { _emptyText = value; Invalidate(); }
    }

    public IReadOnlyList<StudyItem> SelectedStudies => _selected;
    public SeriesItem? SelectedSeries => _series;

    public void SetStudies(IEnumerable<StudyItem> studies)
    {
        _studies = studies.ToList();
        _selected.RemoveAll(s => !_studies.Contains(s));
        if (_series != null && !_selected.Any(s => s.Series.Contains(_series))) _series = null;
        Relayout();
    }

    /// <summary>Selects one study (and optionally a series) without raising <see cref="SelectionChanged"/>.</summary>
    public void Select(StudyItem? study, SeriesItem? series = null)
    {
        _selected.Clear();
        if (study != null && _studies.Contains(study)) _selected.Add(study);
        _series = series;
        _anchor = study;
        Relayout();
        EnsureVisible(study);
    }

    public void RefreshStudy(StudyItem study) => Invalidate();

    private void EnsureVisible(StudyItem? study)
    {
        var item = _layout.FirstOrDefault(l => ReferenceEquals(l.Study, study));
        if (item.Study == null) return;
        var top = item.Card.Top - AutoScrollPosition.Y * -1;
        int y = -AutoScrollPosition.Y;
        var r = item.Card;
        if (r.Top < y) AutoScrollPosition = new Point(0, r.Top - Gap);
        else if (r.Bottom + (item.Series.Count > 0 ? item.Series[^1].Row.Bottom - r.Bottom : 0) > y + ClientSize.Height)
            AutoScrollPosition = new Point(0, Math.Max(0, r.Top - Gap));
        _ = top;
    }

    private void Relayout()
    {
        _layout.Clear();
        int y = Margin_;
        int w = Math.Max(120, ClientSize.Width - 2 * Margin_);
        foreach (var st in _studies)
        {
            var card = new Rectangle(Margin_, y, w, CardHeight);
            var check = new Rectangle(card.Right - 30, card.Top + 10, 18, 18);
            var rows = new List<(Rectangle, SeriesItem)>();
            int bottom = card.Bottom;
            if (_selected.Count == 1 && ReferenceEquals(_selected[0], st))
            {
                int ry = card.Bottom - 4;
                foreach (var se in st.Series)
                {
                    rows.Add((new Rectangle(card.Left + 12, ry, card.Width - 20, SeriesRow), se));
                    ry += SeriesRow;
                }
                bottom = rows.Count > 0 ? ry + 8 : bottom;
                card.Height = bottom - card.Top;
            }
            _layout.Add((card, st, check, rows));
            y = bottom + Gap;
        }
        AutoScrollMinSize = new Size(0, y + Margin_);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    private static Color StateColor(StudyItem st) =>
        st.IsSent ? UiKit.Good
        : st.Status.StartsWith("Failed") || st.Status.StartsWith("Partial") || st.Status == "Cancelled" ? UiKit.Bad
        : st.Status.StartsWith("Sending") ? UiKit.Info
        : st.IsModified ? UiKit.Changed
        : UiKit.Accent;

    private static string StateText(StudyItem st) =>
        st.IsSent ? "Sent" : st.Status.StartsWith("Sending") ? st.Status : st.Status.StartsWith("Failed") ? "Failed"
        : st.Status.StartsWith("Partial") ? "Partial" : st.Status == "Cancelled" ? "Cancelled" : st.IsModified ? "Edited" : "Ready";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(UiKit.Chrome);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

        if (_studies.Count == 0 && _emptyText.Length > 0)
        {
            g.ResetTransform();
            var r = new Rectangle(20, 30, ClientSize.Width - 40, 140);
            g.DrawImage(UiKit.Glyph(UiKit.IcoUpload, UiKit.SubtleText, 32), (ClientSize.Width - 32) / 2, 24);
            TextRenderer.DrawText(g, _emptyText, Font, new Rectangle(r.X, 66, r.Width, 100), UiKit.SubtleText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);
            return;
        }

        using var nameFont = new Font("Segoe UI Semibold", 10F);
        using var smallFont = new Font("Segoe UI", 8.5F);
        using var chipFont = new Font("Segoe UI Semibold", 7.5F);
        int index = 0;
        foreach (var (card, st, check, rows) in _layout)
        {
            bool selected = _selected.Contains(st);
            bool hover = index == _hoverIndex;
            using (var path = UiKit.Rounded(card, 8))
            {
                using var back = new SolidBrush(selected ? UiKit.Window : hover ? UiKit.Window : UiKit.Surface);
                g.FillPath(back, path);
                using var pen = new Pen(selected ? UiKit.Accent : UiKit.ChromeDark, selected ? 1.6f : 1f);
                g.DrawPath(pen, path);
            }
            // state stripe
            var state = StateColor(st);
            using (var stripe = new SolidBrush(state))
            using (var sp = UiKit.Rounded(new RectangleF(card.Left + 1, card.Top + 10, 4, CardHeight - 20), 2))
                g.FillPath(stripe, sp);

            int x = card.Left + 14, w = card.Width - 52;
            var name = st.PatientName.Replace('^', ' ').Trim();
            DrawScrolledText(g, name.Length > 0 ? name : "(no name)", nameFont, new Rectangle(x, card.Top + 8, w, 20),
                st.NewPatientName != null ? UiKit.Changed : UiKit.HeaderText, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var dob = DicomUtil.FormatDate(st.BirthDate);
            DrawScrolledText(g, $"ID {st.PatientId}" + (dob.Length > 0 ? $"   ·   {dob}" : ""), smallFont,
                new Rectangle(x, card.Top + 29, w + 30, 18), st.NewPatientId != null ? UiKit.Changed : UiKit.SubtleText,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var desc = st.StudyDescription.Length > 0 ? st.StudyDescription : "(no description)";
            DrawScrolledText(g, $"{DicomUtil.FormatDate(st.StudyDate)}   {desc}", smallFont,
                new Rectangle(x, card.Top + 47, w + 30, 18), UiKit.WindowText, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // chips: modality, images, accession, state
            int cx = x;
            void Chip(string text, Color fore, Color back)
            {
                var size = TextRenderer.MeasureText(text, chipFont);
                var r = new Rectangle(cx, card.Top + 68, size.Width + 8, 17);
                if (r.Right > card.Right - 8) return;
                using (var b = new SolidBrush(back))
                using (var p = UiKit.Rounded(r, 4))
                    g.FillPath(b, p);
                DrawScrolledText(g, text, chipFont, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                cx = r.Right + 5;
            }
            Chip(st.ModalityText.Length > 0 ? st.ModalityText : "?", UiKit.Accent, UiKit.AccentSoft);
            Chip($"{st.ImageCount} img", UiKit.SubtleText, UiKit.Chrome);
            Chip(StateText(st), state, Color.FromArgb(UiKit.Dark ? 60 : 36, state));
            if (st.Accession.Length > 0) Chip($"Acc {st.Accession}", st.NewAccession != null ? UiKit.Changed : UiKit.SubtleText, UiKit.Chrome);

            // send tick box
            using (var p = UiKit.Rounded(check, 4))
            {
                if (st.Checked)
                {
                    using var b = new SolidBrush(UiKit.Accent);
                    g.FillPath(b, p);
                    g.DrawImage(UiKit.Glyph(UiKit.IcoCheck, UiKit.OnAccent, 16), check.X + 1, check.Y + 1);
                }
                else
                {
                    using var b = new SolidBrush(UiKit.Window);
                    g.FillPath(b, p);
                    using var pen = new Pen(UiKit.Border, 1.4f);
                    g.DrawPath(pen, p);
                }
            }

            // series of the selected study
            foreach (var (row, se) in rows)
            {
                bool cur = ReferenceEquals(se, _series);
                if (cur)
                {
                    using var b = new SolidBrush(UiKit.AccentSoft);
                    using var p = UiKit.Rounded(row, 5);
                    g.FillPath(b, p);
                }
                g.DrawImage(UiKit.Glyph(UiKit.IcoImage, cur ? UiKit.Accent : UiKit.SubtleText, 14), row.Left + 6, row.Top + 5);
                DrawScrolledText(g, se.DisplayName, smallFont, new Rectangle(row.Left + 26, row.Top, row.Width - 30, row.Height),
                    cur ? UiKit.HeaderText : UiKit.WindowText, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            index++;
        }
    }

    private Point ToContent(Point p) => new(p.X - AutoScrollPosition.X, p.Y - AutoScrollPosition.Y);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = ToContent(e.Location);
        int hover = _layout.FindIndex(l => l.Card.Contains(p));
        if (hover != _hoverIndex) { _hoverIndex = hover; Invalidate(); }
        Cursor = hover >= 0 ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = ToContent(e.Location);
        var hit = _layout.FirstOrDefault(l => l.Card.Contains(p));
        if (hit.Study == null) return;

        if (Rectangle.Inflate(hit.Check, 6, 6).Contains(p))
        {
            hit.Study.Checked = !hit.Study.Checked;
            Invalidate();
            CheckChanged?.Invoke(this, hit.Study);
            return;
        }
        var row = hit.Series.FirstOrDefault(r => r.Row.Contains(p));
        if (row.Series != null)
        {
            _series = row.Series;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if ((ModifierKeys & Keys.Control) != 0)
        {
            if (!_selected.Remove(hit.Study)) _selected.Add(hit.Study);
            _anchor = hit.Study;
        }
        else if ((ModifierKeys & Keys.Shift) != 0 && _anchor != null && _studies.Contains(_anchor))
        {
            int a = _studies.IndexOf(_anchor), b = _studies.IndexOf(hit.Study);
            _selected.Clear();
            _selected.AddRange(_studies.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1));
        }
        else
        {
            _selected.Clear();
            _selected.Add(hit.Study);
            _anchor = hit.Study;
        }
        _series = null;
        Relayout();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Up or Keys.Down or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_studies.Count == 0) return;
        int i = _selected.Count > 0 ? _studies.IndexOf(_selected[^1]) : -1;
        switch (e.KeyCode)
        {
            case Keys.Down when i < _studies.Count - 1:
            case Keys.Up when i > 0:
                Select(_studies[e.KeyCode == Keys.Down ? i + 1 : i - 1]);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
            case Keys.Space when _selected.Count > 0:
                bool value = !_selected.All(s => s.Checked);
                foreach (var s in _selected) { s.Checked = value; CheckChanged?.Invoke(this, s); }
                Invalidate();
                e.Handled = true;
                break;
            case Keys.Delete when _selected.Count > 0:
                DeleteRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }
}

/// <summary>Group box with a thin rounded border and caption in the Flow palette (the Windows one is not themeable).</summary>
public class FlowGroup : GroupBox, IThemedControl
{
    public FlowGroup()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public void ApplyTheme()
    {
        ForeColor = UiKit.WindowText;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var font = new Font("Segoe UI Semibold", 8.25F);
        var caption = Text.ToUpperInvariant();
        var size = TextRenderer.MeasureText(caption, font);
        var rect = new RectangleF(0.5f, size.Height / 2f, Width - 1.5f, Height - size.Height / 2f - 1.5f);
        using (var pen = new Pen(UiKit.ChromeDark))
        using (var path = UiKit.Rounded(rect, 8))
            g.DrawPath(pen, path);
        if (caption.Length == 0) return;
        using (var back = new SolidBrush(BackColor))
            g.FillRectangle(back, 8, 0, size.Width + 4, size.Height);
        TextRenderer.DrawText(g, caption, font, new Point(10, 0), UiKit.SubtleText);
    }
}
