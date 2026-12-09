namespace LegionLightingProfiles;

/// <summary>Asks for the LLT export, the profile name and the game's exe.</summary>
internal sealed class ImportForm : Form
{
    private readonly TextBox _file = new() { Width = 320 };
    private readonly TextBox _name = new() { Width = 320 };
    private readonly TextBox _game = new() { Width = 320, PlaceholderText = "for example cod.exe" };
    private readonly CheckBox _replace = new() { Text = "Replace a profile with the same file name", AutoSize = true };

    public string LltFile => _file.Text.Trim();
    public string ProfileName => _name.Text.Trim();
    public string Game => _game.Text.Trim();
    public bool Replace => _replace.Checked;

    public ImportForm()
    {
        Text = "Import LLT layout";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var browseFile = new Button { Text = "Browse...", AutoSize = true };
        browseFile.Click += (_, _) => Browse(_file, "LLT Spectrum export (*.json)|*.json", fillName: true);
        var browseGame = new Button { Text = "Browse...", AutoSize = true };
        browseGame.Click += (_, _) => Browse(_game, "Programs (*.exe)|*.exe", fillName: false);

        var ok = new Button { Text = "Import", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK)
                return;
            var missing = LltFile.Length == 0 ? "the LLT export" : Game.Length == 0 ? "the game's .exe" : null;
            if (missing is null)
                return;
            MessageBox.Show(this, $"Choose {missing}.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            e.Cancel = true;
        };

        var grid = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control field, Control? extra)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) });
            grid.Controls.Add(field);
            if (extra is null)
                grid.Controls.Add(new Label { AutoSize = true });
            else
                grid.Controls.Add(extra);
        }
        Row("LLT export:", _file, browseFile);
        Row("Profile name:", _name, null);
        Row("Game (.exe):", _game, browseGame);
        grid.Controls.Add(new Label { AutoSize = true });
        grid.Controls.Add(_replace);
        grid.Controls.Add(new Label { AutoSize = true });

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 3);
        Controls.Add(grid);
    }

    private void Browse(TextBox target, string filter, bool fillName)
    {
        using var dialog = new OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        target.Text = fillName ? dialog.FileName : Path.GetFileName(dialog.FileName);
        if (fillName && _name.Text.Length == 0)
            _name.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
    }
}
