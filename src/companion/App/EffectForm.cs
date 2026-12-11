using System.Globalization;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>Adds or changes one effect: its type, colours, speed, direction, size and the keys it covers.</summary>
internal sealed class EffectForm : Form
{
    /// <summary>What an effect can cover, offered in the "Applies to" list.</summary>
    public sealed record Coverage(string Label, List<string>? Keys, List<string>? Zones);

    private readonly ComboBox _type = Themed(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 });
    private readonly ComboBox _covers = Themed(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 });
    private readonly FlowLayoutPanel _colours = new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
    private readonly FlatButton _addColour = new("Add colour");
    private readonly FlatButton _removeColour = new("Remove", FlatButtonKind.Quiet);
    private readonly Label _rainbow = Theme.Label("No colours: a rainbow", muted: true);
    private readonly Slider _speed = new() { Width = 220 };
    private readonly Label _speedValue = Theme.Label("", muted: true);
    private readonly Segmented _direction = new("Right", "Left", "Up", "Down");
    private readonly Slider _size = new() { Width = 220 };
    private readonly Label _sizeValue = Theme.Label("", muted: true);
    private readonly Label _note = Theme.Label("", muted: true);
    private readonly List<Rgb> _list = [];
    private readonly IReadOnlyList<Coverage> _coverage;
    private readonly ColorDialog _picker = new() { FullOpen = true };
    private readonly string? _customDirection;
    private readonly int _speedStart, _sizeStart;
    private readonly double? _speedOriginal, _sizeOriginal;

    public ProfileEffect Result { get; }

    public EffectForm(ProfileEffect effect, IReadOnlyList<Coverage> coverage, int selectedCoverage, string title)
    {
        Result = effect.Clone();
        _coverage = coverage;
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
        ClientSize = new Size(640, 450);
        HandleCreated += (_, _) => Theme.TitleBar(this);

        var grid = new TableLayoutPanel { Padding = new Padding(20, 16, 20, 8), ColumnCount = 2, BackColor = Theme.Window, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control content)
        {
            var l = Theme.Label(label);
            grid.Controls.Add(l);
            grid.Controls.Add(content);
        }
        FlowLayoutPanel Line(params Control[] controls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            f.Controls.AddRange(controls);
            return f;
        }

        foreach (var kind in EffectKinds.All)
            _type.Items.Add(EffectKinds.DisplayName(kind));
        EffectKinds.TryParse(effect.Type, out var current);
        _type.SelectedIndex = Array.IndexOf(EffectKinds.All, current);
        Row("Effect", Line(_type));

        foreach (var c in coverage)
            _covers.Items.Add(c.Label);
        _covers.SelectedIndex = Math.Clamp(selectedCoverage, 0, coverage.Count - 1);
        Row("Applies to", Line(_covers));

        foreach (var text in effect.Colours ?? [])
        {
            if (Rgb.TryParse(text, out var c))
                _list.Add(c);
        }
        _addColour.Click += (_, _) =>
        {
            if (Pick(_list.Count > 0 ? _list[^1] : new Rgb(255, 255, 255)) is { } c)
            {
                _list.Add(c);
                RefreshColours();
            }
        };
        _removeColour.Click += (_, _) =>
        {
            if (_list.Count > 0)
                _list.RemoveAt(_list.Count - 1);
            RefreshColours();
        };
        Row("Colours", Line(_colours, _rainbow, _addColour, _removeColour));

        _speed.Value = _speedStart = ToSlider(effect.Speed ?? LightingEffect.DefaultSpeed, 0.1, 5);
        _speedOriginal = effect.Speed;
        _speed.ValueChanged += (_, _) => UpdateValues();
        Row("Speed", Line(_speed, _speedValue));

        var angle = LightingEffect.AngleOf(effect.Direction);
        var named = new[] { 0.0, 180, 270, 90 };
        var index = Array.IndexOf(named, angle);
        if (index < 0)
            _customDirection = effect.Direction;
        _direction.SetQuietly(Math.Max(index, 0));
        Row("Direction", Line(_direction));

        _size.Value = _sizeStart = ToSlider(effect.Size ?? LightingEffect.DefaultSize, 0.05, 2);
        _sizeOriginal = effect.Size;
        _size.ValueChanged += (_, _) => UpdateValues();
        Row("Size", Line(_size, _sizeValue));

        _note.MaximumSize = new Size(420, 0);
        _note.Margin = new Padding(0, 6, 0, 0);
        grid.Controls.Add(new Label { AutoSize = true });
        grid.Controls.Add(_note);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(20, 4, 20, 14), BackColor = Theme.Window };
        var ok = new FlatButton("OK", FlatButtonKind.Primary) { Width = 88, DialogResult = DialogResult.OK };
        var cancel = new FlatButton("Cancel") { DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([ok, cancel]);
        Controls.Add(grid);
        Controls.Add(buttons); // added last, so it docks first and the grid fills the rest
        AcceptButton = ok;
        CancelButton = cancel;

        _type.SelectedIndexChanged += (_, _) => UpdateEnabled();
        RefreshColours();
        UpdateValues();
        UpdateEnabled();
        ResumeLayout(false);
        PerformLayout();

        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK)
                return;
            if (Kind is EffectKind.Solid or EffectKind.Gradient && _list.Count == 0)
            {
                MessageBox.Show(this, $"{EffectKinds.DisplayName(Kind)} needs at least one colour.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }
            Save();
        };
    }

    private EffectKind Kind => EffectKinds.All[Math.Max(_type.SelectedIndex, 0)];

    private static ComboBox Themed(ComboBox box)
    {
        box.FlatStyle = FlatStyle.Flat;
        box.BackColor = Theme.Raised;
        box.ForeColor = Theme.Text;
        box.Margin = new Padding(0, 4, 0, 4);
        return box;
    }

    private Rgb? Pick(Rgb start)
    {
        _picker.Color = Color.FromArgb(start.R, start.G, start.B);
        return _picker.ShowDialog(this) == DialogResult.OK ? new Rgb(_picker.Color.R, _picker.Color.G, _picker.Color.B) : null;
    }

    private void RefreshColours()
    {
        _colours.SuspendLayout();
        foreach (Control c in _colours.Controls)
            c.Dispose();
        _colours.Controls.Clear();
        for (var i = 0; i < _list.Count; i++)
        {
            var n = i;
            var swatch = new Swatch(Color.FromArgb(_list[i].R, _list[i].G, _list[i].B), LogicalToDeviceUnits(28)) { Margin = new Padding(0, 4, 6, 4) };
            swatch.Click += (_, _) =>
            {
                if (Pick(_list[n]) is { } c)
                {
                    _list[n] = c;
                    RefreshColours();
                }
            };
            _colours.Controls.Add(swatch);
        }
        _colours.ResumeLayout();
        _rainbow.Visible = _list.Count == 0;
        _removeColour.Enabled = _list.Count > 0;
        _addColour.Enabled = _list.Count < 8;
    }

    private void UpdateValues()
    {
        var speed = _speed.Value == _speedStart ? _speedOriginal ?? LightingEffect.DefaultSpeed : Round(FromSlider(_speed.Value, 0.1, 5));
        var size = _size.Value == _sizeStart ? _sizeOriginal ?? LightingEffect.DefaultSize : Round(FromSlider(_size.Value, 0.05, 2));
        _speedValue.Text = string.Create(CultureInfo.CurrentCulture, $"{speed:0.0#}x");
        _sizeValue.Text = string.Create(CultureInfo.CurrentCulture, $"{size:0.0#}");
    }

    private void UpdateEnabled()
    {
        var kind = Kind;
        _direction.Enabled = EffectKinds.HasDirection(kind);
        _size.Enabled = EffectKinds.HasSize(kind);
        _speed.Enabled = EffectKinds.IsAnimated(kind);
        _note.Text = kind switch
        {
            EffectKind.Solid => "One fixed colour.",
            EffectKind.Gradient => "A fixed blend of the colours across the keys, in the direction chosen.",
            EffectKind.Wave => "Bands of the colours (or a rainbow) moving across the keys. Size is the band width.",
            EffectKind.Breathing => "Fades in and out, through each colour in turn.",
            EffectKind.ColourCycle => "Moves through the colours (or the spectrum) together.",
            EffectKind.Ripple => "A ring spreads out from each key pressed. Size is the ring width. Needs the app to see key presses (never what is typed).",
            EffectKind.Reactive => "A key lights when pressed, then fades. Needs the app to see key presses (never what is typed).",
            EffectKind.Starlight => "Random keys twinkle. Size is how many.",
            EffectKind.Rain => "Drops fall down the columns. Size is the trail length.",
            _ => "",
        };
        _note.Text += kind is EffectKind.Ripple or EffectKind.Reactive or EffectKind.Starlight or EffectKind.Rain
            ? " Drawn over the colours beneath it."
            : "";
    }

    private void Save()
    {
        var kind = Kind;
        Result.Type = EffectKinds.FileName(kind);
        Result.Colours = _list.Count == 0 ? null : _list.Select(c => c.ToProfileText()).ToList();
        // A slider left where it started keeps the exact value it showed.
        Result.Speed = !EffectKinds.IsAnimated(kind) ? null : _speed.Value == _speedStart ? _speedOriginal : Round(FromSlider(_speed.Value, 0.1, 5));
        Result.Size = !EffectKinds.HasSize(kind) ? null : _size.Value == _sizeStart ? _sizeOriginal : Round(FromSlider(_size.Value, 0.05, 2));
        Result.Direction = EffectKinds.HasDirection(kind)
            ? _customDirection is not null && _direction.SelectedIndex == 0 ? _customDirection : _direction.SelectedIndex switch { 1 => "left", 2 => "up", 3 => "down", _ => "right" }
            : null;
        var cover = _coverage[Math.Max(_covers.SelectedIndex, 0)];
        Result.Keys = cover.Keys is { Count: > 0 } ? [.. cover.Keys] : null;
        Result.Zones = cover.Zones is { Count: > 0 } ? [.. cover.Zones] : null;
        if (Result.Speed is LightingEffect.DefaultSpeed)
            Result.Speed = null;
        if (Result.Size is LightingEffect.DefaultSize)
            Result.Size = null;
        if (Result.Direction == "right")
            Result.Direction = null;
    }

    private static double Round(double v) => Math.Round(v, v < 1 ? 2 : 1);

    private static int ToSlider(double value, double min, double max) =>
        (int)Math.Round(100 * Math.Log(Math.Clamp(value, min, max) / min) / Math.Log(max / min));

    private static double FromSlider(int value, double min, double max) => min * Math.Pow(max / min, value / 100.0);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _picker.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>An effect in the effects row: a strip of its colours and its name.</summary>
internal sealed class EffectChip : DrawnControl
{
    private readonly Rgb[] _colours;

    public EffectChip(ProfileEffect effect, string covers, int height)
    {
        Effect = effect;
        EffectKinds.TryParse(effect.Type, out var kind);
        _colours = (effect.Colours ?? []).Select(t => Rgb.TryParse(t, out var c) ? c : Rgb.Black).ToArray();
        if (_colours.Length == 0)
            _colours = Enumerable.Range(0, 6).Select(i => EffectEngine.Hue(i / 6.0)).ToArray();
        Text = $"{EffectKinds.DisplayName(kind)} ({covers})";
        Height = height;
        Width = height + TextRenderer.MeasureText(Text, Font).Width + height / 2;
    }

    public ProfileEffect Effect { get; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var r = new RectangleF(0.5f, 2 * k, Width - 1, Height - 4 * k);
        using (var path = Theme.Rounded(r, r.Height / 2))
        {
            using (var brush = new SolidBrush(Theme.Mix(Theme.Raised, Theme.RaisedHover, Hover.Value)))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Line, k);
            g.DrawPath(pen, path);
        }
        // A short strip of the effect's colours, or a rainbow when it has none.
        var strip = new RectangleF(r.X + r.Height * 0.35f, r.Y + r.Height * 0.3f, r.Height * 0.75f, r.Height * 0.4f);
        var step = strip.Width / _colours.Length;
        for (var i = 0; i < _colours.Length; i++)
        {
            var c = _colours[i];
            using var brush = new SolidBrush(c.IsOff ? Theme.Off : Color.FromArgb(c.R, c.G, c.B));
            g.FillRectangle(brush, strip.X + i * step, strip.Y, step + 0.5f, strip.Height);
        }
        using (var pen = new Pen(Theme.Mix(Theme.Line, Theme.Text, 0.2), k))
            g.DrawRectangle(pen, strip.X, strip.Y, strip.Width, strip.Height);
        var textLeft = (int)(strip.Right + r.Height * 0.25f);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(textLeft, 0, Width - textLeft, Height), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        FocusRing(g, r, r.Height / 2);
    }
}
