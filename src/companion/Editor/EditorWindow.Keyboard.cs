using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionLightingProfiles.Editor;

/// <summary>Saving the open profile to the keyboard's own memory.</summary>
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
                await Ask("The keyboard cannot be reached", "Close Lenovo Vantage and Lenovo Legion Toolkit, which may be using it, then try again.", "OK");
                return;
            }
            if (await AskSlot(profile, now) is not { } slot)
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

    /// <summary>Asks which of the keyboard's profiles to replace; null if cancelled.</summary>
    private async Task<int?> AskSlot(LightingProfile profile, int current)
    {
        var content = Load<StackPanel>("""
            <StackPanel Spacing="16">
              <TextBlock x:Name="What" TextWrapping="Wrap"/>
              <RadioButtons x:Name="Slots" MaxColumns="3" AutomationProperties.AutomationId="KeyboardSlots"/>
              <TextBlock Text="This replaces what Lenovo Vantage or Lenovo Legion Toolkit stored there. A copy is kept first, which you can put back with Restore keyboard profile in the tray menu." TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
            </StackPanel>
            """);
        ((TextBlock)content.FindName("What")).Text =
            $"Stores {profile.Name} in the keyboard itself. Whenever this app is not lighting it, for example while Windows starts, the keyboard shows the profile in use."
            + (profile.Effects.Count > 0 ? " Only fixed colours can be stored, so the effects are left out." : "");
        var slots = (RadioButtons)content.FindName("Slots");
        slots.Header = "Keyboard profile to replace";
        foreach (var n in Enumerable.Range(SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot))
            slots.Items.Add(new RadioButton { Content = n == current ? $"{n} (in use)" : $"{n}" });
        slots.SelectedIndex = current - SpectrumProtocol.FirstSlot;
        return await Ask("Save to keyboard", content, "Save to keyboard") == ContentDialogResult.Primary && slots.SelectedIndex >= 0
            ? slots.SelectedIndex + SpectrumProtocol.FirstSlot
            : null;
    }
}
