using System.Drawing.Drawing2D;

namespace GDriveDownloader;

/// <summary>
/// Flat, theme-colored progress bar. The native WinForms ProgressBar always draws
/// the system green with a glossy animation, which clashes with the Teal theme.
/// <see cref="Fraction"/> null means "size unknown yet" and shows a sliding segment.
/// </summary>
internal sealed class FlatProgressBar : Control
{
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 30 };
    private double? _fraction;
    private float _phase;

    public FlatProgressBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 6;
        _animation.Tick += (_, _) =>
        {
            _phase = (_phase + 0.015f) % 1.3f;
            Invalidate();
        };
    }

    public Color BarColor { get; set; } = Theme.Accent;

    public double? Fraction
    {
        get => _fraction;
        set
        {
            _fraction = value is double f ? Math.Clamp(f, 0, 1) : null;
            _animation.Enabled = _fraction is null && Visible;
            Invalidate();
        }
    }

    public void StopAnimation()
    {
        _animation.Enabled = false;
        _fraction ??= 0;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Surface);

        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var trackPath = RoundedRect(track))
        using (var trackBrush = new SolidBrush(Theme.Track))
        {
            g.FillPath(trackBrush, trackPath);
        }

        RectangleF fill;
        if (_fraction is double f)
        {
            fill = new RectangleF(0, 0, (float)((Width - 1) * f), Height - 1);
        }
        else
        {
            var segment = (Width - 1) * 0.3f;
            fill = new RectangleF((_phase - 0.3f) * (Width - 1), 0, segment, Height - 1);
            fill.Intersect(track);
        }

        if (fill.Width >= 1)
        {
            using var fillPath = RoundedRect(fill);
            using var fillBrush = new SolidBrush(BarColor);
            g.FillPath(fillBrush, fillPath);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animation.Dispose();
        }

        base.Dispose(disposing);
    }

    private static GraphicsPath RoundedRect(RectangleF r)
    {
        var radius = Math.Min(r.Height, r.Width) / 2f;
        var path = new GraphicsPath();
        if (radius <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }

        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        path.CloseFigure();
        return path;
    }
}
