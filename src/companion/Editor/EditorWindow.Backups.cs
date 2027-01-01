using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace LegionLightingProfiles.Editor;

/// <summary>Backups of the profiles and settings: the Settings card, restoring, and moving to another PC.</summary>
internal sealed partial class EditorWindow
{
    private Action? _refreshBackups;

    private (string Folder, bool FellBack) BackupFolder() => Backups.Folder(_options.ProfilesFolder, _settings.BackupFolder);

    private string Version => UpdateCheck.Show(AppVersion);

    /// <summary>The Backups card on the Settings page.</summary>
    private void MakeBackups(StackPanel group, Action<EditorSettings> change)
    {
        TextBlock lastTitle = null!, lastAbout = null!; // made below; the buttons before them call Show
        var (_, auto) = Switch(group, "\uE777", "Back up automatically", "Profiles and settings, each day you change them.", "BackUpAutomatically");
        auto.IsOn = _settings.BackUpAutomatically;
        auto.Toggled += (_, _) => change(_settings with { BackUpAutomatically = auto.IsOn });

        var copies = Named(new NumberBox
        {
            Minimum = Backups.MinCopies, Maximum = Backups.MaxCopies, Value = _settings.CopiesToKeep, SmallChange = 1, LargeChange = 10, Width = 120,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
        }, "CopiesToKeep", "Copies to keep");
        copies.ValueChanged += (_, e) =>
        {
            if (!double.IsNaN(e.NewValue) && (int)e.NewValue != _settings.CopiesToKeep)
                change(_settings with { CopiesToKeep = Math.Clamp((int)e.NewValue, Backups.MinCopies, Backups.MaxCopies) });
        };
        Row(group, "\uE8F1", "Copies to keep", "The oldest is removed when there are more.", copies);

        var folderButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var folderRow = Row(group, "\uE8B7", "Backup folder", "", folderButtons);
        var folderAbout = (TextBlock)folderRow.FindName("About");
        folderAbout.IsTextSelectionEnabled = true;
        var useDefault = Named(new HyperlinkButton { Content = "Use the default", Padding = new Thickness(8, 4, 8, 4) }, "BackupFolderDefault");
        folderButtons.Children.Add(useDefault);
        folderButtons.Children.Add(Button("Change\u2026", "BackupFolderChange", () => _ = ChooseFolder()));

        var nowButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var lastRow = Row(group, "\uE81C", "", "", nowButtons);
        lastTitle = (TextBlock)lastRow.FindName("Title");
        lastAbout = (TextBlock)lastRow.FindName("About");
        AutomationProperties.SetLiveSetting(lastTitle, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        nowButtons.Children.Add(Button("Back up now", "BackUpNow", () => _ = BackUpNow()));
        nowButtons.Children.Add(Button("Restore\u2026", "RestoreBackup", () => _ = RestoreDialog()));

        var moveButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Row(group, "\uEDE1", "Move to another PC", "All profiles and settings in one .zip file.", moveButtons);
        moveButtons.Children.Add(Button("Export\u2026", "ExportBackup", () => _ = Export()));
        moveButtons.Children.Add(Button("Import\u2026", "ImportBackup", () => _ = Import(null)));

        void Show()
        {
            var (folder, fellBack) = BackupFolder();
            var mine = _settings.BackupFolder is not null;
            useDefault.Visibility = mine ? Visibility.Visible : Visibility.Collapsed;
            folderAbout.Text = fellBack ? $"{_settings.BackupFolder} can't be used, so backups go to {folder} for now."
                : mine ? folder : $"{folder} (beside the profiles)";
            Themed.Set(folderAbout, TextBlock.ForegroundProperty, fellBack ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
            var all = Backups.List(folder);
            lastTitle.Text = all.FirstOrDefault() is { } newest ? $"Last backup {When(newest.Manifest.Created)}" : "No backups yet";
            lastAbout.Text = all.Count switch { 0 => "Back up now, or wait for the first automatic one.", 1 => "1 backup kept.", var n => $"{n} backups kept." };
        }

        async Task ChooseFolder()
        {
            var picker = new FolderPicker(AppWindow.Id) { CommitButtonText = "Back up here" };
            if (await picker.PickSingleFolderAsync() is not { } chosen)
                return;
            change(_settings with { BackupFolder = Path.GetFullPath(chosen.Path).TrimEnd(Path.DirectorySeparatorChar) == Backups.DefaultFolder(_options.ProfilesFolder) ? null : chosen.Path });
            Show();
            Announce(BackupFolder().FellBack ? "That folder can't be written to, so backups stay beside the profiles." : $"Backups now go to {BackupFolder().Folder}. Earlier ones stay where they were.");
        }

        async Task BackUpNow()
        {
            if (await MakeBackup(BackupReason.Manual) is { } path)
                Announce($"Backed up to {Path.GetFileName(path)}.");
            Show();
        }

        useDefault.Click += (_, _) =>
        {
            change(_settings with { BackupFolder = null });
            Show();
        };
        Show();
        _refreshBackups = Show;
    }

    /// <summary>Makes a backup now and removes the oldest past the number kept; tells the user and returns null if it failed.</summary>
    /// <param name="restoring">The backup about to be restored, which stays even if it is the oldest.</param>
    private async Task<string?> MakeBackup(BackupReason reason, string? restoring = null)
    {
        var (folder, _) = BackupFolder();
        try
        {
            var path = Backups.Create(_options.ProfilesFolder, AppFiles.DataFolder, folder, reason, appVersion: Version);
            Backups.Prune(folder, _settings.CopiesToKeep, restoring);
            _options.Write($"Backed up the profiles to {path}");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Write($"Could not back up the profiles: {e.Message}");
            await Ask("Could not back up", $"{e.Message.TrimEnd('.')}.", "OK");
            return null;
        }
    }

    /// <summary>Before a saved profile is deleted, when backups are on. False if it failed and the user chose not to go on.</summary>
    private async Task<bool> BackUpBeforeDelete(Entry entry)
    {
        if (!_settings.BackUpAutomatically || entry.Path is null)
            return true;
        var (folder, _) = BackupFolder();
        try
        {
            Backups.Create(_options.ProfilesFolder, AppFiles.DataFolder, folder, BackupReason.BeforeDelete, entry.Name, Version);
            Backups.Prune(folder, _settings.CopiesToKeep);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Write($"Could not back up before deleting {entry.File}: {e.Message}");
            return await Ask($"Could not back up first", $"{e.Message.TrimEnd('.')}. The file still goes to the Recycle Bin.", "Delete anyway", loses: true) == ContentDialogResult.Primary;
        }
    }

    /// <summary>Choose a backup, and whether its settings come too; or From a file… for one elsewhere.</summary>
    private async Task RestoreDialog()
    {
        var (folder, _) = BackupFolder();
        var all = Backups.List(folder);
        var content = Load<StackPanel>("""
            <StackPanel Spacing="12" Width="460">
              <TextBlock TextWrapping="Wrap" Text="Choose a backup. What you have now is backed up first, so you can undo this."/>
              <ListView x:Name="List" SelectionMode="Single" MaxHeight="300" BorderThickness="1" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" CornerRadius="4" AutomationProperties.Name="Backups"/>
              <TextBlock x:Name="None" Text="There are no backups in the backup folder yet." Visibility="Collapsed" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
              <CheckBox x:Name="Settings" Content="Also restore settings (theme, keyboard layout, updates and backups)" IsChecked="True" AutomationProperties.AutomationId="RestoreSettings"/>
            </StackPanel>
            """);
        var list = (ListView)content.FindName("List");
        foreach (var backup in all)
        {
            var m = backup.Manifest;
            var item = Load<Grid>("""
                <Grid ColumnSpacing="12" Padding="0,6">
                  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                  <StackPanel>
                    <TextBlock x:Name="When"/>
                    <TextBlock x:Name="What" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                  </StackPanel>
                  <TextBlock x:Name="Why" Grid.Column="1" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center"/>
                </Grid>
                """);
            var local = m.Created.ToLocalTime();
            var days = (DateTime.Today - local.Date).Days;
            ((TextBlock)item.FindName("When")).Text = days == 0 ? $"Today, {local:HH:mm}" : days == 1 ? $"Yesterday, {local:HH:mm}" : $"{local:d MMMM yyyy}, {local:HH:mm}";
            ((TextBlock)item.FindName("What")).Text = $"{Count(m.Profiles, "profile", "profiles")} \u00b7 {(m.Reason == BackupReason.Manual ? "Backed up by you" : m.Reason == BackupReason.Export ? "Exported" : "Automatic")}";
            ((TextBlock)item.FindName("Why")).Text = m.Reason switch
            {
                BackupReason.BeforeDelete => $"Before deleting {m.About}",
                BackupReason.BeforeRestore => "Before restoring",
                _ => "",
            };
            AutomationProperties.SetName(item, $"{((TextBlock)item.FindName("When")).Text}, {((TextBlock)item.FindName("What")).Text}. {((TextBlock)item.FindName("Why")).Text}");
            list.Items.Add(new ListViewItem { Content = item, Tag = backup });
        }
        if (all.Count == 0)
        {
            list.Visibility = Visibility.Collapsed;
            ((FrameworkElement)content.FindName("None")).Visibility = Visibility.Visible;
        }
        else
            list.SelectedIndex = 0;
        var settings = (CheckBox)content.FindName("Settings");
        var answer = await Ask("Restore profiles and settings", content, all.Count == 0 ? "From a file\u2026" : "Restore", all.Count == 0 ? null : "From a file\u2026");
        if (all.Count == 0 ? answer == ContentDialogResult.Primary : answer == ContentDialogResult.Secondary)
            await Import(settings.IsChecked == true);
        else if (answer == ContentDialogResult.Primary && list.SelectedItem is ListViewItem { Tag: BackupInfo chosen })
            await RestoreFrom(chosen.Path, settings.IsChecked == true);
    }

    /// <summary>Saves everything to a .zip file chosen by the user.</summary>
    private async Task Export()
    {
        var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = $"Legion lighting profiles {DateTime.Now:d MMMM yyyy}", DefaultFileExtension = ".zip", CommitButtonText = "Export" };
        picker.FileTypeChoices.Add("Backup", [".zip"]);
        if (await picker.PickSaveFileAsync() is not { } file)
            return;
        try
        {
            Backups.Create(_options.ProfilesFolder, AppFiles.DataFolder, file.Path, BackupReason.Export, appVersion: Version);
            Announce($"Exported the profiles and settings to {Path.GetFileName(file.Path)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Ask("Could not export", $"{e.Message.TrimEnd('.')}.", "OK");
        }
    }

    /// <summary>Restores a .zip from elsewhere, such as an export from another PC; asks about the settings when not told.</summary>
    private async Task Import(bool? settings)
    {
        var picker = new FileOpenPicker(AppWindow.Id) { CommitButtonText = "Restore" };
        picker.FileTypeFilter.Add(".zip");
        if (await picker.PickSingleFileAsync() is not { } file)
            return;
        if (Backups.Read(file.Path) is not { } manifest)
        {
            await Ask("Not a backup", $"{Path.GetFileName(file.Path)} is not a backup or export of Legion Lighting Profiles.", "OK");
            return;
        }
        if (settings is null)
        {
            var box = new CheckBox { Content = "Also restore settings (theme, keyboard layout, updates and backups)", IsChecked = true };
            var content = new StackPanel { Spacing = 12, Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Replaces your profiles with the {Count(manifest.Profiles, "profile", "profiles")} in {Path.GetFileName(file.Path)}, from {manifest.Created.ToLocalTime():d MMMM yyyy}. What you have now is backed up first, so you can undo this." }, box } };
            if (await Ask("Import profiles and settings", content, "Import") != ContentDialogResult.Primary)
                return;
            settings = box.IsChecked == true;
        }
        await RestoreFrom(file.Path, settings.Value);
    }

    /// <summary>Backs up what there is now, then puts the backup back and shows its profiles.</summary>
    private async Task RestoreFrom(string path, bool settings)
    {
        if (Entries.Any(e => e.IsEdited)
            && await Ask("Restore over unsaved changes?", "Restoring replaces the profiles, so changes you have not saved are lost.", "Restore", loses: true) != ContentDialogResult.Primary)
            return;
        if (await MakeBackup(BackupReason.BeforeRestore, path) is null)
            return;
        var restored = true;
        try
        {
            Backups.Restore(path, _options.ProfilesFolder, AppFiles.DataFolder, settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            restored = false;
            _options.Write($"Could not restore {path}: {e.Message}");
            await Ask("Could not restore", $"{e.Message.TrimEnd('.')}. What you had is in the backup made just before.", "OK");
        }
        ReloadProfiles();
        if (settings)
        {
            _settings = EditorSettings.Load(AppFiles.DataFolder);
            UseTheme(_settings.Theme);
            UseLayout();
            RebuildSettings();
        }
        else
            _refreshBackups?.Invoke();
        if (restored)
            Announce("Restored. The backup made just before is listed under Restore if you want to undo it.");
    }

    /// <summary>Reads the profiles folder again, as after a restore.</summary>
    private void ReloadProfiles()
    {
        var open = _current?.Path is { } p ? Path.GetFileName(p) : null;
        Open(null);
        _profiles.Items.Clear();
        LoadProfiles();
        if (open is not null && _profiles.Items.OfType<ListViewItem>().FirstOrDefault(i => string.Equals(Path.GetFileName(((Entry)i.Tag).Path), open, StringComparison.OrdinalIgnoreCase)) is { } again)
            _profiles.SelectedItem = again;
    }

    /// <summary>Builds the Settings page again, so it shows restored settings.</summary>
    private void RebuildSettings()
    {
        if (_settingsPage is null)
            return;
        var showing = _settingsPage.Visibility == Visibility.Visible;
        ForgetTray();
        ((Grid)_root.FindName("Content")).Children.Remove(_settingsPage);
        _settingsPage = null;
        if (showing)
            OpenSettings();
    }
}
