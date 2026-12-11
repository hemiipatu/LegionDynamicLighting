using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>Asks which of the keyboard's own profiles to write a layout or backup into.</summary>
internal sealed class KeyboardSaveForm : Form
{
    private readonly Segmented _slots;

    private KeyboardSaveForm(string title, string what, int current)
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
        ClientSize = new Size(520, 290);
        HandleCreated += (_, _) => Theme.TitleBar(this);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 14), ColumnCount = 1, RowCount = 5, BackColor = Theme.Window };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 4; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var intro = Paragraph($"{what} The keyboard shows it when this app is not lighting it: at start-up, after the app or driver stops, and on other systems.");
        layout.Controls.Add(intro);

        var caption = Theme.Label($"Keyboard profile (now showing: {current})", height: 26);
        caption.Margin = new Padding(0, 6, 0, 2);
        layout.Controls.Add(caption);

        var names = Enumerable.Range(SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot).Select(n => n.ToString()).ToArray();
        _slots = new Segmented(names) { Margin = new Padding(0, 0, 0, 10) };
        _slots.SetQuietly(Math.Clamp(current, SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot) - SpectrumProtocol.FirstSlot);
        layout.Controls.Add(_slots);

        layout.Controls.Add(Paragraph($"This replaces what Lenovo Vantage or Lenovo Legion Toolkit stored in that profile. A copy of it is saved first in the keyboard-backups folder, to restore from the tray menu.", muted: true));

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty, BackColor = Theme.Window };
        var ok = new FlatButton("Save to keyboard", FlatButtonKind.Primary) { DialogResult = DialogResult.OK };
        var cancel = new FlatButton("Cancel") { DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([ok, cancel]);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(false);
        PerformLayout();
    }

    private static Label Paragraph(string text, bool muted = false) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(470, 0),
        ForeColor = muted ? Theme.Muted : Theme.Text,
        Margin = new Padding(0, 0, 0, 6),
    };

    private int Slot => _slots.SelectedIndex + SpectrumProtocol.FirstSlot;

    /// <summary>Asks for a profile; null if cancelled or the keyboard cannot be reached.</summary>
    private static int? AskSlot(IWin32Window? owner, string title, string what)
    {
        if (KeyboardMemory.CurrentSlot() is not { } current)
        {
            MessageBox.Show(owner, "The Spectrum keyboard could not be reached. Check that Lenovo Vantage and Lenovo Legion Toolkit are not using it.",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
        using var form = new KeyboardSaveForm(title, what, current);
        return form.ShowDialog(owner) == DialogResult.OK ? form.Slot : null;
    }

    /// <summary>Saves a profile's layout to the keyboard, asking which keyboard profile first.</summary>
    public static void SaveProfile(IWin32Window? owner, LightingProfile profile, WindowsKeyboardLayout layout)
    {
        const string title = "Save to keyboard";
        if (AskSlot(owner, title, $"Saves \"{profile.Name}\" into the keyboard's own memory as fixed colours.") is not { } slot)
            return;
        try
        {
            var result = KeyboardMemory.Save(profile, slot, layout);
            var skipped = result.Unmatched.Count > 0 ? $"\n\nNot on this keyboard, so not saved: {string.Join(", ", result.Unmatched)}." : "";
            MessageBox.Show(owner, $"Saved \"{profile.Name}\" to keyboard profile {slot} ({result.Effects} colour(s)).\n\nIts previous contents are in {result.Backup}.{skipped}",
                title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e) when (e is SpectrumException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"Save to keyboard failed: {e.Message}");
            MessageBox.Show(owner, e.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Writes a backup back into one of the keyboard's profiles.</summary>
    public static void RestoreBackup(IWin32Window? owner)
    {
        const string title = "Restore keyboard profile";
        Directory.CreateDirectory(KeyboardMemory.BackupFolder);
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Keyboard backups (*.json)|*.json",
            InitialDirectory = KeyboardMemory.BackupFolder,
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return;
        try
        {
            var backup = KeyboardBackup.FromJson(File.ReadAllText(dialog.FileName));
            if (AskSlot(owner, title, $"Writes the backup of keyboard profile {backup.Slot} from {backup.Saved:d MMMM yyyy HH:mm} back into the keyboard.") is not { } slot)
                return;
            var previous = KeyboardMemory.Restore(backup, slot);
            MessageBox.Show(owner, $"Restored keyboard profile {slot}.\n\nWhat it held before is in {previous}.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e) when (e is SpectrumException or ProfileException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
        {
            Log.Write($"Restore keyboard profile failed: {e.Message}");
            MessageBox.Show(owner, e.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
