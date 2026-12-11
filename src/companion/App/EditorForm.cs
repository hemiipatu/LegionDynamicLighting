using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>
/// Lists the profiles and edits one at a time on a drawn keyboard. While "Show on
/// keyboard" is ticked, every change is sent to the preview callback so the real
/// keyboard follows the editor; closing the window hands it back to the normal rules.
/// Follows the Windows 11 look, in light or dark as chosen.
/// </summary>
internal sealed class EditorForm : Form
{
    private static readonly Rgb[] Palette =
    [
        new(255, 255, 255), new(255, 0, 0), new(255, 80, 0), new(255, 170, 0), new(255, 230, 0),
        new(0, 255, 60), new(0, 220, 200), new(0, 170, 255), new(0, 100, 255), new(101, 0, 255),
        new(170, 0, 255), new(255, 0, 170),
        Rgb.Black, // off
    ];

    private readonly string _folder;
    private readonly Action<LightingProfile?> _preview;

    static EditorForm() => Theme.Load();

    private readonly ListBox _list = new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed,
        BorderStyle = BorderStyle.None, BackColor = Theme.Panel, ForeColor = Theme.Text,
    };
    private readonly Field _nameField = new(420, "Profile name", Theme.Heading, 46) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 24, 10) };
    private readonly Field _gamesField = new(340, "game.exe, other.exe");
    private readonly Field _priorityField = new(56, align: HorizontalAlignment.Center);
    private readonly Label _gamesHint = Theme.Label("", muted: true);
    private readonly ToggleSwitch _setBrightness = new("Brightness");
    private readonly Slider _brightness = new() { Width = 130 };
    private readonly Label _brightnessValue = Theme.Label("", muted: true);
    private readonly Segmented _layout = new("UK", "US");
    private readonly Segmented _theme = new("System", "Light", "Dark");
    private readonly Segmented _mode = new("Paint", "Select");
    private readonly FlowLayoutPanel _groups = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Margin = Padding.Empty };
    private readonly FlatButton _newGroup = new("New group");
    private readonly ContextMenuStrip _groupMenu = new() { ShowImageMargin = false };
    private string? _shownGroups;
    private readonly FlowLayoutPanel _effects = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, Margin = Padding.Empty };
    private readonly FlatButton _addEffect = new("Add effect...");
    private readonly ContextMenuStrip _effectMenu = new() { ShowImageMargin = false };
    private string? _shownEffects;
    private readonly Swatch _paint = new(Color.White, 38);
    private readonly Swatch _base = new(Color.Black, 32);
    private readonly FlowLayoutPanel _used = new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
    private readonly List<Swatch> _paletteSwatches = [];
    private readonly KeyboardView _keyboard = new() { Dock = DockStyle.Fill };
    private readonly Label _status = Theme.Label("", muted: true);
    private readonly ToggleSwitch _showOnKeyboard = new("Show on keyboard");
    private readonly FlatButton _save = new("Save", FlatButtonKind.Primary) { Width = 96 };
    private readonly FlatButton _revert = new("Revert", FlatButtonKind.Quiet);
    private readonly FlatButton _toKeyboard = new("Save to keyboard...", FlatButtonKind.Quiet);
    private readonly FlatButton _delete = new("Delete", FlatButtonKind.Quiet);
    private readonly ColorDialog _colourDialog = new() { FullOpen = true, AnyColor = true };
    private readonly ToolTip _tips = new();
    private readonly ContextMenuStrip _baseMenu = new() { ShowImageMargin = false };

    // Previews go to the keyboard at most once per interval, so dragging the brightness
    // or painting quickly does not queue up more frames than the lamps can take.
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 40 };
    private bool _previewPending;

    // The list's hover row and the fade-in of its selection.
    private readonly Tween _selectionFade;
    private int _listHover = -1;

    private List<Rgb>? _shownUsed;

    private TextBox _name => _nameField.Box;
    private TextBox _games => _gamesField.Box;

    private readonly List<Entry> _entries = [];
    private Entry? _current;
    private ProfileDocument? _doc;
    private bool _dirty;
    private bool _loading;
    private string? _hint;

    /// <summary>A profile in the list: a file, or a new one not saved yet (Path null).</summary>
    private sealed class Entry(string? path, string name, string detail)
    {
        public string? Path { get; set; } = path;
        public string Name { get; set; } = name;
        public string Detail { get; set; } = detail;
        public ProfileDocument? Unsaved { get; set; }

        /// <summary>The base colour, then the most used painted colours, for the list.</summary>
        public List<Rgb> Colours { get; set; } = [];
    }

    private static List<Rgb> ListColours(ProfileDocument d) => [d.Base, .. d.UsedColours().Where(c => c != d.Base).Take(3)];

    private static string Detail(ProfileDocument d) => d.IsIdleLayout ? "Idle layout" : string.Join(", ", d.Games);

    public EditorForm(string folder, Action<LightingProfile?> preview)
    {
        _folder = folder;
        _preview = preview;

        // Sizes below are at 96 DPI; WinForms scales them to the screen when layout resumes.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Legion Lighting Profiles";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1400, 820);
        MinimumSize = new Size(1220, 720);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        KeyPreview = true;
        using (var iconStream = typeof(EditorForm).Assembly.GetManifestResourceStream("app.ico"))
        {
            if (iconStream is not null)
                Icon = new Icon(iconStream);
        }
        HandleCreated += (_, _) =>
        {
            Theme.TitleBar(this);
            TaskbarIdentity.Set(Handle, TaskbarIdentity.EditorId);
        };
        // Windows asks for the ID to be cleared before the window goes.
        HandleDestroyed += (_, _) => TaskbarIdentity.Set(Handle, null);
        Theme.ThemedScrollBars(_list);
        _selectionFade = new Tween(_list, 1, 0.22f);
        _showOnKeyboard.SetQuietly(true);
        _theme.SetQuietly((int)Theme.Choice);

        _list.ItemHeight = Font.Height * 2 + 22;
        BuildLayout();
        WireEvents();
        ResumeLayout(false);
        PerformLayout();

        _layout.SetQuietly(InputLanguage.CurrentInputLanguage.LayoutName.Equals("US", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        _keyboard.KeyboardLayout = _layout.SelectedIndex == 1 ? KeyboardLayout.Us : KeyboardLayout.Uk;

        LoadList(selectPath: null);
        SetPaint(Palette[0]);
        Shown += (_, _) => ActiveControl = _keyboard;
    }

    // ---- Layout ----

    private void BuildLayout()
    {
        // Left: the profiles.
        var left = new TableLayoutPanel { Dock = DockStyle.Left, Width = 300, BackColor = Theme.Panel, Padding = new Padding(14, 16, 14, 14), RowCount = 5, ColumnCount = 1 };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var head = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 10), BackColor = Theme.Panel };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Theme.Label("Profiles", font: Theme.Section);
        heading.Margin = new Padding(2, 4, 0, 4);
        var add = new FlatButton("New profile");
        add.Click += (_, _) => NewProfile(null);
        head.Controls.Add(heading, 0, 0);
        head.Controls.Add(add, 1, 0);
        left.Controls.Add(head);
        left.Controls.Add(_list);

        var listButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 10, 0, 0), BackColor = Theme.Panel };
        var copy = new FlatButton("Duplicate", FlatButtonKind.Quiet);
        var folder = new FlatButton("Folder", FlatButtonKind.Quiet);
        _tips.SetToolTip(folder, "Open the profiles folder");
        copy.Click += (_, _) => { if (_doc is not null) NewProfile(_doc); };
        _delete.Click += (_, _) => DeleteCurrent();
        folder.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_folder}\"") { UseShellExecute = true })?.Dispose();
        listButtons.Controls.AddRange([copy, _delete, folder]);
        left.Controls.Add(listButtons);

        // The editor's own theme, at the foot of the list.
        var themeLabel = Theme.Label("Theme", muted: true, height: 24);
        themeLabel.Margin = new Padding(2, 12, 0, 2);
        left.Controls.Add(themeLabel);
        _theme.Dock = DockStyle.Fill;
        _theme.Margin = new Padding(0, 0, 0, 0);
        left.Controls.Add(_theme);

        // Right: name and games, the keyboard, the colour tools, then save.
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(26, 18, 26, 14), RowCount = 7, ColumnCount = 1, BackColor = Theme.Window };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.Controls.Add(_nameField, 0, 0);
        _showOnKeyboard.Anchor = AnchorStyles.Right;
        _showOnKeyboard.Margin = new Padding(4, 0, 0, 10);
        title.Controls.Add(_showOnKeyboard, 1, 0);
        right.Controls.Add(title);

        var games = Row();
        var browseGame = new FlatButton("Add game...");
        browseGame.Click += (_, _) => BrowseGame();
        var runs = Theme.Label("Runs with");
        var priority = Theme.Label("Priority");
        priority.Margin = new Padding(18, 4, 8, 4);
        games.Controls.AddRange([runs, _gamesField, browseGame, priority, _priorityField, _gamesHint]);
        _gamesHint.Margin = new Padding(12, 4, 0, 4);
        right.Controls.Add(games);

        // Paint or select, then the profile's key groups, above the keyboard they act on.
        var groupRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 6, 0, 0), BackColor = Theme.Window };
        groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        groupRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        _mode.Margin = new Padding(0, 4, 0, 4);
        var groupsLabel = Theme.Label("Groups");
        groupsLabel.Margin = new Padding(20, 4, 8, 4);
        _groups.BackColor = Theme.Window;
        _newGroup.Margin = new Padding(8, 4, 0, 4);
        groupRow.Controls.Add(_mode, 0, 0);
        groupRow.Controls.Add(groupsLabel, 1, 0);
        groupRow.Controls.Add(_groups, 2, 0);
        groupRow.Controls.Add(_newGroup, 3, 0);
        right.Controls.Add(groupRow);

        // Effects drawn over the colours, in order, with the same chips as the groups.
        var effectRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 2, 0, 0), BackColor = Theme.Window };
        effectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        effectRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        effectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        effectRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        var effectsLabel = Theme.Label("Effects");
        effectsLabel.Margin = new Padding(0, 4, 8, 4);
        _effects.BackColor = Theme.Window;
        _addEffect.Margin = new Padding(8, 4, 0, 4);
        effectRow.Controls.Add(effectsLabel, 0, 0);
        effectRow.Controls.Add(_effects, 1, 0);
        effectRow.Controls.Add(_addEffect, 2, 0);
        right.Controls.Add(effectRow);

        _keyboard.Margin = new Padding(0, 8, 0, 12);
        right.Controls.Add(_keyboard);

        // The colour tools sit on a panel under the keyboard, next to where you paint.
        var tools = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(14, 8, 14, 8), Margin = new Padding(0, 0, 0, 12) };
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var paintRow = Row(Theme.Panel);
        paintRow.WrapContents = false;
        _paint.Margin = new Padding(2, 1, 2, 1);
        paintRow.Controls.Add(_paint);
        var paletteBox = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(8, 0, 0, 0), BackColor = Theme.Panel };
        foreach (var c in Palette)
        {
            var s = new Swatch(ToColor(c), 30) { Margin = new Padding(1, 5, 1, 5) };
            s.Click += (_, _) => ChooseColour(c);
            _tips.SetToolTip(s, c.IsOff ? "Off: paint keys or zones with this to turn their lights off" : c.ToString());
            _paletteSwatches.Add(s);
            paletteBox.Controls.Add(s);
        }
        paintRow.Controls.Add(paletteBox);
        var usedLabel = Theme.Label("In this profile", muted: true);
        usedLabel.Margin = new Padding(16, 4, 4, 4);
        paintRow.Controls.Add(usedLabel);
        _used.BackColor = Theme.Panel;
        _used.Margin = Padding.Empty;
        paintRow.Controls.Add(_used);
        tools.Controls.Add(paintRow);

        var settingsRow = Row(Theme.Panel);
        settingsRow.WrapContents = false;
        var baseLabel = Theme.Label("Base colour");
        baseLabel.Margin = new Padding(2, 4, 6, 4);
        var reset = new FlatButton("Reset all", FlatButtonKind.Quiet);
        reset.Click += (_, _) => ClearKeys();
        _setBrightness.Margin = new Padding(16, 4, 0, 4);
        _brightnessValue.Margin = new Padding(4, 4, 0, 4);
        _brightnessValue.MinimumSize = new Size(60, Theme.ControlHeight);
        var keyboardLabel = Theme.Label("Keyboard");
        keyboardLabel.Margin = new Padding(16, 4, 6, 4);
        settingsRow.Controls.AddRange([baseLabel, _base, reset, _setBrightness, _brightness, _brightnessValue, keyboardLabel, _layout]);
        tools.Controls.Add(settingsRow);
        right.Controls.Add(tools);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.AutoEllipsis = true;
        _status.AutoSize = false;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Margin = new Padding(0, 0, 12, 0);
        bottom.Controls.Add(_status);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.AddRange([_toKeyboard, _revert, _save]);
        bottom.Controls.Add(actions);
        right.Controls.Add(bottom);

        Controls.Add(right);
        Controls.Add(left);
    }

    private static FlowLayoutPanel Row(Color? back = null) => new()
    {
        AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 0, 0, 4), BackColor = back ?? Theme.Window,
    };

    private void WireEvents()
    {
        _list.DrawItem += DrawListItem;
        _list.SelectedIndexChanged += (_, _) => OnSelect();
        _list.MouseMove += (_, e) => SetListHover(_list.IndexFromPoint(e.Location));
        _list.MouseLeave += (_, _) => SetListHover(-1);

        _name.TextChanged += (_, _) => Edit(d => d.Name = _name.Text);
        _games.TextChanged += (_, _) => Edit(d => d.Games = ParseGames(_games.Text));
        _priorityField.Box.TextChanged += (_, _) =>
        {
            if (int.TryParse(_priorityField.Box.Text.Trim(), out var p))
                Edit(d => d.Priority = Math.Clamp(p, -100, 100));
        };
        _tips.SetToolTip(_priorityField.Box, "When two of these games run at once, the higher priority wins");
        _setBrightness.CheckedChanged += (_, _) =>
        {
            _brightness.Enabled = _setBrightness.Checked;
            Edit(d => d.Brightness = _setBrightness.Checked ? _brightness.Value / 100.0 : null);
        };
        _brightness.ValueChanged += (_, _) => Edit(d => d.Brightness = _brightness.Value / 100.0);
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            if (_previewPending)
                Preview();
        };
        _theme.SelectedIndexChanged += (_, _) => Theme.Set((ThemeChoice)_theme.SelectedIndex);
        _tips.SetToolTip(_theme, "Light or dark for this window; System follows Windows");
        Theme.Changed += OnThemeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemColours;
        _layout.SelectedIndexChanged += (_, _) => _keyboard.KeyboardLayout = _layout.SelectedIndex == 1 ? KeyboardLayout.Us : KeyboardLayout.Uk;
        _tips.SetToolTip(_layout, "UK (ISO) or US (ANSI): the Windows keyboard layout, which decides the punctuation keys' names");

        _paint.Click += (_, _) => { if (PickColour(FromColor(_paint.Colour)) is { } c) ChooseColour(c); };
        _baseMenu.BackColor = Theme.Raised;
        _baseMenu.ForeColor = Theme.Text;
        _baseMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColours());
        _baseMenu.Items.Add("Choose a colour...", null, (_, _) =>
        {
            if (_doc is not null && PickColour(_doc.Base) is { } c)
                Edit(d => d.SetBase(c));
        });
        _baseMenu.Items.Add("Use the paint colour", null, (_, _) => Edit(d => d.SetBase(FromColor(_paint.Colour))));
        _baseMenu.Items.Add("Off", null, (_, _) => Edit(d => d.SetBase(Rgb.Black)));
        _base.Click += (_, _) => { if (_doc is not null) _baseMenu.Show(_base, new Point(0, _base.Height)); };
        _tips.SetToolTip(_base, "Every key and zone you have not painted. Click to change it or turn it off.");
        _tips.SetToolTip(_paint, "Paint colour. Click to choose any colour.");

        _keyboard.Changed += () => Edit(_ => { });
        _keyboard.ColourPicked += SetPaint;
        _keyboard.SelectionChanged += () => { RefreshGroups(); UpdateStatus(); };
        _mode.SelectedIndexChanged += (_, _) =>
        {
            _keyboard.SelectMode = _mode.SelectedIndex == 1;
            UpdateStatus();
        };
        _tips.SetToolTip(_mode, "Paint: click or drag to colour keys. Select: click or drag to pick keys, then choose a colour or make a group. Ctrl+click or Ctrl+drag selects in either mode.");
        _newGroup.Click += (_, _) => NewGroup();
        _addEffect.Click += (_, _) => AddEffect();
        _tips.SetToolTip(_addEffect, "Add a gradient, wave, ripple or other effect over the colours");
        _effectMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColours());
        _tips.SetToolTip(_newGroup, "Make a named group of the selected keys (Ctrl+G)");
        _groupMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColours());
        _keyboard.HoverChanged += text => { _hint = text; UpdateStatus(); };

        _showOnKeyboard.CheckedChanged += (_, _) => Preview();
        _save.Click += (_, _) => Save();
        _toKeyboard.Click += (_, _) => SaveToKeyboard();
        _tips.SetToolTip(_toKeyboard, "Store this layout in the keyboard's own memory, so it shows when this app is not running");
        _revert.Click += (_, _) => Revert();

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                Save();
                e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode == Keys.G)
            {
                NewGroup();
                e.SuppressKeyPress = true;
            }
        };
        FormClosing += (_, e) =>
        {
            if (!ConfirmDiscard())
                e.Cancel = true;
        };
        FormClosed += (_, _) =>
        {
            _previewTimer.Stop();
            _preview(null);
        };
    }

    private void OnSystemColours(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color
            or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
            Theme.SystemChanged();
    }

    private void OnThemeChanged(Palette old)
    {
        SuspendLayout();
        Theme.Recolour(this, old);
        _baseMenu.BackColor = Theme.Raised;
        _baseMenu.ForeColor = Theme.Text;
        Theme.TitleBar(this);
        ResumeLayout();
        Invalidate(true);
    }

    /// <summary>Menu colours for the base colour menu, read from the theme as it draws.</summary>
    private sealed class MenuColours : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Raised;
        public override Color MenuItemSelected => Theme.RaisedHover;
        public override Color MenuItemSelectedGradientBegin => Theme.RaisedHover;
        public override Color MenuItemSelectedGradientEnd => Theme.RaisedHover;
        public override Color MenuItemBorder => Theme.RaisedHover;
        public override Color MenuBorder => Theme.Line;
        public override Color ImageMarginGradientBegin => Theme.Raised;
        public override Color ImageMarginGradientMiddle => Theme.Raised;
        public override Color ImageMarginGradientEnd => Theme.Raised;
    }

    // ---- The list ----

    private void LoadList(string? selectPath)
    {
        var unsaved = _entries.Where(e => e.Path is null).ToList();
        _entries.Clear();
        Directory.CreateDirectory(_folder);
        foreach (var path in Directory.GetFiles(_folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string name, detail;
            List<Rgb> colours = [];
            try
            {
                var doc = ProfileDocument.Load(path);
                name = doc.Name;
                detail = Detail(doc);
                colours = ListColours(doc);
            }
            catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
            {
                name = Path.GetFileName(path);
                detail = "Cannot be read";
            }
            _entries.Add(new Entry(path, name, detail) { Colours = colours });
        }
        _entries.AddRange(unsaved);

        _loading = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var e in _entries)
            _list.Items.Add(e);
        _list.EndUpdate();
        _loading = false;

        var index = selectPath is null
            ? (_current is null ? 0 : _entries.IndexOf(_current))
            : _entries.FindIndex(e => string.Equals(e.Path, selectPath, StringComparison.OrdinalIgnoreCase));
        if (_entries.Count == 0)
            NewProfile(null);
        else
            _list.SelectedIndex = Math.Clamp(index, 0, _entries.Count - 1);
    }

    private void DrawListItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _entries.Count)
            return;
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var entry = _entries[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        var hovered = e.Index == _listHover;
        var k = DeviceDpi / 96f;
        using (var back = new SolidBrush(Theme.Panel))
            g.FillRectangle(back, e.Bounds);
        var card = new RectangleF(e.Bounds.X + 0.5f, e.Bounds.Y + 2, e.Bounds.Width - 1, e.Bounds.Height - 4);

        // As Windows 11 lists do: a soft fill on hover, a stronger one when selected,
        // with an accent pill on the left that grows in.
        var fade = selected ? _selectionFade.Value : 0;
        var hoverFill = Theme.Mix(Theme.Panel, Theme.RaisedHover, hovered ? 0.6 : 0);
        var fill = selected ? Theme.Mix(hoverFill, Theme.RaisedHover, Math.Max(fade, 0.35f)) : hoverFill;
        if (fill.ToArgb() != Theme.Panel.ToArgb())
        {
            using var path = Theme.Rounded(card, Theme.Corner * k);
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }
        if (selected)
        {
            var pillHeight = 18 * k * Math.Max(fade, 0.2f);
            var pill = new RectangleF(card.X + 1, card.Y + (card.Height - pillHeight) / 2, 3 * k, pillHeight);
            using var path = Theme.Rounded(pill, 1.5f * k);
            using var brush = new SolidBrush(Theme.Accent);
            g.FillPath(brush, path);
        }

        // The profile's colours: its base as a square, with up to three painted colours beside it.
        var chip = new RectangleF(card.X + 12 * k, card.Y + (card.Height - 24 * k) / 2, 24 * k, 24 * k);
        for (var i = entry.Colours.Count - 1; i >= 1; i--)
        {
            var dot = new RectangleF(chip.Right - 3 * k + 8 * k * (i - 1), chip.Bottom - 10 * k, 10 * k, 10 * k);
            using var brush = new SolidBrush(entry.Colours[i].IsOff ? Theme.Off : ToColor(entry.Colours[i]));
            g.FillEllipse(brush, dot);
            using var pen = new Pen(fill, 1.5f * k);
            g.DrawEllipse(pen, dot);
        }
        if (entry.Colours.Count > 0)
        {
            using var path = Theme.Rounded(chip, 6 * k);
            using var brush = new SolidBrush(entry.Colours[0].IsOff ? Theme.Off : ToColor(entry.Colours[0]));
            g.FillPath(brush, path);
            using var pen = new Pen(Color.FromArgb(60, Theme.Text));
            g.DrawPath(pen, path);
        }

        var name = entry.Name + (ReferenceEquals(entry, _current) && _dirty ? " (changed)" : "") + (entry.Path is null ? " (not saved)" : "");
        var line = Font.Height;
        var textX = (int)(chip.Right + 26 * k);
        var top = (int)card.Y + ((int)card.Height - 2 * line - 2) / 2;
        TextRenderer.DrawText(g, name, Theme.Strong, new Rectangle(textX, top, (int)card.Right - textX - 8, line + 2), Theme.Text, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, entry.Detail, Theme.Small, new Rectangle(textX, top + line + 2, (int)card.Right - textX - 8, line + 2), Theme.Muted, TextFormatFlags.EndEllipsis);
    }

    private void SetListHover(int index)
    {
        if (index == _listHover)
            return;
        _listHover = index;
        _list.Invalidate();
    }

    private void OnSelect()
    {
        if (_loading)
            return;
        var entry = _list.SelectedIndex >= 0 ? _entries[_list.SelectedIndex] : null;
        if (ReferenceEquals(entry, _current))
            return;
        _selectionFade.Set(0);
        _selectionFade.To(1);
        if (!ConfirmDiscard())
        {
            _loading = true;
            _list.SelectedIndex = _current is null ? -1 : _entries.IndexOf(_current);
            _loading = false;
            return;
        }
        Open(entry);
    }

    private void Open(Entry? entry)
    {
        // Leaving an unsaved new profile without saving drops it.
        if (_current is { Path: null } old && !ReferenceEquals(old, entry))
        {
            _entries.Remove(old);
            _loading = true;
            _list.Items.Remove(old);
            _loading = false;
        }

        _current = entry;
        _dirty = false;
        if (entry is null)
        {
            ShowDocument(null);
            return;
        }
        if (entry.Unsaved is not null)
        {
            ShowDocument(entry.Unsaved);
            _dirty = true;
            UpdateStatus();
            return;
        }
        try
        {
            ShowDocument(ProfileDocument.Load(entry.Path!));
        }
        catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
        {
            ShowDocument(null);
            _status.Text = e.Message;
        }
    }

    private void ShowDocument(ProfileDocument? doc)
    {
        _loading = true;
        _doc = doc;
        _keyboard.Document = doc;
        _shownUsed = null;
        foreach (Control c in new Control[] { _nameField, _gamesField, _priorityField, _setBrightness, _brightness, _base, _save, _revert, _toKeyboard, _delete })
            c.Enabled = doc is not null;
        if (doc is not null)
        {
            _name.Text = doc.Name;
            _games.Text = string.Join(", ", doc.Games);
            _priorityField.Box.Text = doc.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _setBrightness.SetQuietly(doc.Brightness is not null);
            _brightness.Value = (int)Math.Round((doc.Brightness ?? 1) * 100);
            _brightness.Enabled = doc.Brightness is not null;
            _base.Colour = ToColor(doc.Base);
        }
        _loading = false;
        _shownGroups = null;
        _shownEffects = null;
        RefreshUsed();
        RefreshGroups();
        RefreshEffects();
        UpdateStatus();
        _list.Invalidate();
        Preview();
    }

    // ---- Editing ----

    private void Edit(Action<ProfileDocument> change)
    {
        if (_loading || _doc is null)
            return;
        change(_doc);
        _dirty = true;
        if (_current is not null)
        {
            _current.Name = _doc.Name;
            _current.Detail = Detail(_doc);
            _current.Colours = ListColours(_doc);
            if (_current.Path is null)
                _current.Unsaved = _doc;
        }
        _base.Colour = ToColor(_doc.Base);
        _keyboard.Invalidate();
        _list.Invalidate();
        RefreshUsed();
        RefreshGroups();
        RefreshEffects();
        UpdateStatus();
        Preview();
    }

    private void ClearKeys()
    {
        if (_doc is null || (_doc.KeyColours.Count == 0 && _doc.Zones.Count == 0))
            return;
        if (MessageBox.Show(this, "Set every key, the light bar, vents and logo back to the base colour?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
            Edit(d =>
            {
                d.KeyColours.Clear();
                d.Zones.Clear();
                foreach (var g in d.Groups)
                    g.Colour = d.Base; // groups stay, at the base colour
            });
    }

    /// <summary>
    /// A colour chosen from the palette or the paint swatch: it becomes the paint colour
    /// and, with keys selected, colours them. Whole groups in the selection change their
    /// own colour and keep their keys.
    /// </summary>
    private void ChooseColour(Rgb colour)
    {
        SetPaint(colour);
        var selected = _keyboard.Selection.ToList();
        if (_doc is null || selected.Count == 0)
            return;
        Edit(d =>
        {
            var set = selected.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var g in d.Groups.Where(g => g.Keys.Count > 0 && g.Keys.All(set.Contains)))
            {
                g.Colour = colour;
                set.ExceptWith(g.Keys);
            }
            foreach (var key in set)
                d.Paint(key, colour);
        });
    }

    private void SetPaint(Rgb colour)
    {
        _keyboard.PaintColour = colour;
        _paint.Colour = ToColor(colour);
        foreach (var s in _paletteSwatches.Concat(_used.Controls.OfType<Swatch>()))
            s.Selected = s.Colour.ToArgb() == _paint.Colour.ToArgb();
    }

    private void RefreshUsed()
    {
        // Rebuilding the swatches is slow, so only when the colours themselves change.
        var colours = (_doc?.UsedColours() ?? []).Take(6).ToList();
        if (_shownUsed is not null && colours.SequenceEqual(_shownUsed))
            return;
        _shownUsed = colours;
        _used.SuspendLayout();
        foreach (Control c in _used.Controls)
            c.Dispose();
        _used.Controls.Clear();
        foreach (var colour in colours)
        {
            // Added after the form scaled, so sized in screen pixels here.
            var s = new Swatch(ToColor(colour), LogicalToDeviceUnits(30)) { Selected = ToColor(colour).ToArgb() == _paint.Colour.ToArgb(), Margin = new Padding(1, 5, 1, 5) };
            s.Margin = Scaled(s.Margin);
            _tips.SetToolTip(s, colour.ToProfileText());
            s.Click += (_, _) => ChooseColour(colour);
            _used.Controls.Add(s);
        }
        if (_used.Controls.Count == 0)
        {
            var none = Theme.Label("Nothing painted yet", muted: true);
            none.Margin = Scaled(none.Margin);
            none.MinimumSize = new Size(0, LogicalToDeviceUnits(40));
            _used.Controls.Add(none);
        }
        _used.ResumeLayout();
    }

    // ---- Key groups ----

    // ---- Effects ----

    private void RefreshEffects()
    {
        _addEffect.Enabled = _doc is not null;
        var effects = _doc?.Effects ?? [];
        var signature = string.Join("|", effects.Select(e => System.Text.Json.JsonSerializer.Serialize(new ProfileFile { Effects = [e] }, ProfileLoader.JsonOptions)))
            + $"|{Theme.Current.IsDark}";
        if (signature != _shownEffects)
        {
            _shownEffects = signature;
            _effects.SuspendLayout();
            foreach (Control c in _effects.Controls)
                c.Dispose();
            _effects.Controls.Clear();
            for (var i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                var chip = new EffectChip(effect, Covers(effect), LogicalToDeviceUnits(36)) { Margin = Scaled(new Padding(0, 2, 6, 2)) };
                chip.Click += (_, _) => EditEffect(effect);
                chip.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right)
                        ShowEffectMenu(chip, effect, e.Location);
                };
                _tips.SetToolTip(chip, "Click to change; right-click to move or delete. Later effects draw over earlier ones.");
                _effects.Controls.Add(chip);
            }
            if (effects.Count == 0)
            {
                var none = Theme.Label("None: the keys show their own colours", muted: true);
                none.Margin = Scaled(none.Margin);
                none.MinimumSize = new Size(0, LogicalToDeviceUnits(40));
                _effects.Controls.Add(none);
            }
            _effects.ResumeLayout();
        }

        LightingProfile? profile = null;
        if (_doc is { Effects.Count: > 0 })
        {
            try
            {
                profile = _doc.ToLightingProfile(_current?.Path ?? "new profile.json");
            }
            catch (ProfileException)
            {
            }
        }
        _keyboard.ShowEffects(profile);
    }

    private string Covers(ProfileEffect e)
    {
        var keys = e.Keys?.Count ?? 0;
        var zones = e.Zones?.Count ?? 0;
        if (keys == 0 && zones == 0)
            return "whole keyboard";
        if (keys > 0 && _doc?.Groups.FirstOrDefault(g => g.Keys.Count == keys && g.Keys.All(k => e.Keys!.Contains(k, StringComparer.OrdinalIgnoreCase))) is { } group && zones == 0)
            return group.Name;
        return keys == 0 ? "light bar, vents and logo" : (keys == 1 ? "1 key" : $"{keys} keys") + (zones > 0 ? " and zones" : "");
    }

    /// <summary>The choices for what an effect covers; index is the one matching the effect's own keys.</summary>
    private (List<EffectForm.Coverage> Choices, int Index) Coverages(ProfileEffect? effect)
    {
        var zoneNames = LightingZones.All.Select(LightingZones.FieldName).ToList();
        var choices = new List<EffectForm.Coverage> { new("Whole keyboard", null, null) };
        var selection = _keyboard.Selection.ToList();
        if (selection.Count > 0)
            choices.Add(new($"Selected keys ({selection.Count})", selection, null));
        foreach (var g in _doc?.Groups ?? [])
            choices.Add(new($"Group: {g.Name} ({g.Keys.Count})", [.. g.Keys], null));
        choices.Add(new("Light bar, vents and logo", null, zoneNames));
        var index = 0;
        if (effect is { } e && ((e.Keys?.Count ?? 0) + (e.Zones?.Count ?? 0)) > 0)
        {
            index = choices.FindIndex(c =>
                (c.Keys ?? []).Order(StringComparer.OrdinalIgnoreCase).SequenceEqual((e.Keys ?? []).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase) &&
                (c.Zones ?? []).Order().SequenceEqual((e.Zones ?? []).Order(), StringComparer.OrdinalIgnoreCase));
            if (index < 0)
            {
                choices.Add(new($"Its own keys ({(e.Keys?.Count ?? 0) + (e.Zones?.Count ?? 0)})", e.Keys, e.Zones));
                index = choices.Count - 1;
            }
        }
        else if (selection.Count > 0 && effect is null)
        {
            index = 1; // a new effect with keys selected starts on them
        }
        return (choices, index);
    }

    private void AddEffect()
    {
        if (_doc is null)
            return;
        var (choices, index) = Coverages(null);
        using var form = new EffectForm(new ProfileEffect { Type = "wave" }, choices, index, "Add effect");
        if (form.ShowDialog(this) == DialogResult.OK)
            Edit(d => d.Effects.Add(form.Result));
    }

    private void EditEffect(ProfileEffect effect)
    {
        if (_doc is null)
            return;
        var (choices, index) = Coverages(effect);
        using var form = new EffectForm(effect, choices, index, "Change effect");
        if (form.ShowDialog(this) != DialogResult.OK)
            return;
        Edit(d =>
        {
            var at = d.Effects.IndexOf(effect);
            if (at >= 0)
                d.Effects[at] = form.Result;
        });
    }

    private void ShowEffectMenu(Control chip, ProfileEffect effect, Point at)
    {
        if (_doc is null)
            return;
        var i = _doc.Effects.IndexOf(effect);
        _effectMenu.Items.Clear();
        _effectMenu.BackColor = Theme.Raised;
        _effectMenu.ForeColor = Theme.Text;
        _effectMenu.Items.Add("Change...", null, (_, _) => EditEffect(effect));
        var earlier = _effectMenu.Items.Add("Move earlier (drawn under)", null, (_, _) => Edit(d => { d.Effects.RemoveAt(i); d.Effects.Insert(i - 1, effect); }));
        earlier.Enabled = i > 0;
        var later = _effectMenu.Items.Add("Move later (drawn over)", null, (_, _) => Edit(d => { d.Effects.RemoveAt(i); d.Effects.Insert(i + 1, effect); }));
        later.Enabled = i >= 0 && i < _doc.Effects.Count - 1;
        _effectMenu.Items.Add(new ToolStripSeparator());
        _effectMenu.Items.Add("Delete effect", null, (_, _) => Edit(d => d.Effects.Remove(effect)));
        _effectMenu.Show(chip, at);
    }

    private void RefreshGroups()
    {
        var selection = _keyboard.Selection.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _newGroup.Enabled = _doc is not null && selection.Count > 0;
        var groups = _doc?.Groups ?? [];
        var signature = string.Join("|", groups.Select(g => $"{g.Name}/{g.Colour}/{g.Keys.Count}")) + $"|{Theme.Current.IsDark}";
        if (signature != _shownGroups)
        {
            _shownGroups = signature;
            _groups.SuspendLayout();
            foreach (Control c in _groups.Controls)
                c.Dispose();
            _groups.Controls.Clear();
            foreach (var group in groups)
            {
                // Added after the form scaled, so sized in screen pixels here.
                var chip = new GroupChip(group, LogicalToDeviceUnits(36)) { Margin = Scaled(new Padding(0, 2, 6, 2)) };
                chip.Click += (_, _) => SelectGroup(group);
                chip.DoubleClick += (_, _) => RenameGroup(group);
                chip.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right)
                        ShowGroupMenu(chip, group, e.Location);
                };
                _tips.SetToolTip(chip, $"{group.Name}: {string.Join(", ", group.Keys)}. Click to select its keys; right-click for more.");
                _groups.Controls.Add(chip);
            }
            if (groups.Count == 0)
            {
                var none = Theme.Label("Select keys, then New group", muted: true);
                none.Margin = Scaled(none.Margin);
                none.MinimumSize = new Size(0, LogicalToDeviceUnits(40));
                _groups.Controls.Add(none);
            }
            _groups.ResumeLayout();
        }
        foreach (var chip in _groups.Controls.OfType<GroupChip>())
            chip.Selected = chip.Group.Keys.Count > 0 && chip.Group.Keys.Count == selection.Count && chip.Group.Keys.All(selection.Contains);
    }

    private void SelectGroup(NamedKeyGroup group)
    {
        _keyboard.Select(group.Keys);
        _keyboard.Focus();
    }

    private void NewGroup()
    {
        if (_doc is null || _keyboard.Selection.Count == 0)
            return;
        var keys = _keyboard.Selection.ToList();
        if (Prompt.Ask(this, "New group", $"Name for the group of {keys.Count} key(s)", _doc.UniqueGroupName("Group")) is not { } name)
            return;
        Edit(d => d.CreateGroup(d.UniqueGroupName(name), keys));
    }

    private void RenameGroup(NamedKeyGroup group)
    {
        if (Prompt.Ask(this, "Rename group", "Group name", group.Name) is not { } name || name == group.Name)
            return;
        Edit(d => group.Name = d.UniqueGroupName(name));
    }

    private void ShowGroupMenu(Control chip, NamedKeyGroup group, Point at)
    {
        var selected = _keyboard.Selection.ToList();
        _groupMenu.Items.Clear();
        _groupMenu.BackColor = Theme.Raised;
        _groupMenu.ForeColor = Theme.Text;
        _groupMenu.Items.Add("Select its keys", null, (_, _) => SelectGroup(group));
        _groupMenu.Items.Add("Rename...", null, (_, _) => RenameGroup(group));
        _groupMenu.Items.Add("Use the paint colour", null, (_, _) => Edit(_ => group.Colour = FromColor(_paint.Colour)));
        _groupMenu.Items.Add("Choose a colour...", null, (_, _) =>
        {
            if (PickColour(group.Colour) is { } c)
                Edit(_ => group.Colour = c);
        });
        _groupMenu.Items.Add(new ToolStripSeparator());
        var add = _groupMenu.Items.Add($"Add the selected keys ({selected.Count(k => !group.Contains(k))})", null, (_, _) => Edit(d => d.AddToGroup(group, selected)));
        add.Enabled = selected.Any(k => !group.Contains(k));
        var remove = _groupMenu.Items.Add($"Remove the selected keys ({selected.Count(group.Contains)})", null, (_, _) => Edit(d => d.RemoveFromGroup(group, selected)));
        remove.Enabled = selected.Any(group.Contains);
        _groupMenu.Items.Add(new ToolStripSeparator());
        _groupMenu.Items.Add("Delete group (keys keep their colour)", null, (_, _) => Edit(d => d.DeleteGroup(group)));
        _groupMenu.Show(chip, at);
    }

    private Padding Scaled(Padding p) =>
        new(LogicalToDeviceUnits(p.Left), LogicalToDeviceUnits(p.Top), LogicalToDeviceUnits(p.Right), LogicalToDeviceUnits(p.Bottom));

    private Rgb? PickColour(Rgb start)
    {
        // The dialog cannot show "off"; black there is off too.
        _colourDialog.Color = ToColor(start);
        return _colourDialog.ShowDialog(this) == DialogResult.OK ? FromColor(_colourDialog.Color) : null;
    }

    private void BrowseGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose the game's .exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        var exe = Path.GetFileName(dialog.FileName);
        var games = ParseGames(_games.Text);
        if (!games.Any(g => LightingProfile.NormaliseGame(g) == LightingProfile.NormaliseGame(exe)))
            _games.Text = string.Join(", ", games.Append(exe));
    }

    private static List<string> ParseGames(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // ---- Profiles ----

    private void NewProfile(ProfileDocument? from)
    {
        if (!ConfirmDiscard())
            return;
        var doc = from is null
            ? new ProfileDocument { Name = "New profile", Base = Rgb.Black }
            : ProfileDocument.FromFile(from.ToFile(), from.Name);
        if (from is not null)
            doc.Name = from.Name + " copy";
        var entry = new Entry(null, doc.Name, Detail(doc)) { Unsaved = doc, Colours = ListColours(doc) };
        _entries.Add(entry);
        _loading = true;
        _list.Items.Add(entry);
        _list.SelectedItem = entry;
        _loading = false;
        _dirty = false; // the previous profile was saved or discarded above
        Open(entry);
        _name.Focus();
        _name.SelectAll();
    }

    private bool Save()
    {
        if (_doc is null || _current is null)
            return true;
        if (string.IsNullOrWhiteSpace(_doc.Name))
        {
            MessageBox.Show(this, "Give the profile a name.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _name.Focus();
            return false;
        }

        var path = _current.Path ?? ProfileDocument.NewFileName(_folder, _doc.Name);
        try
        {
            if (_current.Path is not null && File.Exists(path) && File.ReadAllText(path).Contains("//", StringComparison.Ordinal)
                && MessageBox.Show(this, $"{Path.GetFileName(path)} has comments, which saving removes. Save anyway?", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            {
                return false;
            }
            File.WriteAllText(path, _doc.ToJson(KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not save {Path.GetFileName(path)}: {e.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        _current.Path = path;
        _current.Unsaved = null;
        _dirty = false;
        Log.Write($"Saved {Path.GetFileName(path)} from the editor");

        var otherIdle = _doc.IsIdleLayout ? OtherIdleProfile(path) : null;
        LoadList(path);
        _status.Text = otherIdle is null
            ? $"Saved {Path.GetFileName(path)}"
            : $"Saved {Path.GetFileName(path)}. {otherIdle} also has no games; only the first idle layout by file name is used.";
        return true;
    }

    private string? OtherIdleProfile(string path)
    {
        foreach (var e in _entries.Where(e => e.Path is not null && !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (ProfileDocument.Load(e.Path!).IsIdleLayout)
                    return Path.GetFileName(e.Path);
            }
            catch (Exception ex) when (ex is ProfileException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    private void Revert()
    {
        if (_current is null || !_dirty)
            return;
        if (_current.Path is null)
        {
            var doc = new ProfileDocument { Name = "New profile", Base = Rgb.Black };
            _current.Unsaved = doc;
            ShowDocument(doc);
            _dirty = true;
            UpdateStatus();
            return;
        }
        _dirty = false;
        var entry = _current;
        _current = null;
        Open(entry);
    }

    private void DeleteCurrent()
    {
        if (_current is null)
            return;
        if (_current.Path is null)
        {
            _dirty = false;
            var gone = _current;
            Open(null);
            _entries.Remove(gone);
            _list.Items.Remove(gone);
            if (_entries.Count > 0)
                _list.SelectedIndex = 0;
            return;
        }
        var file = Path.GetFileName(_current.Path);
        if (MessageBox.Show(this, $"Move {file} ({_current.Name}) to the Recycle Bin?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(_current.Path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            MessageBox.Show(this, $"Could not delete {file}: {e.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Log.Write($"Deleted {file} from the editor");
        _dirty = false;
        _current = null;
        LoadList(selectPath: null);
        _status.Text = $"Moved {file} to the Recycle Bin";
    }

    /// <summary>Asks to save unsaved changes. False means stay where we are.</summary>
    private bool ConfirmDiscard()
    {
        if (!_dirty || _doc is null || _current is null)
            return true;
        var answer = MessageBox.Show(this, $"Save the changes to {_doc.Name}?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.Cancel)
            return false;
        if (answer == DialogResult.Yes)
            return Save();
        _dirty = false;
        return true;
    }

    // ---- Status and preview ----

    private void SaveToKeyboard()
    {
        if (_doc is null)
            return;
        LightingProfile profile;
        try
        {
            profile = _doc.ToLightingProfile(_current?.Path ?? "new profile.json");
        }
        catch (ProfileException e)
        {
            MessageBox.Show(this, e.Message, "Save to keyboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        KeyboardSaveForm.SaveProfile(this, profile, _layout.SelectedIndex == 1 ? WindowsKeyboardLayout.Us : WindowsKeyboardLayout.Uk);
    }

    private void UpdateStatus()
    {
        if (_doc is null)
        {
            _status.Text = "";
            return;
        }
        var where = _current?.Path is { } p ? Path.GetFileName(p) : "not saved yet";
        var kept = _doc.Kept.Count > 0 ? $" Also lights {_doc.Kept.Sum(g => g.Keys?.Count ?? 0)} lamp or key name(s) not shown here." : "";
        var selected = _keyboard.Selection.Count;
        _status.Text = _hint is not null ? _hint
            : selected > 0 ? $"{selected} key(s) selected: pick a colour, or New group (Ctrl+G). Esc clears."
            : _keyboard.SelectMode ? $"{where}{(_dirty ? ", not saved" : "")}. Click or drag to select; Ctrl adds; Ctrl+A selects all.{kept}"
            : $"{where}{(_dirty ? ", not saved" : "")}. Click or drag to paint; Ctrl+drag selects; right-click resets; Alt+click picks.{kept}";
        _brightnessValue.Text = _doc.Brightness is { } b ? $"{b:P0}" : "Default";
        _gamesHint.Text = _doc.IsIdleLayout ? "No games: shown when no game is running" : "";
        Text = $"Legion Lighting Profiles - {_doc.Name}{(_dirty ? " *" : "")}";
    }

    private void Preview()
    {
        if (_previewTimer.Enabled)
        {
            _previewPending = true;
            return;
        }
        _previewPending = false;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        if (!_showOnKeyboard.Checked || _doc is null)
            _preview(null);
        else
            _preview(_doc.ToLightingProfile(_current?.Path ?? Path.Combine(_folder, "preview.json")));
        // Wait at least twice as long as the keyboard took, so it is never sent frames faster than it can show them.
        _previewTimer.Interval = Math.Clamp((int)(watch.ElapsedMilliseconds * 2), 30, 250);
        _previewTimer.Start();
    }

    private static Color ToColor(Rgb c) => Color.FromArgb(c.R, c.G, c.B);
    private static Rgb FromColor(Color c) => new(c.R, c.G, c.B);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemColours;
            _previewTimer.Dispose();
            _colourDialog.Dispose();
            _tips.Dispose();
            _baseMenu.Dispose();
            _groupMenu.Dispose();
            _effectMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
