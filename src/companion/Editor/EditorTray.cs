namespace LegionLightingProfiles.Editor;

/// <summary>Whether the app starts when you sign in, and who decides it.</summary>
public enum StartupState
{
    /// <summary>The app is not installed with its package, so Windows has no startup task for it.</summary>
    Unavailable,
    Off,
    On,

    /// <summary>Turned off in Task Manager or Settings; only there can it be turned on again.</summary>
    OffByUser,
    OffByPolicy,
    OnByPolicy,
}

/// <summary>The tray app's own settings, which the editor's Settings page shows too.</summary>
public interface IEditorTray
{
    /// <summary>Raised on any thread when Pause changes in the tray menu.</summary>
    event Action? Changed;

    Task<StartupState> Startup();

    /// <summary>Turns starting with Windows on or off, and says what it is afterwards.</summary>
    Task<StartupState> SetStartup(bool enabled);

    /// <summary>Keeps the lighting as it is whatever is in focus.</summary>
    bool Paused { get; set; }

    /// <summary>The app's log file.</summary>
    string LogFile { get; }
}
