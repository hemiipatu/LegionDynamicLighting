using LegionLightingProfiles.Core;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.System;
using WinColor = Windows.UI.Color;

namespace LegionLightingProfiles;

/// <summary>
/// Finds the LegionDynamicLighting keyboard through Windows Dynamic Lighting and shows
/// profiles on it. Windows only lets this app drive the lamps in the background after
/// the user picks it under Settings, Dynamic Lighting, Background light control.
/// All members run on the UI thread; device events are posted there.
/// </summary>
internal sealed class LightingController : IDisposable
{
    // The virtual LampArray device the LegionDynamicLighting driver creates (src/driver/Driver.h).
    private const ushort DriverVendorId = 0x1209;
    private const ushort DriverProductId = 0x0001;

    private sealed class Device(string id)
    {
        public string Id { get; } = id;
        public LampArray? Lamps { get; set; }
        public WindowsLampLayout? Layout { get; set; }
        public string? LastUnmatched { get; set; }
        public TypedEventHandler<LampArray, object>? AvailabilityHandler { get; set; }
    }

    private readonly SynchronizationContext _ui;
    private readonly Dictionary<string, Device> _devices = new();
    private readonly HashSet<string> _ignored = new();
    private DeviceWatcher? _watcher;
    private LightingProfile? _profile;
    private int _generation;

    public LightingController(SynchronizationContext ui) => _ui = ui;

    /// <summary>Raised on the UI thread when devices or their state change.</summary>
    public event Action? Changed;

    public static bool BackgroundControlSupported =>
        ApiInformation.IsPropertyPresent("Windows.Devices.Lights.LampArray", "IsAvailable");

    public int DeviceCount => _devices.Count;

    /// <summary>Keys in the current profile that match no lamp, per device.</summary>
    public IEnumerable<string> Unmatched => _devices.Values.Select(d => d.LastUnmatched).OfType<string>();

    /// <summary>True when a device is present but Windows has not given this app control.</summary>
    public bool WaitingForControl =>
        BackgroundControlSupported && _devices.Values.Any(d => d.Lamps is { } l && !l.IsAvailable);

    public void Start()
    {
        _watcher = DeviceInformation.CreateWatcher(LampArray.GetDeviceSelector());
        _watcher.Added += (_, info) => _ui.Post(_ => _ = OnAddedAsync(info.Id), null);
        _watcher.Removed += (_, update) => _ui.Post(_ => OnRemoved(update.Id), null);
        _watcher.Start();
    }

    /// <summary>Shows a profile on every device, or with null hands the lamps back to Windows.</summary>
    public void Show(LightingProfile? profile)
    {
        _profile = profile;
        _generation++;
        if (profile is null)
        {
            Release();
            Changed?.Invoke();
            return;
        }
        foreach (var device in _devices.Values.ToList())
            _ = ApplyAsync(device, _generation);
    }

    private async Task OnAddedAsync(string id)
    {
        if (_devices.ContainsKey(id) || _ignored.Contains(id))
            return;

        var lamps = await OpenAsync(id);
        if (lamps is null)
            return;
        if (lamps.HardwareVendorId != DriverVendorId || lamps.HardwareProductId != DriverProductId)
        {
            Log.Write($"Ignoring LampArray {lamps.HardwareVendorId:X4}:{lamps.HardwareProductId:X4} (not the LegionDynamicLighting keyboard)");
            _ignored.Add(id);
            return;
        }

        var device = new Device(id);
        _devices[id] = device;
        Log.Write($"Found the keyboard: {lamps.LampCount} lamps, id {id}");
        Changed?.Invoke();

        // Hold the keyboard only while there is a profile to show; ApplyAsync opens it again.
        if (_profile is null)
            return;
        Attach(device, lamps);
        await ApplyAsync(device, _generation);
    }

    private void OnRemoved(string id)
    {
        if (_devices.Remove(id))
        {
            Log.Write($"Keyboard removed: {id}");
            Changed?.Invoke();
        }
        _ignored.Remove(id);
    }

    private void Attach(Device device, LampArray lamps)
    {
        device.Lamps = lamps;
        device.Layout = new WindowsLampLayout(lamps);
        if (BackgroundControlSupported)
        {
            device.AvailabilityHandler = (sender, _) =>
            {
                // Read the foreground app now, on the event thread, before focus moves on.
                var foreground = Foreground.ProcessName();
                _ui.Post(_ =>
                {
                    if (!ReferenceEquals(device.Lamps, sender))
                        return;
                    Log.Write(sender.IsAvailable
                        ? $"Dynamic Lighting control given to this app (foreground: {foreground})"
                        : $"Dynamic Lighting control taken from this app (foreground: {foreground})");
                    if (sender.IsAvailable && _profile is not null)
                        _ = ApplyAsync(device, _generation);
                    Changed?.Invoke();
                }, null);
            };
            lamps.AvailabilityChanged += device.AvailabilityHandler;
        }
    }

    /// <summary>
    /// Lets go of a device's LampArray at once: unhooks the event and releases the
    /// native object, instead of waiting for the garbage collector to do it.
    /// </summary>
    private static void Detach(Device device)
    {
        var lamps = device.Lamps;
        device.Lamps = null;
        device.Layout = null;
        device.LastUnmatched = null;
        if (lamps is null)
            return;
        try
        {
            if (device.AvailabilityHandler is { } handler)
                lamps.AvailabilityChanged -= handler;
            if (lamps is WinRT.IWinRTObject winrt)
                winrt.NativeObject.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"Releasing the LampArray: {e.Message}");
        }
        device.AvailabilityHandler = null;
    }

    private async Task ApplyAsync(Device device, int generation)
    {
        if (device.Lamps is null)
        {
            var lamps = await OpenAsync(device.Id);
            if (lamps is null || generation != _generation || !_devices.ContainsKey(device.Id))
                return;
            Attach(device, lamps);
        }

        var profile = _profile;
        if (profile is null || device.Lamps is null || device.Layout is null)
            return;

        try
        {
            var unmatched = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var frame = FramePlanner.Plan(profile, device.Layout, unmatched);
            var colours = frame.Select(c => new WinColor { A = 255, R = c.R, G = c.G, B = c.B }).ToArray();
            var indices = Enumerable.Range(0, frame.Length).ToArray();

            device.Lamps.BrightnessLevel = profile.Brightness ?? 1.0;
            device.Lamps.SetColorsForIndices(colours, indices);

            device.LastUnmatched = unmatched.Count == 0 ? null : $"{profile.Name}: {string.Join(", ", unmatched)}";
            var waiting = BackgroundControlSupported && !device.Lamps.IsAvailable
                ? $"; Windows has not given this app control yet (foreground: {Foreground.ProcessName()})"
                : "";
            Log.Write($"Showing '{profile.Name}' on {frame.Length} lamps" +
                      (unmatched.Count == 0 ? "" : $"; no lamp for {string.Join(", ", unmatched)}") + waiting);
        }
        catch (Exception e)
        {
            Log.Write($"Could not set the lamps: {e.Message}");
        }
        Changed?.Invoke();
    }

    /// <summary>Lets go of the keyboard so Windows can hand the lamps back to its own effect.</summary>
    private void Release()
    {
        foreach (var device in _devices.Values)
            Detach(device);
        Log.Write("No profile to show; released the keyboard");
    }

    private static async Task<LampArray?> OpenAsync(string id)
    {
        try
        {
            return await LampArray.FromIdAsync(id);
        }
        catch (Exception e)
        {
            Log.Write($"Could not open LampArray {id}: {e.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        if (_watcher is { Status: DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted })
            _watcher.Stop();
        _watcher = null;
        foreach (var device in _devices.Values)
            Detach(device);
        _devices.Clear();
    }

    /// <summary>The planner's view of a LampArray: key lookups are cached per device.</summary>
    private sealed class WindowsLampLayout(LampArray lamps) : ILampLayout
    {
        private readonly Dictionary<ushort, int[]> _keys = new();
        private int[]? _accent;

        public int LampCount { get; } = lamps.LampCount;

        public IReadOnlyList<int> AccentIndices => _accent ??= lamps.GetIndicesForPurposes(LampPurposes.Accent);

        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => _zones ??= FindZones();

        private Dictionary<int, LightingZone>? _zones;

        private Dictionary<int, LightingZone> FindZones()
        {
            var isKey = new bool[LampCount];
            for (var vk = 1; vk < 255; vk++)
            {
                foreach (var i in IndicesForKey((ushort)vk))
                {
                    if (i >= 0 && i < isKey.Length)
                        isKey[i] = true;
                }
            }
            var spots = Enumerable.Range(0, LampCount).Select(i =>
            {
                var p = lamps.GetLampInfo(i).Position;
                return new LampSpot(i, p.X, p.Y, isKey[i]);
            }).ToList();
            var zones = LightingZones.Classify(spots);
            Log.Write("Zone lamps: " + string.Join("; ", LightingZones.All.Select(z =>
                $"{LightingZones.DisplayName(z)} {string.Join(",", zones.Where(kv => kv.Value == z).Select(kv => kv.Key))}")));
            return zones;
        }

        public IReadOnlyList<int> IndicesForKey(ushort virtualKey)
        {
            if (!_keys.TryGetValue(virtualKey, out var indices))
            {
                indices = lamps.GetIndicesForKey((VirtualKey)virtualKey);
                _keys[virtualKey] = indices;
            }
            return indices;
        }
    }
}
