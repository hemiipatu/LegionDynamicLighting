using System.ComponentModel;
using System.Diagnostics;
using LegionLightingProfiles.Core;
using Microsoft.Win32;

namespace LegionLightingProfiles;

/// <summary>
/// The LegionDynamicLighting driver's settings, kept in its device's registry key. While Windows
/// lights the keyboard, the keyboard still runs one of its own six profiles underneath, which shows
/// through dimly on the light bar and vents; AuroraProfile picks which one, so a dark one can be used.
/// Reading needs no rights; writing runs this app again as administrator.
/// </summary>
internal static class DriverSettings
{
    private const string HardwareId = @"root\LegionDynamicLighting";
    private const string EnumKey = @"SYSTEM\CurrentControlSet\Enum";
    public const string Command = "set-windows-profile";

    /// <summary>The driver's device instance, such as ROOT\HIDCLASS\0000; null if it is not installed.</summary>
    public static string? FindInstance()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(EnumKey + @"\ROOT");
            foreach (var kind in root?.GetSubKeyNames() ?? [])
            {
                using var kindKey = root!.OpenSubKey(kind);
                foreach (var instance in kindKey?.GetSubKeyNames() ?? [])
                {
                    using var key = kindKey!.OpenSubKey(instance);
                    if (key?.GetValue("HardwareID") is string[] ids && ids.Any(id => id.Equals(HardwareId, StringComparison.OrdinalIgnoreCase)))
                        return $@"ROOT\{kind}\{instance}";
                }
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Write($"Could not look for the driver's device: {e.Message}");
        }
        return null;
    }

    /// <summary>The keyboard profile the driver uses while Windows lights the keyboard; null for the one showing.</summary>
    public static int? WindowsSlot(string instance)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{EnumKey}\{instance}\Device Parameters");
            return key?.GetValue("AuroraProfile") is int slot && slot is >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot ? slot : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks Windows to run this app as administrator to change the setting, and waits for it.
    /// Null when done; otherwise why not, or "" when the person said no.
    /// </summary>
    public static async Task<string?> SetWindowsSlotElevated(int? slot)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Command} {slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null)
                return "Windows did not start it.";
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? null : $"The change did not go through (code {process.ExitCode}); see the log.";
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // the person chose No
        {
            return "";
        }
        catch (Win32Exception e)
        {
            return e.Message;
        }
    }

    /// <summary>
    /// The command run as administrator: writes or removes AuroraProfile, then restarts the
    /// driver's device so it reads it. Returns the exit code.
    /// </summary>
    public static int Run(IReadOnlyList<string> args)
    {
        try
        {
            int? slot = args is ["none"] ? null
                : args is [var s] && int.TryParse(s, out var n) && n is >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot ? n
                : throw new ArgumentException($"Usage: {Command} {SpectrumProtocol.FirstSlot}-{SpectrumProtocol.LastSlot}|none");
            var instance = FindInstance() ?? throw new InvalidOperationException("The LegionDynamicLighting driver is not installed.");
            using (var key = Registry.LocalMachine.CreateSubKey($@"{EnumKey}\{instance}\Device Parameters"))
            {
                if (slot is { } value)
                    key.SetValue("AuroraProfile", value, RegistryValueKind.DWord);
                else
                    key.DeleteValue("AuroraProfile", throwOnMissingValue: false);
            }
            Log.Write(slot is { } chosen ? $"The driver now uses keyboard profile {chosen} while Windows lights the keyboard" : "The driver now uses the keyboard profile showing");
            using var restart = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), $"/restart-device \"{instance}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            restart?.WaitForExit(30_000);
            if (restart is not { HasExited: true, ExitCode: 0 })
            {
                Log.Write($"Restarting the driver's device did not finish ({(restart is { HasExited: true } p ? p.ExitCode : -1)}); the setting is read when it next starts");
                return 2;
            }
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Could not change the driver's keyboard profile: {e.Message}");
            return 1;
        }
    }
}
