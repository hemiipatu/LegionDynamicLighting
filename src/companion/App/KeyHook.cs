using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LegionLightingProfiles;

/// <summary>
/// A low-level keyboard hook that reports only that a key went down, for effects such as
/// Ripple. It is installed only while such an effect is showing. Nothing typed is
/// stored or logged: the virtual key is passed on at once and forgotten, and keys held
/// down (auto-repeat) report once.
/// </summary>
internal sealed class KeyHook : IDisposable
{
    private readonly Action<ushort> _pressed;
    private readonly HookProc _proc;
    private readonly HashSet<uint> _down = [];
    private nint _hook;

    public KeyHook(Action<ushort> pressed)
    {
        _pressed = pressed;
        _proc = Callback; // kept in a field so the delegate is not collected while hooked
        using var module = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookExW(WhKeyboardLl, _proc, GetModuleHandleW(module?.ModuleName), 0);
        if (_hook == 0)
            Log.Write($"Could not watch key presses (error {Marshal.GetLastPInvokeError()}); Ripple and Reactive will not react");
    }

    private nint Callback(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var vk = (uint)Marshal.ReadInt32(data);
            if (message is WmKeyDown or WmSysKeyDown)
            {
                if (_down.Add(vk))
                    _pressed((ushort)vk);
            }
            else if (message is WmKeyUp or WmSysKeyUp)
            {
                _down.Remove(vk);
            }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose()
    {
        if (_hook != 0)
            UnhookWindowsHookEx(_hook);
        _hook = 0;
        _down.Clear();
    }

    private const int WhKeyboardLl = 13;
    private const nint WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;

    private delegate nint HookProc(int code, nint message, nint data);

    [DllImport("user32.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetModuleHandleW(string? name);
}
