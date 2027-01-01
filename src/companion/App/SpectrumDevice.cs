using System.Runtime.InteropServices;
using LegionLightingProfiles.Core;
using Microsoft.Win32.SafeHandles;

namespace LegionLightingProfiles;

/// <summary>
/// The Spectrum keyboard's vendor HID collection, opened beside the driver (both share
/// it) to read and write the keyboard's own stored profiles. Only the packets in
/// SpectrumProtocol are sent.
/// </summary>
internal sealed class SpectrumDevice : IDisposable
{
    private readonly SafeFileHandle _handle;

    private SpectrumDevice(SafeFileHandle handle) => _handle = handle;

    public void Dispose() => _handle.Dispose();

    /// <summary>Opens the keyboard, or returns null if there is no Spectrum keyboard. Replies gets the start of each answer, for a report.</summary>
    public static SpectrumDevice? Open(List<string>? replies = null)
    {
        HidD_GetHidGuid(out var guid);
        foreach (var path in InterfacePaths(guid))
        {
            if (!IsSpectrumCollection(path))
                continue;
            var handle = CreateFileW(path, GenericRead | GenericWrite, FileShareRead | FileShareWrite, 0, OpenExisting, 0, 0);
            if (handle.IsInvalid)
                continue;
            var device = new SpectrumDevice(handle);
            try
            {
                var reply = device.Transact(SpectrumProtocol.CompatibilityRequest());
                replies?.Add(Convert.ToHexString(reply, 0, 8));
                if (SpectrumProtocol.IsCompatible(reply))
                    return device;
            }
            catch (SpectrumException e)
            {
                replies?.Add(e.Message);
            }
            device.Dispose();
        }
        return null;
    }

    public SpectrumKeyMap ReadKeyMap()
    {
        var (rows, cols) = SpectrumProtocol.KeyCount(Transact(SpectrumProtocol.KeyCountRequest()))
            ?? throw new SpectrumException("The keyboard did not report its key map");
        var grid = new List<ushort[]>();
        for (var row = 0; row < rows; row++)
            grid.Add(SpectrumProtocol.KeyPage(Transact(SpectrumProtocol.KeyPageRequest(row, false)), cols));
        var extra = SpectrumProtocol.KeyPage(Transact(SpectrumProtocol.KeyPageRequest(0, true)), cols);
        return new SpectrumKeyMap(grid, extra);
    }

    /// <summary>The keyboard's current profile, 1 to 6.</summary>
    public int CurrentSlot() => SpectrumProtocol.Profile(Transact(SpectrumProtocol.GetProfileRequest()));

    /// <summary>A stored profile's effects. Asking for them also switches the keyboard to that profile; see <see cref="KeepSlot"/>.</summary>
    public List<SpectrumEffect> ReadEffects(int slot)
    {
        // The driver shares the keyboard, so a reply can belong to its request; check and ask again.
        for (var attempt = 0; ; attempt++)
        {
            var reply = Transact(SpectrumProtocol.GetEffectsRequest(slot));
            if (reply[1] == SpectrumProtocol.OpGetEffects && reply[4] == slot)
                return SpectrumProtocol.ParseEffects(reply).Effects;
            if (attempt == 4)
                throw new SpectrumException($"The keyboard did not answer with profile {slot}'s effects");
            Thread.Sleep(30);
        }
    }

    public void WriteEffects(int slot, IReadOnlyList<SpectrumEffect> effects)
    {
        SetFeature(SpectrumProtocol.SetEffectsRequest(slot, effects));
        Thread.Sleep(100); // as Lenovo Legion Toolkit waits after changing a profile
    }

    /// <summary>
    /// Does something with the stored profiles and puts the keyboard back on the profile it
    /// was on, by reading that one: the keyboard switches to whichever is read.
    /// </summary>
    public T KeepSlot<T>(Func<T> work)
    {
        var before = CurrentSlot();
        try
        {
            return work();
        }
        finally
        {
            try
            {
                if (before is >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot && CurrentSlot() != before)
                {
                    ReadEffects(before);
                    if (CurrentSlot() is var now && now != before)
                        Log.Write($"The keyboard stayed on profile {now} instead of going back to {before}");
                }
            }
            catch (SpectrumException e)
            {
                Log.Write($"Could not put the keyboard back on profile {before}: {e.Message}"); // the work itself went through, or has its own error
            }
        }
    }

    private byte[] Transact(byte[] request)
    {
        SetFeature(request);
        var reply = new byte[SpectrumProtocol.ReportLength];
        reply[0] = SpectrumProtocol.ReportId;
        if (!HidD_GetFeature(_handle, reply, reply.Length))
            throw new SpectrumException($"Reading from the keyboard failed (error {Marshal.GetLastPInvokeError()})");
        return reply;
    }

    private void SetFeature(byte[] packet)
    {
        if (!HidD_SetFeature(_handle, packet, packet.Length))
            throw new SpectrumException($"Writing to the keyboard failed (error {Marshal.GetLastPInvokeError()})");
    }

    /// <summary>Every HID collection of the lighting controller, whether or not it is a Spectrum keyboard.</summary>
    public static List<LightingCollection> Collections()
    {
        HidD_GetHidGuid(out var guid);
        return [.. InterfacePaths(guid).Select(Describe).OfType<LightingCollection>()];
    }

    private static bool IsSpectrumCollection(string path) => Describe(path)?.FeatureLength == SpectrumProtocol.ReportLength;

    /// <summary>The collection at a path, or null if it is not the lighting controller's.</summary>
    private static LightingCollection? Describe(string path)
    {
        // Opened without access rights, so devices Windows holds exclusively can still be queried.
        using var handle = CreateFileW(path, 0, FileShareRead | FileShareWrite, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid)
            return null;
        var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        if (!HidD_GetAttributes(handle, ref attributes) || attributes.VendorId != 0x048D)
            return null;
        if (!HidD_GetPreparsedData(handle, out var preparsed))
            return null;
        try
        {
            return HidP_GetCaps(preparsed, out var caps) == HidpStatusSuccess
                ? new LightingCollection(attributes.ProductId, attributes.VersionNumber, caps.UsagePage, caps.Usage, caps.FeatureReportByteLength)
                : null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private static List<string> InterfacePaths(Guid guid)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_Interface_List_SizeW(out var length, ref guid, null, CmGetDeviceInterfaceListPresent) != 0 || length <= 1)
                return [];
            var buffer = new char[length];
            var result = CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, CmGetDeviceInterfaceListPresent);
            if (result == CrBufferSmall)
                continue;
            if (result != 0)
                return [];
            return [.. new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)];
        }
        return [];
    }

    // ---- Native ----

    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint FileShareRead = 1, FileShareWrite = 2, OpenExisting = 3;
    private const uint CmGetDeviceInterfaceListPresent = 0;
    private const uint CrBufferSmall = 0x1A;
    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct HiddAttributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("hid.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void HidD_GetHidGuid(out Guid guid);

    [DllImport("hid.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);

    [DllImport("hid.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint preparsed);

    [DllImport("hid.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint preparsed);

    [DllImport("hid.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int HidP_GetCaps(nint preparsed, out HidpCaps caps);

    [DllImport("hid.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] buffer, int length);

    [DllImport("hid.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] buffer, int length);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? deviceId, [Out] char[] buffer, uint length, uint flags);
}

/// <summary>Saving a profile to the keyboard's own memory, backing a profile up and restoring it.</summary>
internal static class KeyboardMemory
{
    public static string BackupFolder => Path.Combine(AppFiles.DataFolder, AppFiles.KeyboardBackupsName);

    public sealed record SaveResult(int Slot, int Effects, string Backup, IReadOnlyCollection<string> Unmatched, IReadOnlyCollection<string> Differences);

    public static SpectrumDevice OpenKeyboard() =>
        SpectrumDevice.Open() ?? throw new SpectrumException("No Spectrum keyboard found");

    /// <summary>The keyboard's current profile, or null if the keyboard cannot be reached.</summary>
    public static int? CurrentSlot()
    {
        try
        {
            using var device = OpenKeyboard();
            var slot = device.CurrentSlot();
            return slot is >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot ? slot : null;
        }
        catch (SpectrumException)
        {
            return null;
        }
    }

    /// <summary>Writes a profile's layout into a keyboard profile, after backing that profile up.</summary>
    public static SaveResult Save(LightingProfile profile, int slot, WindowsKeyboardLayout layout)
    {
        using var device = OpenKeyboard();
        var unmatched = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var keyMap = device.ReadKeyMap();
        var differences = new List<string>();
        var effects = KeyboardLayoutPlanner.Effects(profile, keyMap, layout, unmatched, differences);
        SpectrumProtocol.SetEffectsRequest(slot, effects); // fails here, before anything is written, if it does not fit
        var backup = Write(device, slot, effects);
        var uk = layout switch { WindowsKeyboardLayout.Uk => true, WindowsKeyboardLayout.Us => false, _ => keyMap.IsIso };
        Note(KeyboardSlotRecord.From(slot, profile.Name, effects, keyMap.IsIso, uk));
        Log.Write($"Saved '{profile.Name}' to keyboard profile {slot}: {effects.Count} effect(s); backup {backup}");
        return new SaveResult(slot, effects.Count, backup, unmatched, differences);
    }

    /// <summary>
    /// Makes a keyboard profile one for Windows lighting to run on, after backing it up: Aurora sync
    /// over every light, as Lenovo's software sets one up, so none of its own lighting shows through.
    /// </summary>
    public static string SaveForWindows(int slot)
    {
        using var device = OpenKeyboard();
        List<SpectrumEffect> effects = [SpectrumEffect.AuroraSync()];
        var backup = Write(device, slot, effects);
        var iso = device.ReadKeyMap().IsIso;
        Note(KeyboardSlotRecord.From(slot, "For Windows lighting", effects, iso, iso));
        Log.Write($"Made keyboard profile {slot} one for Windows lighting (Aurora sync); backup {backup}");
        return backup;
    }

    /// <summary>Writes a backup's effects into a keyboard profile, after backing that profile up too.</summary>
    public static string Restore(KeyboardBackup source, int slot)
    {
        using var device = OpenKeyboard();
        var effects = source.ToEffects();
        var backup = Write(device, slot, effects);
        var iso = device.ReadKeyMap().IsIso;
        Note(KeyboardSlotRecord.From(slot, $"A backup of keyboard profile {source.Slot} from {source.Saved.ToLocalTime():d MMMM yyyy}", effects, iso, iso, restored: true));
        Log.Write($"Restored keyboard profile {slot} from a backup of profile {source.Slot}; previous contents in {backup}");
        return backup;
    }

    /// <summary>Notes what a keyboard profile now holds, for the editor. A failure only goes in the log.</summary>
    private static void Note(KeyboardSlotRecord record)
    {
        try
        {
            KeyboardSlotRecords.Note(AppFiles.DataFolder, record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not note what keyboard profile {record.Slot} holds: {e.Message}");
        }
    }

    /// <summary>Saves a keyboard profile's effects to a file; returns its path.</summary>
    public static string Backup(SpectrumDevice device, int slot, string? path = null)
    {
        var effects = device.KeepSlot(() => device.ReadEffects(slot));
        path ??= Path.Combine(BackupFolder, $"profile-{slot}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        AppFiles.Write(path, KeyboardBackup.From(slot, effects).ToJson());
        return path;
    }

    private static string Write(SpectrumDevice device, int slot, IReadOnlyList<SpectrumEffect> effects) => device.KeepSlot(() =>
    {
        var backup = Backup(device, slot);
        device.WriteEffects(slot, effects);
        var stored = device.ReadEffects(slot);
        if (stored.Count != effects.Count || !stored.Zip(effects).All(p => p.First.SameAs(p.Second)))
            throw new SpectrumException($"Keyboard profile {slot} reads back differently from what was written. Its previous contents are in {backup}");
        return backup;
    });
}
