using LegionLightingProfiles.Core;
using LegionLightingProfiles.Editor;

namespace LegionLightingProfiles;

/// <summary>
/// Saves to the keyboard for the editor, on the tray app's thread: that holds back the frames
/// of animated effects meanwhile, whose replies from the keyboard could be taken for ours.
/// Without the tray (ui is null) the editor's own thread does both.
/// </summary>
internal sealed class EditorKeyboardMemory(SynchronizationContext? ui) : IEditorKeyboardMemory
{
    public Task<int?> CurrentSlot() => Run(KeyboardMemory.CurrentSlot);

    public Task<SavedToKeyboard> Save(LightingProfile profile, int slot, WindowsKeyboardLayout layout) => Run(() =>
    {
        var result = KeyboardMemory.Save(profile, slot, layout);
        return new SavedToKeyboard(result.Backup, result.Unmatched);
    });

    public string BackupFolder => KeyboardMemory.BackupFolder;

    public (bool Installed, int? Slot) WindowsSlot() =>
        DriverSettings.FindInstance() is { } instance ? (true, DriverSettings.WindowsSlot(instance)) : (false, null);

    public async Task<string?> UseWindowsSlot(int? slot, WindowsKeyboardLayout layout)
    {
        if (slot is { } n)
        {
            var dark = ProfileDocument.Parse("""{ "name": "All off, for Windows lighting", "base": "off", "lightBar": "off", "vents": "off", "logo": "off" }""", "windows-lighting.json");
            try
            {
                await Save(dark.ToLightingProfile("windows-lighting.json"), n, layout);
            }
            catch (Exception e) when (e is SpectrumException or IOException)
            {
                return e.Message;
            }
        }
        return await DriverSettings.SetWindowsSlotElevated(slot);
    }

    public KeyboardSlotRecords Records() => KeyboardSlotRecords.Load(Program.AppFolder);

    public Task<string> Restore(KeyboardBackup backup, int slot) => Run(() => KeyboardMemory.Restore(backup, slot));

    private Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Do()
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }
        if (ui is null)
            Do();
        else
            ui.Post(_ => Do(), null);
        return done.Task;
    }
}
