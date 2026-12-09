using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DexPanel.Companion.Ui;

/// <summary>The window's look: the same near-black, neutral greys and iOS colours as the phone.</summary>
internal static partial class Theme
{
    public static readonly Color Background = Color.FromArgb(10, 10, 11);
    public static readonly Color Sidebar = Color.FromArgb(16, 16, 18);
    public static readonly Color Surface = Color.FromArgb(22, 22, 24);
    public static readonly Color Raised = Color.FromArgb(32, 32, 35);
    public static readonly Color Hover = Color.FromArgb(42, 42, 46);
    public static readonly Color Border = Color.FromArgb(44, 44, 48);
    public static readonly Color Text = Color.FromArgb(242, 242, 245);
    public static readonly Color Muted = Color.FromArgb(142, 142, 150);
    public static readonly Color Faint = Color.FromArgb(88, 88, 96);
    public static readonly Color Accent = Color.FromArgb(10, 132, 255);
    public static readonly Color Green = Color.FromArgb(48, 209, 88);
    public static readonly Color Red = Color.FromArgb(255, 69, 58);
    public static readonly Color Orange = Color.FromArgb(255, 159, 10);

    private static readonly string TextFamily = Installed("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    private static readonly string SemiboldFamily = Installed("Segoe UI Semibold") ? "Segoe UI Semibold" : "Segoe UI";
    private static readonly string MonoFamily = Installed("Cascadia Mono") ? "Cascadia Mono" : "Consolas";
    private static readonly string IconFamily = Installed("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font Body = new(TextFamily, 9.75f);
    public static readonly Font Small = new(TextFamily, 8.75f);
    public static readonly Font Strong = new(SemiboldFamily, 9.75f);
    public static readonly Font Heading = new(SemiboldFamily, 11.5f);
    public static readonly Font Title = new(SemiboldFamily, 19f);
    public static readonly Font Big = new(SemiboldFamily, 16f);
    public static readonly Font Code = new(MonoFamily, 24f, FontStyle.Bold);
    public static readonly Font Mono = new(MonoFamily, 9.5f);

    private static readonly Dictionary<float, Font> IconFonts = [];

    /// <summary>The Windows icon font (Segoe Fluent Icons / MDL2) at a size in points.</summary>
    public static Font Icons(float size)
    {
        if (!IconFonts.TryGetValue(size, out var f)) IconFonts[size] = f = new Font(IconFamily, size);
        return f;
    }

    private static bool Installed(string family) =>
        FontFamily.Families.Any(f => string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase));

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            p.AddRectangle(r);
            return p;
        }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
    {
        using var path = Rounded(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void DrawRounded(Graphics g, Color color, RectangleF r, float radius, float width = 1f)
    {
        using var path = Rounded(r, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color? ParseHex(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF)
            : null;

    /// <summary>Dark title bar, coloured like the window (Windows 11; ignored elsewhere).</summary>
    public static void StyleTitleBar(Form form)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        var dark = 1;
        _ = DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        var caption = ColorTranslator.ToWin32(Background);
        _ = DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
        var border = ColorTranslator.ToWin32(Background);
        _ = DwmSetWindowAttribute(form.Handle, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Glyphs of the Windows icon font.</summary>
    public static class Glyph
    {
        public const string Home = "\uE80F";
        public const string Tiles = "\uECA5";
        public const string Copy = "\uE8C8";
        public const string Folder = "\uE8B7";
        public const string Power = "\uE7E8";
        public const string Refresh = "\uE72C";
        public const string Add = "\uE710";
        public const string Delete = "\uE74D";
        public const string Up = "\uE70E";
        public const string Down = "\uE70D";
        public const string Record = "\uE7C8";
        public const string Warning = "\uE7BA";
        public const string Check = "\uE73E";
        public const string Picture = "\uEB9F";
        public const string OpenFile = "\uE8E5";
        public const string Keyboard = "\uE765";
        public const string Play = "\uE768";
        public const string Mic = "\uE720";
        public const string Monitor = "\uE7F4";
        public const string Calendar = "\uE787";
        public const string Cancel = "\uE711";
        public const string More = "\uE712";
        public const string Chart = "\uE9D9";

        /// <summary>The phone's built-in button icons, drawn with the closest Windows glyph.</summary>
        public static string ForIcon(string? name) => name switch
        {
            "mic" => "\uE720",
            "camera" => "\uE722",
            "monitor" => "\uE7F4",
            "folder" => "\uE8B7",
            "gamepad" => "\uE7FC",
            "music" => "\uE8D6",
            "globe" => "\uE774",
            "terminal" => "\uE756",
            "settings" => "\uE713",
            "activity" => "\uE9D9",
            "message" => "\uE8BD",
            "keyboard" => "\uE765",
            "play" => "\uE768",
            "next" => "\uE893",
            "previous" => "\uE892",
            "volume" => "\uE767",
            "volume-mute" => "\uE74F",
            "scissors" => "\uE8C6",
            _ => "\uE71D",
        };
    }
}
