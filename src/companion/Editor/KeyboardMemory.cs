using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>What a save to the keyboard did: where the old contents went, and keys the keyboard does not have.</summary>
public sealed record SavedToKeyboard(string Backup, IReadOnlyCollection<string> Unmatched);

/// <summary>The keyboard's own six profiles. The app does the writing, as it also has commands and a tray menu for it.</summary>
public interface IEditorKeyboardMemory
{
    /// <summary>The profile the keyboard is on, or null if it cannot be reached.</summary>
    Task<int?> CurrentSlot();

    /// <summary>Stores a profile's colours, after backing up what was there.</summary>
    /// <exception cref="SpectrumException">The keyboard refused it or could not be reached.</exception>
    /// <exception cref="IOException">The backup could not be written, so nothing was stored.</exception>
    Task<SavedToKeyboard> Save(LightingProfile profile, int slot, WindowsKeyboardLayout layout);
}
