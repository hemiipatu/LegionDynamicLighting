using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionLightingProfiles.Editor;

/// <summary>Saving the open profile to the keyboard's own memory, and putting back what was there.</summary>
internal sealed partial class EditorWindow
{
    private bool _savingToKeyboard;

    private async void SaveToKeyboard()
    {
        if (_asking || _savingToKeyboard || _current is not { Document: { } doc } entry)
            return;
        LightingProfile profile;
        _savingToKeyboard = true;
        try
        {
            profile = doc.ToLightingProfile(entry.File);
            var current = await _options.Memory.CurrentSlot();
            _savingToKeyboard = false;
            if (current is not { } now)
            {
                await AskUnreachable();
                return;
            }
            var about = $"Stores {profile.Name} in the keyboard itself. Whenever this app is not lighting it, for example while Windows starts, the keyboard shows the profile in use."
                + (profile.Effects.Count > 0 ? " Only fixed colours can be stored, so the effects are left out." : "");
            if (await AskSlot("Save to keyboard", about, "Save to keyboard", now, now) is not { } slot)
                return;

            _savingToKeyboard = true;
            Announce($"Saving to keyboard profile {slot}…");
            var layout = _keyboard.Layout == KeyboardLayout.Us ? WindowsKeyboardLayout.Us : WindowsKeyboardLayout.Uk;
            var saved = await _options.Memory.Save(profile, slot, layout);
            _savingToKeyboard = false;
            Announce($"Saved {profile.Name} to keyboard profile {slot}. What it held before is in {Path.GetFileName(saved.Backup)}.");
            if (saved.Unmatched.Count > 0)
                await Ask($"Saved to keyboard profile {slot}", $"This keyboard does not have these keys, so they were left out: {string.Join(", ", saved.Unmatched)}.", "OK");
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
                "Restore", now, backup.Slot) is not { } slot)
                return;

            _savingToKeyboard = true;
            Announce($"Restoring keyboard profile {slot}…");
            var previous = await _options.Memory.Restore(backup, slot);
            _savingToKeyboard = false;
            Announce($"Restored keyboard profile {slot}. What it held before is in {Path.GetFileName(previous)}.");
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
        KeyboardBackup? backup = null;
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

    /// <summary>Asks which of the keyboard's profiles to replace; null if cancelled.</summary>
    private async Task<int?> AskSlot(string title, string about, string button, int current, int suggested)
    {
        var content = Load<StackPanel>("""
            <StackPanel Spacing="16">
              <TextBlock x:Name="What" TextWrapping="Wrap"/>
              <RadioButtons x:Name="Slots" MaxColumns="3" AutomationProperties.AutomationId="KeyboardSlots"/>
              <TextBlock Text="This replaces what Lenovo Vantage or Lenovo Legion Toolkit stored there. A copy is kept first, which you can put back from Settings or the tray menu." TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
            </StackPanel>
            """);
        ((TextBlock)content.FindName("What")).Text = about;
        var slots = (RadioButtons)content.FindName("Slots");
        slots.Header = "Keyboard profile to replace";
        foreach (var n in Enumerable.Range(SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot))
            slots.Items.Add(new RadioButton { Content = n == current ? $"{n} (in use)" : $"{n}" });
        slots.SelectedIndex = suggested - SpectrumProtocol.FirstSlot;
        return await Ask(title, content, button) == ContentDialogResult.Primary && slots.SelectedIndex >= 0
            ? slots.SelectedIndex + SpectrumProtocol.FirstSlot
            : null;
    }
}
