using System.Runtime.InteropServices;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Gives a window its own taskbar ID (AppUserModelID). The app has package identity, so
/// without this the taskbar draws the package logo on an accent-coloured plate; with its
/// own ID the taskbar uses the window's icon, which keeps its transparent background.
/// </summary>
internal static class TaskbarIdentity
{
    public const string EditorId = "LegionLightingProfiles.Editor";

    // PKEY_AppUserModel_ID
    private static readonly PropertyKey AppUserModelId = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    /// <summary>Sets the window's taskbar ID, or clears it when id is null.</summary>
    public static void Set(IntPtr hwnd, string? id)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null)
            return;
        var value = new PropVariant();
        try
        {
            if (id is not null)
            {
                value.vt = 31; // VT_LPWSTR
                value.pointer = Marshal.StringToCoTaskMemUni(id);
            }
            var key = AppUserModelId;
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        catch (COMException e)
        {
            Log.Write($"Could not set the taskbar ID: {e.Message}");
        }
        finally
        {
            _ = PropVariantClear(ref value);
            Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid format, uint id)
    {
        public Guid FormatId = format;
        public uint PropertyId = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort reserved1, reserved2, reserved3;
        public IntPtr pointer;
        public IntPtr padding;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [DllImport("shell32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("ole32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PropVariantClear(ref PropVariant value);
}
