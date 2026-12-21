using LegionLightingProfiles.Editor;
using Windows.ApplicationModel;

namespace LegionLightingProfiles;

/// <summary>
/// The tray's Start with Windows and Pause for the editor, which runs on a thread of its own:
/// everything is done on the tray's thread.
/// </summary>
internal sealed class EditorTray(SynchronizationContext ui, bool hasIdentity, string taskId, Func<bool> paused, Action<bool> pause, string logFile) : IEditorTray
{
    private volatile bool _paused = paused();

    public event Action? Changed;

    public string LogFile => logFile;

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            ui.Post(_ => pause(value), null);
        }
    }

    /// <summary>Called by the tray when Pause changes there.</summary>
    public void PauseChanged()
    {
        _paused = paused();
        Changed?.Invoke();
    }

    public Task<StartupState> Startup() => OnTray(Read);

    public Task<StartupState> SetStartup(bool enabled) => OnTray(async () =>
    {
        if (!hasIdentity)
            return StartupState.Unavailable;
        try
        {
            var task = await StartupTask.GetAsync(taskId);
            if (enabled && task.State == StartupTaskState.Disabled)
                await task.RequestEnableAsync();
            else if (!enabled && task.State == StartupTaskState.Enabled)
                task.Disable();
        }
        catch (Exception e)
        {
            Log.Write($"Could not change the startup task: {e.Message}");
        }
        return await Read();
    });

    private async Task<StartupState> Read()
    {
        if (!hasIdentity)
            return StartupState.Unavailable;
        try
        {
            return (await StartupTask.GetAsync(taskId)).State switch
            {
                StartupTaskState.Enabled => StartupState.On,
                StartupTaskState.EnabledByPolicy => StartupState.OnByPolicy,
                StartupTaskState.DisabledByUser => StartupState.OffByUser,
                StartupTaskState.DisabledByPolicy => StartupState.OffByPolicy,
                _ => StartupState.Off,
            };
        }
        catch (Exception e)
        {
            Log.Write($"Startup task unavailable: {e.Message}");
            return StartupState.Unavailable;
        }
    }

    private Task<T> OnTray<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(async _ =>
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }, null);
        return done.Task;
    }
}
