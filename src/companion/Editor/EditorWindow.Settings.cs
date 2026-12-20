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
          <Grid Padding="24,18,24,24">
          <Grid.ColumnDefinitions><ColumnDefinition Width="*" MaxWidth="860"/></Grid.ColumnDefinitions>
          <StackPanel Spacing="8">
            <StackPanel Orientation="Horizontal" Spacing="8" Margin="-8,0,0,12">
              <Button x:Name="Back" Style="{ThemeResource SubtleButtonStyle}" Padding="8" ToolTipService.ToolTip="Back to the profile (Esc)" AutomationProperties.Name="Back to the profile" AutomationProperties.AutomationId="SettingsBack"><FontIcon Glyph="&#xE72B;" FontSize="16"/></Button>
              <TextBlock Text="Settings" Style="{ThemeResource SubtitleTextBlockStyle}" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level1"/>
            </StackPanel>
            <InfoBar x:Name="Problem" Severity="Warning" IsClosable="False"/>
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="4" Padding="16">
              <Grid ColumnSpacing="24">
                <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <TextBlock Text="Theme" VerticalAlignment="Center"/>
                <ComboBox x:Name="Theme" Grid.Column="1" Width="220" VerticalAlignment="Center" AutomationProperties.Name="Theme" AutomationProperties.AutomationId="Theme">
                  <ComboBoxItem Content="Same as Windows"/>
                  <ComboBoxItem Content="Light"/>
                  <ComboBoxItem Content="Dark"/>
                </ComboBox>
              </Grid>
            </Border>
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="4" Padding="16">
              <Grid ColumnSpacing="24">
                <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <StackPanel VerticalAlignment="Center">
                  <TextBlock Text="Keyboard layout"/>
                  <TextBlock x:Name="LayoutAbout" Text="Sets which keys are drawn and what profiles call the punctuation keys. Choose the layout Windows uses while you play." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                </StackPanel>
                <ComboBox x:Name="Layout" Grid.Column="1" Width="220" VerticalAlignment="Center" AutomationProperties.Name="Keyboard layout" AutomationProperties.AutomationId="Layout">
                  <ComboBoxItem x:Name="LayoutAuto"/>
                  <ComboBoxItem Content="US"/>
                  <ComboBoxItem Content="UK"/>
                </ComboBox>
              </Grid>
            </Border>
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="4" Padding="16">
              <Grid ColumnSpacing="24">
                <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <StackPanel VerticalAlignment="Center">
                  <TextBlock Text="Profiles folder"/>
                  <TextBlock x:Name="Folder" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap" IsTextSelectionEnabled="True"/>
                </StackPanel>
                <Button x:Name="OpenFolder" Grid.Column="1" Content="Open folder" VerticalAlignment="Center" AutomationProperties.AutomationId="OpenFolder"/>
              </Grid>
            </Border>
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="4" Padding="16">
              <Grid ColumnSpacing="24">
                <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <StackPanel VerticalAlignment="Center">
                  <TextBlock Text="Keyboard backups"/>
                  <TextBlock Text="Save to keyboard keeps a copy of what the keyboard profile held before. Restoring one puts it back." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                </StackPanel>
                <Button x:Name="Restore" Grid.Column="1" Content="Restore a backup…" VerticalAlignment="Center" AutomationProperties.AutomationId="RestoreKeyboard"/>
              </Grid>
            </Border>
          </StackPanel>
          </Grid>
        </ScrollViewer>
        """;

    private EditorSettings _settings;
    private ScrollViewer? _settingsPage;

    private bool InSettings => _settingsPage?.Visibility == Visibility.Visible;

    private static bool WindowsUsesUs =>
        System.Windows.Forms.InputLanguage.CurrentInputLanguage.LayoutName.Equals("US", StringComparison.OrdinalIgnoreCase);

    private KeyboardLayout ChosenLayout => _settings.Layout switch
    {
        WindowsKeyboardLayout.Us => KeyboardLayout.Us,
        WindowsKeyboardLayout.Uk => KeyboardLayout.Uk,
        _ => WindowsUsesUs ? KeyboardLayout.Us : KeyboardLayout.Uk,
    };

    // ---- The page ----

    private void OpenSettings()
    {
        Finish();
        _settingsPage ??= MakeSettingsPage();
        _settingsPage.Visibility = Visibility.Visible;
        _detailSplit.Visibility = Visibility.Collapsed;
        _settingsPage.UpdateLayout();
        ((ComboBox)_settingsPage.FindName("Theme")).Focus(FocusState.Programmatic);
    }

    /// <summary>Goes back to the profile, with the focus on the button that opened the page if nothing else takes it.</summary>
    private void CloseSettings(bool focus = false)
    {
        if (!InSettings)
            return;
        _detailSplit.Visibility = Visibility.Visible;
        if (focus)
            ((Button)_root.FindName("Settings")).Focus(FocusState.Programmatic);
        _settingsPage!.Visibility = Visibility.Collapsed;
    }

    private ScrollViewer MakeSettingsPage()
    {
        var page = Load<ScrollViewer>(SettingsMarkup);
        var theme = (ComboBox)page.FindName("Theme");
        var layout = (ComboBox)page.FindName("Layout");
        ((ComboBoxItem)page.FindName("LayoutAuto")).Content = $"Same as Windows ({(WindowsUsesUs ? "US" : "UK")})";
        ((TextBlock)page.FindName("Folder")).Text = Path.GetFullPath(_options.ProfilesFolder);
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
        ((Button)page.FindName("Back")).Click += (_, _) => CloseSettings(focus: true);
        ((Button)page.FindName("OpenFolder")).Click += (_, _) => Attempt("open the folder", () =>
        {
            Directory.CreateDirectory(_options.ProfilesFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetFullPath(_options.ProfilesFolder)) { UseShellExecute = true })?.Dispose();
        });
        ((Button)page.FindName("Restore")).Click += (_, _) => RestoreKeyboard();
        page.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape)
                return;
            e.Handled = true;
            CloseSettings(focus: true);
        };
        ((Grid)_root.FindName("Content")).Children.Add(page);
        return page;

        void Change(EditorSettings settings)
        {
            _settings = settings;
            Attempt("save the settings", () => settings.Save(Options.AppFolder), "Your choice applies until you close the editor.");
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
        keyboard.Edited += Commit;
        keyboard.Picked += OpenLayerOf;
        keyboard.ResetWanted += ResetLamps;
        keyboard.View = d => d.WithoutHidden();
        keyboard.SelectMode = true; // a click selects; colours and effects are then chosen for the selection
        keyboard.HotChanged += _ => ShowStatus();
        keyboard.FocusedChanged += ShowStatus;
        keyboard.Drawn += Light;
        ((ContentControl)_root.FindName("Stage")).Content = keyboard;
        return keyboard;
    }
}
