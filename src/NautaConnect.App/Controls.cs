using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NautaConnect.App;

internal enum ButtonKind
{
    /// <summary>The one main action of a surface.</summary>
    Primary,
    /// <summary>Outlined alternative action.</summary>
    Secondary,
    /// <summary>Text-only action that highlights on hover.</summary>
    Ghost,
    /// <summary>Small pill for a preset choice.</summary>
    Chip,
}

/// <summary>Rounded, palette-drawn button. Keeps the standard keyboard and dialog behavior.</summary>
internal sealed class FlatButton : Button
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    private bool _hover;
    private bool _down;

    public FlatButton(ButtonKind kind, string text, string? glyph = null)
    {
        Kind = kind;
        Glyph = Theme.HasIconFont ? glyph : null;
        Text = text;
        Font = kind == ButtonKind.Primary ? Theme.Semibold() : Theme.Body(kind == ButtonKind.Chip ? 9f : 9.75f);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        UseMnemonic = false;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Size = GetPreferredSize(Size.Empty);
    }

    public ButtonKind Kind { get; }

    /// <summary>Optional icon-font character drawn before the text.</summary>
    public string? Glyph { get; }

    /// <summary>Draws the glyph after the text instead of before it.</summary>
    public bool GlyphTrailing { get; set; }

    private Font GlyphFont => Theme.Icons(Kind == ButtonKind.Primary ? 11f : 10.5f);

    public override Size GetPreferredSize(Size proposedSize)
    {
        int height = Theme.Px(Kind == ButtonKind.Primary ? 40 : Kind == ButtonKind.Chip ? 28 : 32);
        int padding = Theme.Px(Kind == ButtonKind.Chip ? 11 : Kind == ButtonKind.Ghost ? 10 : 18);
        return new Size(ContentWidth() + 2 * padding, height);
    }

    private int ContentWidth()
    {
        int width = Text.Length == 0 ? 0 : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags).Width;
        if (Glyph != null)
        {
            width += TextRenderer.MeasureText(Glyph, GlyphFont, Size.Empty, TextFlags).Width;
            if (Text.Length > 0)
            {
                width += Theme.Px(7);
            }
        }
        return width;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _down = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _down = e.Button == MouseButtons.Left;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _down = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette palette = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color fill;
        Color text;
        Color? border = null;
        if (!Enabled)
        {
            fill = Kind == ButtonKind.Ghost ? Color.Transparent : palette.Surface;
            text = palette.Muted;
            border = Kind == ButtonKind.Ghost ? null : palette.Line;
        }
        else if (Kind == ButtonKind.Primary)
        {
            fill = _down ? palette.Brand : _hover ? palette.BrandHover : palette.Brand;
            text = palette.BrandText;
        }
        else if (Kind == ButtonKind.Ghost)
        {
            fill = _hover || _down ? palette.SurfaceHover : Color.Transparent;
            text = SystemInformation.HighContrast && (_hover || _down) ? palette.BrandText : palette.Text;
        }
        else
        {
            fill = _hover || _down ? palette.SurfaceHover : palette.Surface;
            text = SystemInformation.HighContrast && (_hover || _down) ? palette.BrandText : palette.Text;
            border = palette.Line;
        }

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        float radius = Kind == ButtonKind.Chip ? Height / 2f : Theme.Px(6);
        using (GraphicsPath shape = Theme.RoundRect(bounds, radius))
        {
            if (fill.A > 0)
            {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, shape);
            }
            if (border.HasValue)
            {
                using var pen = new Pen(border.Value);
                g.DrawPath(pen, shape);
            }
            if (Focused && ShowFocusCues)
            {
                using var focus = new Pen(Kind == ButtonKind.Primary ? palette.Text : palette.Brand, Theme.Px(2));
                g.DrawPath(focus, shape);
            }
        }

        int gap = Theme.Px(7);
        Size glyphSize = Glyph == null ? Size.Empty : TextRenderer.MeasureText(Glyph, GlyphFont, Size.Empty, TextFlags);
        int glyphSpace = Glyph == null ? 0 : glyphSize.Width + (Text.Length > 0 ? gap : 0);
        Size textSize = Text.Length == 0 ? Size.Empty : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags);

        // Text that does not fit the button is cut with an ellipsis.
        int textWidth = Math.Min(textSize.Width, Math.Max(0, Width - 2 * Theme.Px(8) - glyphSpace));
        int x = (Width - textWidth - glyphSpace) / 2;
        if (Glyph != null && !GlyphTrailing)
        {
            TextRenderer.DrawText(g, Glyph, GlyphFont, new Point(x, (Height - glyphSize.Height) / 2 + 1), text, TextFlags);
            x += glyphSpace;
        }
        if (Text.Length > 0)
        {
            var area = new Rectangle(x, (Height - textSize.Height) / 2, textWidth, textSize.Height);
            TextFormatFlags flags = textWidth < textSize.Width ? TextFlags | TextFormatFlags.EndEllipsis : TextFlags;
            TextRenderer.DrawText(g, Text, Font, area, text, flags);
            x += textWidth + gap;
        }
        if (Glyph != null && GlyphTrailing)
        {
            TextRenderer.DrawText(g, Glyph, GlyphFont, new Point(x, (Height - glyphSize.Height) / 2 + 1), text, TextFlags);
        }
    }
}

/// <summary>
/// One saved account: a radio button (the checked one connects next) with
/// buttons to change its password and to remove it.
/// </summary>
internal sealed class AccountRow : RadioButton
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

    private readonly FlatButton _edit;
    private readonly FlatButton _remove;

    public AccountRow(string account, int logicalWidth, string editName, string removeName, Action edit, Action remove)
    {
        Account = account;
        Text = account;
        Font = Theme.Body(10f);
        AutoSize = false;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        BackColor = Theme.Current.Surface;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Size = new Size(Theme.Px(logicalWidth), Theme.Px(42));

        _edit = MakeAction("\uE70F", "✎", editName + ": " + account, edit);
        _remove = MakeAction("\uE74D", "✕", removeName + ": " + account, remove);
        int top = (Height - _edit.Height) / 2;
        _remove.Location = new Point(Width - Theme.Px(6) - _remove.Width, top);
        _edit.Location = new Point(_remove.Left - _edit.Width, top);
        Controls.Add(_edit);
        Controls.Add(_remove);
    }

    public string Account { get; }

    private static FlatButton MakeAction(string glyph, string fallback, string name, Action action)
    {
        var button = new FlatButton(ButtonKind.Ghost, Theme.HasIconFont ? string.Empty : fallback, glyph)
        {
            AccessibleName = name,
        };
        button.Size = new Size(Theme.Px(32), Theme.Px(30));
        button.Click += (_, _) => action();
        return button;
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void OnEnter(EventArgs e)
    {
        // A radio button selects itself when focus enters it. Focus that lands on
        // one of the row's own buttons must not select the account.
        if (_edit.Focused || _remove.Focused)
        {
            return;
        }
        base.OnEnter(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette palette = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float stroke = Checked ? Theme.Px(2) : 1;
        var bounds = new RectangleF(stroke / 2, stroke / 2, Width - stroke, Height - stroke);
        using (GraphicsPath shape = Theme.RoundRect(bounds, Theme.Px(6)))
        {
            using var surface = new SolidBrush(palette.Surface);
            g.FillPath(surface, shape);
            using var line = new Pen(Checked ? palette.Brand : palette.Line, stroke);
            g.DrawPath(line, shape);
        }

        int ring = Theme.Px(16);
        var mark = new RectangleF(Theme.Px(13), (Height - ring) / 2f, ring, ring);
        if (Checked)
        {
            using var on = new SolidBrush(palette.Brand);
            g.FillEllipse(on, mark);
            using var dot = new SolidBrush(palette.BrandText);
            g.FillEllipse(dot, RectangleF.Inflate(mark, -Theme.Px(5), -Theme.Px(5)));
        }
        else
        {
            using var off = new Pen(palette.Muted, 1.4f);
            g.DrawEllipse(off, mark);
        }
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(palette.Text, 1.4f);
            g.DrawEllipse(focus, RectangleF.Inflate(mark, Theme.Px(3), Theme.Px(3)));
        }

        int textLeft = (int)mark.Right + Theme.Px(10);
        int textHeight = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags).Height;
        var area = new Rectangle(textLeft, (Height - textHeight) / 2, Math.Max(0, _edit.Left - Theme.Px(6) - textLeft), textHeight);
        TextRenderer.DrawText(g, Text, Font, area, palette.Text, TextFlags);
    }
}

/// <summary>On/off switch with a label; a check box underneath, so keyboard and accessibility work as usual.</summary>
internal sealed class ToggleSwitch : CheckBox
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    public ToggleSwitch(string text)
    {
        Text = text;
        Font = Theme.Body();
        AutoSize = false;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Size = GetPreferredSize(Size.Empty);
    }

    private static int TrackWidth => Theme.Px(40);
    private static int TrackHeight => Theme.Px(20);

    public override Size GetPreferredSize(Size proposedSize)
    {
        int textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags).Width;
        return new Size(TrackWidth + Theme.Px(12) + textWidth + Theme.Px(4), Theme.Px(30));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette palette = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var track = new RectangleF(1, (Height - TrackHeight) / 2f, TrackWidth - 2, TrackHeight);
        using (GraphicsPath shape = Theme.RoundRect(track, TrackHeight / 2f))
        {
            if (Checked)
            {
                using var on = new SolidBrush(palette.Brand);
                g.FillPath(on, shape);
            }
            else
            {
                using var off = new Pen(palette.Muted, 1.4f);
                g.DrawPath(off, shape);
            }
            if (Focused && ShowFocusCues)
            {
                RectangleF ring = RectangleF.Inflate(track, Theme.Px(2), Theme.Px(2));
                ring.X = Math.Max(0, ring.X);
                using GraphicsPath ringShape = Theme.RoundRect(ring, ring.Height / 2f);
                using var focus = new Pen(palette.Text, 1.4f);
                g.DrawPath(focus, ringShape);
            }
        }

        float knob = TrackHeight - Theme.Px(8);
        float knobX = Checked ? track.Right - knob - Theme.Px(4) : track.X + Theme.Px(4);
        using (var knobBrush = new SolidBrush(Checked ? palette.BrandText : palette.Muted))
        {
            g.FillEllipse(knobBrush, knobX, track.Y + Theme.Px(4), knob, knob);
        }

        Size textSize = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFlags);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            new Point(TrackWidth + Theme.Px(12), (Height - textSize.Height) / 2),
            Enabled ? palette.Text : palette.Muted,
            TextFlags);
    }
}

/// <summary>Row of mutually exclusive choices; replaces a drop-down for short lists.</summary>
internal sealed class SegmentedControl : Control
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    private readonly string[] _items;
    private int _selectedIndex;
    private int _hoverIndex = -1;

    public SegmentedControl(string[] items)
    {
        _items = items;
        Font = Theme.Body(9.25f);
        TabStop = true;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Grouping;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable,
            true);

        int widest = 0;
        foreach (string item in items)
        {
            widest = Math.Max(widest, TextRenderer.MeasureText(item, Font, Size.Empty, TextFlags).Width);
        }
        Size = new Size((widest + Theme.Px(26)) * items.Length + 2, Theme.Px(32));
    }

    public event EventHandler? SelectedIndexChanged;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Max(0, Math.Min(_items.Length - 1, value));
            if (clamped == _selectedIndex)
            {
                return;
            }
            _selectedIndex = clamped;
            AccessibleDescription = _items[clamped];
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private float SegmentWidth => (Width - 2f) / _items.Length;

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left)
        {
            SelectedIndex--;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right)
        {
            SelectedIndex++;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            SelectedIndex = (int)((e.X - 1) / SegmentWidth);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int index = (int)((e.X - 1) / SegmentWidth);
        if (index != _hoverIndex)
        {
            _hoverIndex = index;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette palette = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (GraphicsPath shape = Theme.RoundRect(outer, Theme.Px(6)))
        {
            using var surface = new SolidBrush(palette.Surface);
            g.FillPath(surface, shape);
            using var line = new Pen(Focused && ShowFocusCues ? palette.Brand : palette.Line, Focused && ShowFocusCues ? Theme.Px(2) : 1);
            g.DrawPath(line, shape);
        }

        for (int i = 0; i < _items.Length; i++)
        {
            var segment = new RectangleF(1 + i * SegmentWidth, 1, SegmentWidth, Height - 2);
            bool selected = i == _selectedIndex;
            Color text = Enabled ? palette.Text : palette.Muted;

            if (selected || (Enabled && i == _hoverIndex))
            {
                RectangleF pill = RectangleF.Inflate(segment, -Theme.Px(3), -Theme.Px(3));
                using GraphicsPath pillShape = Theme.RoundRect(pill, Theme.Px(4));
                Color fill = !selected ? palette.SurfaceHover : Enabled ? palette.Brand : palette.Line;
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, pillShape);
                if (selected && Enabled)
                {
                    text = palette.BrandText;
                }
            }

            Size size = TextRenderer.MeasureText(_items[i], Font, Size.Empty, TextFlags);
            var origin = new Point(
                (int)(segment.X + (segment.Width - size.Width) / 2),
                (int)(segment.Y + (segment.Height - size.Height) / 2));
            TextRenderer.DrawText(g, _items[i], Font, origin, text, TextFlags);
        }
    }
}

/// <summary>Single-line text field with a rounded border that turns to the brand color on focus.</summary>
internal sealed class InputBox : Control
{
    private const int EmSetCueBanner = 0x1501;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

    public InputBox(int logicalWidth, bool password = false)
    {
        Palette palette = Theme.Current;
        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = palette.Surface,
            ForeColor = palette.Text,
            Font = Theme.Body(10f),
            UseSystemPasswordChar = password,
        };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);

        TabStop = false;
        Margin = Padding.Empty;
        Cursor = Cursors.IBeam;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Size = new Size(Theme.Px(logicalWidth), Theme.Px(36));
    }

    public TextBox Box { get; }

    /// <summary>Placeholder shown while the field is empty.</summary>
    public void SetPlaceholder(string text)
    {
        SendMessage(Box.Handle, EmSetCueBanner, (IntPtr)1, text);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        int inset = Theme.Px(11);
        Box.SetBounds(inset, (Height - Box.PreferredHeight) / 2, Width - 2 * inset, Box.PreferredHeight);
    }

    protected override void OnClick(EventArgs e)
    {
        Box.Focus();
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette palette = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        bool focused = Box.Focused;
        float stroke = focused ? Theme.Px(2) : 1;
        var bounds = new RectangleF(stroke / 2, stroke / 2, Width - stroke, Height - stroke);
        using GraphicsPath shape = Theme.RoundRect(bounds, Theme.Px(6));
        using var surface = new SolidBrush(palette.Surface);
        g.FillPath(surface, shape);
        using var line = new Pen(focused ? palette.Brand : palette.Line, stroke);
        g.DrawPath(line, shape);
    }
}
