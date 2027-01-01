using System.Runtime.InteropServices;

namespace LegionLightingProfiles;

/// <summary>Says when Windows turns this session's display off or on. It is called on a thread of Windows' own, first with the state now.</summary>
internal sealed class DisplayWatcher : IDisposable
{
    private readonly PowerCallback _callback; // kept in a field so the delegate is not collected while registered
    private nint _registration;

    public DisplayWatcher(Action<bool> changed)
    {
        _callback = (_, type, setting) =>
        {
            // POWERBROADCAST_SETTING: the setting's GUID, the data's length, then 0 for off, 1 for on or 2 for dimmed.
            if (type == PowerSettingChange && setting != 0 && Marshal.ReadInt32(setting, 16) >= sizeof(int))
                changed(Marshal.ReadInt32(setting, 20) != 0);
            return 0;
        };
        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
        var error = PowerSettingRegisterNotification(SessionDisplayStatus, DeviceNotifyCallback, subscription, out _registration);
        if (error != 0)
            Log.Write($"Could not watch the display (error {error}); effects will not pause while it is off");
    }

    public void Dispose()
    {
        if (_registration != 0)
            _ = PowerSettingUnregisterNotification(_registration);
        _registration = 0;
    }

    private static readonly Guid SessionDisplayStatus = new("2b84c20e-ad23-4ddf-93db-05ffbd7efca5");
    private const uint DeviceNotifyCallback = 2, PowerSettingChange = 0x8013;

    private delegate uint PowerCallback(nint context, uint type, nint setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct Subscription
    {
        public nint Callback;
        public nint Context;
    }

    [DllImport("powrprof.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerSettingRegisterNotification(in Guid setting, uint flags, in Subscription recipient, out nint registration);

    [DllImport("powrprof.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerSettingUnregisterNotification(nint registration);
}
