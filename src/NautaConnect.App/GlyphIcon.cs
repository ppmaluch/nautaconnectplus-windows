using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NautaConnect.App;

/// <summary>
/// Draws the NautaConnect glyph (path data from assets/icon.svg) at any size,
/// so the tray icon follows the DPI and the taskbar theme without image files.
/// </summary>
public static class GlyphIcon
{
    // Absolute M/C/L/Z path from assets/icon.svg.
    private const string PathData =
        "M143.376,353.91C138.2,353.65 73.374,361.267 48.972,324.144C8.005,261.819 119.007,184.283 122.522,184.183" +
        "C126.634,184.067 118.882,189.058 116.239,191.182C115.723,191.597 111.544,194.735 111.135,195.042" +
        "C64.837,229.811 33.523,295.711 103.63,320.036C106.722,321.109 108.886,321.55 107.679,318.439" +
        "C101.363,302.163 102.692,271.573 114.7,253.626C146.936,205.445 222.092,218.76 245.403,208.288" +
        "C248.319,206.978 261.678,200.978 255.203,169.553C250.703,147.716 225.852,139.885 196.473,146.384" +
        "C167.884,152.709 158.03,164.027 155.487,164.437C153.988,164.679 154.298,158.975 154.325,158.491" +
        "C155.633,134.445 153.771,134.466 154.277,132.444C154.906,129.931 173.145,121.561 188.578,115.699" +
        "C207.693,108.438 247.881,101.491 278.551,109.31C289.884,112.199 290.024,111.652 302.453,109.28" +
        "C344.284,101.297 412.654,108.32 391.494,176.498C386.324,193.154 370.08,216.712 361.421,226.43" +
        "C330.075,261.612 326.713,260.037 310.52,274.536C306.702,277.954 300.412,310.288 302.625,319.474" +
        "C307.884,341.305 331.565,326.112 332.739,330.411C333.067,331.611 330.455,344.887 330.219,345.382" +
        "C328.251,349.523 309.84,353.539 308.533,353.722C267.392,359.477 252.607,351.224 239.303,324.599" +
        "C237.655,321.3 234.94,326.738 230.516,331.515C193.266,371.737 151.665,354.264 143.376,353.91" +
        "L142.442,351.621C159.818,352.501 210.286,340.091 267.218,304.059C270.553,301.949 303.657,280.997 307.317,275.313" +
        "C310.645,270.145 312.668,253.621 317.06,240.402C318.795,235.18 314.617,239.296 314.459,239.452" +
        "C309.584,244.255 279.73,270.838 241.363,292.259C230.669,298.23 230.162,298.354 229.74,297.428" +
        "C229.644,297.216 231.536,292.583 238.001,268.383C238.7,265.765 244.99,242.219 246.094,235.499" +
        "C246.448,233.342 244.957,234.453 235.511,234.735C210.316,235.487 169.189,248.728 175.861,299.444" +
        "C177.01,308.185 186.036,315.402 185.373,316.397C184.582,317.583 158.295,323.224 153.506,323.572" +
        "C150.215,323.811 130.405,326.122 113.449,322.818C108.02,321.76 112.023,326.718 112.031,326.734" +
        "C122.031,345.268 139.441,350.686 142.442,351.621L143.376,353.91L320.499,233.498" +
        "C332.04,220.354 360.192,193.1 361.531,158.501C363.211,115.112 302.843,116.015 301.58,117.587" +
        "C298.999,120.8 332.836,127.464 328.356,185.489C327.438,197.38 322.112,222.67 319.252,232.569" +
        "C318.695,234.496 319.966,233.468 320.499,233.498L143.376,353.91Z";

    // Bounds of the path in its own coordinates.
    private const float MinX = 8.01f;
    private const float MinY = 101.3f;
    private const float GlyphWidth = 404.65f;
    private const float GlyphHeight = 270.44f;

    private static readonly Regex Token = new(@"([MCLZ])|(-?\d+(?:\.\d+)?)", RegexOptions.Compiled);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>Glyph in <paramref name="color"/> on a transparent square bitmap.</summary>
    public static Bitmap Render(int size, Color color, Color? tileColor = null)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.Clear(Color.Transparent);

        float inset = size * 0.03f;
        if (tileColor.HasValue)
        {
            using GraphicsPath tile = RoundedSquare(size, size * 0.22f);
            using var tileBrush = new SolidBrush(tileColor.Value);
            graphics.FillPath(tileBrush, tile);
            inset = size * 0.14f;
        }

        using GraphicsPath glyph = BuildPath(new RectangleF(inset, inset, size - 2 * inset, size - 2 * inset));
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, glyph);
        return bitmap;
    }

    /// <summary>An icon that owns its handle (safe to dispose normally).</summary>
    public static Icon CreateIcon(int size, Color color)
    {
        using Bitmap bitmap = Render(size, color);
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    /// <summary>Writes the application icon (white glyph on a blue tile) as a multi-size .ico.</summary>
    public static void SaveIco(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = new List<byte[]>();
        foreach (int size in sizes)
        {
            using Bitmap bitmap = Render(size, Color.White, Color.FromArgb(0, 92, 185));
            using var png = new MemoryStream();
            bitmap.Save(png, ImageFormat.Png);
            images.Add(png.ToArray());
        }

        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(file);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);

        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (byte[] image in images)
        {
            writer.Write(image);
        }
    }

    private static GraphicsPath BuildPath(RectangleF target)
    {
        float scale = Math.Min(target.Width / GlyphWidth, target.Height / GlyphHeight);
        float offsetX = target.X + (target.Width - GlyphWidth * scale) / 2;
        float offsetY = target.Y + (target.Height - GlyphHeight * scale) / 2;

        PointF Map(float x, float y) => new(offsetX + (x - MinX) * scale, offsetY + (y - MinY) * scale);

        var path = new GraphicsPath(FillMode.Alternate);
        var numbers = new List<float>();
        char command = ' ';
        PointF current = PointF.Empty;

        void Flush()
        {
            switch (command)
            {
                case 'M':
                    path.StartFigure();
                    current = Map(numbers[0], numbers[1]);
                    break;
                case 'L':
                {
                    PointF next = Map(numbers[0], numbers[1]);
                    path.AddLine(current, next);
                    current = next;
                    break;
                }
                case 'C':
                {
                    PointF c1 = Map(numbers[0], numbers[1]);
                    PointF c2 = Map(numbers[2], numbers[3]);
                    PointF end = Map(numbers[4], numbers[5]);
                    path.AddBezier(current, c1, c2, end);
                    current = end;
                    break;
                }
                case 'Z':
                    path.CloseFigure();
                    break;
            }
            numbers.Clear();
        }

        foreach (Match match in Token.Matches(PathData))
        {
            if (match.Groups[1].Success)
            {
                if (command != ' ')
                {
                    Flush();
                }
                command = match.Groups[1].Value[0];
            }
            else
            {
                numbers.Add(float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
            }
        }
        Flush();
        return path;
    }

    private static GraphicsPath RoundedSquare(float size, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(size - d, 0, d, d, 270, 90);
        path.AddArc(size - d, size - d, d, d, 0, 90);
        path.AddArc(0, size - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
