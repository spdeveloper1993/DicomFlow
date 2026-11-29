using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DicomFlow.Models;
using DicomFlow.Services;
using FellowOakDicom;
using FellowOakDicom.Imaging;

namespace DicomFlow.Controls;

public enum ViewerTool { WindowLevel, Pan, Zoom }

/// <summary>
/// DICOM image viewport: black background, corner overlays, stack scrolling (mouse wheel / arrow keys),
/// window/level, pan, zoom, invert and cine playback.
/// </summary>
public class ImageViewer : Control
{
    private readonly List<(string Path, int Frame)> _items = new();
    private int _index = -1;

    private string? _filePath;
    private DicomDataset? _dataset;
    private DicomImage? _image;
    private int _frame;
    private Bitmap? _bitmap;
    private string? _error;

    private double _wc, _ww;
    private bool _userWindow;          // user changed W/L: keep it while scrolling
    private bool _invert;
    private float _scale = 1f;
    private bool _fit = true;
    private PointF _pan;

    private Point _dragStart;
    private MouseButtons _dragButton;
    private double _dragWc, _dragWw;
    private float _dragScale;
    private PointF _dragPan;

    private readonly System.Windows.Forms.Timer _cine = new() { Interval = 100 };

    private StudyItem? _study;
    private SeriesItem? _series;

    public ViewerTool Tool { get; set; } = ViewerTool.WindowLevel;

    /// <summary>Raised when another image/frame is shown (or the viewer is cleared).</summary>
    public event EventHandler? ImageChanged;

    /// <summary>Raised when zoom / W-L / play state changes (for the status bar).</summary>
    public event EventHandler? ViewChanged;

    public DicomDataset? CurrentDataset => _dataset;
    public string? CurrentFile => _filePath;
    public int CurrentIndex => _index;
    public int Count => _items.Count;
    public bool IsPlaying => _cine.Enabled;
    public float ZoomPercent => GetScale() * 100f;
    public double WindowCenter => _wc;
    public double WindowWidth => _ww;

    public int FramesPerSecond
    {
        get => 1000 / _cine.Interval;
        set => _cine.Interval = Math.Max(10, 1000 / Math.Clamp(value, 1, 60));
    }

    public ImageViewer()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.Black;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9F);
        _cine.Tick += (_, _) => Navigate(1, wrap: true);
    }

    #region Public API

    public void ShowSeries(StudyItem study, SeriesItem series, int startIndex = 0)
    {
        Stop();
        _study = study;
        _series = series;
        _items.Clear();
        foreach (var inst in series.Ordered)
        {
            if (inst.Frames == 0) continue; // no pixel data (SR, PR, ...)
            for (int f = 0; f < inst.Frames; f++) _items.Add((inst.Path, f));
        }
        _userWindow = false;
        _fit = true;
        _pan = PointF.Empty;
        if (_items.Count == 0)
        {
            ClearImage();
            _error = "This series contains no displayable images.";
            Invalidate();
            ImageChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        ShowIndex(Math.Clamp(startIndex, 0, _items.Count - 1));
    }

    public void Clear()
    {
        Stop();
        _study = null;
        _series = null;
        _items.Clear();
        _index = -1;
        ClearImage();
        Invalidate();
        ImageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Repaint overlays (e.g. after patient tags were edited).</summary>
    public void RefreshOverlay() => Invalidate();

    public void ShowIndex(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        _index = index;
        var (path, frame) = _items[index];
        _error = null;
        try
        {
            if (_filePath != path || _dataset == null)
            {
                var file = DicomFile.Open(path, FileReadOption.ReadAll);
                _dataset = file.Dataset;
                _filePath = path;
                _image = new DicomImage(_dataset);
            }
            _frame = frame;
            if (!_userWindow || _image == null)
            {
                _wc = _image!.WindowCenter;
                _ww = _image.WindowWidth;
            }
            Render();
        }
        catch (Exception ex)
        {
            _bitmap?.Dispose();
            _bitmap = null;
            _error = "Cannot display image: " + DicomUtil.Explain(ex);
        }
        Invalidate();
        ImageChanged?.Invoke(this, EventArgs.Empty);
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Navigate(int delta, bool wrap = false)
    {
        if (_items.Count == 0) return;
        int next = _index + delta;
        if (wrap) next = ((next % _items.Count) + _items.Count) % _items.Count;
        else next = Math.Clamp(next, 0, _items.Count - 1);
        if (next != _index) ShowIndex(next);
    }

    public void Play()
    {
        if (_items.Count > 1) _cine.Start();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        _cine.Stop();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FitToWindow()
    {
        _fit = true;
        _pan = PointF.Empty;
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ActualSize()
    {
        _fit = false;
        _scale = 1f;
        _pan = PointF.Empty;
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomBy(float factor)
    {
        _scale = Math.Clamp(GetScale() * factor, 0.05f, 40f);
        _fit = false;
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetWindow()
    {
        _userWindow = false;
        if (_image != null)
        {
            _image = new DicomImage(_dataset!); // re-read defaults
            _wc = _image.WindowCenter;
            _ww = _image.WindowWidth;
            Render();
            Invalidate();
        }
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetWindow(double center, double width)
    {
        _wc = center;
        _ww = Math.Max(1, width);
        _userWindow = true;
        Render();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleInvert()
    {
        _invert = !_invert;
        Render();
        Invalidate();
    }

    #endregion

    #region Rendering

    private void ClearImage()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _dataset = null;
        _image = null;
        _filePath = null;
        _error = null;
    }

    private void Render()
    {
        if (_image == null) return;
        try
        {
            _image.WindowCenter = _wc;
            _image.WindowWidth = _ww;
            using var rendered = _image.RenderImage(_frame);
            var bytes = rendered.AsBytes();
            int w = _image.Width, h = _image.Height;

            var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                if (_invert)
                    for (int i = 0; i < bytes.Length; i += 4)
                    {
                        bytes[i] = (byte)(255 - bytes[i]);
                        bytes[i + 1] = (byte)(255 - bytes[i + 1]);
                        bytes[i + 2] = (byte)(255 - bytes[i + 2]);
                    }
                Marshal.Copy(bytes, 0, data.Scan0, Math.Min(bytes.Length, data.Stride * h));
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            _bitmap?.Dispose();
            _bitmap = bmp;
            _error = null;
        }
        catch (Exception ex)
        {
            _bitmap?.Dispose();
            _bitmap = null;
            _error = "Cannot display image: " + DicomUtil.Explain(ex);
        }
    }

    private float GetScale()
    {
        if (_bitmap == null) return 1f;
        if (!_fit) return _scale;
        return Math.Min((float)ClientSize.Width / _bitmap.Width, (float)ClientSize.Height / _bitmap.Height);
    }

    private RectangleF ImageRect()
    {
        if (_bitmap == null) return RectangleF.Empty;
        float s = GetScale();
        float w = _bitmap.Width * s, h = _bitmap.Height * s;
        return new RectangleF((ClientSize.Width - w) / 2f + _pan.X, (ClientSize.Height - h) / 2f + _pan.Y, w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);

        if (_bitmap != null)
        {
            float s = GetScale();
            g.InterpolationMode = s >= 6f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_bitmap, ImageRect());
        }

        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        if (_items.Count == 0 && _error == null)
        {
            DrawCentered(g, _study == null ? "No images loaded" : "Select a series in the DICOM browser", Color.Gray);
            return;
        }
        if (_error != null) DrawCentered(g, _error, Color.FromArgb(255, 120, 120));
        DrawOverlays(g);
    }

    private void DrawCentered(Graphics g, string text, Color color)
    {
        using var brush = new SolidBrush(color);
        var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, Font, brush, ClientRectangle, fmt);
    }

    private void DrawOverlays(Graphics g)
    {
        string Get(DicomTag tag) => _dataset == null ? "" : DicomUtil.Get(_dataset, tag);

        // Patient values show the *edited* values (what will be sent), marked with * when changed.
        var name = _study?.PatientName ?? Get(DicomTag.PatientName);
        var id = _study?.PatientId ?? Get(DicomTag.PatientID);
        var acc = _study?.Accession ?? Get(DicomTag.AccessionNumber);
        string Mark(bool changed) => changed ? " *" : "";

        var tl = new List<string>
        {
            name.Replace('^', ' ').Trim() + Mark(_study?.NewPatientName != null),
            "ID: " + id + Mark(_study?.NewPatientId != null),
            $"DOB: {DicomUtil.FormatDate(_study?.BirthDate ?? Get(DicomTag.PatientBirthDate))}  {Get(DicomTag.PatientSex)}" + Mark(_study?.NewBirthDate != null),
            "Acc: " + acc + Mark(_study?.NewAccession != null)
        };
        var tr = new List<string>
        {
            Get(DicomTag.InstitutionName),
            Get(DicomTag.StudyDescription),
            $"{DicomUtil.FormatDate(Get(DicomTag.StudyDate))} {FormatTime(Get(DicomTag.StudyTime))}",
            $"Se: {Get(DicomTag.SeriesNumber)}  {Get(DicomTag.SeriesDescription)}"
        };
        var (_, frame) = _index >= 0 ? _items[_index] : ("", 0);
        int frames = _image?.NumberOfFrames ?? 1;
        var bl = new List<string>
        {
            $"Im: {_index + 1} / {_items.Count}" + (frames > 1 ? $"   Fr: {frame + 1} / {frames}" : "") +
            (Get(DicomTag.InstanceNumber).Length > 0 ? $"   (#{Get(DicomTag.InstanceNumber)})" : ""),
            _image != null && !IsColor() ? $"WL: {_wc:0}  WW: {_ww:0}" + (_invert ? "  (inverted)" : "") : "",
        };
        var br = new List<string>
        {
            _bitmap != null ? $"{_bitmap.Width} x {_bitmap.Height}" : "",
            $"Zoom: {GetScale() * 100:0}%",
            Get(DicomTag.Modality)
        };

        DrawBlock(g, tl, ContentAlignment.TopLeft);
        DrawBlock(g, tr, ContentAlignment.TopRight);
        DrawBlock(g, bl, ContentAlignment.BottomLeft);
        DrawBlock(g, br, ContentAlignment.BottomRight);
    }

    private bool IsColor()
    {
        var pi = _dataset == null ? "" : DicomUtil.Get(_dataset, DicomTag.PhotometricInterpretation);
        return !pi.StartsWith("MONOCHROME", StringComparison.OrdinalIgnoreCase) && pi.Length > 0;
    }

    private static string FormatTime(string tm) =>
        tm.Length >= 4 && tm[..4].All(char.IsDigit) ? $"{tm[..2]}:{tm.Substring(2, 2)}" : tm;

    private void DrawBlock(Graphics g, List<string> lines, ContentAlignment align)
    {
        lines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count == 0) return;
        const int margin = 8;
        float lineH = Font.GetHeight(g) + 1;
        float y = align is ContentAlignment.TopLeft or ContentAlignment.TopRight
            ? margin
            : ClientSize.Height - margin - lineH * lines.Count;
        bool right = align is ContentAlignment.TopRight or ContentAlignment.BottomRight;

        using var shadow = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
        using var fore = new SolidBrush(Color.FromArgb(235, 235, 235));
        foreach (var line in lines)
        {
            var size = g.MeasureString(line, Font);
            float x = right ? ClientSize.Width - margin - size.Width : margin;
            g.DrawString(line, Font, shadow, x + 1, y + 1);
            g.DrawString(line, Font, line.EndsWith(" *") ? Brushes.Gold : fore, x, y);
            y += lineH;
        }
    }

    #endregion

    #region Mouse / keyboard

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _dragStart = e.Location;
        _dragButton = e.Button;
        _dragWc = _wc;
        _dragWw = _ww;
        _dragScale = GetScale();
        _dragPan = _pan;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragButton == MouseButtons.None || _bitmap == null) return;
        int dx = e.X - _dragStart.X, dy = e.Y - _dragStart.Y;

        var tool = _dragButton switch
        {
            MouseButtons.Right => ViewerTool.WindowLevel,
            MouseButtons.Middle => ViewerTool.Pan,
            _ => Tool
        };

        switch (tool)
        {
            case ViewerTool.WindowLevel when !IsColor():
                double sens = Math.Max(0.5, _dragWw / 400.0);
                _ww = Math.Max(1, _dragWw + dx * sens);
                _wc = _dragWc + dy * sens;
                _userWindow = true;
                Render();
                break;
            case ViewerTool.Pan:
                _pan = new PointF(_dragPan.X + dx, _dragPan.Y + dy);
                break;
            case ViewerTool.Zoom:
                _scale = Math.Clamp(_dragScale * (float)Math.Pow(1.01, -dy), 0.05f, 40f);
                _fit = false;
                break;
        }
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragButton = MouseButtons.None;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        FitToWindow();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0)
            ZoomBy(e.Delta > 0 ? 1.15f : 1 / 1.15f);
        else
            Navigate(e.Delta > 0 ? -1 : 1);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Up or Keys.Left or Keys.PageUp: Navigate(-1); break;
            case Keys.Down or Keys.Right or Keys.PageDown: Navigate(1); break;
            case Keys.Home: ShowIndex(0); break;
            case Keys.End: ShowIndex(_items.Count - 1); break;
            case Keys.Space: if (IsPlaying) Stop(); else Play(); break;
        }
    }

    #endregion

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cine.Dispose();
            _bitmap?.Dispose();
        }
        base.Dispose(disposing);
    }
}
