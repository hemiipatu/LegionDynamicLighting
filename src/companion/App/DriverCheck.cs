using LegionLightingProfiles.Core;
using Windows.Devices.Enumeration;

namespace LegionLightingProfiles;

/// <summary>Asks Windows whether the LegionDynamicLighting driver's device is installed and running.</summary>
internal static class DriverCheck
{
    // The hardware ID Install-LegionDynamicLighting.ps1 gives the device (src/driver/LegionDynamicLighting.inx).
    private const string Query = "System.Devices.HardwareIds:~~\"root\\LegionDynamicLighting\"";
    private const string Present = "System.Devices.Present";
    private const string ProblemCode = "{4340a6c5-93fa-4706-972c-7b648008a5a7} 3"; // DEVPKEY_Device_ProblemCode

    /// <summary>The driver's status, or null if Windows could not be asked.</summary>
    public static async Task<DriverStatus?> CheckAsync()
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(Query, (string[])[Present, ProblemCode], DeviceInformationKind.Device);
            if (devices.Count == 0)
                return new DriverStatus(DriverState.NotInstalled);
            // A working device wins over leftovers from earlier installs.
            var statuses = devices.Select(d =>
            {
                var present = d.Properties.TryGetValue(Present, out var p) && p is true;
                var problem = d.Properties.TryGetValue(ProblemCode, out var c) && c is uint code ? (int)code : 0;
                return !present ? new DriverStatus(DriverState.Missing)
                    : problem != 0 ? new DriverStatus(DriverState.Problem, problem)
                    : new DriverStatus(DriverState.Running);
            }).ToList();
            return statuses.OrderByDescending(s => s.State).First();
        }
        catch (Exception e)
        {
            Log.Write($"Could not check the driver: {e.Message}");
            return null;
        }
    }
}
