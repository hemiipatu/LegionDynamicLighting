using System.Diagnostics;
using LegionLightingProfiles.Core;
using LegionLightingProfiles.Editor;
using Windows.ApplicationModel;

namespace LegionLightingProfiles;

/// <summary>The notification-area icon, its menu, and the loop that follows running games.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private const string StartupTaskId = "LegionLightingProfiles";

    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _device = new() { Enabled = false };
    private readonly ToolStripMenuItem _pause = new("Pause") { CheckOnClick = true };
    private readonly ToolStripMenuItem _problems = new("Show problems...");
    private readonly ToolStripMenuItem _startup = new("Start with Windows");
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly FileSystemWatcher? _watcher;
    private readonly LightingController _lighting;
    private readonly ProfileSelector _selector = new();
    private readonly bool _hasIdentity = HasPackageIdentity();

    private List<LightingProfile> _profiles = [];
    private List<string> _loadProblems = [];
    private LightingProfile? _active;
    private bool _first = true;
    private volatile bool _reloadPending = true;
    private string _folderSignature = "";
    private readonly EditorHost _editor;
    private readonly TrayKeyboard _editorKeyboard;
    private EditorForm? _oldEditor;
    private readonly SynchronizationContext _ui;
    private LightingProfile? _preview;

    public TrayContext()
    {
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(
        [
            _status,
            _device,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Edit profiles...", null, (_, _) => OpenEditor()) { Font = new Font(menu.Font, FontStyle.Bold) },
            new ToolStripMenuItem("Edit in the earlier editor...", null, (_, _) => OpenOldEditor()),
            _pause,
            new ToolStripMenuItem("Reload profiles", null, (_, _) => _reloadPending = true),
            new ToolStripMenuItem("Open profiles folder", null, (_, _) => OpenProfilesFolder()),
            new ToolStripMenuItem("Import LLT layout...", null, (_, _) => ImportLlt()),
            new ToolStripMenuItem("Save to keyboard...", null, (_, _) => SaveToKeyboard()),
            new ToolStripMenuItem("Restore keyboard profile...", null, (_, _) => KeyboardSaveForm.RestoreBackup(null)),
            _problems,
            _startup,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => Exit()),
        ]);
        _pause.CheckedChanged += (_, _) => Tick();
        _problems.Click += (_, _) => ShowProblems();
        _startup.Click += async (_, _) => await ToggleStartupAsync();
        menu.Opening += async (_, _) => await RefreshStartupAsync();

        using var iconStream = typeof(TrayContext).Assembly.GetManifestResourceStream("app.ico");
        _icon = new NotifyIcon
        {
            Icon = iconStream is null ? SystemIcons.Application : new Icon(iconStream, SystemInformation.SmallIconSize),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenEditor();

        // The menu above created the WinForms synchronisation context; device events use it.
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _lighting = new LightingController(_ui);
        _lighting.Changed += UpdateMenu;
        _editorKeyboard = new TrayKeyboard(_ui, ShowPreview);
        _editor = new EditorHost(Program.ProfilesFolder, _editorKeyboard, new EditorKeyboardMemory(_ui), Log.Write);
        _editor.Closed += () => _ui.Post(_ => OnEditorClosed(), null);

        try
        {
            if (ExampleProfiles.CreateFolder(Program.ProfilesFolder))
                Log.Write("Made the profiles folder, with the example idle layout");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not write the example idle layout: {e.Message}");
        }
        try
        {
            _watcher = new FileSystemWatcher(Program.ProfilesFolder, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += (_, _) => _reloadPending = true;
            _watcher.Created += (_, _) => _reloadPending = true;
            _watcher.Deleted += (_, _) => _reloadPending = true;
            _watcher.Renamed += (_, _) => _reloadPending = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            Log.Write($"Not watching the profiles folder: {e.Message}");
        }

        Log.Write($"Started {Application.ProductVersion}; package identity: {_hasIdentity}; background control API: {LightingController.BackgroundControlSupported}");
        _lighting.Start();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    private void Tick()
    {
        // The folder watcher can miss changes (for example files written from WSL),
        // so also compare the profile files' names, sizes and times every tick.
        var signature = FolderSignature();
        if (signature != _folderSignature)
        {
            _folderSignature = signature;
            _reloadPending = true;
        }

        if (_reloadPending)
        {
            _reloadPending = false;
            Reload();
        }

        LightingProfile? next = null;
        if (_preview is not null)
        {
            next = _preview;
        }
        else if (!_pause.Checked)
        {
            var running = new List<string>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                    running.Add(p.ProcessName);
            }
            next = _selector.Select(_profiles, running);
        }

        if (_first || !ReferenceEquals(next, _active))
        {
            _first = false;
            _active = next;
            if (!ReferenceEquals(next, _preview))
                Log.Write(next is null ? "No profile" : $"Profile: {next.Name}");
            _lighting.Show(next);
        }
        UpdateMenu();
    }

    private static string FolderSignature()
    {
        try
        {
            return string.Join("|", new DirectoryInfo(Program.ProfilesFolder).GetFiles("*.json")
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => $"{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private void Reload()
    {
        var problems = new List<string>();
        _profiles = ProfileLoader.LoadFolder(Program.ProfilesFolder, problems);
        _loadProblems = problems;
        _active = null;
        _first = true;
        Log.Write($"Loaded {_profiles.Count} profile(s)" + (problems.Count == 0 ? "" : $"; {problems.Count} problem(s)"));
        foreach (var p in problems)
            Log.Write("  " + p);
        if (problems.Count > 0)
            _icon.ShowBalloonTip(5000, "Legion Lighting Profiles", $"{problems.Count} problem(s) in the profiles. Open the menu, Show problems.", ToolTipIcon.Warning);
    }

    private void UpdateMenu()
    {
        _editorKeyboard.Update(_lighting.DeviceCount > 0, _lighting.HasControl);
        _status.Text = _preview is not null ? $"Editing: {_preview.Name}"
            : _pause.Checked ? "Paused"
            : _profiles.Count == 0 ? $"No profiles in {Program.ProfilesFolder}"
            : _active is null ? "No game running"
            : _active.IsIdleLayout ? $"Idle layout: {_active.Name}"
            : $"Showing: {_active.Name}";

        _device.Text = !_hasIdentity ? "Not installed: run Install-LegionLightingProfiles.ps1"
            : !LightingController.BackgroundControlSupported ? "Needs Windows 11 build 23466 or later"
            : _lighting.DeviceCount == 0 ? "Keyboard not found (is the driver installed?)"
            : _lighting.WaitingForControl ? "Waiting for Windows to hand over the keyboard (see the log)"
            : "Keyboard connected";

        var problemCount = _loadProblems.Count + _lighting.Unmatched.Count();
        _problems.Enabled = problemCount > 0;
        _problems.Text = problemCount > 0 ? $"Show problems ({problemCount})..." : "Show problems...";

        var tip = $"Legion Lighting Profiles - {_status.Text}";
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    private void ShowProblems()
    {
        var lines = _loadProblems.Concat(_lighting.Unmatched.Select(u => $"No lamp for these keys in {u}")).ToList();
        MessageBox.Show(lines.Count == 0 ? "No problems." : string.Join("\n\n", lines),
            "Legion Lighting Profiles", MessageBoxButtons.OK, lines.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void OpenEditor()
    {
        // One editor at a time: they would not see each other's unsaved changes.
        if (_editor.HasFailed || _oldEditor is not null)
            OpenOldEditor();
        else
            _editor.Open();
    }

    private void OnEditorClosed()
    {
        _reloadPending = true;
        if (_editor.HasFailed)
            OpenOldEditor();
    }

    /// <summary>The WinForms editor, kept until the new one has been in use for a while.</summary>
    private void OpenOldEditor()
    {
        if (_editor.IsOpen)
        {
            _editor.Open();
            return;
        }
        if (_oldEditor is { IsDisposed: false })
        {
            if (_oldEditor.WindowState == FormWindowState.Minimized)
                _oldEditor.WindowState = FormWindowState.Normal;
            _oldEditor.Activate();
            return;
        }
        _oldEditor = new EditorForm(Program.ProfilesFolder, ShowPreview);
        _oldEditor.FormClosed += (_, _) =>
        {
            _oldEditor = null;
            _reloadPending = true;
        };
        _oldEditor.Show();
    }

    /// <summary>Exits once the editor has closed, which asks about unsaved changes and can be cancelled.</summary>
    private void Exit()
    {
        if (!_editor.IsOpen)
        {
            ExitThread();
            return;
        }
        _editor.RequestClose(closed => _ui.Post(_ =>
        {
            if (closed)
                ExitThread();
        }, null));
    }

    /// <summary>Shows the editor's profile on the keyboard, or with null goes back to the usual rules.</summary>
    private void ShowPreview(LightingProfile? profile)
    {
        if (profile is null && _preview is null)
            return;
        _preview = profile;
        Tick();
    }

    private static void OpenProfilesFolder()
    {
        Directory.CreateDirectory(Program.ProfilesFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Program.ProfilesFolder}\"") { UseShellExecute = true })?.Dispose();
    }

    private void SaveToKeyboard()
    {
        if (_active is null)
        {
            MessageBox.Show("No profile is showing. Open the editor to save a profile to the keyboard.", "Save to keyboard",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        KeyboardSaveForm.SaveProfile(null, _active, WindowsKeyboardLayout.Auto);
    }

    private void ImportLlt()
    {
        using var form = new ImportForm();
        if (form.ShowDialog() != DialogResult.OK)
            return;

        var output = new StringWriter();
        var error = new StringWriter();
        var args = new List<string> { form.LltFile, "--game", form.Game };
        if (form.ProfileName.Length > 0)
            args.AddRange(new[] { "--name", form.ProfileName });
        if (form.Replace)
            args.Add("--force");
        var code = ImportCommand.RunSafely(args, Program.ProfilesFolder, output, error);

        var message = (output + "\n" + error).Trim();
        var cut = message.IndexOf("Usage:", StringComparison.Ordinal);
        if (cut > 0)
            message = message[..cut].Trim();
        MessageBox.Show(message, "Import LLT layout", MessageBoxButtons.OK, code == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        _reloadPending = true;
    }

    private async Task RefreshStartupAsync()
    {
        _startup.Enabled = _hasIdentity;
        if (!_hasIdentity)
            return;
        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            _startup.Checked = task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            _startup.Enabled = task.State is StartupTaskState.Enabled or StartupTaskState.Disabled;
        }
        catch (Exception e)
        {
            _startup.Enabled = false;
            Log.Write($"Startup task unavailable: {e.Message}");
        }
    }

    private async Task ToggleStartupAsync()
    {
        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            if (task.State == StartupTaskState.Enabled)
                task.Disable();
            else
                await task.RequestEnableAsync();
        }
        catch (Exception e)
        {
            Log.Write($"Could not change the startup task: {e.Message}");
        }
        await RefreshStartupAsync();
    }

    private static bool HasPackageIdentity()
    {
        try
        {
            _ = Package.Current.Id;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _icon.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _editor.Dispose();
            _oldEditor?.Dispose();
            _watcher?.Dispose();
            _lighting.Dispose();
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
