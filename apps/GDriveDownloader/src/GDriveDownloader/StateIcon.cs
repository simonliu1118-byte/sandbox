using System.Drawing.Drawing2D;

namespace GDriveDownloader;

internal enum StateIconKind
{
    Waiting,
    Spinner,
    Percent,
    Done,
    Error,
}

/// <summary>The round status marker at the left of a task row.</summary>
internal sealed class StateIcon : Control
{
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 40 };
    private StateIconKind _kind = StateIconKind.Waiting;
    private Color _spinnerColor = Theme.Accent;
    private double _fraction;
    private float _angle;

    public StateIcon()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Size = new Size(26, 26);
        _animation.Tick += (_, _) =>
        {
            _angle = (_angle + 18) % 360;
            Invalidate();
        };
    }

    public void ShowWaiting() => Set(StateIconKind.Waiting);

    public void ShowDone() => Set(StateIconKind.Done);

    public void ShowError() => Set(StateIconKind.Error);

    public void ShowSpinner(Color color)
    {
        _spinnerColor = color;
        Set(StateIconKind.Spinner);
    }

    public void ShowPercent(double fraction)
    {
        _fraction = Math.Clamp(fraction, 0, 1);
        Set(StateIconKind.Percent);
    }

    private void Set(StateIconKind kind)
    {
        _kind = kind;
        _animation.Enabled = kind == StateIconKind.Spinner;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);

        switch (_kind)
        {
            case StateIconKind.Waiting:
                using (var pen = new Pen(Theme.BorderStrong, 2f))
                {
                    g.DrawEllipse(pen, r);
                }

                break;

            case StateIconKind.Spinner:
                using (var track = new Pen(Theme.Track, 2.5f))
                using (var arc = new Pen(_spinnerColor, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawEllipse(track, r);
                    g.DrawArc(arc, r, _angle, 100);
                }

                break;

            case StateIconKind.Percent:
                using (var track = new Pen(Theme.Track, 2.5f))
                using (var arc = new Pen(Theme.Accent, 2.5f))
                using (var font = new Font(Theme.FontFamily, 6.5f, FontStyle.Bold))
                using (var brush = new SolidBrush(Theme.AccentHover))
                {
                    g.DrawEllipse(track, r);
                    if (_fraction > 0)
                    {
                        g.DrawArc(arc, r, -90, (float)(360 * _fraction));
                    }

                    var text = ((int)(_fraction * 100)).ToString();
                    var size = g.MeasureString(text, font);
                    g.DrawString(text, font, brush, (Width - size.Width) / 2f + 0.5f, (Height - size.Height) / 2f + 0.5f);
                }

                break;

            case StateIconKind.Done:
            case StateIconKind.Error:
                using (var fill = new SolidBrush(_kind == StateIconKind.Done ? Theme.Accent : Theme.Danger))
                {
                    g.FillEllipse(fill, r);
                }

                if (_kind == StateIconKind.Done)
                {
                    using var pen = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(pen, new[] { new PointF(8, 13.5f), new PointF(11.5f, 17), new PointF(18, 9.5f) });
                }
                else
                {
                    using var pen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(pen, 13, 8, 13, 14.5f);
                    g.FillEllipse(Brushes.White, 11.8f, 16.8f, 2.6f, 2.6f);
                }

                break;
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
}
