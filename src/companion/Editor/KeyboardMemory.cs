using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>What a save to the keyboard did: where the old contents went, keys the keyboard does not have, and what it shows differently, as sentences.</summary>
public sealed record SavedToKeyboard(string Backup, IReadOnlyCollection<string> Unmatched, IReadOnlyCollection<string> Differences);

/// <summary>The keyboard's own six profiles. The app does the writing, as it also has commands and a tray menu for it.</summary>
public interface IEditorKeyboardMemory
{
    /// <summary>The profile the keyboard is on, or null if it cannot be reached.</summary>
    Task<int?> CurrentSlot();

    /// <summary>Stores a profile's colours and effects, after backing up what was there.</summary>
    /// <exception cref="SpectrumException">The keyboard refused it or could not be reached.</exception>
    /// <exception cref="IOException">The backup could not be written, so nothing was stored.</exception>
    Task<SavedToKeyboard> Save(LightingProfile profile, int slot, WindowsKeyboardLayout layout);

    /// <summary>What this app last wrote into each keyboard profile.</summary>
    KeyboardSlotRecords Records();

    /// <summary>
    /// Whether the driver is installed, and the keyboard profile it runs underneath while Windows
    /// lights the keyboard: null for the one the keyboard is showing.
    /// </summary>
    (bool Installed, int? Slot) WindowsSlot();

    /// <summary>
    /// Sets a keyboard profile up for Windows lighting (after backing it up) and has the driver use it
    /// while Windows lights the keyboard, so nothing shows through; null goes back to the one showing.
    /// Returns null when done, "" if the person said no to running as administrator, else why not.
    /// </summary>
    Task<string?> UseWindowsSlot(int? slot);

    /// <summary>What the keyboard says about its lights, for testing other laptops. Only reads.</summary>
    Task<KeyboardReport> Report();

    /// <summary>Where the backups go.</summary>
    string BackupFolder { get; }

    /// <summary>Writes a backup into a keyboard profile, after backing that up too. Returns the new backup's path.</summary>
    /// <exception cref="SpectrumException">The keyboard refused it or could not be reached.</exception>
    /// <exception cref="IOException">The new backup could not be written, so nothing was stored.</exception>
    Task<string> Restore(KeyboardBackup backup, int slot);
}
