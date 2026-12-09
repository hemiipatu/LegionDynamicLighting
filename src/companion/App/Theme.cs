namespace LegionLightingProfiles;

/// <summary>The editor's dark colours and helpers to apply them to standard controls.</summary>
internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(23, 21, 28);
    public static readonly Color Panel = Color.FromArgb(32, 29, 39);
    public static readonly Color Field = Color.FromArgb(44, 40, 54);
    public static readonly Color Deck = Color.FromArgb(42, 38, 50);
    public static readonly Color UnlitKey = Color.FromArgb(58, 54, 66);
    public static readonly Color Off = Color.FromArgb(14, 13, 18);
    public static readonly Color OffMark = Color.FromArgb(220, 60, 60);
    public static readonly Color Text = Color.FromArgb(232, 230, 238);
    public static readonly Color DimText = Color.FromArgb(150, 144, 160);
    public static readonly Color Highlight = Color.FromArgb(255, 210, 74);
    public static readonly Color Primary = Color.FromArgb(124, 77, 255);
    public static readonly Color Border = Color.FromArgb(70, 64, 84);

    public static Button Button(string text, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Primary : Field,
            ForeColor = Text,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(3),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = primary ? Primary : Border;
        return b;
    }

    public static Label Label(string text, bool dim = false) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = dim ? DimText : Text,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 7, 3, 3),
    };

    public static T Style<T>(T control) where T : Control
    {
        control.BackColor = Field;
        control.ForeColor = Text;
        if (control is TextBox t)
            t.BorderStyle = BorderStyle.FixedSingle;
        if (control is ListBox l)
            l.BorderStyle = BorderStyle.None;
        if (control is ComboBox c)
            c.FlatStyle = FlatStyle.Flat;
        if (control is CheckBox x)
        {
            x.BackColor = Color.Transparent;
            x.AutoSize = true;
        }
        return control;
    }
}

/// <summary>A clickable colour square. Black is shown as "off": dark, with a red slash.</summary>
internal sealed class Swatch : Control
{
    private Color _colour;
    private bool _selected;

    public Swatch(Color colour, int size = 26)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        _colour = colour;
        Size = new Size(size, size);
        Margin = new Padding(2, 3, 2, 3);
        Cursor = Cursors.Hand;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Colour
    {
        get => _colour;
        set { _colour = value; Invalidate(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);
        var r = new Rectangle(2, 2, Width - 5, Height - 5);
        var off = _colour.R == 0 && _colour.G == 0 && _colour.B == 0;
        using (var brush = new SolidBrush(off ? Theme.Off : _colour))
            e.Graphics.FillRectangle(brush, r);
        if (off)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var slash = new Pen(Theme.OffMark, 2);
            e.Graphics.DrawLine(slash, r.Left + 3, r.Bottom - 3, r.Right - 3, r.Top + 3);
        }
        using var pen = new Pen(_selected ? Theme.Highlight : Theme.Border, _selected ? 3 : 1);
        e.Graphics.DrawRectangle(pen, r);
    }
}
