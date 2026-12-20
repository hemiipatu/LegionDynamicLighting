using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Microsoft.Windows.ApplicationModel.Resources;

namespace LegionLightingProfiles.Editor;

/// <summary>What the tray menu opens the editor for.</summary>
public enum EditorTask { Edit, Import, SaveToKeyboard, RestoreKeyboard }

/// <summary>
/// Opens the editor for the tray app. WinUI gets a thread of its own the first time, and
/// keeps it, as it cannot be started twice in one process. Called on the app's thread.
/// </summary>
public sealed class EditorHost(string profilesFolder, IEditorKeyboard keyboard, IEditorKeyboardMemory memory, Action<string> log) : IDisposable
{
    private Thread? _thread;
    private volatile EditorApp? _app;
    private volatile bool _isOpen, _failed;

    public bool IsOpen => _isOpen;

    /// <summary>The tray's Start with Windows and Pause, for the Settings page; without it those are not shown.</summary>
    public IEditorTray? Tray { get; init; }

    /// <summary>True when WinUI could not start, which is not tried again.</summary>
    public bool HasFailed => _failed;

    /// <summary>Raised on the editor's thread when it has closed, or could not open.</summary>
    public event Action? Closed;

    /// <summary>Opens the editor, or brings it to the front, and starts a task in it. A newly opened one starts on the profile given.</summary>
    public void Open(EditorTask task = EditorTask.Edit, string? profile = null)
    {
        if (_failed)
            return;
        _isOpen = true;
        if (_app is { } app)
            app.Queue.TryEnqueue(() => app.OpenEditor(task, profile));
        else if (_thread is null)
            Start(task, profile);
    }

    private void Start(EditorTask task, string? profile)
    {
        var options = new Options(profilesFolder) { Log = log, Keyboard = keyboard, Memory = memory, Tray = Tray };
        _thread = new Thread(() =>
        {
            try
            {
                EditorApp.Run(options, openNow: false, app =>
                {
                    app.EditorClosed += () =>
                    {
                        _isOpen = false;
                        Closed?.Invoke();
                    };
                    _app = app;
                    app.OpenEditor(task, profile);
                });
            }
            catch (Exception e)
            {
                log($"The editor could not start: {e}");
                _failed = true;
                _isOpen = false;
                Closed?.Invoke();
            }
        }) { Name = "Editor" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>Asks the editor to close, and says on its thread whether it did; with unsaved changes the user can cancel.</summary>
    public void RequestClose(Action<bool> done)
    {
        if (_app is { } app)
            app.Queue.TryEnqueue(async () => done(await app.RequestClose()));
    }

    public void Dispose()
    {
        if (_app is { } app)
            app.Queue.TryEnqueue(app.Exit);
        _thread?.Join(5000);
    }

    /// <summary>Runs only the editor, until its window closes, with the options in the command line.</summary>
    public static void RunAlone(string[] args, IEditorKeyboardMemory memory) => EditorApp.Run(Options.Parse(args, memory), openNow: true);
}

internal sealed partial class EditorApp : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _types = new();
    private readonly Options _options;
    private readonly bool _openNow;
    private readonly Action<EditorApp>? _started;
    private EditorWindow? _window;

    public DispatcherQueue Queue { get; }

    /// <summary>Raised on the WinUI thread when the editor has been closed.</summary>
    public event Action? EditorClosed;

    /// <summary>Runs WinUI on this thread until it is told to stop, or, when opened directly, its window closes.</summary>
    public static void Run(Options options, bool openNow, Action<EditorApp>? started = null)
    {
        // A single-file build unpacks itself first; this tells the Windows App SDK where to.
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Start(_ =>
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
            new EditorApp(options, queue, openNow, started);
        });
    }

    private EditorApp(Options options, DispatcherQueue queue, bool openNow, Action<EditorApp>? started)
    {
        _options = options;
        _openNow = openNow;
        _started = started;
        Queue = queue;
        // The installer puts a resources.pri with the app's logos beside the exe; WinUI needs its own one.
        ResourceManagerRequested += (_, e) => e.CustomResourceManager = new ResourceManager(Path.Combine(AppContext.BaseDirectory, "resources.pri"));
        // Under the tray, closing the editor must not end WinUI, so it can be opened again.
        DispatcherShutdownMode = openNow ? DispatcherShutdownMode.OnLastWindowClose : DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) => options.Write($"Unhandled in the editor: {e.Message}\n{e.Exception}");
    }

    public IXamlType GetXamlType(Type type) => _types.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _types.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _types.GetXmlnsDefinitions();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        if (_openNow)
            OpenEditor();
        _started?.Invoke(this);
    }

    public void OpenEditor(EditorTask task = EditorTask.Edit, string? profile = null)
    {
        if (_window is null)
        {
            _window = new EditorWindow(profile is null ? _options : _options with { Select = Path.GetFileNameWithoutExtension(profile) }, task, showing: profile is not null);
            _window.Closed += (_, _) =>
            {
                _window = null;
                EditorClosed?.Invoke();
            };
            _window.ToFront();
            return;
        }
        _window.ToFront();
        _window.Do(task);
    }

    public async Task<bool> RequestClose() => _window is null || await _window.RequestClose();
}
