using System.Drawing.Drawing2D;
using DicomFlow.Controls;

namespace DicomFlow.Forms;

/// <summary>Theme picker: one preview card per theme; clicking a card applies it immediately.</summary>
public class ThemeForm : Form
{
    private readonly Action<FlowTheme> _apply;
    private readonly FlowLayoutPanel _cards = new() { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 14, 8), AutoScroll = true };

    public ThemeForm(Action<FlowTheme> apply)
    {
        _apply = apply;
        Text = "Theme";
        Font = new Font("Segoe UI", 9F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(4 * 172 + 40, 2 * 136 + 92);

        var info = new Label
        {
            Dock = DockStyle.Top, Height = 34, Padding = new Padding(16, 10, 0, 0), ForeColor = Color.DimGray,
            Text = "Choose a theme - it applies at once and is remembered for your Windows account."
        };
        var close = new Button { Text = "Close", Width = 90, Height = 30, DialogResult = DialogResult.OK };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 14, 8) };
        bottom.Controls.Add(close);
        foreach (var theme in FlowTheme.All) _cards.Controls.Add(new ThemeCard(theme, () => Select(theme)));
        Controls.Add(_cards);
        Controls.Add(info);
        Controls.Add(bottom);
        AcceptButton = close;
        CancelButton = close;
        UiKit.Apply(this);
    }

    private void Select(FlowTheme theme)
    {
        _apply(theme);
        UiKit.Apply(this);
        foreach (Control c in _cards.Controls) c.Invalidate();
    }

    /// <summary>Miniature of the main window in the theme's colours.</summary>
    private sealed class ThemeCard : Control, IThemedControl
    {
        private readonly FlowTheme _theme;
        private bool _hover;

        public ThemeCard(FlowTheme theme, Action onClick)
        {
            _theme = theme;
            Size = new Size(160, 124);
            Margin = new Padding(6);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = theme.Name;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Click += (_, _) => onClick();
            KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) onClick(); };
        }

        public void ApplyTheme() => Invalidate();

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? UiKit.Chrome);
            bool current = UiKit.Theme == _theme;
            var t = _theme;
            var frame = new RectangleF(2, 2, Width - 5, 88);
            using (var clip = UiKit.Rounded(frame, 8))
            {
                g.SetClip(clip);
                using (var b = new SolidBrush(t.Chrome)) g.FillRectangle(b, frame);
                using (var b = new SolidBrush(t.Rail)) g.FillRectangle(b, 2, 2, 22, 88);
                using (var b = new SolidBrush(t.RailAccent)) g.FillRectangle(b, 6, 10, 14, 14);
                using (var b = new SolidBrush(t.Window)) g.FillRectangle(b, 24, 2, Width - 27, 14);
                using (var b = new SolidBrush(t.Window)) g.FillRectangle(b, 30, 22, 40, 60);
                using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, 74, 22, 40, 60);
                using (var b = new SolidBrush(t.Window)) g.FillRectangle(b, 118, 22, Width - 124, 60);
                using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, 120, 70, Width - 128, 10);
                using (var b = new SolidBrush(t.Changed)) g.FillRectangle(b, 30, 24, 3, 18);
                using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, 30, 46, 3, 18);
                g.ResetClip();
            }
            using (var pen = new Pen(current ? UiKit.Accent : _hover || Focused ? UiKit.Border : UiKit.ChromeDark, current ? 2.5f : 1f))
            using (var path = UiKit.Rounded(frame, 8))
                g.DrawPath(pen, path);
            using var font = new Font(current ? "Segoe UI Semibold" : "Segoe UI", 9F);
            TextRenderer.DrawText(g, t.Name + (current ? "  ✓" : ""), font, new Rectangle(0, 94, Width, 18), UiKit.WindowText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            using var small = new Font("Segoe UI", 7.5F);
            TextRenderer.DrawText(g, t.IsDark ? "dark" : "light", small, new Rectangle(0, 110, Width, 14), UiKit.SubtleText,
                TextFormatFlags.HorizontalCenter);
        }
    }
}
