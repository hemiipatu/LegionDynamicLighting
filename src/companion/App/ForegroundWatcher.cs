using System.Runtime.InteropServices;

namespace LegionLightingProfiles;

/// <summary>
/// Says when another window comes to the front, so a game's profile shows at once instead of
/// at the next look. Windows posts the events to the thread that makes this, which must have a message loop.
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    private readonly WinEventProc _proc;
    private nint _hook;

    public ForegroundWatcher(Action changed)
    {
        _proc = (_, _, window, _, _, _, _) =>
        {
            if (window != 0)
                changed();
        }; // kept in a field so the delegate is not collected while hooked
        _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, _proc, 0, 0, WinEventOutOfContext);
        if (_hook == 0)
            Log.Write("Could not watch which window is in front; looking once a second instead");
    }

    public void Dispose()
    {
        if (_hook != 0)
            UnhookWinEvent(_hook);
        _hook = 0;
    }

    private const uint EventSystemForeground = 3, WinEventOutOfContext = 0;

    private delegate void WinEventProc(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc proc, uint process, uint thread, uint flags);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
}
