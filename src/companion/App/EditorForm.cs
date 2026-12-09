using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>
/// Lists the profiles and edits one at a time on a drawn keyboard. While "Show on
/// keyboard" is ticked, every change is sent to the preview callback so the real
/// keyboard follows the editor; closing the window hands it back to the normal rules.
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

    private readonly ListBox _list = Theme.Style(new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, ItemHeight = 34, DrawMode = DrawMode.OwnerDrawFixed });
    private readonly TextBox _name = Theme.Style(new TextBox { Width = 260 });
    private readonly TextBox _games = Theme.Style(new TextBox { Width = 380, PlaceholderText = "cod.exe, other.exe (empty = idle layout)" });
    private readonly NumericUpDown _priority = Theme.Style(new NumericUpDown { Width = 60, Minimum = -100, Maximum = 100 });
    private readonly CheckBox _setBrightness = Theme.Style(new CheckBox { Text = "Brightness" });
    private readonly TrackBar _brightness = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 160, AutoSize = false, Height = 28, BackColor = Theme.Window };
    private readonly Label _brightnessValue = Theme.Label("", dim: true);
    private readonly ComboBox _layout = Theme.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 });
    private readonly Swatch _paint = new(Color.White, 34);
    private readonly Swatch _base = new(Color.Black, 34);
    private readonly FlowLayoutPanel _used = new() { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
    private readonly List<Swatch> _paletteSwatches = [];
    private readonly KeyboardView _keyboard = new() { Dock = DockStyle.Fill };
    private readonly Label _status = Theme.Label("", dim: true);
    private readonly CheckBox _showOnKeyboard = Theme.Style(new CheckBox { Text = "Show on keyboard", Checked = true });
    private readonly Button _save = Theme.Button("Save", primary: true);
    private readonly Button _revert = Theme.Button("Revert");
    private readonly Button _delete = Theme.Button("Delete");
    private readonly ColorDialog _colourDialog = new() { FullOpen = true, AnyColor = true };
    private readonly ToolTip _tips = new();
    private readonly ContextMenuStrip _baseMenu = new();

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
    }

    public EditorForm(string folder, Action<LightingProfile?> preview)
    {
        _folder = folder;
        _preview = preview;

        Text = "Legion Lighting Profiles";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1360, 760);
        MinimumSize = new Size(980, 560);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;
        using (var iconStream = typeof(EditorForm).Assembly.GetManifestResourceStream("app.ico"))
        {
            if (iconStream is not null)
                Icon = new Icon(iconStream);
        }

        _list.ItemHeight = Font.Height * 2 + 12;
        BuildLayout();
        WireEvents();

        _layout.Items.AddRange([KeyboardLayout.Uk.Name, KeyboardLayout.Us.Name]);
        _layout.SelectedIndex = InputLanguage.CurrentInputLanguage.LayoutName.Equals("US", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        LoadList(selectPath: null);
        SetPaint(Palette[0]);
    }

    // ---- Layout ----

    private void BuildLayout()
    {
        // Left: the profile list and its buttons.
        var left = new TableLayoutPanel { Dock = DockStyle.Left, Width = 250, BackColor = Theme.Panel, Padding = new Padding(10), RowCount = 3, ColumnCount = 1 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = Theme.Label("Profiles");
        heading.Font = new Font(Font.FontFamily, 11f, FontStyle.Bold);
        heading.Margin = new Padding(3, 0, 3, 8);
        left.Controls.Add(heading);
        _list.BackColor = Theme.Panel;
        left.Controls.Add(_list);
        var listButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        var add = Theme.Button("New");
        var copy = Theme.Button("Duplicate");
        var folder = Theme.Button("Folder");
        add.Click += (_, _) => NewProfile(null);
        copy.Click += (_, _) => { if (_doc is not null) NewProfile(_doc); };
        _delete.Click += (_, _) => DeleteCurrent();
        folder.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_folder}\"") { UseShellExecute = true })?.Dispose();
        listButtons.Controls.AddRange([add, copy, _delete, folder]);
        left.Controls.Add(listButtons);

        // Right: settings rows, the keyboard, then the status bar.
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 10), RowCount = 4, ColumnCount = 1 };
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var row1 = Flow();
        var browseGame = Theme.Button("Add .exe...");
        browseGame.Click += (_, _) => BrowseGame();
        row1.Controls.AddRange([Theme.Label("Name"), _name, Theme.Label("Games"), _games, browseGame, Theme.Label("Priority"), _priority]);
        _priority.Margin = new Padding(3, 5, 3, 3);
        _name.Margin = _games.Margin = new Padding(3, 5, 12, 3);
        right.Controls.Add(row1);

        var row2 = Flow();
        row2.Controls.Add(Theme.Label("Paint"));
        row2.Controls.Add(_paint);
        var paletteBox = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(6, 0, 6, 0) };
        foreach (var c in Palette)
        {
            var s = new Swatch(ToColor(c));
            s.Click += (_, _) => SetPaint(c);
            if (c.IsOff)
                _tips.SetToolTip(s, "Off: paint keys or zones with this to turn their lights off");
            _paletteSwatches.Add(s);
            paletteBox.Controls.Add(s);
        }
        row2.Controls.Add(paletteBox);
        row2.Controls.Add(Theme.Label("In use", dim: true));
        row2.Controls.Add(_used);
        var gap = Theme.Label("   ");
        row2.Controls.Add(gap);
        row2.Controls.Add(Theme.Label("Base"));
        row2.Controls.Add(_base);
        var fill = Theme.Button("Reset all");
        fill.Click += (_, _) => ClearKeys();
        row2.Controls.Add(fill);
        _setBrightness.Margin = new Padding(14, 7, 0, 3);
        row2.Controls.AddRange([_setBrightness, _brightness, _brightnessValue, Theme.Label("Keyboard"), _layout]);
        _layout.Margin = new Padding(3, 5, 3, 3);
        right.Controls.Add(row2);

        right.Controls.Add(_keyboard);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1 };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.AutoEllipsis = true;
        _status.AutoSize = false;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        bottom.Controls.Add(_status);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        _showOnKeyboard.Margin = new Padding(3, 8, 12, 3);
        actions.Controls.AddRange([_showOnKeyboard, _revert, _save]);
        bottom.Controls.Add(actions);
        right.Controls.Add(bottom);

        Controls.Add(right);
        Controls.Add(left);
        AcceptButton = null;
    }

    private static FlowLayoutPanel Flow() => new() { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };

    private void WireEvents()
    {
        _list.DrawItem += DrawListItem;
        _list.SelectedIndexChanged += (_, _) => OnSelect();

        _name.TextChanged += (_, _) => Edit(d => d.Name = _name.Text);
        _games.TextChanged += (_, _) => Edit(d => d.Games = ParseGames(_games.Text));
        _priority.ValueChanged += (_, _) => Edit(d => d.Priority = (int)_priority.Value);
        _setBrightness.CheckedChanged += (_, _) =>
        {
            _brightness.Enabled = _setBrightness.Checked;
            Edit(d => d.Brightness = _setBrightness.Checked ? _brightness.Value / 100.0 : null);
        };
        _brightness.ValueChanged += (_, _) => Edit(d => d.Brightness = _brightness.Value / 100.0);
        _layout.SelectedIndexChanged += (_, _) => _keyboard.KeyboardLayout = _layout.SelectedIndex == 1 ? KeyboardLayout.Us : KeyboardLayout.Uk;

        _paint.Click += (_, _) => { if (PickColour(FromColor(_paint.Colour)) is { } c) SetPaint(c); };
        _baseMenu.Items.Add("Choose a colour...", null, (_, _) =>
        {
            if (_doc is not null && PickColour(_doc.Base) is { } c)
                Edit(d => d.SetBase(c));
        });
        _baseMenu.Items.Add("Use the paint colour", null, (_, _) => Edit(d => d.SetBase(FromColor(_paint.Colour))));
        _baseMenu.Items.Add("Off", null, (_, _) => Edit(d => d.SetBase(Rgb.Black)));
        _base.Click += (_, _) => { if (_doc is not null) _baseMenu.Show(_base, new Point(0, _base.Height)); };
        _tips.SetToolTip(_base, "Base colour: every key and zone you have not painted. Click to change it or turn it off.");
        _tips.SetToolTip(_paint, "Paint colour. Click to choose any colour.");

        _keyboard.Changed += () => Edit(_ => { });
        _keyboard.ColourPicked += SetPaint;
        _keyboard.HoverChanged += text => { _hint = text; UpdateStatus(); };

        _showOnKeyboard.CheckedChanged += (_, _) => Preview();
        _save.Click += (_, _) => Save();
        _revert.Click += (_, _) => Revert();

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                Save();
                e.SuppressKeyPress = true;
            }
        };
        FormClosing += (_, e) =>
        {
            if (!ConfirmDiscard())
                e.Cancel = true;
        };
        FormClosed += (_, _) => _preview(null);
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
            try
            {
                var doc = ProfileDocument.Load(path);
                name = doc.Name;
                detail = doc.IsIdleLayout ? "Idle layout" : string.Join(", ", doc.Games);
            }
            catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
            {
                name = Path.GetFileName(path);
                detail = "Cannot be read";
            }
            _entries.Add(new Entry(path, name, detail));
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
        var entry = _entries[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? Theme.Field : Theme.Panel))
            e.Graphics.FillRectangle(back, e.Bounds);
        if (selected)
        {
            using var bar = new SolidBrush(Theme.Primary);
            e.Graphics.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
        }
        var name = entry.Name + (ReferenceEquals(entry, _current) && _dirty ? " *" : "") + (entry.Path is null ? " (not saved)" : "");
        using var bold = new Font(Font, FontStyle.Bold);
        var line = Font.Height;
        TextRenderer.DrawText(e.Graphics, name, bold, new Rectangle(e.Bounds.X + 12, e.Bounds.Y + 5, e.Bounds.Width - 14, line + 2), Theme.Text, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, entry.Detail, Font, new Rectangle(e.Bounds.X + 12, e.Bounds.Y + 6 + line, e.Bounds.Width - 14, line + 2), Theme.DimText, TextFormatFlags.EndEllipsis);
    }

    private void OnSelect()
    {
        if (_loading)
            return;
        var entry = _list.SelectedIndex >= 0 ? _entries[_list.SelectedIndex] : null;
        if (ReferenceEquals(entry, _current))
            return;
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
        foreach (Control c in new Control[] { _name, _games, _priority, _setBrightness, _brightness, _base, _save, _revert, _delete })
            c.Enabled = doc is not null;
        if (doc is not null)
        {
            _name.Text = doc.Name;
            _games.Text = string.Join(", ", doc.Games);
            _priority.Value = Math.Clamp(doc.Priority, (int)_priority.Minimum, (int)_priority.Maximum);
            _setBrightness.Checked = doc.Brightness is not null;
            _brightness.Value = (int)Math.Round((doc.Brightness ?? 1) * 100);
            _brightness.Enabled = doc.Brightness is not null;
            _base.Colour = ToColor(doc.Base);
        }
        _loading = false;
        RefreshUsed();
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
            _current.Detail = _doc.IsIdleLayout ? "Idle layout" : string.Join(", ", _doc.Games);
            if (_current.Path is null)
                _current.Unsaved = _doc;
        }
        _base.Colour = ToColor(_doc.Base);
        _keyboard.Invalidate();
        _list.Invalidate();
        RefreshUsed();
        UpdateStatus();
        Preview();
    }

    private void ClearKeys()
    {
        if (_doc is null || (_doc.KeyColours.Count == 0 && _doc.Zones.Count == 0))
            return;
        if (MessageBox.Show(this, "Set every key, the light bar, vents and logo back to the base colour?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
            Edit(d => { d.KeyColours.Clear(); d.Zones.Clear(); });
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
        _used.SuspendLayout();
        foreach (Control c in _used.Controls)
            c.Dispose();
        _used.Controls.Clear();
        foreach (var colour in (_doc?.UsedColours() ?? []).Where(c => !Palette.Contains(c)).Take(8))
        {
            var s = new Swatch(ToColor(colour)) { Selected = ToColor(colour).ToArgb() == _paint.Colour.ToArgb() };
            s.Click += (_, _) => SetPaint(colour);
            _used.Controls.Add(s);
        }
        if (_used.Controls.Count == 0)
            _used.Controls.Add(Theme.Label("none", dim: true));
        _used.ResumeLayout();
    }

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
            ? new ProfileDocument { Name = "New profile", Base = new Rgb(101, 0, 255) }
            : ProfileDocument.FromFile(from.ToFile(), from.Name);
        if (from is not null)
            doc.Name = from.Name + " copy";
        var entry = new Entry(null, doc.Name, doc.IsIdleLayout ? "Idle layout" : string.Join(", ", doc.Games)) { Unsaved = doc };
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
            var doc = new ProfileDocument { Name = "New profile", Base = new Rgb(101, 0, 255) };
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

    private void UpdateStatus()
    {
        if (_doc is null)
        {
            _status.Text = "";
            return;
        }
        var where = _current?.Path is { } p ? Path.GetFileName(p) : "not saved yet";
        var kept = _doc.Kept.Count > 0 ? $" Also lights {_doc.Kept.Sum(g => g.Keys?.Count ?? 0)} lamp or key name(s) not shown here." : "";
        _status.Text = _hint is not null
            ? _hint
            : $"{where}{(_dirty ? " (changed)" : "")}. Drag to paint keys, light bar, vents and logo; right-click resets to the base colour, Alt+click picks a colour.{kept}";
        _brightnessValue.Text = _doc.Brightness is { } b ? $"{b:P0}" : "keyboard default";
        Text = $"Legion Lighting Profiles - {_doc.Name}{(_dirty ? " *" : "")}";
    }

    private void Preview()
    {
        if (!_showOnKeyboard.Checked || _doc is null)
        {
            _preview(null);
            return;
        }
        _preview(_doc.ToLightingProfile(_current?.Path ?? Path.Combine(_folder, "preview.json")));
    }

    private static Color ToColor(Rgb c) => Color.FromArgb(c.R, c.G, c.B);
    private static Rgb FromColor(Color c) => new(c.R, c.G, c.B);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _colourDialog.Dispose();
            _tips.Dispose();
            _baseMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
