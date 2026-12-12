using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace LegionLightingProfiles.Editor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // A single-file build unpacks itself first; this tells the Windows App SDK where to.
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        var options = Options.Parse(args);
        try
        {
            if (options.Tray || options.HostTest)
                TrayHost.Run(options);
            else
                RunWinUI(options, openNow: true);
        }
        catch (Exception e)
        {
            options.Write($"Failed: {e}");
            throw;
        }
    }

    /// <summary>Runs WinUI on this thread until it is told to stop, or, when opened directly, its window closes.</summary>
    internal static void RunWinUI(Options options, bool openNow, Action<App>? started = null)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(start =>
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
            var app = new App(options, queue, openNow, started);
        });
    }
}

internal sealed partial class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _types = new();
    private readonly Options _options;
    private readonly bool _openNow;
    private readonly Action<App>? _started;
    private EditorWindow? _window;

    public DispatcherQueue Queue { get; }

    /// <summary>Raised on the WinUI thread when the editor has been closed.</summary>
    public event Action? EditorClosed;

    public App(Options options, DispatcherQueue queue, bool openNow, Action<App>? started)
    {
        _options = options;
        _openNow = openNow;
        _started = started;
        Queue = queue;
        if (options.Theme is { } theme)
            RequestedTheme = theme;
        // Under the tray, closing the editor must not end WinUI, so it can be opened again.
        DispatcherShutdownMode = openNow ? DispatcherShutdownMode.OnLastWindowClose : DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) => options.Write($"Unhandled: {e.Message}\n{e.Exception}");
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

    public void OpenEditor()
    {
        if (_window is null)
        {
            _window = new EditorWindow(_options);
            _window.Closed += (_, _) =>
            {
                _window = null;
                EditorClosed?.Invoke();
            };
        }
        _window.Activate();
    }

    public void CloseEditor() => _window?.Close();
}
