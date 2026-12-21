using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NautaConnect.App;

/// <summary>Colors of the app for one Windows theme.</summary>
internal sealed class Palette
{
    public bool IsDark { get; set; }
    public Color Window { get; set; }
    public Color Surface { get; set; }
    public Color SurfaceHover { get; set; }
    public Color Line { get; set; }
    public Color Text { get; set; }
    public Color Muted { get; set; }
    public Color Brand { get; set; }
    public Color BrandHover { get; set; }
    public Color BrandText { get; set; }
    public Color Success { get; set; }
    public Color Warning { get; set; }
    public Color Danger { get; set; }
}

/// <summary>
/// Visual system shared by the flyout, the menu, the settings window and the
/// dialogs: palette that follows the Windows app theme, Windows 11 typefaces
/// with fallbacks, DPI scaling and window chrome.
/// </summary>
internal static class Theme
{
    private static readonly Dictionary<string, Font> Fonts = new();
    private static readonly HashSet<string> InstalledFamilies = LoadInstalledFamilies();
    private static readonly float Scale = ReadSystemScale();
    private static Palette? _current;

    public static Palette Current => _current ??= Build();

    /// <summary>Re-reads the Windows theme (after a user preference change).</summary>
    public static void Refresh() => _current = null;

    /// <summary>Logical (96 dpi) pixels to device pixels.</summary>
    public static int Px(int logical) => (int)Math.Round(logical * Scale);

    public static Font Body(float points = 9.75f) =>
        Get(points, "Segoe UI Variable Text", "Segoe UI");

    public static Font Semibold(float points = 9.75f) =>
        Get(points, "Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Segoe UI");

    public static Font Display(float points) =>
        Get(points, "Segoe UI Variable Display Semib", "Segoe UI Semibold", "Segoe UI");

    public static Font Icons(float points) =>
        Get(points, "Segoe Fluent Icons", "Segoe MDL2 Assets");

    public static bool HasIconFont =>
        InstalledFamilies.Contains("Segoe Fluent Icons") || InstalledFamilies.Contains("Segoe MDL2 Assets");

    public static GraphicsPath RoundRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Title bar that matches the palette (Windows 11; ignored on older builds).</summary>
    public static void ApplyTitleBar(IntPtr window)
    {
        Palette palette = Current;
        SetAttribute(window, DwmUseImmersiveDarkMode, palette.IsDark ? 1 : 0);
        if (!SystemInformation.HighContrast)
        {
            SetAttribute(window, DwmCaptionColor, ColorTranslator.ToWin32(palette.Window));
            SetAttribute(window, DwmTextColor, ColorTranslator.ToWin32(palette.Text));
        }
    }

    /// <summary>Rounded corners and a themed border for borderless windows (Windows 11).</summary>
    public static void ApplyRoundedCorners(IntPtr window)
    {
        SetAttribute(window, DwmWindowCornerPreference, DwmCornerRound);
        if (!SystemInformation.HighContrast)
        {
            SetAttribute(window, DwmBorderColor, ColorTranslator.ToWin32(Current.Line));
        }
    }

    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const int DwmCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private static void SetAttribute(IntPtr window, int attribute, int value)
    {
        try
        {
            DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            // Cosmetic only.
        }
    }

    private static Font Get(float points, params string[] families)
    {
        string family = families.FirstOrDefault(InstalledFamilies.Contains) ?? SystemFonts.MessageBoxFont.FontFamily.Name;
        string key = family + "|" + points.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Fonts.TryGetValue(key, out Font? font))
        {
            font = new Font(family, points, FontStyle.Regular, GraphicsUnit.Point);
            Fonts[key] = font;
        }
        return font;
    }

    private static HashSet<string> LoadInstalledFamilies()
    {
        using var collection = new InstalledFontCollection();
        return new HashSet<string>(collection.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
    }

    private static float ReadSystemScale()
    {
        using Graphics graphics = Graphics.FromHwnd(IntPtr.Zero);
        return graphics.DpiX / 96f;
    }

    private static Palette Build()
    {
        if (SystemInformation.HighContrast)
        {
            return new Palette
            {
                IsDark = SystemColors.Window.GetBrightness() < 0.5f,
                Window = SystemColors.Window,
                Surface = SystemColors.Window,
                SurfaceHover = SystemColors.Highlight,
                Line = SystemColors.WindowText,
                Text = SystemColors.WindowText,
                Muted = SystemColors.GrayText,
                Brand = SystemColors.Highlight,
                BrandHover = SystemColors.Highlight,
                BrandText = SystemColors.HighlightText,
                Success = SystemColors.WindowText,
                Warning = SystemColors.WindowText,
                Danger = SystemColors.WindowText,
            };
        }

        if (AppsUseLightTheme())
        {
            return new Palette
            {
                IsDark = false,
                Window = Hex(0xF5F8FB),
                Surface = Hex(0xFFFFFF),
                SurfaceHover = Hex(0xE9EFF5),
                Line = Hex(0xD5DEE7),
                Text = Hex(0x13202C),
                Muted = Hex(0x5A6B7C),
                Brand = Hex(0x0057B8),
                BrandHover = Hex(0x0A6AD6),
                BrandText = Hex(0xFFFFFF),
                Success = Hex(0x0E9F6E),
                Warning = Hex(0xB7791F),
                Danger = Hex(0xC5342B),
            };
        }

        return new Palette
        {
            IsDark = true,
            Window = Hex(0x0F1A24),
            Surface = Hex(0x172533),
            SurfaceHover = Hex(0x203244),
            Line = Hex(0x2A3D50),
            Text = Hex(0xEDF2F7),
            Muted = Hex(0x93A4B5),
            Brand = Hex(0x4AA3FF),
            BrandHover = Hex(0x6BB4FF),
            BrandText = Hex(0x04121F),
            Success = Hex(0x34C98E),
            Warning = Hex(0xF2A93B),
            Danger = Hex(0xFF7A70),
        };
    }

    private static Color Hex(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    private static bool AppsUseLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            // Missing value (older Windows) means the classic light theme.
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
        {
            return true;
        }
    }
}

/// <summary>Context menu drawn with the app palette.</summary>
internal sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly Palette _palette = Theme.Current;

    public ThemedMenuRenderer()
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_palette.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // No icon gutter.
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(_palette.Line);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        using (var background = new SolidBrush(_palette.Surface))
        {
            e.Graphics.FillRectangle(background, bounds);
        }

        bool highlighted = e.Item.Enabled && (e.Item.Selected || e.Item.Pressed);
        if (!highlighted)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var inner = new RectangleF(Theme.Px(4), 1, bounds.Width - Theme.Px(8), bounds.Height - 2);
        using GraphicsPath path = Theme.RoundRect(inner, Theme.Px(4));
        using var hover = new SolidBrush(_palette.SurfaceHover);
        e.Graphics.FillPath(hover, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        bool highlighted = e.Item.Enabled && (e.Item.Selected || e.Item.Pressed);
        e.TextColor = !e.Item.Enabled
            ? _palette.Muted
            : highlighted && SystemInformation.HighContrast ? _palette.BrandText : _palette.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle box = e.ImageRectangle;
        float centerX = box.X + box.Width / 2f;
        float centerY = box.Y + box.Height / 2f;
        float unit = Theme.Px(4);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(SystemInformation.HighContrast ? _palette.Text : _palette.Brand, Theme.Px(2))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        e.Graphics.DrawLines(pen, new[]
        {
            new PointF(centerX - unit, centerY),
            new PointF(centerX - unit / 3, centerY + unit * 0.7f),
            new PointF(centerX + unit, centerY - unit * 0.8f),
        });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is { Enabled: true } ? _palette.Text : _palette.Muted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(_palette.Line);
        e.Graphics.DrawLine(pen, Theme.Px(10), y, e.Item.Width - Theme.Px(10), y);
    }
}
