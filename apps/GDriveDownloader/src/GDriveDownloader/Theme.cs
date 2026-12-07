using System.Runtime.InteropServices;

namespace GDriveDownloader;

internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(244, 246, 248);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(226, 229, 234);
    public static readonly Color BorderStrong = Color.FromArgb(207, 212, 220);
    public static readonly Color TextPrimary = Color.FromArgb(31, 41, 55);
    public static readonly Color TextSecondary = Color.FromArgb(102, 112, 133);
    public static readonly Color TextMuted = Color.FromArgb(152, 162, 179);
    public static readonly Color Track = Color.FromArgb(236, 239, 243);

    public static readonly Color Accent = Color.FromArgb(13, 148, 136);
    public static readonly Color AccentHover = Color.FromArgb(15, 118, 110);
    public static readonly Color AccentPressed = Color.FromArgb(17, 94, 89);
    public static readonly Color AccentSoft = Color.FromArgb(213, 243, 238);
    public static readonly Color AccentTint = Color.FromArgb(241, 251, 249);
    public static readonly Color Merge = Color.FromArgb(47, 111, 179);

    public static readonly Color Danger = Color.FromArgb(180, 55, 55);
    public static readonly Color DangerHover = Color.FromArgb(164, 47, 47);
    public static readonly Color DangerBorder = Color.FromArgb(236, 200, 200);
    public static readonly Color DangerSoft = Color.FromArgb(251, 236, 236);

    public const string FontFamily = "Microsoft JhengHei UI";

    /// <summary>Windows 10/11 built-in icon font.</summary>
    public const string IconFontFamily = "Segoe MDL2 Assets";

    public static Font BodyFont { get; } = new(FontFamily, 9.5f, FontStyle.Regular, GraphicsUnit.Point);

    public static Font SectionFont { get; } = new(FontFamily, 9.5f, FontStyle.Bold, GraphicsUnit.Point);

    public static Font HeaderFont { get; } = new(FontFamily, 10.5f, FontStyle.Bold, GraphicsUnit.Point);

    public static Font TitleFont { get; } = new(FontFamily, 13f, FontStyle.Bold, GraphicsUnit.Point);

    public static Font CaptionFont { get; } = new(FontFamily, 8.5f, FontStyle.Regular, GraphicsUnit.Point);

    public static Font InputFont { get; } = new(FontFamily, 10f, FontStyle.Regular, GraphicsUnit.Point);

    public static Font IconFont { get; } = new(IconFontFamily, 9f, FontStyle.Regular, GraphicsUnit.Point);

    public static void ApplyForm(Form form)
    {
        form.BackColor = Window;
        form.Font = BodyFont;
    }

    public static void StylePrimaryButton(Button button)
    {
        Flat(button, Accent, Color.White, Accent, AccentHover, AccentPressed);
        button.Font = SectionFont;
    }

    public static void StyleSecondaryButton(Button button)
    {
        Flat(button, Surface, TextPrimary, BorderStrong, AccentTint, AccentSoft);
        button.Font = BodyFont;
    }

    /// <summary>Text-only button for low-emphasis actions (e.g. "清除已完成").</summary>
    public static void StyleGhostButton(Button button)
    {
        Flat(button, Window, TextSecondary, Window, AccentTint, AccentSoft);
        button.FlatAppearance.BorderSize = 0;
        button.Font = BodyFont;
    }

    /// <summary>The "已登入 Google" state of the login button.</summary>
    public static void StyleSuccessButton(Button button)
    {
        Flat(button, AccentTint, AccentHover, Color.FromArgb(185, 230, 222), AccentSoft, AccentSoft);
        button.Font = BodyFont;
    }

    /// <summary>28×28 square button showing a Segoe MDL2 Assets glyph.</summary>
    public static void StyleIconButton(Button button, string glyph, bool danger = false)
    {
        Flat(button, Surface, danger ? Danger : TextSecondary, Border, danger ? Color.FromArgb(251, 236, 236) : AccentTint, AccentSoft);
        button.Font = IconFont;
        button.Text = glyph;
        button.Size = new Size(28, 28);
        button.Padding = Padding.Empty;
        button.TextAlign = ContentAlignment.MiddleCenter;
    }

    public static void StyleLabel(Label label, bool secondary = false)
    {
        label.Font = BodyFont;
        label.ForeColor = secondary ? TextSecondary : TextPrimary;
        label.BackColor = Color.Transparent;
    }

    public static void StyleHeading(Label label)
    {
        label.Font = TitleFont;
        label.ForeColor = TextPrimary;
        label.BackColor = Color.Transparent;
    }

    public static void StyleCaption(Label label)
    {
        label.Font = CaptionFont;
        label.ForeColor = TextSecondary;
        label.BackColor = Color.Transparent;
    }

    public static Panel MakeDivider(DockStyle dock = DockStyle.Bottom)
    {
        return new Panel { Dock = dock, Height = 1, BackColor = Border };
    }

    private static void Flat(Button button, Color back, Color fore, Color border, Color hover, Color pressed)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = border;
        button.FlatAppearance.MouseOverBackColor = hover;
        button.FlatAppearance.MouseDownBackColor = pressed;
        button.BackColor = back;
        button.ForeColor = fore;
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
    }
}

/// <summary>Segoe MDL2 Assets code points used by the icon buttons.</summary>
internal static class Glyphs
{
    public const string Stop = "";
    public const string Close = "";
    public const string Folder = "";
    public const string Retry = "";
    public const string Settings = "";
    public const string Sync = "";
}

/// <summary>
/// A single-line text box drawn inside a 1px rounded-look border at any height,
/// so it can sit at exactly the same height as the button next to it (a plain
/// WinForms TextBox's height is fixed by its font).
/// </summary>
internal sealed class FieldBox : Panel
{
    private const int EM_SETCUEBANNER = 0x1501;

    public FieldBox(int height = 36)
    {
        Height = height;
        BackColor = Theme.Surface;
        Padding = new Padding(10, 0, 10, 0);
        Box = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.InputFont, ForeColor = Theme.TextPrimary, BackColor = Theme.Surface };
        Controls.Add(Box);
        Resize += (_, _) => CenterBox();
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Click += (_, _) => Box.Focus();
        CenterBox();
    }

    public TextBox Box { get; }

    public string Placeholder
    {
        set
        {
            if (Box.IsHandleCreated)
            {
                SendMessage(Box.Handle, EM_SETCUEBANNER, (IntPtr)1, value);
            }
            else
            {
                Box.HandleCreated += (_, _) => SendMessage(Box.Handle, EM_SETCUEBANNER, (IntPtr)1, value);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Box.Focused ? Theme.Accent : Theme.BorderStrong);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private void CenterBox()
    {
        Box.Left = Padding.Left;
        Box.Width = Math.Max(10, Width - Padding.Horizontal);
        Box.Top = Math.Max(0, (Height - Box.Height) / 2);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
}
