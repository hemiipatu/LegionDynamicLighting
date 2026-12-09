namespace LegionLightingProfiles;

/// <summary>A small themed window that asks for one line of text, such as a group name.</summary>
internal sealed class Prompt : Form
{
    private readonly Field _field;

    private Prompt(string title, string label, string text)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        ClientSize = new Size(380, 150);
        HandleCreated += (_, _) => Theme.TitleBar(this);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 14), ColumnCount = 1, RowCount = 3, BackColor = Theme.Window };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var caption = Theme.Label(label, height: 24);
        caption.Margin = new Padding(0, 0, 0, 4);
        layout.Controls.Add(caption);

        _field = new Field(340) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10) };
        _field.Box.Text = text;
        layout.Controls.Add(_field);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty, BackColor = Theme.Window };
        var ok = new FlatButton("OK", FlatButtonKind.Primary) { Width = 88, DialogResult = DialogResult.OK };
        var cancel = new FlatButton("Cancel") { DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([ok, cancel]);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        _field.Box.TextChanged += (_, _) => ok.Enabled = _field.Box.Text.Trim().Length > 0;
        ok.Enabled = text.Trim().Length > 0;
        ResumeLayout(false);
        PerformLayout();
        Shown += (_, _) =>
        {
            _field.Box.Focus();
            _field.Box.SelectAll();
        };
    }

    /// <summary>Asks for text; null if cancelled.</summary>
    public static string? Ask(IWin32Window owner, string title, string label, string text)
    {
        using var prompt = new Prompt(title, label, text);
        return prompt.ShowDialog(owner) == DialogResult.OK ? prompt._field.Box.Text.Trim() : null;
    }
}

/// <summary>A key group in the groups row: its colour, name and number of keys.</summary>
internal sealed class GroupChip : DrawnControl
{
    private readonly Tween _selected;

    public GroupChip(Core.NamedKeyGroup group, int height)
    {
        Group = group;
        var colour = group.Colour;
        Colour = Color.FromArgb(colour.R, colour.G, colour.B);
        Text = $"{group.Name} ({group.Keys.Count})";
        Height = height;
        Width = (int)(height * 0.9f) + TextRenderer.MeasureText(Text, Font).Width + height / 2;
        _selected = new Tween(this);
    }

    public Core.NamedKeyGroup Group { get; }

    private Color Colour { get; }

    /// <summary>True when the selection is exactly this group's keys.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected.Value > 0.5f;
        set => _selected.To(value ? 1 : 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var r = new RectangleF(0.5f, 2 * k, Width - 1, Height - 4 * k);
        using (var path = Theme.Rounded(r, r.Height / 2))
        {
            var fill = Theme.Mix(Theme.Mix(Theme.Raised, Theme.RaisedHover, Hover.Value), Theme.Accent, 0.18 * _selected.Value);
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Mix(Theme.Line, Theme.Accent, _selected.Value), (1 + _selected.Value) * k);
            g.DrawPath(pen, path);
        }
        var d = r.Height * 0.5f;
        var dot = new RectangleF(r.X + r.Height * 0.3f, r.Y + (r.Height - d) / 2, d, d);
        var off = Colour.R == 0 && Colour.G == 0 && Colour.B == 0;
        using (var brush = new SolidBrush(off ? Theme.Off : Colour))
            g.FillEllipse(brush, dot);
        using (var pen = new Pen(Theme.Mix(Theme.Line, Theme.Text, 0.2), k))
            g.DrawEllipse(pen, dot);
        if (off)
        {
            using var slash = new Pen(Theme.OffMark, 1.5f * k);
            g.DrawLine(slash, dot.Left + 2 * k, dot.Bottom - 2 * k, dot.Right - 2 * k, dot.Top + 2 * k);
        }
        var textLeft = (int)(dot.Right + r.Height * 0.25f);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(textLeft, 0, Width - textLeft, Height), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        FocusRing(g, r, r.Height / 2);
    }
}
