using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionLightingProfiles.Editor;

/// <summary>Saving the open profile to the keyboard's own memory, and putting back what was there.</summary>
internal sealed partial class EditorWindow
{
    private bool _savingToKeyboard;

    /// <summary>Save to keyboard for the open profile, from its side panel or the tray.</summary>
    private void SaveToKeyboard() => SaveToKeyboard(_current, null);

    /// <summary>Saves a profile into one of the keyboard's own; asks which profile when entry is null, and which slot when slot is.</summary>
    private async void SaveToKeyboard(Entry? entry, int? slot)
    {
        if (_asking || _savingToKeyboard)
            return;
        var choices = Entries.Where(e => e.Document is not null).ToList();
        if (choices.Count == 0)
        {
            await Ask("No profile to save", "Make a profile first, then save it to the keyboard.", "OK");
            return;
        }
        int? saved = null;
        _savingToKeyboard = true;
        try
        {
            var current = await _options.Memory.CurrentSlot();
            _savingToKeyboard = false;
            if (current is not { } now)
            {
                await AskUnreachable();
                return;
            }
            var about = entry is null
                ? "Stores a profile in the keyboard itself. Whenever this app is not lighting it, for example while Windows starts, the keyboard shows the profile in use. It runs its own version of the effects, which will not look exactly the same."
                : $"Stores {entry.Name} in the keyboard itself. Whenever this app is not lighting it, for example while Windows starts, the keyboard shows the profile in use."
                    + (entry.Document!.Effects.Count > 0 ? " The keyboard runs its own version of the effects, which will not look exactly the same." : "");
            if (await AskSlot(slot is { } s ? $"Save to keyboard profile {s}" : "Save to keyboard", about, "Save to keyboard", now, slot ?? now, slot is null,
                entry is null ? choices : null, _current is { Document: not null } open ? open : choices[0]) is not { } chosen)
                return;
            entry = chosen.Entry!; // there is always one when saving
            var profile = entry.Document!.ToLightingProfile(entry.File);

            _savingToKeyboard = true;
            Announce($"Saving {profile.Name} to keyboard profile {chosen.Slot}…");
            var result = await _options.Memory.Save(profile, chosen.Slot, DrawnLayout);
            _savingToKeyboard = false;
            saved = chosen.Slot;
            Announce($"Saved {profile.Name} to keyboard profile {chosen.Slot}. What it held before is in {Path.GetFileName(result.Backup)}.");
            var notes = result.Differences.ToList();
            if (result.Unmatched.Count > 0)
                notes.Add($"This keyboard does not have these keys, so they were left out: {string.Join(", ", result.Unmatched)}.");
            if (notes.Count > 0)
                await Ask($"Saved to keyboard profile {chosen.Slot}", string.Join("\n\n", notes), "OK");
        }
        catch (Exception e) when (e is ProfileException or SpectrumException or IOException or UnauthorizedAccessException)
        {
            _savingToKeyboard = false;
            _options.Write($"Save to keyboard failed: {e.Message}");
            ShowStatus();
            await Ask("Could not save to the keyboard", e.Message.TrimEnd('.') + ".", "OK");
        }
        finally
        {
            _savingToKeyboard = false;
        }
        if (saved is { } slotWritten && _memoryPage?.Visibility == Visibility.Visible)
            _ = ShowMemory(slotWritten);
    }

    private async void RestoreKeyboard()
    {
        if (_asking || _savingToKeyboard)
            return;
        try
        {
            Directory.CreateDirectory(_options.Memory.BackupFolder);
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id) { CommitButtonText = "Choose backup", SuggestedFolder = _options.Memory.BackupFolder };
            picker.FileTypeFilter.Add(".json");
            if (await picker.PickSingleFileAsync() is not { } file || _asking || _savingToKeyboard)
                return;
            var backup = ReadBackup(file.Path);
            _savingToKeyboard = true;
            var current = await _options.Memory.CurrentSlot();
            _savingToKeyboard = false;
            if (current is not { } now)
            {
                await AskUnreachable();
                return;
            }
            if (await AskSlot("Restore keyboard profile", $"Puts back what keyboard profile {backup.Slot} held on {backup.Saved.ToLocalTime():d MMMM yyyy} at {backup.Saved.ToLocalTime():HH:mm}.",
                "Restore", now, backup.Slot, chooseSlot: true, null, null) is not { Slot: var slot })
                return;

            _savingToKeyboard = true;
            Announce($"Restoring keyboard profile {slot}…");
            var previous = await _options.Memory.Restore(backup, slot);
            _savingToKeyboard = false;
            Announce($"Restored keyboard profile {slot}. What it held before is in {Path.GetFileName(previous)}.");
            if (_memoryPage?.Visibility == Visibility.Visible)
                _ = ShowMemory();
        }
        catch (Exception e) when (e is ProfileException or SpectrumException or IOException or UnauthorizedAccessException)
        {
            _savingToKeyboard = false;
            _options.Write($"Restore keyboard profile failed: {e.Message}");
            ShowStatus();
            await Ask("Could not restore the keyboard profile", e.Message.TrimEnd('.') + ".", "OK");
        }
        finally
        {
            _savingToKeyboard = false;
        }
    }

    /// <exception cref="ProfileException">It is not a backup of a keyboard profile.</exception>
    private static KeyboardBackup ReadBackup(string path)
    {
        KeyboardBackup? backup;
        try
        {
            backup = KeyboardBackup.FromJson(File.ReadAllText(path));
            backup.ToEffects(); // finds bad colours and key codes before anything is asked
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or ProfileException)
        {
            backup = null;
        }
        // Other JSON files, such as profiles, read as a backup with nothing in it.
        return backup is { Slot: >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot }
            ? backup
            : throw new ProfileException($"{Path.GetFileName(path)} is not a backup of a keyboard profile");
    }

    private Task AskUnreachable() =>
        Ask("The keyboard cannot be reached", "Close Lenovo Vantage and Lenovo Legion Toolkit, which may be using it, then try again.", "OK");

    /// <summary>
    /// Asks which of the keyboard's profiles to replace, unless chooseSlot is false, and which of
    /// the profiles to save when there is a list of them; null if cancelled.
    /// </summary>
    private async Task<(int Slot, Entry? Entry)?> AskSlot(string title, string about, string button, int current, int suggested, bool chooseSlot, List<Entry>? profiles, Entry? profile)
    {
        var content = Load<StackPanel>("""
            <StackPanel Spacing="16">
              <TextBlock x:Name="What" TextWrapping="Wrap"/>
              <ComboBox x:Name="Profile" Header="Profile to save" HorizontalAlignment="Stretch" Visibility="Collapsed" AutomationProperties.AutomationId="ProfileToSave"/>
              <RadioButtons x:Name="Slots" MaxColumns="3" AutomationProperties.AutomationId="KeyboardSlots"/>
              <TextBlock x:Name="Replaces" TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
            </StackPanel>
            """);
        ((TextBlock)content.FindName("What")).Text = about;
        ((TextBlock)content.FindName("Replaces")).Text = (chooseSlot ? "This replaces" : $"This replaces what keyboard profile {suggested} holds, which may be") +
            " what Lenovo Vantage or Lenovo Legion Toolkit stored there. A copy is kept first, which you can put back from Keyboard memory or the tray menu.";
        var choose = (ComboBox)content.FindName("Profile");
        if (profiles is not null)
        {
            choose.Visibility = Visibility.Visible;
            foreach (var p in profiles)
                choose.Items.Add(p.Name);
            choose.SelectedIndex = Math.Max(0, profile is null ? 0 : profiles.IndexOf(profile));
        }
        var slots = (RadioButtons)content.FindName("Slots");
        slots.Header = "Keyboard profile to replace";
        foreach (var n in Enumerable.Range(SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot))
            slots.Items.Add(new RadioButton { Content = n == current ? $"{n} (in use)" : $"{n}" });
        slots.SelectedIndex = suggested - SpectrumProtocol.FirstSlot;
        slots.Visibility = chooseSlot ? Visibility.Visible : Visibility.Collapsed;
        if (await Ask(title, content, button) != ContentDialogResult.Primary || slots.SelectedIndex < 0)
            return null;
        var picked = profiles is not null && choose.SelectedIndex >= 0 ? profiles[choose.SelectedIndex] : profile;
        return (slots.SelectedIndex + SpectrumProtocol.FirstSlot, picked);
    }
}
