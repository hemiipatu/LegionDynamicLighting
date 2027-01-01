using LegionLightingProfiles.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LegionLightingProfiles.Editor;

/// <summary>The settings page, shown in place of the profile, and putting its choices to use.</summary>
internal sealed partial class EditorWindow
{
    private const string SettingsMarkup = """
        <ScrollViewer VerticalScrollBarVisibility="Auto">
          <StackPanel Padding="24,18,24,24" Spacing="12" MaxWidth="1100" HorizontalAlignment="Left">
            <StackPanel Orientation="Horizontal" Spacing="8" Margin="-8,0,0,4">
              <Button x:Name="Back" Style="{ThemeResource SubtleButtonStyle}" Padding="8" ToolTipService.ToolTip="Back to the profile (Esc)" AutomationProperties.Name="Back to the profile" AutomationProperties.AutomationId="SettingsBack"><FontIcon Glyph="&#xE72B;" FontSize="16"/></Button>
              <TextBlock Text="Settings" Style="{ThemeResource SubtitleTextBlockStyle}" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level1"/>
            </StackPanel>
            <InfoBar x:Name="Problem" Severity="Warning" IsClosable="False"/>
            <Grid x:Name="Columns" ColumnSpacing="24" RowSpacing="12">
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
              <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
              <StackPanel x:Name="Left" Spacing="6"/>
              <StackPanel x:Name="Right" Grid.Column="1" Spacing="6"/>
            </Grid>
          </StackPanel>
        </ScrollViewer>
        """;

    private EditorSettings _settings;
    private ScrollViewer? _settingsPage;

    /// <summary>Settings or Keyboard memory is showing in place of the profile.</summary>
    private bool InPage => _settingsPage?.Visibility == Visibility.Visible || _memoryPage?.Visibility == Visibility.Visible;

    private static bool WindowsUsesUs =>
        System.Windows.Forms.InputLanguage.CurrentInputLanguage.LayoutName.Equals("US", StringComparison.OrdinalIgnoreCase);

    private KeyboardLayout ChosenLayout => _settings.Layout switch
    {
        WindowsKeyboardLayout.Us => KeyboardLayout.Us,
        WindowsKeyboardLayout.Uk => KeyboardLayout.Uk,
        _ => WindowsUsesUs ? KeyboardLayout.Us : KeyboardLayout.Uk,
    };

    /// <summary>The layout the keyboard is drawn in, as the keyboard's memory names it.</summary>
    private WindowsKeyboardLayout DrawnLayout => _keyboard.Layout == KeyboardLayout.Us ? WindowsKeyboardLayout.Us : WindowsKeyboardLayout.Uk;

    // ---- The page ----

    private void OpenSettings()
    {
        Finish();
        CloseMemory();
        _settingsPage ??= MakeSettingsPage();
        _settingsPage.Visibility = Visibility.Visible;
        Motion.Rise(_settingsPage);
        _detailSplit.Visibility = Visibility.Collapsed;
        _refreshStartup?.Invoke(); // it may have been changed in Task Manager meanwhile
        _refreshUpdates?.Invoke(); // the tray may have checked meanwhile
        _refreshBackups?.Invoke(); // and backed up
        _settingsPage.UpdateLayout();
        _firstSetting?.Focus(FocusState.Programmatic);
    }

    /// <summary>Goes back to the profile, with the focus on the button that opened the page if nothing else takes it.</summary>
    private void CloseSettings(bool focus = false)
    {
        CloseMemory();
        if (_settingsPage?.Visibility != Visibility.Visible)
            return;
        _detailSplit.Visibility = Visibility.Visible;
        if (focus)
            ((Button)_root.FindName("Settings")).Focus(FocusState.Programmatic);
        _settingsPage!.Visibility = Visibility.Collapsed;
    }

    /// <summary>Below this width the two columns of cards become one.</summary>
    private const double OneColumnBelow = 820;

    private ScrollViewer MakeSettingsPage()
    {
        var page = Load<ScrollViewer>(SettingsMarkup);
        var left = (StackPanel)page.FindName("Left");
        var right = (StackPanel)page.FindName("Right");
        var columns = (Grid)page.FindName("Columns");

        // ---- Appearance
        var group = Group(left, "Appearance");
        var theme = Choice(group, "\uE790", "Theme", "The keyboard drawing stays dark.", "Theme", ["Same as Windows", "Light", "Dark"]);
        var layout = Choice(group, "\uE765", "Keyboard layout", "Match the layout Windows uses while you play. It names the punctuation keys.", "Layout",
            [$"Same as Windows ({(WindowsUsesUs ? "US" : "UK")})", "US", "UK"]);
        _firstSetting = theme;
        theme.SelectedIndex = (int)_settings.Theme; // both lists are in the order of their enum
        layout.SelectedIndex = (int)_settings.Layout;
        theme.SelectionChanged += (_, _) =>
        {
            Change(_settings with { Theme = (EditorTheme)theme.SelectedIndex });
            UseTheme(_settings.Theme);
        };
        layout.SelectionChanged += (_, _) =>
        {
            Change(_settings with { Layout = (WindowsKeyboardLayout)layout.SelectedIndex });
            UseLayout();
        };

        // ---- Running
        group = Group(left, "Running");
        if (_options.Tray is { } tray)
        {
            var (startupRow, startup) = Switch(group, "\uE7E8", "Start with Windows", "Starts in the notification area when you sign in.", "StartWithWindows");
            var startupAbout = (TextBlock)startupRow.FindName("About");
            var showing = false;
            void ShowStartup(StartupState state)
            {
                showing = true;
                startup.IsOn = state is StartupState.On or StartupState.OnByPolicy;
                startup.IsEnabled = state is StartupState.On or StartupState.Off;
                startupAbout.Text = state switch
                {
                    StartupState.OffByUser => "Turned off in Task Manager > Startup apps. Turn it on there.",
                    StartupState.OffByPolicy => "Turned off by your organisation.",
                    StartupState.OnByPolicy => "Turned on by your organisation.",
                    StartupState.Unavailable => "Needs the app installed with its installer.",
                    _ => "Starts in the notification area when you sign in.",
                };
                startupRow.Opacity = startup.IsEnabled ? 1 : 0.75;
                showing = false;
            }
            startup.Toggled += async (_, _) =>
            {
                if (!showing)
                    ShowStartup(await tray.SetStartup(startup.IsOn));
            };
            _ = Refresh();
            async Task Refresh() => ShowStartup(await tray.Startup());
            _refreshStartup = () => _ = Refresh();

            var (_, pause) = Switch(group, "\uE769", "Pause profile switching", "Keeps the current lighting whatever is in focus.", "PauseSwitching");
            pause.IsOn = tray.Paused;
            pause.Toggled += (_, _) => tray.Paused = pause.IsOn;
            _trayChanged = () => DispatcherQueue.TryEnqueue(() => pause.IsOn = tray.Paused);
            tray.Changed += _trayChanged;
        }
        Row(group, "\uE781", "Dynamic Lighting", "Choose this app under Background light control.",
            Button("Open", "DynamicLighting", () => _ = Launcher.LaunchUriAsync(new Uri("ms-settings:personalization-lighting")), "\uE8A7"));
        if (_options.Memory.WindowsSlot() is (true, var windowsSlotNow))
            MakeWindowsSlot(group, windowsSlotNow, page);

        // ---- Updates
        group = Group(right, "Updates");
        MakeUpdates(group, Change);

        // ---- Backups
        group = Group(right, "Backups");
        MakeBackups(group, Change);

        // ---- Profiles
        group = Group(left, "Profiles");
        var folderRow = Row(group, "\uE8B7", "Profiles folder", Path.GetFullPath(_options.ProfilesFolder),
            Button("Open folder", "OpenFolder", () => Attempt("open the folder", () =>
            {
                Directory.CreateDirectory(_options.ProfilesFolder);
                OpenPath(Path.GetFullPath(_options.ProfilesFolder));
            })));
        ((TextBlock)folderRow.FindName("About")).IsTextSelectionEnabled = true;
        Row(group, "\uE8B5", "Import from Legion Toolkit", "Makes a new profile from a Lenovo Legion Toolkit layout.", Button("Import\u2026", "ImportLlt", Import));

        // ---- About
        group = Group(right, "About"); // last, after Updates and Backups, in one column or two
        var version = typeof(EditorWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
        var about = Load<StackPanel>("""
            <StackPanel Spacing="6" Padding="16,12">
              <StackPanel Orientation="Horizontal" Spacing="14">
                <Image x:Name="Logo" Width="24" Height="24" Margin="-3,0" VerticalAlignment="Center"/>
                <StackPanel VerticalAlignment="Center">
                  <TextBlock x:Name="Name" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                  <TextBlock Text="Free software under the GNU GPL v3. Tested on a Legion 7 16IAX7 only." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                </StackPanel>
              </StackPanel>
              <StackPanel x:Name="Links" Orientation="Horizontal" Spacing="4" Margin="24,0,0,0"/>
            </StackPanel>
            """);
        ((TextBlock)about.FindName("Name")).Text = $"Legion Lighting Profiles {version}";
        ((Image)about.FindName("Logo")).Source = ((ImageIconSource)_root.FindName("TitleIcon")).ImageSource;
        var links = (StackPanel)about.FindName("Links");
        void Link(string text, string id, Action open)
        {
            var link = Named(new HyperlinkButton { Content = text, Padding = new Thickness(8, 4, 8, 4) }, id);
            link.Click += (_, _) => open();
            links.Children.Add(link);
        }
        Link("Installation guide", "Guide", () => _ = Launcher.LaunchUriAsync(new Uri(DriverNotice.GuideUrl)));
        Link("Report a problem", "ReportProblem", () => _ = Launcher.LaunchUriAsync(new Uri("https://github.com/hemiipatu/LegionDynamicLighting/issues/new/choose")));
        if (_options.Tray is { } withLog)
            Link("Open the log file", "OpenLog", () => Attempt("open the log file", () => OpenPath(withLog.LogFile)));
        Link("Licences", "Licences", () => Attempt("open the licences", () => OpenPath(Path.Combine(AppFiles.AppFolder, "licences"))));
        group.Children.Add(about);
        Row(group, "\uE765", "Report your keyboard", "Helps other Legion models get tested.",
            Button("Report\u2026", "ReportKeyboard", () => ReportKeyboard((InfoBar)page.FindName("Problem"))));

        ((Button)page.FindName("Back")).Click += (_, _) => CloseSettings(focus: true);
        page.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape)
                return;
            e.Handled = true;
            CloseSettings(focus: true);
        };
        page.SizeChanged += (_, e) =>
        {
            var one = e.NewSize.Width < OneColumnBelow;
            Grid.SetColumn(right, one ? 0 : 1);
            Grid.SetRow(right, one ? 1 : 0);
            columns.ColumnDefinitions[1].Width = one ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            columns.ColumnSpacing = one ? 0 : 24;
        };
        ((Grid)_root.FindName("Content")).Children.Add(page);
        return page;

        void Change(EditorSettings settings)
        {
            _settings = settings;
            Attempt("save the settings", () => settings.Save(AppFiles.DataFolder), "Your choice applies until you close the editor.");
        }

        void Attempt(string what, Action action, string? then = null)
        {
            var problem = (InfoBar)page.FindName("Problem");
            problem.IsOpen = false;
            try
            {
                action();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                problem.Title = $"Could not {what}";
                problem.Message = $"{e.Message} {then}".Trim();
                problem.IsOpen = true;
            }
        }
    }

    private const string ReportFormUrl = "https://github.com/hemiipatu/LegionDynamicLighting/issues/new?template=keyboard_report.yml";

    /// <summary>Shows what the keyboard says about its lights, to copy into the form on GitHub. The app sends nothing itself.</summary>
    private async void ReportKeyboard(InfoBar problem)
    {
        problem.IsOpen = false;
        if (_asking || _savingToKeyboard)
            return;
        var report = await _options.Memory.Report();
        var text = report.ToText();
        var content = Load<StackPanel>("""
            <StackPanel Spacing="14">
              <TextBlock Text="This is what your keyboard says about its lights. Only one Legion has been tested so far, so a report from another helps that model work." TextWrapping="Wrap"/>
              <InfoBar x:Name="NotFound" Severity="Warning" IsClosable="False" Message="A report is still useful: it shows what this laptop has instead."/>
              <Grid ColumnSpacing="20" RowSpacing="4">
                <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                <TextBlock Text="Laptop" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                <TextBlock x:Name="Laptop" Grid.Column="1" TextWrapping="Wrap"/>
                <TextBlock Grid.Row="1" Text="Lights" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                <TextBlock x:Name="Lights" Grid.Row="1" Grid.Column="1" TextWrapping="Wrap"/>
                <TextBlock x:Name="UnknownLabel" Grid.Row="2" Text="Not recognised" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                <TextBlock x:Name="Unknown" Grid.Row="2" Grid.Column="1" TextWrapping="Wrap"/>
              </Grid>
              <TextBox x:Name="Text" IsReadOnly="True" IsTabStop="False" AcceptsReturn="True" TextWrapping="Wrap" IsSpellCheckEnabled="False" Height="160" FontFamily="Consolas" FontSize="12"
                       Padding="11,5,20,6" ScrollViewer.VerticalScrollBarVisibility="Auto" AutomationProperties.Name="The report" AutomationProperties.AutomationId="ReportText"/>
              <TextBlock Text="It has no serial numbers or names, and the app sends nothing. The form opens in your browser, for you to paste the report and post it with a GitHub account." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
            </StackPanel>
            """);
        ((TextBlock)content.FindName("Laptop")).Text = report.Laptop;
        ((TextBlock)content.FindName("Lights")).Text = report.KeyMap is { } map ? $"{map.LampCodes().Count}: {report.Kinds()}" : "Not known";
        var unknown = (TextBlock)content.FindName("Unknown");
        unknown.Text = report.UnknownCodes().Count == 0 ? "None" : report.Unknown();
        var unknownLabel = (TextBlock)content.FindName("UnknownLabel");
        unknown.Visibility = unknownLabel.Visibility = report.KeyMap is null ? Visibility.Collapsed : Visibility.Visible;
        var box = (TextBox)content.FindName("Text");
        box.Text = text;
        var notFound = (InfoBar)content.FindName("NotFound");
        notFound.Title = report.Problem ?? "";
        notFound.IsOpen = report.Problem is not null;
        notFound.Visibility = notFound.IsOpen ? Visibility.Visible : Visibility.Collapsed; // or the panel spaces it when closed

        bool Copy()
        {
            try
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(text);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                Windows.ApplicationModel.DataTransfer.Clipboard.Flush(); // so it outlives the app
                return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                return false; // another program has the clipboard open
            }
        }
        const string failed = "Could not copy. Select the text instead.";
        var answer = await Ask("Report your keyboard", content, "Copy and open form", "Copy", close: "Close", prepare: dialog =>
        {
            dialog.Opened += (_, _) => box.IsTabStop = true; // not before, or the focus starts in it rather than on the main button
            dialog.PrimaryButtonClick += (_, e) =>
            {
                e.Cancel = !Copy();
                if (e.Cancel)
                    dialog.Title = failed;
            };
            dialog.SecondaryButtonClick += (_, e) =>
            {
                e.Cancel = true; // stays open, to say it worked
                if (Copy())
                    dialog.SecondaryButtonText = "Copied";
                else
                    dialog.Title = failed;
            };
        });
        if (answer == ContentDialogResult.Primary && !await Launcher.LaunchUriAsync(new Uri(ReportFormUrl)))
        {
            problem.Title = "Could not open the form";
            problem.Message = $"The report is copied. Paste it at {ReportFormUrl}";
            problem.IsOpen = true;
        }
    }

    private Action? _refreshStartup;
    private Action? _trayChanged;

    /// <summary>Stops following the tray, which outlives the window and would keep it, and this page, in memory.</summary>
    private void ForgetTray()
    {
        if (_options.Tray is { } tray && _trayChanged is not null)
            tray.Changed -= _trayChanged;
        _trayChanged = null;
    }

    /// <summary>
    /// Keyboard profile for Windows: while Windows lights the keyboard, the keyboard still runs one of
    /// its own profiles underneath, which shows through dimly on the light bar and vents. Choosing one
    /// makes it one for Windows lighting (Lenovo's Aurora sync, which lights nothing itself) and has
    /// the driver use it.
    /// </summary>
    private void MakeWindowsSlot(StackPanel group, int? slot, ScrollViewer page)
    {
        string[] items = ["The one showing", .. Enumerable.Range(SpectrumProtocol.FirstSlot, SpectrumProtocol.LastSlot).Select(n => $"Keyboard profile {n}")];
        var box = Choice(group, "\uE7F4", "Keyboard profile for Windows", "Set aside for Windows lighting, so the keyboard's own lighting does not show through on the light bar and vents.", "WindowsSlot", items);
        box.SelectedIndex = slot ?? 0;
        var shown = slot;
        var changing = false;
        box.SelectionChanged += async (_, _) =>
        {
            if (changing)
                return;
            int? chosen = box.SelectedIndex > 0 ? box.SelectedIndex : null;
            if (chosen == shown)
                return;
            void Back()
            {
                changing = true;
                box.SelectedIndex = shown ?? 0;
                changing = false;
            }
            var problem = (InfoBar)page.FindName("Problem");
            problem.IsOpen = false;
            var (title, text, button) = chosen is { } n
                ? ($"Use keyboard profile {n} for Windows?",
                   $"Keyboard profile {n} is set up for Windows lighting, as Lenovo's software does, so nothing shows through the colours Windows sends. What it holds now is backed up first, and Keyboard memory can put it back. Windows then asks to let this app change the driver's setting, and the keyboard lighting restarts.",
                   $"Use profile {n}")
                : ("Stop using a keyboard profile for Windows?",
                   "The driver goes back to the keyboard profile that is showing, whose lighting can show through. Windows asks to let this app change the driver's setting, and the keyboard lighting restarts.",
                   "Stop using it");
            if (await Ask(title, text, button) != ContentDialogResult.Primary)
            {
                Back();
                return;
            }
            box.IsEnabled = false;
            // Kept first: setting it restarts the keyboard, and the tray app then compares the two.
            var before = _settings;
            Remember(_settings with { WindowsProfile = chosen });
            var failed = await _options.Memory.UseWindowsSlot(chosen);
            box.IsEnabled = true;
            if (failed is not null)
                Remember(before);
            if (failed is null)
            {
                shown = chosen;
                Announce(chosen is { } done ? $"Windows lighting now runs over keyboard profile {done}, which shows nothing of its own." : "Windows lighting now runs over the keyboard profile showing.");
                return;
            }
            Back();
            if (failed.Length == 0)
                return; // they said no to running as administrator
            problem.Title = "Could not change the keyboard profile for Windows";
            problem.Message = failed;
            problem.IsOpen = true;
        };
    }

    private static readonly Version AppVersion = typeof(EditorWindow).Assembly.GetName().Version ?? new Version(0, 0);

    /// <summary>The Updates card: what the last check found, Check now, and the two choices.</summary>
    private void MakeUpdates(StackPanel group, Action<EditorSettings> change)
    {
        var you = UpdateCheck.Show(AppVersion);
        var status = Row(group, "\uE895", "", "", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 });
        var title = (TextBlock)status.FindName("Title");
        var about = (TextBlock)status.FindName("About");
        var icon = (FontIcon)status.FindName("Icon");
        var buttons = (StackPanel)status.Children[^1];
        var spinner = new ProgressRing { Width = 18, Height = 18, IsActive = false, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(spinner, "Checking for updates");
        status.Children.Add(spinner); // in the icon's place while it asks GitHub
        AutomationProperties.SetLiveSetting(title, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var check = Button("Check now", "CheckForUpdates", () => { });
        var get = Button("Get the update", "GetUpdate", () => { }, "\uE8A7");
        get.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        buttons.Children.Add(get);
        buttons.Children.Add(check);
        string? url = null;
        get.Click += (_, _) => _ = Launcher.LaunchUriAsync(new Uri(url ?? UpdateCheck.ReleasesPage));

        void Show(UpdateState state, string? problem = null)
        {
            var newer = state.NewerThan(AppVersion);
            url = newer?.Url;
            get.Visibility = newer is null ? Visibility.Collapsed : Visibility.Visible;
            check.Visibility = newer is null ? Visibility.Visible : Visibility.Collapsed;
            icon.Glyph = newer is null ? "\uE895" : "\uE896";
            Themed.Set(icon, IconElement.ForegroundProperty, newer is null ? "TextFillColorPrimaryBrush" : "AccentTextFillColorPrimaryBrush");
            if (newer is not null)
            {
                title.Text = $"Version {UpdateCheck.Show(newer.Version)} is available";
                about.Text = $"You have {you}." + (newer.Published > DateTimeOffset.MinValue ? $" Released {newer.Published.ToLocalTime():d MMMM yyyy}." : "") + " It opens the release page; nothing is installed for you.";
            }
            else
            {
                title.Text = problem is null ? state.LastChecked is null ? "Not checked yet" : "You have the latest version" : "Could not check for updates";
                about.Text = problem ?? (state.LastChecked is { } at ? $"{you} \u00b7 Checked {When(at)}" : you);
            }
        }

        async Task CheckNow()
        {
            check.IsEnabled = false;
            title.Text = "Checking for updates\u2026";
            spinner.IsActive = true;
            spinner.Visibility = Visibility.Visible;
            icon.Visibility = Visibility.Collapsed;
            var state = UpdateState.Load(AppFiles.DataFolder);
            string? problem = null;
            try
            {
                var found = await UpdateCheck.CheckAsync(AppVersion, _settings.Prereleases(AppVersion));
                state = UpdateState.Load(AppFiles.DataFolder);
                state.Found(found, DateTimeOffset.Now);
                try
                {
                    state.Save(AppFiles.DataFolder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _options.Write($"Could not note the update check: {e.Message}");
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _options.Write($"Could not check for updates: {e.Message}");
                problem = e is TaskCanceledException ? "GitHub did not answer in time. Try again later." : "GitHub could not be reached. Check the internet connection and try again.";
            }
            check.IsEnabled = true;
            spinner.IsActive = false;
            spinner.Visibility = Visibility.Collapsed;
            icon.Visibility = Visibility.Visible;
            var was = url;
            Show(state, problem);
            if (was is null && url is not null)
                Motion.SlideIn(status);
        }

        check.Click += (_, _) => _ = CheckNow();
        Show(UpdateState.Load(AppFiles.DataFolder));
        _refreshUpdates = () => Show(UpdateState.Load(AppFiles.DataFolder));

        var (_, auto) = Switch(group, "\uE823", "Check for updates automatically", "Once a day, from GitHub. Nothing about you or your PC is sent.", "CheckAutomatically");
        auto.IsOn = _settings.CheckForUpdates;
        auto.Toggled += (_, _) => change(_settings with { CheckForUpdates = auto.IsOn });
        var (_, pre) = Switch(group, "\uE9D9", "Include pre-releases",
            UpdateCheck.PrereleasesByDefault(AppVersion) ? $"Test versions. {you} is one." : "Test versions, which may have problems.", "IncludePrereleases");
        pre.IsOn = _settings.Prereleases(AppVersion);
        pre.Toggled += (_, _) =>
        {
            change(_settings with { IncludePrereleases = pre.IsOn });
            _ = CheckNow(); // what counts as newer has changed
        };
    }

    /// <summary>"today at 18:20", "yesterday at 09:15" or "on 14 December 2026".</summary>
    private static string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        var days = (DateTime.Today - local.Date).Days;
        return days == 0 ? $"today at {local:HH:mm}" : days == 1 ? $"yesterday at {local:HH:mm}" : $"on {local:d MMMM yyyy}";
    }

    private Action? _refreshUpdates;
    private Control? _firstSetting;

    private static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new IOException($"{path} does not exist yet");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    // ---- Building the cards ----

    /// <summary>A heading and an empty card under it; rows go in the card, divided by lines.</summary>
    private static StackPanel Group(StackPanel column, string heading)
    {
        column.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Margin = new Thickness(2, column.Children.Count == 0 ? 0 : 14, 0, 2),
        });
        AutomationProperties.SetHeadingLevel((TextBlock)column.Children[^1], Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var rows = new StackPanel();
        var card = Card(column);
        card.Child = rows;
        return rows;
    }

    private static Border Card(StackPanel parent)
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        Themed.Set(card, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        Themed.Set(card, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        parent.Children.Add(card);
        return card;
    }

    /// <summary>One setting: an icon, its name and a line about it, and its control on the right.</summary>
    private static Grid Row(StackPanel rows, string glyph, string title, string about, FrameworkElement control)
    {
        var row = Load<Grid>("""
            <Grid ColumnSpacing="14" Padding="16,12" MinHeight="64">
              <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <FontIcon x:Name="Icon" FontSize="18" VerticalAlignment="Center"/>
              <StackPanel Grid.Column="1" VerticalAlignment="Center">
                <TextBlock x:Name="Title" TextWrapping="Wrap"/>
                <TextBlock x:Name="About" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
              </StackPanel>
            </Grid>
            """);
        ((FontIcon)row.FindName("Icon")).Glyph = glyph;
        ((TextBlock)row.FindName("Title")).Text = title;
        ((TextBlock)row.FindName("About")).Text = about;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 2);
        row.Children.Add(control);
        if (rows.Children.Count > 0)
            Themed.Set(row, Grid.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        row.BorderThickness = new Thickness(0, rows.Children.Count > 0 ? 1 : 0, 0, 0);
        if (control is Control named && AutomationProperties.GetName(named) is "" or null)
            AutomationProperties.SetName(named, title);
        rows.Children.Add(row);
        return row;
    }

    private static ComboBox Choice(StackPanel rows, string glyph, string title, string about, string id, string[] items)
    {
        var box = Named(new ComboBox { Width = 210 }, id, title);
        foreach (var item in items)
            box.Items.Add(item);
        Row(rows, glyph, title, about, box);
        return box;
    }

    private static (Grid Row, ToggleSwitch Switch) Switch(StackPanel rows, string glyph, string title, string about, string id)
    {
        var toggle = Named(new ToggleSwitch { OnContent = "On", OffContent = "Off", MinWidth = 0, FlowDirection = FlowDirection.LeftToRight }, id, title);
        return (Row(rows, glyph, title, about, toggle), toggle);
    }

    private static Button Button(string text, string id, Action click, string? glyph = null)
    {
        var button = Named(new Button(), id, text.TrimEnd('\u2026'));
        button.Content = glyph is null ? text : new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text } },
        };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Keeps a setting changed outside the page's own rows; a file that cannot be written only loses it.</summary>
    private void Remember(EditorSettings settings)
    {
        _settings = settings;
        try
        {
            settings.Save(AppFiles.DataFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The driver keeps its own copy; only setting it again after a reinstall needs this one.
        }
    }

    // ---- Using them ----

    private void UseTheme(EditorTheme theme)
    {
        _root.RequestedTheme = theme switch { EditorTheme.Light => ElementTheme.Light, EditorTheme.Dark => ElementTheme.Dark, _ => ElementTheme.Default };
        // The window buttons follow Windows rather than the page, so they are told as well.
        AppWindow.TitleBar.PreferredTheme = theme switch { EditorTheme.Light => TitleBarTheme.Light, EditorTheme.Dark => TitleBarTheme.Dark, _ => TitleBarTheme.UseDefaultAppMode };
    }

    /// <summary>Draws the keyboard again if the layout is another one. The profile itself is not changed.</summary>
    private void UseLayout()
    {
        if (_keyboard.Layout != ChosenLayout)
            DrawAgain();
    }

    /// <summary>Takes up or leaves the colours of a Windows contrast theme.</summary>
    private void UseContrast()
    {
        if (!_windowsTheme.HighContrast && !Editor.Stage.Contrast)
            return;
        Editor.Stage.Use(_windowsTheme.HighContrast);
        DrawAgain();
        _colours.Show([]); // the chips are drawn in the new colours
        _colours.Show(Colours);
        ShowStatus();
    }

    private void DrawAgain()
    {
        Finish();
        var old = _keyboard;
        _keyboard = MakeKeyboard();
        _keyboard.PaintColour = old.PaintColour;
        _keyboard.SelectMode = old.SelectMode;
        Open(_current);
    }

    private KeyboardView MakeKeyboard()
    {
        var keyboard = new KeyboardView(ChosenLayout);
        keyboard.SelectionChanged += OnSelectionChanged;
        keyboard.GestureEnded += AfterGesture;
        keyboard.Edited += Commit;
        keyboard.Picked += OpenLayerOf;
        keyboard.ResetWanted += ResetLamps;
        keyboard.CtrlClicked = CtrlClickInLayer;
        keyboard.MenuWanted += ShowKeyMenu;
        keyboard.View = d => d.WithoutHidden();
        keyboard.SelectMode = true; // a click selects; colours and effects are then chosen for the selection
        keyboard.HotChanged += _ => ShowStatus();
        keyboard.FocusedChanged += ShowStatus;
        keyboard.Drawn += Light;
        ((ContentControl)_root.FindName("Stage")).Content = keyboard;
        return keyboard;
    }
}
