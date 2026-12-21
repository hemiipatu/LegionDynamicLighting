using LegionLightingProfiles.Core;
using LegionLightingProfiles.Editor;

namespace LegionLightingProfiles;

/// <summary>
/// Lets the editor, which has a thread of its own, show profiles on the keyboard the tray
/// app already lights. Only the latest waits, so a quick drag cannot queue up behind it.
/// </summary>
internal sealed class TrayKeyboard(SynchronizationContext ui, Action<LightingProfile?> show) : IEditorKeyboard
{
    private readonly object _gate = new();
    private LightingProfile? _next;
    private bool _waiting;
    private volatile bool _found, _control;
    private volatile int _lamps;

    public bool IsFound => _found;
    public bool HasControl => _control;
    public int LampCount => _lamps;
    public event Action? Changed;

    public void Show(LightingProfile? profile)
    {
        lock (_gate)
        {
            _next = profile;
            if (_waiting)
                return;
            _waiting = true;
        }
        ui.Post(_ =>
        {
            LightingProfile? next;
            lock (_gate)
            {
                next = _next;
                _waiting = false;
            }
            show(next);
        }, null);
    }

    /// <summary>Passes on what the tray app knows of the keyboard.</summary>
    public void Update(bool found, bool control, int lamps)
    {
        if (found == _found && control == _control && lamps == _lamps)
            return;
        _found = found;
        _control = control;
        _lamps = lamps;
        Changed?.Invoke();
    }
}
