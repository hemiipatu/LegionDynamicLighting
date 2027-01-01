using System.Windows.Forms;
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
        public EffectEngine? Engine { get; set; }
        public Rgb[]? Sent { get; set; } // the last frame, so the same one is not sent again
        public WinColor[] Colours { get; set; } = []; // kept between frames, with the index of each
        public int[] Indices { get; set; } = [];
        public TypedEventHandler<LampArray, object>? AvailabilityHandler { get; set; }
    }

    private readonly SynchronizationContext _ui;
    private readonly Dictionary<string, Device> _devices = [];
    private readonly HashSet<string> _ignored = [];
    private DeviceWatcher? _watcher;
    private LightingProfile? _profile;
    private int _generation;

    // Animated effects: frames on a timer, only while something animates, the session is unlocked and the display is on.
    private readonly System.Windows.Forms.Timer _frames = new();
    private KeyHook? _keyHook;
    private bool _locked, _displayOff;
    private readonly DisplayWatcher _display;

    public LightingController(SynchronizationContext ui)
    {
        _ui = ui;
        _frames.Tick += (_, _) => SendFrames();
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        _display = new DisplayWatcher(on => _ui.Post(_ =>
        {
            _displayOff = !on;
            UpdateAnimation();
        }, null));
    }

    // The same clock as the editor's drawing, so effects move together on screen and on the keyboard.
    private static double Now => System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalSeconds;

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        _locked = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
            or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect;
        _ui.Post(_ => UpdateAnimation(), null);
    }

    /// <summary>Starts or stops the frame timer and the key hook to match what is showing.</summary>
    private void UpdateAnimation()
    {
        var engines = _devices.Values.Select(d => d.Engine).OfType<EffectEngine>().ToList();
        var animate = !_locked && !_displayOff && engines.Any(e => e.IsAnimated);
        if (animate)
        {
            // About 30 frames a second, 15 on battery; the driver sends the keyboard at most one per update interval.
            _frames.Interval = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline ? 66 : 33;
            _frames.Start();
        }
        else
        {
            _frames.Stop();
        }
        var hook = animate && engines.Any(e => e.UsesKeyPresses);
        if (hook && _keyHook is null)
        {
            _keyHook = new KeyHook(vk =>
            {
                var now = Now;
                foreach (var engine in _devices.Values.Select(d => d.Engine).OfType<EffectEngine>())
                    engine.Press(vk, now);
            });
        }
        else if (!hook && _keyHook is not null)
        {
            _keyHook.Dispose();
            _keyHook = null;
        }
    }

    private void SendFrames()
    {
        var now = Now;
        foreach (var device in _devices.Values)
        {
            if (device is not { Engine.IsAnimated: true, Lamps: { } lamps })
                continue;
            if (BackgroundControlSupported && !lamps.IsAvailable)
                continue;
            try
            {
                // Ripple and Reactive, for example, change nothing until a key is pressed.
                var frame = device.Engine.Frame(now);
                if (frame.AsSpan().SequenceEqual(device.Sent))
                    continue;
                Send(device, lamps, frame);
                device.Sent = frame;
            }
            catch (Exception e)
            {
                Log.Write($"Could not set the lamps: {e.Message}");
                device.Engine = null;
                UpdateAnimation();
            }
        }
    }

    private static void Send(Device device, LampArray lamps, Rgb[] frame)
    {
        if (device.Colours.Length != frame.Length)
        {
            device.Colours = new WinColor[frame.Length];
            device.Indices = [.. Enumerable.Range(0, frame.Length)];
        }
        for (var i = 0; i < frame.Length; i++)
            device.Colours[i] = new WinColor { A = 255, R = frame[i].R, G = frame[i].G, B = frame[i].B };
        lamps.SetColorsForIndices(device.Colours, device.Indices);
    }

    /// <summary>Raised on the UI thread when devices or their state change.</summary>
    public event Action? Changed;

    /// <summary>Asked once: it is read for every frame, and does not change while the app runs.</summary>
    public static bool BackgroundControlSupported { get; } =
        ApiInformation.IsPropertyPresent("Windows.Devices.Lights.LampArray", "IsAvailable");

    public int DeviceCount => _devices.Count;

    /// <summary>The lamps of every open device, for showing what was found.</summary>
    public int LampCount => _devices.Values.Sum(d => d.Lamps?.LampCount ?? 0);

    /// <summary>Keys in the current profile that match no lamp, per device.</summary>
    public IEnumerable<string> Unmatched => _devices.Values.Select(d => d.LastUnmatched).OfType<string>();

    /// <summary>True when a device is present but Windows has not given this app control.</summary>
    public bool WaitingForControl =>
        BackgroundControlSupported && _devices.Values.Any(d => d.Lamps is { } l && !l.IsAvailable);

    /// <summary>True when a device is open and Windows lets this app set it.</summary>
    public bool HasControl =>
        BackgroundControlSupported && _devices.Values.Any(d => d.Lamps is { } l && l.IsAvailable);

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
            Free(lamps);
            return;
        }

        var device = new Device(id);
        _devices[id] = device;
        Log.Write($"Found the keyboard: {lamps.LampCount} lamps, id {id}");
        Changed?.Invoke();

        // Hold the keyboard only while there is a profile to show; ApplyAsync opens it again.
        // Changed can have shown a profile, or the keyboard can have gone, before this.
        if (_profile is null || device.Lamps is not null || !_devices.ContainsKey(id))
        {
            Free(lamps);
            return;
        }
        Attach(device, lamps);
        await ApplyAsync(device, _generation);
    }

    private void OnRemoved(string id)
    {
        if (_devices.Remove(id, out var device))
        {
            Log.Write($"Keyboard removed: {id}");
            Detach(device);
            UpdateAnimation(); // no frames or key hook for a keyboard that has gone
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
        device.Engine = null;
        device.Sent = null;
        if (lamps is null)
            return;
        try
        {
            if (device.AvailabilityHandler is { } handler)
                lamps.AvailabilityChanged -= handler;
        }
        catch (Exception e)
        {
            Log.Write($"Releasing the LampArray: {e.Message}");
        }
        device.AvailabilityHandler = null;
        Free(lamps);
    }

    /// <summary>Releases the native object of a LampArray that is not used, or no longer.</summary>
    private static void Free(LampArray lamps)
    {
        try
        {
            if (lamps is WinRT.IWinRTObject winrt)
                winrt.NativeObject.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"Releasing the LampArray: {e.Message}");
        }
    }

    private async Task ApplyAsync(Device device, int generation)
    {
        if (device.Lamps is null)
        {
            var lamps = await OpenAsync(device.Id);
            if (lamps is null)
                return;
            if (generation != _generation || device.Lamps is not null || !_devices.ContainsKey(device.Id))
            {
                // A later call shows the profile, or the keyboard has gone.
                if (!ReferenceEquals(lamps, device.Lamps))
                    Free(lamps);
                return;
            }
            Attach(device, lamps);
        }

        var profile = _profile;
        if (profile is null || device.Lamps is null || device.Layout is null)
            return;

        try
        {
            var unmatched = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var engine = new EffectEngine(profile, device.Layout, device.Layout.Positions, unmatched);
            device.Engine = engine;
            var frame = engine.Frame(Now);
            device.Lamps.BrightnessLevel = profile.Brightness ?? 1.0;
            Send(device, device.Lamps, frame);
            device.Sent = frame;

            device.LastUnmatched = unmatched.Count == 0 ? null : $"{profile.Name}: {string.Join(", ", unmatched)}";
            var waiting = BackgroundControlSupported && !device.Lamps.IsAvailable
                ? $"; Windows has not given this app control yet (foreground: {Foreground.ProcessName()})"
                : "";
            Log.Write($"Showing '{profile.Name}' on {frame.Length} lamps" +
                      (profile.Effects.Count == 0 ? "" : $", {profile.Effects.Count} effect(s)") +
                      (unmatched.Count == 0 ? "" : $"; no lamp for {string.Join(", ", unmatched)}") + waiting);
        }
        catch (Exception e)
        {
            Log.Write($"Could not set the lamps: {e.Message}");
        }
        UpdateAnimation();
        Changed?.Invoke();
    }

    /// <summary>Lets go of the keyboard so Windows can hand the lamps back to its own effect.</summary>
    private void Release()
    {
        foreach (var device in _devices.Values)
            Detach(device);
        UpdateAnimation();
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
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        _display.Dispose();
        _frames.Dispose();
        _keyHook?.Dispose();
        _keyHook = null;
        foreach (var device in _devices.Values)
            Detach(device);
        _devices.Clear();
    }

    /// <summary>The planner's view of a LampArray: key lookups are cached per device.</summary>
    private sealed class WindowsLampLayout(LampArray lamps) : ILampLayout
    {
        private readonly Dictionary<ushort, int[]> _keys = [];
        private int[]? _accent;

        public int LampCount { get; } = lamps.LampCount;

        public IReadOnlyList<int> AccentIndices => _accent ??= lamps.GetIndicesForPurposes(LampPurposes.Accent);

        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => _zones ??= FindZones();

        /// <summary>Lamp centres in keyboard widths from the top left, for effects.</summary>
        public IReadOnlyList<(float X, float Y)> Positions => _positions ??= FindPositions();

        private (float X, float Y)[]? _positions;

        private (float X, float Y)[] FindPositions()
        {
            var points = Enumerable.Range(0, LampCount).Select(i => lamps.GetLampInfo(i).Position).ToList();
            if (points.Count == 0)
                return [];
            float left = points.Min(p => p.X), top = points.Min(p => p.Y);
            var width = Math.Max(points.Max(p => p.X) - left, 1e-6f);
            return [.. points.Select(p => ((p.X - left) / width, (p.Y - top) / width))];
        }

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
