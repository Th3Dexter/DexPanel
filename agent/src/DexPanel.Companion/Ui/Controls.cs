using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DexPanel.Companion.Ui;

/// <summary>Base for the owner-drawn controls: double-buffered, redrawn on resize, sizes in 96-dpi units.</summary>
internal abstract class DrawnControl : Control
{
    protected DrawnControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = Theme.Body;
        ForeColor = Theme.Text;
    }

    protected float Px(float logical) => logical * DeviceDpi / 96f;

    protected bool Hovered { get; private set; }
    protected bool Pressed { get; private set; }

    protected Color Behind => Parent?.BackColor ?? Theme.Background;

    protected static Graphics Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        return g;
    }

    protected override void OnMouseEnter(EventArgs e) { Hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hovered = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
}

/// <summary>A rounded surface that groups related things (with an optional heading).</summary>
internal sealed class Card : Panel
{
    private string? _heading;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Heading { get => _heading; set { _heading = value; Invalidate(); } }

    public Card(string? heading = null)
    {
        _heading = heading;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Padding = new Padding(20, heading is null ? 18 : 50, 20, 18);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        if (e.Control is not Card) e.Control!.BackColor = Theme.Surface;
        base.OnControlAdded(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var radius = 12f * DeviceDpi / 96f;
        Theme.FillRounded(g, Theme.Surface, r, radius);
        Theme.DrawRounded(g, Color.FromArgb(30, 30, 33), r, radius);
        if (_heading is not null)
        {
            var s = DeviceDpi / 96f;
            TextRenderer.DrawText(g, _heading, Theme.Heading, new Point((int)(20 * s), (int)(17 * s)), Theme.Text, Theme.Surface);
        }
    }
}

/// <summary>Lays its children out top to bottom, full width, each at its own height, with a gap; scrolls.</summary>
internal class Stack : Panel
{
    private readonly int _gap;

    public Stack(int gap = 16)
    {
        _gap = gap;
        AutoScroll = true;
        BackColor = Theme.Background;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var s = DeviceDpi / 96f;
        var y = Padding.Top + AutoScrollPosition.Y;
        var width = ClientSize.Width - Padding.Horizontal;
        foreach (Control c in Controls)
        {
            if (!c.Visible) continue;
            c.SetBounds(Padding.Left, y, width, c.Height);
            y += c.Height + (int)(_gap * s);
        }
        AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y - (int)(_gap * s) + Padding.Bottom);
        base.OnLayout(levent);
    }
}

internal enum ButtonKind { Primary, Secondary, Subtle, Danger }

/// <summary>Rounded button with an optional icon glyph; icon-only when it has no text.</summary>
internal sealed class PillButton : DrawnControl
{
    private ButtonKind _kind;
    private string? _glyph;

    public PillButton(string text, string? glyph = null, ButtonKind kind = ButtonKind.Secondary)
    {
        Text = text;
        _glyph = glyph;
        _kind = kind;
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = 34;
        Width = 40;
        AutoSize = true;
        Margin = new Padding(0, 0, 8, 0);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonKind Kind { get => _kind; set { _kind = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Glyph { get => _glyph; set { _glyph = value; Invalidate(); PerformLayout(); } }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var h = (int)Px(34);
        if (Text.Length == 0) return new Size(h, h);
        var w = TextRenderer.MeasureText(Text, Theme.Strong).Width + (int)Px(_glyph is null ? 28 : 50);
        return new Size(w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var (fill, fore) = _kind switch
        {
            ButtonKind.Primary => (Theme.Accent, Color.White),
            ButtonKind.Danger => (Color.FromArgb(70, 28, 26), Theme.Red),
            ButtonKind.Subtle => (Behind, Theme.Text),
            _ => (Theme.Raised, Theme.Text),
        };
        if (!Enabled) (fill, fore) = (_kind == ButtonKind.Subtle ? Behind : Theme.Raised, Theme.Faint);
        else if (Pressed) fill = Theme.Mix(fill, Color.Black, 0.18f);
        else if (Hovered) fill = _kind == ButtonKind.Subtle ? Theme.Raised : Theme.Mix(fill, Color.White, 0.08f);

        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        var radius = Px(8);
        Theme.FillRounded(g, fill, r, radius);
        if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Accent, RectangleF.Inflate(r, -1, -1), radius, Px(2));

        if (Text.Length == 0)
        {
            TextRenderer.DrawText(g, _glyph, Theme.Icons(10.5f), ClientRectangle, fore, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }
        var x = (int)Px(14);
        if (_glyph is not null)
        {
            var gr = new Rectangle(x, 0, (int)Px(16), Height);
            TextRenderer.DrawText(g, _glyph, Theme.Icons(10f), gr, fore, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += (int)Px(24);
        }
        TextRenderer.DrawText(g, Text, Theme.Strong, new Rectangle(x, 0, Width - x - (int)Px(10), Height), fore, fill,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }
}

/// <summary>An on/off switch.</summary>
internal sealed class ToggleSwitch : DrawnControl
{
    private bool _checked;
    private float _knob;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };

    public event EventHandler? Toggled;

    public ToggleSwitch()
    {
        Size = new Size(52, 30);
        TabStop = true;
        Cursor = Cursors.Hand;
        _anim.Tick += (_, _) =>
        {
            var target = _checked ? 1f : 0f;
            _knob += Math.Sign(target - _knob) * 0.2f;
            if (Math.Abs(target - _knob) < 0.2f) { _knob = target; _anim.Stop(); }
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            if (IsHandleCreated && Visible) _anim.Start();
            else _knob = value ? 1 : 0;
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (!Enabled) return;
        Checked = !Checked;
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        var track = Theme.Mix(Theme.Hover, Theme.Green, _knob);
        if (!Enabled) track = Theme.Mix(track, Behind, 0.5f);
        Theme.FillRounded(g, track, r, r.Height / 2);
        if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Accent, r, r.Height / 2, Px(2));
        var d = r.Height - Px(6);
        var x = r.X + Px(3) + (r.Width - d - Px(6)) * _knob;
        using var knob = new SolidBrush(Enabled ? Color.White : Theme.Muted);
        g.FillEllipse(knob, x, r.Y + Px(3), d, d);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A text field: borderless TextBox inside a rounded, focus-highlighted frame.</summary>
internal sealed class InputBox : DrawnControl
{
    public TextBox Box { get; } = new()
    {
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Raised,
        ForeColor = Theme.Text,
        Font = Theme.Body,
    };

    public InputBox(string? placeholder = null, Font? font = null)
    {
        Height = 36;
        if (font is not null) Box.Font = font;
        if (placeholder is not null) Box.PlaceholderText = placeholder;
        Controls.Add(Box);
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Box.TextChanged += (_, _) => OnTextChanged(EventArgs.Empty);
        Cursor = Cursors.IBeam;
        Margin = new Padding(0, 0, 8, 0);
    }

    [AllowNull]
    public override string Text { get => Box.Text; set => Box.Text = value; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Recording { get; set; }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var pad = (int)Px(11);
        Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Width - pad * 2, Box.PreferredHeight);
        base.OnLayout(levent);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Box.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Theme.FillRounded(g, Theme.Raised, r, Px(8));
        var border = Recording ? Theme.Red : Box.Focused ? Theme.Accent : Theme.Border;
        Theme.DrawRounded(g, border, r, Px(8), Box.Focused || Recording ? Px(1.5f) : 1f);
    }
}

/// <summary>Left-side navigation entry.</summary>
internal sealed class NavItem : DrawnControl
{
    private readonly string _glyph;
    private bool _selected;

    public NavItem(string text, string glyph)
    {
        Text = text;
        _glyph = glyph;
        Height = 40;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var fill = _selected ? Theme.Raised : Hovered ? Color.FromArgb(26, 26, 29) : Behind;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        Theme.FillRounded(g, fill, r, Px(8));
        if (_selected) Theme.FillRounded(g, Theme.Accent, new RectangleF(0, Height * 0.3f, Px(3), Height * 0.4f), Px(1.5f));
        if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Accent, r, Px(8));
        var fore = _selected ? Theme.Text : Theme.Muted;
        TextRenderer.DrawText(g, _glyph, Theme.Icons(11f), new Rectangle((int)Px(14), 0, (int)Px(20), Height), fore, fill,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Text, _selected ? Theme.Strong : Theme.Body, new Rectangle((int)Px(46), 0, Width - (int)Px(50), Height), fore, fill,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>A row of mutually exclusive choices (like iOS's segmented control).</summary>
internal sealed class Segmented : DrawnControl
{
    private readonly (string Text, string Glyph)[] _items;
    private int _selected = -1;
    private int _hover = -1;

    public event EventHandler? SelectedIndexChanged;

    public Segmented(params (string Text, string Glyph)[] items)
    {
        _items = items;
        Height = 38;
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private int At(int x) => Math.Clamp(x * _items.Length / Math.Max(1, Width), 0, _items.Length - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = At(e.X);
        if (h != _hover) { _hover = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        Focus();
        SelectedIndex = At(e.X);
        base.OnMouseClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left && _selected > 0) SelectedIndex--;
        if (e.KeyCode == Keys.Right && _selected < _items.Length - 1) SelectedIndex++;
        base.OnKeyDown(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var outer = new RectangleF(0, 0, Width - 1, Height - 1);
        Theme.FillRounded(g, Theme.Raised, outer, Px(9));
        var w = (Width - Px(6)) / _items.Length;
        for (var i = 0; i < _items.Length; i++)
        {
            var seg = new RectangleF(Px(3) + i * w, Px(3), w, Height - Px(6) - 1);
            var fill = i == _selected ? Theme.Hover : i == _hover ? Color.FromArgb(38, 38, 42) : Theme.Raised;
            if (fill != Theme.Raised) Theme.FillRounded(g, fill, seg, Px(7));
            var fore = i == _selected ? Theme.Text : Theme.Muted;
            var label = _items[i].Text;
            var textW = TextRenderer.MeasureText(label, Theme.Strong).Width;
            var total = textW + (int)Px(22);
            var x = (int)(seg.X + (seg.Width - total) / 2);
            var rowRect = new Rectangle(x, (int)seg.Y, (int)Px(16), (int)seg.Height);
            TextRenderer.DrawText(g, _items[i].Glyph, Theme.Icons(10f), rowRect, fore, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, label, Theme.Strong, new Rectangle(x + (int)Px(22), (int)seg.Y, textW + 4, (int)seg.Height), fore, fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        if (Focused && ShowFocusCues) Theme.DrawRounded(g, Theme.Accent, outer, Px(9));
    }
}

/// <summary>Colour choice: none, a few presets, or any colour.</summary>
internal sealed class Swatches : DrawnControl
{
    public static readonly string[] Presets = ["#0A84FF", "#5865F2", "#BF5AF2", "#FF375F", "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#1DB954", "#64D2FF"];

    private string? _value;
    private int _hover = -2;

    /// <summary>Raised when the user picks; the value is "#RRGGBB" or null (no colour).</summary>
    public event Action<string?>? Picked;

    public Swatches()
    {
        Height = 32;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Value { get => _value; set { _value = value; Invalidate(); } }

    // Slots: 0 = none, 1..n = presets, n+1 = custom.
    private static int Slots => Presets.Length + 2;
    private float Step => Px(34);

    private int At(int x) => x / (int)Step is var i && i < Slots ? i : -2;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = At(e.X);
        if (h != _hover) { _hover = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -2; base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var i = At(e.X);
        if (i == 0) Pick(null);
        else if (i >= 1 && i <= Presets.Length) Pick(Presets[i - 1]);
        else if (i == Slots - 1)
        {
            using var dlg = new ColorDialog { FullOpen = true, Color = Theme.ParseHex(_value) ?? Theme.Accent };
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK) Pick($"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}");
        }
        base.OnMouseClick(e);
    }

    private void Pick(string? hex)
    {
        Value = hex;
        Picked?.Invoke(hex);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var d = Px(24);
        var isPreset = _value is not null && Presets.Contains(_value, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Slots; i++)
        {
            var cx = i * Step + Step / 2;
            var circle = new RectangleF(cx - d / 2, (Height - d) / 2, d, d);
            var selected = i == 0 ? _value is null
                : i <= Presets.Length ? string.Equals(_value, Presets[i - 1], StringComparison.OrdinalIgnoreCase)
                : _value is not null && !isPreset;
            if (selected || i == _hover)
            {
                using var ring = new Pen(selected ? Theme.Text : Theme.Faint, Px(2));
                g.DrawEllipse(ring, RectangleF.Inflate(circle, Px(3.5f), Px(3.5f)));
            }
            if (i == 0)
            {
                using var pen = new Pen(Theme.Muted, Px(1.5f));
                g.DrawEllipse(pen, circle);
                g.DrawLine(pen, circle.Left + d * 0.2f, circle.Bottom - d * 0.2f, circle.Right - d * 0.2f, circle.Top + d * 0.2f);
            }
            else if (i <= Presets.Length)
            {
                using var b = new SolidBrush(Theme.ParseHex(Presets[i - 1])!.Value);
                g.FillEllipse(b, circle);
            }
            else
            {
                var custom = selected ? Theme.ParseHex(_value) : null;
                if (custom is { } c)
                {
                    using var b = new SolidBrush(c);
                    g.FillEllipse(b, circle);
                }
                else
                {
                    using var b = new LinearGradientBrush(circle, Color.FromArgb(255, 69, 58), Color.FromArgb(10, 132, 255), 45f);
                    b.InterpolationColors = new ColorBlend
                    {
                        Colors = [Color.FromArgb(255, 69, 58), Color.FromArgb(255, 214, 10), Color.FromArgb(48, 209, 88), Color.FromArgb(10, 132, 255), Color.FromArgb(191, 90, 242)],
                        Positions = [0f, 0.25f, 0.5f, 0.75f, 1f],
                    };
                    g.FillEllipse(b, circle);
                }
                TextRenderer.DrawText(g, Theme.Glyph.Add, Theme.Icons(7.5f), Rectangle.Round(circle), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

/// <summary>A small coloured status dot with a label.</summary>
internal sealed class StatusLabel : DrawnControl
{
    private Color _dot = Theme.Faint;

    public StatusLabel(Font? font = null)
    {
        Font = font ?? Theme.Body;
        Height = 24;
        AutoSize = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Dot { get => _dot; set { _dot = value; Invalidate(); } }

    public void Set(string text, Color dot, Color? fore = null)
    {
        Text = text;
        _dot = dot;
        ForeColor = fore ?? Theme.Text;
        PerformLayout();
        Parent?.PerformLayout();
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var t = TextRenderer.MeasureText(Text, Font);
        return new Size(t.Width + (int)Px(Font.Size * 1.6f + 6), Math.Max(t.Height, (int)Px(20)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var d = Px(Math.Max(8, Font.Size * 0.9f));
        var cy = Height / 2f;
        using (var glow = new SolidBrush(Color.FromArgb(50, _dot))) g.FillEllipse(glow, Px(1), cy - d * 0.85f, d * 1.7f, d * 1.7f);
        using (var b = new SolidBrush(_dot)) g.FillEllipse(b, Px(1) + d * 0.35f, cy - d / 2, d, d);
        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(d * 1.7f + Px(8)), 0, Width, Height), ForeColor, Behind,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }
}

/// <summary>A rounded square with a glyph, tinted with a colour.</summary>
internal sealed class IconTile : DrawnControl
{
    private string _glyph;
    private Color _color;

    public IconTile(string glyph, Color color, int size = 48)
    {
        _glyph = glyph;
        _color = color;
        Size = new Size(size, size);
        Margin = new Padding(0, 0, 16, 0);
    }

    public void Set(string glyph, Color color)
    {
        _glyph = glyph;
        _color = color;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Smooth(e.Graphics);
        g.Clear(Behind);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        var fill = Theme.Mix(Theme.Raised, _color, 0.22f);
        Theme.FillRounded(g, fill, r, Width * 0.26f);
        TextRenderer.DrawText(g, _glyph, Theme.Icons(Width / Px(1) * 0.3f), ClientRectangle, _color, fill,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

internal static class Make
{
    public static Label Text(string text, Font? font = null, Color? color = null, int maxWidth = 0) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font ?? Theme.Body,
        ForeColor = color ?? Theme.Text,
        MaximumSize = new Size(maxWidth, 0),
        Margin = new Padding(0),
        UseMnemonic = false,
    };

    public static ComboBox Combo(bool editable = false)
    {
        var c = new ComboBox
        {
            DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Raised,
            ForeColor = Theme.Text,
            Font = Theme.Body,
            Margin = new Padding(0, 0, 8, 0),
        };
        return c;
    }

    /// <summary>A table with columns: AutoSize for each "auto", the rest share the width.</summary>
    public static TableLayoutPanel Grid(params bool[] autoColumns)
    {
        var t = new TableLayoutPanel { ColumnCount = autoColumns.Length, Margin = new Padding(0), Padding = new Padding(0) };
        foreach (var auto in autoColumns)
            t.ColumnStyles.Add(auto ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    public static FlowLayoutPanel Row(params Control[] items)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
        f.Controls.AddRange(items);
        return f;
    }
}
