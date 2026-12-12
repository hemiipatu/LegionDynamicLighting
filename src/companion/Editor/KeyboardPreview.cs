using LegionLightingProfiles.Core;
using Microsoft.UI.Dispatching;

namespace LegionLightingProfiles
{
    /// <summary>Where the shared lighting code writes its log: the editor's report file, if there is one.</summary>
    internal static class Log
    {
        public static Action<string>? To { get; set; }

        public static void Write(string message) => To?.Invoke(message);
    }
}

namespace LegionLightingProfiles.Editor
{
    /// <summary>What the real keyboard is doing while a profile is edited.</summary>
    internal enum KeyboardState
    {
        /// <summary>Started, or brought to the front, a moment ago.</summary>
        Connecting,
        Live,
        /// <summary>Turned off in the editor.</summary>
        Off,
        /// <summary>Another window is in front, and Windows gives the keyboard to that.</summary>
        Paused,
        NotFound,
        /// <summary>This window is in front and Windows still keeps the keyboard.</summary>
        NotGiven,
        WindowsTooOld,
    }

    /// <summary>
    /// Shows the profile being edited on the real keyboard. Windows lets an app light it
    /// while its window is in front, so this needs no registration. Runs on the WinUI thread.
    /// </summary>
    internal sealed class KeyboardPreview : IDisposable
    {
        private readonly LightingController _lighting;
        private readonly DispatcherQueueTimer _gap, _settle;
        private LightingProfile? _profile;
        private bool _on = true, _inFront, _settled, _pending, _disposed;

        public KeyboardState State { get; private set; } = KeyboardState.Connecting;

        public event Action? StateChanged;

        public KeyboardPreview(DispatcherQueue queue)
        {
            _lighting = new LightingController(new DispatcherQueueSynchronizationContext(queue));
            _lighting.Changed += Update;
            _gap = queue.CreateTimer();
            _gap.IsRepeating = false;
            _gap.Tick += (_, _) =>
            {
                if (_pending)
                    Send();
            };
            // Finding the keyboard and being given it take a moment, which is not a problem to report.
            _settle = queue.CreateTimer();
            _settle.IsRepeating = false;
            _settle.Interval = TimeSpan.FromSeconds(3);
            _settle.Tick += (_, _) =>
            {
                _settled = true;
                Update();
            };
            _settle.Start();
            _lighting.Start();
            Update();
        }

        /// <summary>Whether to light the real keyboard. Turning it off hands it back to Windows.</summary>
        public bool IsOn
        {
            get => _on;
            set
            {
                if (value == _on)
                    return;
                _on = value;
                Settle();
                Send();
                Update();
            }
        }

        public void InFront(bool inFront)
        {
            if (_disposed || inFront == _inFront) // closing the window also takes it out of the front
                return;
            _inFront = inFront;
            Settle();
            Update();
        }

        /// <summary>Shows a profile, or with null hands the keyboard back to Windows.</summary>
        public void Show(LightingProfile? profile)
        {
            if (_disposed)
                return;
            _profile = profile;
            if (_gap.IsRunning)
                _pending = true;
            else
                Send();
        }

        private void Send()
        {
            _pending = false;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            _lighting.Show(_on ? _profile : null);
            // Wait at least twice as long as the keyboard took, so a drag never sends faster than it can show.
            var took = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _gap.Interval = TimeSpan.FromMilliseconds(Math.Clamp(took * 2, 30, 250));
            _gap.Start();
        }

        private void Settle()
        {
            _settled = false;
            _settle.Stop();
            _settle.Start();
        }

        private void Update()
        {
            if (_disposed)
                return;
            // Windows takes the keyboard back just before the window hears it is no longer in front.
            if (State == KeyboardState.Live && _on && _settled && !_lighting.HasControl)
                Settle();
            var state = !_on ? KeyboardState.Off
                : !LightingController.BackgroundControlSupported ? KeyboardState.WindowsTooOld
                : _lighting.DeviceCount == 0 ? _settled ? KeyboardState.NotFound : KeyboardState.Connecting
                : _lighting.HasControl ? KeyboardState.Live
                : !_inFront ? KeyboardState.Paused
                : _settled ? KeyboardState.NotGiven
                : State is KeyboardState.Live or KeyboardState.Paused ? State : KeyboardState.Connecting;
            if (state == State)
                return;
            State = state;
            Log.Write($"Keyboard state: {state}");
            StateChanged?.Invoke();
        }

        public void Dispose()
        {
            _disposed = true;
            _gap.Stop();
            _settle.Stop();
            _lighting.Changed -= Update;
            _lighting.Dispose();
        }
    }
}
