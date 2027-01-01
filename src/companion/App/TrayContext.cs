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
    private readonly EventWaitHandle _openRequest = new(false, EventResetMode.AutoReset, Program.OpenEditorEvent);
    private readonly RegisteredWaitHandle _openRequestWait;
    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _device = new() { Enabled = false };
    private readonly ToolStripMenuItem _pause = new("Pause") { CheckOnClick = true };
    private readonly ToolStripMenuItem _problems = new("Show problems...");
    private readonly ToolStripMenuItem _startup = new("Start with Windows");
    private readonly ToolStripMenuItem _update = new() { Visible = false };
    private readonly ToolStripMenuItem _clash = new() { Visible = false };
    private static readonly Version AppVersion = typeof(TrayContext).Assembly.GetName().Version ?? new Version(0, 0);
    private static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromMinutes(2), UpdateCheckRetry = TimeSpan.FromHours(1), UpdateCheckLook = TimeSpan.FromMinutes(10);
    private DateTime _nextUpdateCheck, _nextBackup;
    private bool _backingUp;
    private bool _checkingUpdate;
    private Action? _balloonClick; // what clicking the last notification does
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _settle = new() { Interval = 50 }; // focus can pass through other windows on its way
    private readonly ForegroundWatcher _foreground;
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
    private readonly EditorTray _editorTray;
    private readonly SynchronizationContext _ui;
    private LightingProfile? _preview;

    // Why the keyboard is not found, checked from a short while after starting and then now and again.
    private static readonly TimeSpan FirstDriverCheck = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DriverCheckInterval = TimeSpan.FromSeconds(30);
    private readonly DateTime _started = DateTime.UtcNow;
    private DateTime _nextDriverCheck;
    private bool _checkingDriver;
    private DriverNotice? _driverNotice;
    private bool _hadKeyboard;

    // Other programs lighting the keyboard, looked for while it is there: when another window comes to the front, and now and again for ones without a window.
    private static readonly TimeSpan ClashCheckInterval = TimeSpan.FromSeconds(10);
    private DateTime _nextClashCheck;
    private bool _checkingClash;
    private readonly HashSet<string> _toldClashes = []; // each is notified once a run
    private string? _shownNotice;

    public TrayContext()
    {
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(
        [
            _status,
            _device,
            _clash,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Edit profiles...", null, (_, _) => OpenEditor()) { Font = new Font(menu.Font, FontStyle.Bold) },
            _pause,
            new ToolStripMenuItem("Reload profiles", null, (_, _) => _reloadPending = true),
            new ToolStripMenuItem("Open profiles folder", null, (_, _) => OpenProfilesFolder()),
            new ToolStripMenuItem("Import LLT layout...", null, (_, _) => OpenEditor(EditorTask.Import)),
            new ToolStripMenuItem("Save to keyboard...", null, (_, _) => OpenEditor(EditorTask.SaveToKeyboard)),
            new ToolStripMenuItem("Restore keyboard profile...", null, (_, _) => OpenEditor(EditorTask.RestoreKeyboard)),
            _problems,
            _update,
            _startup,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => Exit()),
        ]);
        _pause.CheckedChanged += (_, _) => Tick();
        _problems.Click += (_, _) => ShowProblems();
        _startup.Click += async (_, _) => await ToggleStartupAsync();
        menu.Opening += async (_, _) => await RefreshStartupAsync();
        menu.Opening += (_, _) => ShowUpdate(UpdateState.Load(AppFiles.DataFolder)); // the editor may have checked

        using var iconStream = typeof(TrayContext).Assembly.GetManifestResourceStream("app.ico");
        _icon = new NotifyIcon
        {
            Icon = iconStream is null ? SystemIcons.Application : new Icon(iconStream, SystemInformation.SmallIconSize),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenEditor();
        _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
        _update.Click += (_, _) => OpenUrl(UpdateState.Load(AppFiles.DataFolder).NewerThan(AppVersion)?.Url ?? UpdateCheck.ReleasesPage);
        _nextUpdateCheck = _started + FirstUpdateCheck;
        _nextBackup = _started + TimeSpan.FromMinutes(1);
        ShowUpdate(UpdateState.Load(AppFiles.DataFolder));
        _device.Click += (_, _) => OpenDriverHelp();
        _clash.Click += (_, _) => OpenUrl(LightingClash.HelpUrl);
        _nextDriverCheck = _started + FirstDriverCheck;

        // The menu above created the WinForms synchronisation context; device events use it.
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _lighting = new LightingController(_ui);
        _lighting.Changed += UpdateMenu;
        _editorKeyboard = new TrayKeyboard(_ui, ShowPreview);
        _editorTray = new EditorTray(_ui, _hasIdentity, StartupTaskId, () => _pause.Checked, on => _pause.Checked = on, Log.LogPath);
        _pause.CheckedChanged += (_, _) => _editorTray.PauseChanged();
        _editor = new EditorHost(AppFiles.ProfilesFolder, _editorKeyboard, new EditorKeyboardMemory(_ui), Log.Write) { Tray = _editorTray };
        _editor.Closed += () => _ui.Post(_ => OnEditorClosed(), null);
        // Started again while running (from Start, or by clicking one of its notifications in the
        // notification centre, which Windows does by starting it): the editor opens here instead.
        _openRequestWait = ThreadPool.RegisterWaitForSingleObject(_openRequest, (_, _) => _ui.Post(_ => OpenEditor(), null), null, Timeout.Infinite, executeOnlyOnce: false);

        try
        {
            if (ExampleProfiles.CreateFolder(AppFiles.ProfilesFolder))
                Log.Write("Made the profiles folder, with the example idle layout");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not write the example idle layout: {e.Message}");
        }
        try
        {
            _watcher = new FileSystemWatcher(AppFiles.ProfilesFolder, "*.json")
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
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            FollowForeground();
            _nextClashCheck = default;
            CheckClash();
        };
        _foreground = new ForegroundWatcher(() =>
        {
            _settle.Stop();
            _settle.Start();
        });
        Tick();
        DeleteOldCopies();
    }

    /// <summary>Clears what earlier builds unpacked into the temporary folder, out of the way of starting.</summary>
    private static void DeleteOldCopies() => Task.Run(() =>
    {
        var deleted = UnpackedCopies.DeleteOld(AppContext.BaseDirectory, AppFiles.AppFolder, DateTime.UtcNow);
        if (deleted > 0)
            Log.Write($"Deleted {deleted} unpacked {(deleted == 1 ? "copy" : "copies")} of other versions from the temporary folder");
    });

    private void Tick()
    {
        CheckForUpdate();
        BackUpDaily();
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

        FollowForeground();
        CheckDriver();
        CheckClash();
        UpdateMenu();
    }

    /// <summary>Shows the profile for the window in front: at once when that changes, and each tick in case a change was missed.</summary>
    private void FollowForeground()
    {
        LightingProfile? next = null;
        if (_preview is not null)
        {
            next = _preview;
        }
        else if (!_pause.Checked)
        {
            // Only the game in focus: switching to another window shows the idle layout.
            next = _selector.Select(_profiles, Foreground.ProcessName());
        }

        if (_first || !ReferenceEquals(next, _active))
        {
            _first = false;
            _active = next;
            if (!ReferenceEquals(next, _preview))
                Log.Write(next is null ? "No profile" : $"Profile: {next.Name}");
            _lighting.Show(next);
            UpdateMenu();
        }
    }

    /// <summary>
    /// While Dynamic Lighting lists no keyboard, asks Windows about the driver now and again, and
    /// says once in a notification what is wrong. Nothing is checked while the keyboard is there.
    /// </summary>
    private void CheckDriver()
    {
        if (_lighting.DeviceCount > 0 != _hadKeyboard)
        {
            _hadKeyboard = !_hadKeyboard;
            if (_hadKeyboard)
                CheckWindowsProfile();
        }
        if (_lighting.DeviceCount > 0 || !_hasIdentity || !LightingController.BackgroundControlSupported)
        {
            if (_driverNotice is not null)
                Log.Write("Keyboard found");
            _driverNotice = null;
            _shownNotice = null;
            _nextDriverCheck = DateTime.UtcNow + FirstDriverCheck;
            return;
        }
        if (_checkingDriver || DateTime.UtcNow < _nextDriverCheck)
            return;
        _checkingDriver = true;
        _nextDriverCheck = DateTime.UtcNow + DriverCheckInterval;
        _ = Task.Run(DriverCheck.CheckAsync).ContinueWith(t => _ui.Post(_ =>
        {
            _checkingDriver = false;
            if (t.Result is not { } status || _lighting.DeviceCount > 0)
                return;
            _driverNotice = DriverNotice.For(status);
            if (_driverNotice.Message != _shownNotice)
            {
                _shownNotice = _driverNotice.Message;
                Log.Write($"Keyboard not found: driver {status.State}" + (status.ProblemCode == 0 ? "" : $", code {status.ProblemCode}"));
                _balloonClick = OpenDriverHelp;
                _icon.ShowBalloonTip(10000, "Keyboard not found", _driverNotice.Message, ToolTipIcon.Warning);
            }
            UpdateMenu();
        }, null), TaskScheduler.Default);
    }

    /// <summary>
    /// Lenovo's programs and Lenovo Legion Toolkit send the keyboard their own lighting, which shows as
    /// wrong or flickering colours. The menu names one while it runs, and a notification says so once.
    /// </summary>
    private void CheckClash()
    {
        if (_lighting.DeviceCount == 0)
        {
            _clash.Visible = false;
            return;
        }
        if (_checkingClash || DateTime.UtcNow < _nextClashCheck)
            return;
        _checkingClash = true;
        _nextClashCheck = DateTime.UtcNow + ClashCheckInterval;
        _ = Task.Run(ClashCheck.Find).ContinueWith(t => _ui.Post(_ =>
        {
            _checkingClash = false;
            if (t.Exception is { } e)
            {
                Log.Write($"Could not look for other lighting programs: {e.InnerException?.Message ?? e.Message}");
                return;
            }
            var clashes = t.Result;
            _clash.Visible = clashes.Count > 0 && _lighting.DeviceCount > 0;
            if (!_clash.Visible)
                return;
            _clash.Text = $"{string.Join(", ", clashes.Select(c => c.Program))} may take the keyboard...";
            var untold = clashes.Where(c => _toldClashes.Add(c.Program)).ToList();
            if (untold.Count == 0)
                return;
            Log.Write($"May take the keyboard: {string.Join(", ", untold.Select(c => c.Program))}");
            _balloonClick = () => OpenUrl(LightingClash.HelpUrl);
            _icon.ShowBalloonTip(10000, "Another program may take the keyboard",
                string.Join(" ", untold.Select(c => $"{c.Program} can light the keyboard over your profiles. {c.Advice}")) + " Click for the steps.", ToolTipIcon.Warning);
        }, null), TaskScheduler.Default);
    }

    /// <summary>
    /// Reinstalling or updating the driver makes its device again, without the keyboard profile chosen
    /// for Windows lighting, so the keyboard's own lighting shows through again. Each time the keyboard
    /// appears, the profile kept in the settings is compared with the driver's, and a notification offers
    /// to set it again. A profile set before the app kept one is taken up from the driver.
    /// </summary>
    private void CheckWindowsProfile()
    {
        _ = Task.Run(() => DriverSettings.FindInstance() is { } instance ? (true, DriverSettings.WindowsSlot(instance)) : (false, (int?)null))
            .ContinueWith(t => _ui.Post(_ =>
            {
                var (installed, slot) = t.Result;
                var settings = EditorSettings.Load(AppFiles.DataFolder);
                if (!installed)
                    return;
                if (slot is { } now && settings.WindowsProfile is null)
                {
                    try
                    {
                        (settings with { WindowsProfile = now }).Save(AppFiles.DataFolder);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Log.Write($"Could not note keyboard profile {now} for Windows lighting: {e.Message}");
                    }
                    return;
                }
                if (slot is not null || settings.WindowsProfile is not { } wanted || wanted is < SpectrumProtocol.FirstSlot or > SpectrumProtocol.LastSlot)
                    return;
                Log.Write($"The driver no longer uses keyboard profile {wanted} for Windows lighting; offering to set it again");
                _balloonClick = () => SetWindowsProfileAgain(wanted);
                _icon.ShowBalloonTip(15000, "Keyboard profile for Windows was cleared",
                    $"Reinstalling or updating the driver cleared it, so the keyboard's own lighting can show through again. Click to use keyboard profile {wanted} again; Windows asks first.",
                    ToolTipIcon.Warning);
            }, null), TaskScheduler.Default);
    }

    private async void SetWindowsProfileAgain(int slot)
    {
        var failed = await DriverSettings.SetWindowsSlotElevated(slot);
        if (failed is null)
        {
            _balloonClick = null;
            _icon.ShowBalloonTip(5000, "Keyboard profile for Windows", $"Windows lighting runs over keyboard profile {slot} again.", ToolTipIcon.Info);
        }
        else if (failed.Length > 0) // "" when they said no to running as administrator
        {
            Log.Write($"Could not set keyboard profile {slot} for Windows lighting again: {failed}");
            _balloonClick = () => SetWindowsProfileAgain(slot);
            _icon.ShowBalloonTip(10000, "Could not set the keyboard profile for Windows", $"{failed} Click to try again, or choose it in the editor's Settings.", ToolTipIcon.Warning);
        }
    }

    /// <summary>
    /// Once a day, if turned on in the editor's settings, asks GitHub whether there is a newer
    /// version, and says so once per version. It never downloads or installs anything.
    /// </summary>
    private void CheckForUpdate()
    {
        if (_checkingUpdate || DateTime.UtcNow < _nextUpdateCheck)
            return;
        _nextUpdateCheck = DateTime.UtcNow + UpdateCheckLook;
        var settings = EditorSettings.Load(AppFiles.DataFolder);
        var state = UpdateState.Load(AppFiles.DataFolder);
        if (!settings.CheckForUpdates || !UpdateCheck.IsDue(state.LastChecked, DateTimeOffset.Now))
            return;
        _checkingUpdate = true;
        var prereleases = settings.Prereleases(AppVersion);
        Task.Run(() => UpdateCheck.CheckAsync(AppVersion, prereleases)).ContinueWith(t => _ui.Post(_ =>
        {
            _checkingUpdate = false;
            if (t.Exception is { } e)
            {
                Log.Write($"Could not check for updates: {e.InnerException?.Message ?? e.Message}");
                _nextUpdateCheck = DateTime.UtcNow + UpdateCheckRetry;
                return;
            }
            var latest = UpdateState.Load(AppFiles.DataFolder); // the editor may have checked meanwhile
            latest.Found(t.Result, DateTimeOffset.Now);
            var tell = t.Result is { } release && latest.Notified != release.Tag;
            if (tell)
                latest.Notified = t.Result!.Tag;
            try
            {
                latest.Save(AppFiles.DataFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Could not note the update check: {ex.Message}");
            }
            Log.Write(t.Result is { } found ? $"Update available: {found.Tag}" : "Checked for updates: up to date");
            ShowUpdate(latest);
            if (tell)
            {
                var url = t.Result!.Url;
                _balloonClick = () => OpenUrl(url);
                _icon.ShowBalloonTip(10000, "Update available", $"Legion Lighting Profiles {UpdateCheck.Show(t.Result.Version)} is out; you have {UpdateCheck.Show(AppVersion)}. Click to see what's new and get it.", ToolTipIcon.Info);
            }
        }, null), TaskScheduler.Default);
    }

    /// <summary>Every ten minutes, makes the day's backup if it is turned on and the profiles or settings changed.</summary>
    private void BackUpDaily()
    {
        if (_backingUp || DateTime.UtcNow < _nextBackup)
            return;
        _nextBackup = DateTime.UtcNow + UpdateCheckLook;
        var settings = EditorSettings.Load(AppFiles.DataFolder);
        if (!settings.BackUpAutomatically)
            return;
        _backingUp = true;
        Task.Run(() =>
        {
            var (folder, fellBack) = Backups.Folder(AppFiles.ProfilesFolder, settings.BackupFolder);
            if (fellBack)
                Log.Write($"Backup folder {settings.BackupFolder} cannot be used; backing up to {folder}");
            return Backups.Daily(AppFiles.ProfilesFolder, AppFiles.DataFolder, folder, settings.CopiesToKeep, UpdateCheck.Show(AppVersion));
        }).ContinueWith(t => _ui.Post(_ =>
        {
            _backingUp = false;
            if (t.Exception is { } e)
                Log.Write($"Could not back up the profiles: {e.InnerException?.Message ?? e.Message}");
            else if (t.Result is { } path)
                Log.Write($"Backed up the profiles to {path}");
        }, null), TaskScheduler.Default);
    }

    private void ShowUpdate(UpdateState state)
    {
        var newer = state.NewerThan(AppVersion);
        _update.Visible = newer is not null;
        if (newer is not null)
            _update.Text = $"Update available: {UpdateCheck.Show(newer.Version)}...";
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"Could not open {url}: {e.Message}");
        }
    }

    private void OpenDriverHelp()
    {
        if (_driverNotice is not { } notice)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(notice.HelpTarget) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"Could not open {notice.HelpTarget}: {e.Message}");
        }
    }

    private static string FolderSignature()
    {
        try
        {
            return string.Join("|", new DirectoryInfo(AppFiles.ProfilesFolder).GetFiles("*.json")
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
        _profiles = ProfileLoader.LoadFolder(AppFiles.ProfilesFolder, problems);
        _loadProblems = problems;
        _active = null;
        _first = true;
        Log.Write($"Loaded {_profiles.Count} profile(s)" + (problems.Count == 0 ? "" : $"; {problems.Count} problem(s)"));
        foreach (var p in problems)
            Log.Write("  " + p);
        if (problems.Count > 0)
        {
            _balloonClick = ShowProblems;
            _icon.ShowBalloonTip(5000, "Legion Lighting Profiles", $"{problems.Count} problem(s) in the profiles. Click to see them, or open the menu, Show problems.", ToolTipIcon.Warning);
        }
    }

    private void UpdateMenu()
    {
        _editorKeyboard.Update(_lighting.DeviceCount > 0, _lighting.HasControl, _lighting.LampCount);
        _status.Text = _preview is not null ? $"Editing: {_preview.Name}"
            : _pause.Checked ? "Paused"
            : _profiles.Count == 0 ? $"No profiles in {AppFiles.ProfilesFolder}"
            : _active is null ? "No game running"
            : _active.IsIdleLayout ? $"Idle layout: {_active.Name}"
            : $"Showing: {_active.Name}";

        _device.Text = !_hasIdentity ? "Not installed: run Install-LegionLightingProfiles.ps1"
            : !LightingController.BackgroundControlSupported ? "Needs Windows 11 build 23466 or later"
            : _lighting.DeviceCount == 0 ? _driverNotice?.Menu ?? "Looking for the keyboard..."
            : _lighting.WaitingForControl ? "Waiting for Windows to hand over the keyboard (see the log)"
            : "Keyboard connected";

        // Clickable only when it leads to help.
        _device.Enabled = _driverNotice is not null && _lighting.DeviceCount == 0 && _hasIdentity && LightingController.BackgroundControlSupported;

        var problemCount = _loadProblems.Count + _lighting.Unmatched.Count();
        _problems.Enabled = problemCount > 0;
        _problems.Text = problemCount > 0 ? $"Show problems ({problemCount})..." : "Show problems...";

        var tip = _device.Enabled ? "Legion Lighting Profiles - Keyboard not found" : $"Legion Lighting Profiles - {_status.Text}";
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    private void ShowProblems()
    {
        var lines = _loadProblems.Concat(_lighting.Unmatched.Select(u => $"No lamp for these keys in {u}")).ToList();
        MessageBox.Show(lines.Count == 0 ? "No problems." : string.Join("\n\n", lines),
            "Legion Lighting Profiles", MessageBoxButtons.OK, lines.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void OpenEditor(EditorTask task = EditorTask.Edit)
    {
        if (_editor.HasFailed)
            ShowEditorFailed();
        else
            _editor.Open(task, _active?.SourcePath);
    }

    private void OnEditorClosed()
    {
        _reloadPending = true;
        if (_editor.HasFailed)
            ShowEditorFailed();
    }

    private static void ShowEditorFailed()
    {
        if (MessageBox.Show("The profile editor could not start. Restarting the app may help; LegionLightingProfiles.log, in the app's data folder, says what went wrong.\n\nProfiles still work, and their files can be changed in a text editor. Open the profiles folder?",
                "Legion Lighting Profiles", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            OpenProfilesFolder();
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
        Directory.CreateDirectory(AppFiles.ProfilesFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppFiles.ProfilesFolder}\"") { UseShellExecute = true })?.Dispose();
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
            _openRequestWait.Unregister(null);
            _openRequest.Dispose();
            _timer.Dispose();
            _foreground.Dispose();
            _settle.Dispose();
            _editor.Dispose();
            _watcher?.Dispose();
            _lighting.Dispose();
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
