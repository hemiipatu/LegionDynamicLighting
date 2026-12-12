using LegionLightingProfiles.Core;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The editor window: profiles on the left, the keyboard in the middle and details of
/// whatever is selected on the right. This prototype shows profiles and never writes them.
/// </summary>
internal sealed partial class EditorWindow : Window
{
    // Loaded as text at run time: ThemeResource follows light, dark and high contrast, which colours set in code do not.
    private const string Shell = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
          <TitleBar x:Name="TitleBar" Title="Legion Lighting Profiles" Subtitle="Prototype">
            <TitleBar.IconSource><ImageIconSource x:Name="TitleIcon"/></TitleBar.IconSource>
          </TitleBar>
          <SplitView x:Name="ListSplit" Grid.Row="1" DisplayMode="CompactInline" IsPaneOpen="True" OpenPaneLength="272" CompactPaneLength="64" PaneBackground="Transparent">
            <SplitView.Pane>
              <Grid>
                <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                <TextBlock x:Name="ListHeading" Text="Profiles" Style="{ThemeResource BodyStrongTextBlockStyle}" Margin="20,12,12,8" AutomationProperties.HeadingLevel="Level1"/>
                <ListView x:Name="Profiles" Grid.Row="1" SelectionMode="Single" Padding="4,0,4,8" AutomationProperties.Name="Profiles"/>
              </Grid>
            </SplitView.Pane>
            <Border Background="{ThemeResource LayerFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1,1,0,0" CornerRadius="8,0,0,0">
              <SplitView x:Name="DetailSplit" PanePlacement="Right" DisplayMode="Inline" IsPaneOpen="True" OpenPaneLength="304" PaneBackground="Transparent">
                <SplitView.Pane>
                  <ScrollViewer x:Name="DetailScroll" VerticalScrollBarVisibility="Auto" BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}" BorderThickness="1,0,0,0">
                    <StackPanel x:Name="Details" Padding="20,20,20,24" Spacing="16"/>
                  </ScrollViewer>
                </SplitView.Pane>
                <Grid Padding="24,18,24,16" RowSpacing="12">
                  <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                  <Grid ColumnSpacing="12">
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <TextBlock x:Name="ProfileName" Style="{ThemeResource SubtitleTextBlockStyle}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level1"/>
                    <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="6" VerticalAlignment="Center">
                      <FontIcon Glyph="&#xE7F4;" FontSize="14" Foreground="{ThemeResource TextFillColorSecondaryBrush}" AutomationProperties.AccessibilityView="Raw"/>
                      <TextBlock Text="Shown on screen only" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                    </StackPanel>
                    <Button x:Name="ShowDetails" Grid.Column="2" Content="Details" Visibility="Collapsed"/>
                  </Grid>
                  <Grid Grid.Row="1" RowSpacing="12" VerticalAlignment="Top">
                    <Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                    <ContentControl x:Name="Stage" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" IsTabStop="False"/>
                    <TextBlock x:Name="Status" Grid.Row="1" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                  </Grid>
                </Grid>
              </SplitView>
            </Border>
          </SplitView>
        </Grid>
        """;

    private const string ItemTemplate = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" ColumnSpacing="16" Padding="0,8">
          <Grid.ColumnDefinitions><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
          <Border Width="24" Height="24" CornerRadius="4" BorderThickness="1" BorderBrush="{ThemeResource ControlStrongStrokeColorDefaultBrush}">
            <Grid x:Name="Swatch"/>
          </Border>
          <StackPanel x:Name="Text" Grid.Column="1">
            <TextBlock x:Name="Name" TextTrimming="CharacterEllipsis"/>
            <TextBlock x:Name="Detail" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
          </StackPanel>
        </Grid>
        """;

    private const string FactTemplate = """
        <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Spacing="4">
          <TextBlock x:Name="Label" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
          <StackPanel Orientation="Horizontal" Spacing="8">
            <Border x:Name="Chip" Width="20" Height="20" CornerRadius="4" BorderThickness="1" BorderBrush="{ThemeResource ControlStrongStrokeColorDefaultBrush}" VerticalAlignment="Center"/>
            <TextBlock x:Name="Value" TextWrapping="Wrap" MaxWidth="260" VerticalAlignment="Center" IsTextSelectionEnabled="True"/>
          </StackPanel>
        </StackPanel>
        """;

    private const string TitleTemplate = """
        <TextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Style="{ThemeResource BodyStrongTextBlockStyle}" TextWrapping="Wrap" AutomationProperties.HeadingLevel="Level2"/>
        """;

    /// <summary>Below these widths, in effective pixels, the list shrinks and then the details slide over.</summary>
    private const double ListShrinksAt = 1180, DetailsOverlayAt = 960;

    private sealed record Entry(string Path, string Name, string Detail, ProfileDocument? Document, string? Problem);

    private readonly Options _options;
    private readonly Grid _root;
    private readonly ListView _profiles;
    private readonly StackPanel _details;
    private readonly SplitView _listSplit, _detailSplit;
    private readonly TextBlock _profileName, _status, _listHeading;
    private readonly Button _showDetails;
    private readonly KeyboardView _keyboard = new(KeyboardLayout.Uk);
    private Entry? _current;
    private bool? _listOpen, _detailsInline;
    private DispatcherQueueTimer? _measure; // kept, or it is collected before it fires

    public EditorWindow(Options options)
    {
        _options = options;
        _root = (Grid)XamlReader.Load(Shell);
        T Part<T>(string name) => (T)_root.FindName(name);
        _profiles = Part<ListView>("Profiles");
        _details = Part<StackPanel>("Details");
        _listSplit = Part<SplitView>("ListSplit");
        _detailSplit = Part<SplitView>("DetailSplit");
        _profileName = Part<TextBlock>("ProfileName");
        _status = Part<TextBlock>("Status");
        _listHeading = Part<TextBlock>("ListHeading");
        _showDetails = Part<Button>("ShowDetails");
        Part<ContentControl>("Stage").Content = _keyboard;

        Title = "Legion Lighting Profiles";
        SystemBackdrop = new MicaBackdrop();
        Content = _root;
        ExtendsContentIntoTitleBar = true;
        var titleBar = Part<TitleBar>("TitleBar");
        SetTitleBar(titleBar);
        var icon = Path.Combine(AppContext.BaseDirectory, "app.ico");
        if (File.Exists(icon))
        {
            AppWindow.SetIcon(icon);
            Part<ImageIconSource>("TitleIcon").ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon));
        }
        // The window buttons follow Windows rather than the app, so a chosen theme has to be passed on.
        if (options.Theme is { } theme)
            AppWindow.TitleBar.PreferredTheme = theme == ApplicationTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        SizeToScreen();

        _profiles.SelectionChanged += (_, _) => Open((_profiles.SelectedItem as ListViewItem)?.Tag as Entry);
        _keyboard.SelectionChanged += ShowSelection;
        _showDetails.Click += (_, _) => _detailSplit.IsPaneOpen = true;
        _root.SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        _root.Loaded += (_, _) => Ready();
        LoadProfiles();
    }

    /// <summary>1400 by 680 effective pixels, or most of the screen if that is smaller.</summary>
    private void SizeToScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var k = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int w = (int)Math.Min(1400 * k, area.Width * 0.92), h = (int)Math.Min(680 * k, area.Height * 0.92);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * k);
            presenter.PreferredMinimumHeight = (int)(480 * k);
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    private void Adapt(double width)
    {
        var listOpen = width >= ListShrinksAt;
        if (listOpen != _listOpen)
        {
            _listOpen = listOpen;
            _listSplit.IsPaneOpen = listOpen;
            _listHeading.Opacity = listOpen ? 1 : 0;
            foreach (var item in _profiles.Items.OfType<ListViewItem>())
                ((FrameworkElement)((FrameworkElement)item.Content).FindName("Text")).Visibility = listOpen ? Visibility.Visible : Visibility.Collapsed;
        }
        var inline = width >= DetailsOverlayAt;
        if (inline == _detailsInline)
            return;
        _detailsInline = inline;
        _detailSplit.DisplayMode = inline ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        _detailSplit.IsPaneOpen = inline;
        _showDetails.Visibility = inline ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- Profiles ----

    private void LoadProfiles()
    {
        var files = Directory.Exists(_options.ProfilesFolder)
            ? Directory.GetFiles(_options.ProfilesFolder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();
        foreach (var path in files)
        {
            Entry entry;
            try
            {
                var doc = ProfileDocument.Load(path);
                entry = new Entry(path, doc.Name, doc.IsIdleLayout ? "Idle layout" : string.Join(", ", doc.Games), doc, null);
            }
            catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
            {
                entry = new Entry(path, Path.GetFileName(path), "Cannot be read", null, e.Message);
            }
            _profiles.Items.Add(Item(entry));
        }
        if (_profiles.Items.Count == 0)
            Open(null);
        else
            _profiles.SelectedIndex = Math.Max(0, _profiles.Items.OfType<ListViewItem>().ToList().FindIndex(i =>
                string.Equals(Path.GetFileNameWithoutExtension(((Entry)i.Tag).Path), _options.Select, StringComparison.OrdinalIgnoreCase)));
    }

    private static ListViewItem Item(Entry entry)
    {
        var content = (Grid)XamlReader.Load(ItemTemplate);
        ((TextBlock)content.FindName("Name")).Text = entry.Name;
        ((TextBlock)content.FindName("Detail")).Text = entry.Detail;
        // The profile's colours as stripes: its base, then the most used.
        var swatch = (Grid)content.FindName("Swatch");
        var colours = entry.Document is { } d ? new[] { d.Base }.Concat(d.UsedColours()).Distinct().Take(4).ToList() : [];
        for (var i = 0; i < colours.Count; i++)
        {
            swatch.ColumnDefinitions.Add(new ColumnDefinition());
            var stripe = new Border { Background = new SolidColorBrush(colours[i].IsOff ? Editor.Stage.Off : Editor.Stage.ToColor(colours[i])) };
            Grid.SetColumn(stripe, i);
            swatch.Children.Add(stripe);
        }
        var item = new ListViewItem { Content = content, Tag = entry, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, $"{entry.Name}, {entry.Detail}");
        ToolTipService.SetToolTip(item, $"{entry.Name}\n{entry.Detail}");
        return item;
    }

    private void Open(Entry? entry)
    {
        _current = entry;
        _profileName.Text = entry?.Name ?? "No profiles";
        LightingProfile? profile = null;
        if (entry?.Document is { } doc)
        {
            try
            {
                profile = doc.ToLightingProfile(entry.Path);
            }
            catch (ProfileException e)
            {
                _current = entry with { Problem = e.Message };
            }
        }
        _keyboard.Show(entry?.Document, profile);
    }

    // ---- Details ----

    private void ShowSelection()
    {
        _details.Children.Clear();
        var selected = _keyboard.Selection.ToList();
        _status.Text = _current is null
            ? $"Put profiles in {_options.ProfilesFolder} and open the editor again."
            : selected.Count == 0
                ? "Click a key to see its colour. Hold Ctrl to select more. With the keyboard: arrow keys to move, Space to select."
                : $"{CountLamps(selected)} selected. Press Esc to clear.";
        if (_current is null)
            return;
        if (_current.Problem is { } problem)
        {
            Heading(_current.Document is null ? "This profile cannot be read" : "This profile has a problem");
            Fact("What is wrong", problem);
            Fact("What to do", $"Correct {Path.GetFileName(_current.Path)} in a text editor, then open the editor again.");
            return;
        }
        var doc = _current.Document!;
        if (selected.Count == 0)
        {
            Heading("Profile");
            Fact("When it shows", doc.IsIdleLayout ? "Idle layout: shows when no game is running" : $"Shows when {Any(doc.Games)} is running");
            if (!doc.IsIdleLayout)
                Fact("Priority", doc.Priority.ToString(System.Globalization.CultureInfo.CurrentCulture));
            Fact("Base colour", Stage(doc.Base), doc.Base);
            Fact("Brightness", doc.Brightness is { } b ? $"{Math.Round(b * 100)}%" : "Default");
            if (doc.Groups.Count > 0)
            {
                Heading("Groups");
                foreach (var g in doc.Groups)
                    Fact(Count(g.Keys.Count, "key", "keys"), g.Name, g.Colour);
            }
            if (doc.Effects.Count > 0)
            {
                Heading("Effects, first drawn underneath");
                foreach (var e in doc.Effects)
                    Fact((e.Keys?.Count ?? 0) + (e.Zones?.Count ?? 0) == 0 ? "Whole keyboard" : "Some keys or zones",
                        EffectKinds.TryParse(e.Type, out var kind) ? EffectKinds.DisplayName(kind) : e.Type ?? "Unknown");
            }
            return;
        }
        if (selected.Count == 1)
        {
            var lamp = selected[0];
            var colour = lamp.Zone is { } zone ? doc.ColourOf(zone.Zone) : doc.ColourOf(lamp.Key!);
            Heading(lamp.Title);
            Fact("Colour", Stage(colour), colour);
            if (lamp.Key is not null)
                Fact("Group", doc.GroupOf(lamp.Key)?.Name ?? "None");
            return;
        }
        Heading($"{CountLamps(selected)} selected");
        foreach (var colour in selected.GroupBy(l => l.Zone is { } z ? doc.ColourOf(z.Zone) : doc.ColourOf(l.Key!)).OrderByDescending(g => g.Count()))
            Fact(CountLamps([.. colour]), Stage(colour.Key), colour.Key);
    }

    private static string Stage(Rgb c) => c.IsOff ? "Off" : $"{Editor.Stage.NameOf(c)} ({c})";
    private static string CountLamps(List<LampView> lamps) =>
        lamps.All(l => l.Key is not null) ? Count(lamps.Count, "key", "keys")
        : lamps.All(l => l.Zone is not null) ? Count(lamps.Count, "zone", "zones")
        : Count(lamps.Count, "key or zone", "keys or zones");
    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
    private static string Any(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}";

    private void Heading(string text)
    {
        var heading = (TextBlock)XamlReader.Load(TitleTemplate);
        heading.Text = text;
        if (_details.Children.Count > 0)
            heading.Margin = new Thickness(0, 12, 0, 0);
        _details.Children.Add(heading);
    }

    private void Fact(string label, string value, Rgb? colour = null)
    {
        var fact = (StackPanel)XamlReader.Load(FactTemplate);
        ((TextBlock)fact.FindName("Label")).Text = label;
        var text = (TextBlock)fact.FindName("Value");
        text.Text = value;
        var chip = (Border)fact.FindName("Chip");
        if (colour is { } c)
        {
            chip.Background = new SolidColorBrush(c.IsOff ? Editor.Stage.Off : Editor.Stage.ToColor(c));
            text.MaxWidth = 232;
        }
        else
        {
            chip.Visibility = Visibility.Collapsed;
        }
        _details.Children.Add(fact);
    }

    // ---- Measurements ----

    private void Ready()
    {
        if (_options.Keys is { } names)
        {
            var lamps = names.Split(',').Select(_keyboard.Find).OfType<LampView>().ToList();
            _keyboard.Select(lamps);
            lamps.FirstOrDefault()?.Focus(FocusState.Keyboard);
        }
        if (_options.Report is null)
            return;
        _options.Write($"Window ready {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the process started");
        if (_options.HostTest)
            return;
        // Each second: effect frames drawn, the UI thread time they took and the CPU used.
        var cpu = Environment.CpuUsage.TotalTime;
        var second = 0;
        var timer = _measure = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) =>
        {
            var total = Environment.CpuUsage.TotalTime;
            var t = _keyboard.FrameTimes;
            _options.Write($"{++second,2} s: {t.Count,3} effect frames, {(t.Count > 0 ? t.Average() : 0):0.00} ms each, worst {(t.Count > 0 ? t.Max() : 0):0.0} ms, CPU {(total - cpu).TotalMilliseconds / 10:0.0}% of one core");
            t.Clear();
            cpu = total;
            if (second == 15)
                timer.Stop();
        };
        timer.Start();
    }
}
