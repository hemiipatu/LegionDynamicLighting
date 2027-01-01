using LegionLightingProfiles.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;
using Shape = Microsoft.UI.Xaml.Shapes.Shape;
using Windows.Graphics;
using Windows.System;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The editor window: profiles on the left, the keyboard in the middle and details of
/// whatever is selected on the right. Each profile keeps its own undo history while the
/// window is open, so moving between profiles loses nothing.
/// </summary>
internal sealed partial class EditorWindow : Window
{
    // Loaded as text at run time: ThemeResource follows light, dark and high contrast, which colours set in code do not.
    private const string Shell = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
          <TeachingTip x:Name="LockedTip" Grid.Row="1" IsLightDismissEnabled="True" PreferredPlacement="Top"/>
          <Grid x:Name="ThemeProbes" Visibility="Collapsed"/>
          <TitleBar x:Name="TitleBar" Title="Legion Lighting Profiles">
            <TitleBar.IconSource><ImageIconSource x:Name="TitleIcon"/></TitleBar.IconSource>
          </TitleBar>
          <SplitView x:Name="ListSplit" IsTabStop="False" Grid.Row="1" DisplayMode="CompactInline" IsPaneOpen="True" OpenPaneLength="272" CompactPaneLength="64" PaneBackground="Transparent">
            <SplitView.Pane>
              <Grid>
                <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                <Grid Margin="4,6,4,4">
                  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                  <TextBlock x:Name="ListHeading" Text="Profiles" Style="{ThemeResource BodyStrongTextBlockStyle}" Margin="16,0,0,0" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level1"/>
                  <Button x:Name="New" Grid.Column="1" Style="{ThemeResource SubtleButtonStyle}" Padding="10" Margin="0,0,8,0" ToolTipService.ToolTip="New profile (Ctrl+N)" AutomationProperties.AutomationId="NewProfile" AutomationProperties.Name="New profile">
                    <FontIcon Glyph="&#xE710;" FontSize="16"/>
                  </Button>
                </Grid>
                <ListView x:Name="Profiles" Grid.Row="1" SelectionMode="Single" IsItemClickEnabled="True" Padding="4,0,4,8" AutomationProperties.Name="Profiles"/>
                <Button x:Name="Memory" Grid.Row="2" Style="{ThemeResource SubtleButtonStyle}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Margin="4,4,4,0" Padding="19,10" ToolTipService.ToolTip="The keyboard's own six profiles" AutomationProperties.AutomationId="KeyboardMemory" AutomationProperties.Name="Keyboard memory">
                  <StackPanel Orientation="Horizontal" Spacing="20">
                    <FontIcon Glyph="&#xE765;" FontSize="16"/>
                    <TextBlock x:Name="MemoryText" Text="Keyboard memory"/>
                  </StackPanel>
                </Button>
                <Button x:Name="Settings" Grid.Row="3" Style="{ThemeResource SubtleButtonStyle}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Margin="4,4,4,12" Padding="19,10" ToolTipService.ToolTip="Settings (Ctrl+,)" AutomationProperties.AutomationId="Settings" AutomationProperties.Name="Settings">
                  <StackPanel Orientation="Horizontal" Spacing="20">
                    <FontIcon Glyph="&#xE713;" FontSize="16"/>
                    <TextBlock x:Name="SettingsText" Text="Settings"/>
                  </StackPanel>
                </Button>
              </Grid>
            </SplitView.Pane>
            <Border Background="{ThemeResource LayerFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1,1,0,0" CornerRadius="8,0,0,0">
              <Grid x:Name="Content">
              <SplitView x:Name="DetailSplit" IsTabStop="False" TabFocusNavigation="Local" PanePlacement="Right" DisplayMode="Inline" IsPaneOpen="True" OpenPaneLength="304" PaneBackground="Transparent">
                <!-- Tab goes to the keyboard before the panel on its right, which SplitView has first. Only controls can say so. -->
                <SplitView.Pane>
                  <ContentControl TabIndex="2" IsTabStop="False" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" TabFocusNavigation="Local">
                  <Grid>
                    <Border x:Name="DetailBack" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" Visibility="Collapsed"/>
                    <ScrollViewer x:Name="DetailScroll" IsTabStop="False" AutomationProperties.Name="Details" VerticalScrollBarVisibility="Auto" BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}" BorderThickness="1,0,0,0">
                      <StackPanel x:Name="Details" Padding="20,20,20,24" Spacing="16"/>
                    </ScrollViewer>
                  </Grid>
                  </ContentControl>
                </SplitView.Pane>
                <ContentControl TabIndex="1" IsTabStop="False" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" TabFocusNavigation="Local">
                <Grid Padding="24,18,24,16" RowSpacing="12">
                  <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                  <!-- Spacing by margins: a hidden column would still get ColumnSpacing and push the status in from the edge. -->
                  <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <StackPanel Spacing="2" VerticalAlignment="Top">
                      <Grid>
                        <TextBlock x:Name="ProfileName" Style="{ThemeResource SubtitleTextBlockStyle}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" AutomationProperties.HeadingLevel="Level1" ToolTipService.ToolTip="Double-click to rename (F2)"/>
                        <!-- Renaming in place: the same size of text, pulled left and up by the box's padding so the name does not move. -->
                        <TextBox x:Name="ProfileNameEdit" Visibility="Collapsed" FontSize="20" FontWeight="SemiBold" MaxLength="100" Padding="10,1,6,2" Margin="-11,-3,0,-3" MinWidth="240" HorizontalAlignment="Left" AutomationProperties.Name="Profile name" AutomationProperties.AutomationId="ProfileNameEdit"/>
                      </Grid>
                      <!-- A grid, not a stack, so in a narrow window the words are cut short rather than the link. -->
                      <Grid x:Name="WhenLine" HorizontalAlignment="Left">
                        <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                        <TextBlock x:Name="When" VerticalAlignment="Center" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
                        <HyperlinkButton x:Name="ChangeGames" Grid.Column="1" Padding="8,2" Margin="8,0,0,0" VerticalAlignment="Center" AutomationProperties.AutomationId="ChangeGames"/>
                      </Grid>
                    </StackPanel>
                    <Button x:Name="Live" Grid.Column="1" Style="{ThemeResource SubtleButtonStyle}" VerticalAlignment="Top" Margin="12,-2,0,0" Padding="10,5,10,6" AutomationProperties.AutomationId="KeyboardStatus" AutomationProperties.LiveSetting="Polite">
                      <!-- Centred on the profile's name. The dot belongs to its words, so it sits closer to them than to the icon. -->
                      <StackPanel Orientation="Horizontal" Spacing="10">
                        <!-- Its outline ends on the words' baseline rather than being centred on them. -->
                        <FontIcon Glyph="&#xE765;" FontSize="16" VerticalAlignment="Center" Margin="0,2.67,0,0"/>
                        <StackPanel Orientation="Horizontal" Spacing="6">
                          <Ellipse x:Name="LiveDot" Width="8" Height="8" VerticalAlignment="Center" Margin="0,2,0,0"/>
                          <TextBlock x:Name="LiveText" VerticalAlignment="Center"/>
                        </StackPanel>
                        <FontIcon Glyph="&#xE70D;" FontSize="12" VerticalAlignment="Center" Margin="-2,2,0,0" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                      </StackPanel>
                      <Button.Flyout>
                        <Flyout Placement="BottomEdgeAlignedRight" ShouldConstrainToRootBounds="False">
                          <StackPanel Width="340" Spacing="12">
                            <Grid ColumnSpacing="12" Margin="16,0,0,0">
                              <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                              <StackPanel>
                                <TextBlock Text="Show edits on the keyboard" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                                <TextBlock Text="Turn off to edit without changing the lighting" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                              </StackPanel>
                              <ToggleSwitch x:Name="LiveOn" Grid.Column="1" IsOn="True" OnContent="" OffContent="" MinWidth="0" Margin="0,0,-12,0" VerticalAlignment="Center" AutomationProperties.Name="Show edits on the keyboard" AutomationProperties.AutomationId="LightKeyboard"/>
                            </Grid>
                            <Border Height="1" Background="{ThemeResource DividerStrokeColorDefaultBrush}"/>
                            <!-- The dot goes before the state's name, as on the button; everything else lines up with the
                                 name (the dot's 8 px and its 8 px gap in), so the dot stands out at the edge, and text
                                 keeps the same 16 px from the right. -->
                            <StackPanel Spacing="2">
                              <StackPanel Orientation="Horizontal" Spacing="8">
                                <Ellipse x:Name="LiveDot2" Width="8" Height="8" VerticalAlignment="Center" Margin="0,2,0,0"/>
                                <TextBlock x:Name="LiveTitle" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                              </StackPanel>
                              <TextBlock x:Name="LiveAbout" TextWrapping="Wrap" Margin="16,0,16,0" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                            </StackPanel>
                            <Grid x:Name="LiveFacts" ColumnSpacing="16" RowSpacing="4" Margin="16,0,16,0">
                              <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                              <Grid.RowDefinitions><RowDefinition/><RowDefinition/><RowDefinition/></Grid.RowDefinitions>
                              <TextBlock Text="Keyboard" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                              <TextBlock x:Name="LiveKeyboard" Grid.Column="1" TextWrapping="Wrap"/>
                              <TextBlock x:Name="LiveLampsLabel" Grid.Row="1" Text="Lamps" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                              <TextBlock x:Name="LiveLamps" Grid.Row="1" Grid.Column="1"/>
                              <TextBlock Grid.Row="2" Text="Lighting control" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                              <TextBlock x:Name="LiveControl" Grid.Row="2" Grid.Column="1" TextWrapping="Wrap"/>
                            </Grid>
                            <Button x:Name="LiveFix" Style="{ThemeResource AccentButtonStyle}" Visibility="Collapsed" Margin="16,0,16,0" HorizontalAlignment="Stretch" AutomationProperties.AutomationId="HowToFix">
                              <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE897;" FontSize="14"/><TextBlock Text="How to fix this"/></StackPanel>
                            </Button>
                            <!-- As wide as the text above, inside the same 16 px either side, so the panel ends evenly. -->
                            <Button x:Name="LiveSettings" Margin="16,0,16,0" HorizontalAlignment="Stretch" AutomationProperties.AutomationId="DynamicLightingSettings">
                              <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE8A7;" FontSize="14"/><TextBlock Text="Dynamic Lighting settings"/></StackPanel>
                            </Button>
                          </StackPanel>
                        </Flyout>
                      </Button.Flyout>
                    </Button>
                    <Button x:Name="ShowDetails" Grid.Column="2" Content="Details" Visibility="Collapsed" Margin="12,0,0,0"/>
                  </Grid>
                  <Grid Grid.Row="1">
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <DropDownButton x:Name="QuickSelect" AutomationProperties.AutomationId="QuickSelect" ToolTipService.ToolTip="Select keys by layer, or all of them">
                      <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE8B3;" FontSize="16"/><TextBlock Text="Quick select"/></StackPanel>
                    </DropDownButton>
                    <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="4" VerticalAlignment="Center">
                      <StackPanel x:Name="Hint" Orientation="Horizontal" Spacing="8" Margin="0,0,12,0" VerticalAlignment="Center" ToolTipService.ToolTip="Hold Ctrl to add keys, or to take one out. Ctrl+A selects every key, Esc none.">
                        <FontIcon Glyph="&#xE946;" FontSize="14" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
                        <TextBlock Text="Click or drag across keys to select them" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center"/>
                      </StackPanel>
                      <Button x:Name="Undo" AllowFocusWhenDisabled="True" Style="{ThemeResource SubtleButtonStyle}" AutomationProperties.Name="Undo" Padding="10,7"><FontIcon Glyph="&#xE7A7;" FontSize="16"/></Button>
                      <Button x:Name="Redo" AllowFocusWhenDisabled="True" Style="{ThemeResource SubtleButtonStyle}" AutomationProperties.Name="Redo" Padding="10,7"><FontIcon Glyph="&#xE7A6;" FontSize="16"/></Button>
                    </StackPanel>
                  </Grid>
                  <!-- The keyboard is as tall as SizeKeyboard says, which only the window changes. In a short
                       window it keeps a usable size and the area scrolls, rather than squeeze it. -->
                  <ScrollViewer x:Name="StageScroll" Grid.Row="2" VerticalScrollBarVisibility="Auto" HorizontalScrollMode="Disabled" Padding="0,0,14,0" Margin="0,0,-14,0">
                  <Grid x:Name="StageArea" RowSpacing="12">
                    <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                    <ContentControl x:Name="Stage" HorizontalContentAlignment="Center" VerticalContentAlignment="Stretch" IsTabStop="False"/>
                    <Grid x:Name="SelectionBar" Grid.Row="1" ColumnSpacing="16" Visibility="Collapsed">
                      <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                      <StackPanel MinWidth="150" VerticalAlignment="Center">
                        <StackPanel Orientation="Horizontal" Spacing="2">
                          <TextBlock x:Name="SelectedCount" Style="{ThemeResource BodyStrongTextBlockStyle}" VerticalAlignment="Center"/>
                          <Button x:Name="ClearSelection" Style="{ThemeResource SubtleButtonStyle}" Padding="6" Margin="0,-4" ToolTipService.ToolTip="Clear selection (Esc or Ctrl+D)" AutomationProperties.Name="Clear selection" AutomationProperties.AutomationId="ClearSelection"><FontIcon Glyph="&#xE711;" FontSize="10"/></Button>
                        </StackPanel>
                        <TextBlock x:Name="SelectedLayer" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" MaxWidth="200"/>
                      </StackPanel>
                      <!-- No spacing: each swatch ends with its own 4 px gap, so Any colour and Off are spaced the same. -->
                      <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Center">
                        <GridView x:Name="Colours" SelectionMode="Single" SingleSelectionFollowsFocus="False" IsItemClickEnabled="True" AutomationProperties.Name="Colours" VerticalAlignment="Center" Padding="0" ScrollViewer.VerticalScrollMode="Disabled" ScrollViewer.VerticalScrollBarVisibility="Hidden"/>
                        <Button x:Name="Custom" Padding="0" Width="28" Height="28" Margin="0,0,4,0" BorderThickness="0" CornerRadius="4" ToolTipService.ToolTip="Choose any colour" AutomationProperties.AutomationId="CustomColour">
                          <Grid Width="28" Height="28" CornerRadius="4">
                            <Grid.Background>
                              <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
                                <GradientStop Color="#FF3333" Offset="0"/><GradientStop Color="#FFCC00" Offset="0.25"/><GradientStop Color="#33DD66" Offset="0.5"/><GradientStop Color="#3399FF" Offset="0.75"/><GradientStop Color="#AA33FF" Offset="1"/>
                              </LinearGradientBrush>
                            </Grid.Background>
                            <Ellipse Width="18" Height="18" Fill="#99000000"/>
                            <FontIcon Glyph="&#xE710;" FontSize="10" Foreground="White"/>
                          </Grid>
                          <Button.Flyout>
                            <Flyout x:Name="CustomFlyout" Placement="Bottom" ShouldConstrainToRootBounds="False">
                              <ColorPicker x:Name="Picker" IsAlphaEnabled="False" IsMoreButtonVisible="False" IsColorSliderVisible="True" ColorSpectrumShape="Box"/>
                            </Flyout>
                          </Button.Flyout>
                        </Button>
                        <Button x:Name="Off" Content="Off" Padding="12,5" ToolTipService.ToolTip="Turn these lights off" AutomationProperties.AutomationId="OffColour" AutomationProperties.Name="Off: turn these lights off"/>
                      </StackPanel>
                      <Button x:Name="AddEffectHere" Grid.Column="3" VerticalAlignment="Center" AutomationProperties.AutomationId="AddEffectHere">
                        <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE945;" FontSize="16"/><TextBlock x:Name="AddEffectText" Text="Add effect"/></StackPanel>
                      </Button>
                    </Grid>
                    <Border x:Name="InspectorBox" Grid.Row="2" BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}" BorderThickness="0,1,0,0" Padding="0,16,0,0" Visibility="Collapsed" VerticalAlignment="Top">
                      <StackPanel x:Name="Inspector" Spacing="14" AutomationProperties.Name="Layer settings"/>
                    </Border>
                  </Grid>
                  </ScrollViewer>
                  <Grid Grid.Row="3" ColumnSpacing="12">
                    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <TextBlock x:Name="Status" AutomationProperties.AutomationId="Status" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap" MaxLines="2" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
                    <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="8" VerticalAlignment="Bottom">
                      <Button x:Name="Reset" Content="Reset all colours"/>
                      <Button x:Name="Revert" AllowFocusWhenDisabled="True" Content="Discard" AutomationProperties.AutomationId="Discard" ToolTipService.ToolTip="Discard your changes and go back to the saved profile. Undo brings them back."/>
                      <Button x:Name="Save" AllowFocusWhenDisabled="True" Content="Save" MinWidth="96" Style="{ThemeResource AccentButtonStyle}" ToolTipService.ToolTip="Save this profile (Ctrl+S)"/>
                    </StackPanel>
                  </Grid>
                </Grid>
                </ContentControl>
              </SplitView>
              </Grid>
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

    /// <summary>Below these widths, in effective pixels, the list shrinks and then the details slide over.</summary>
    private const double ListShrinksAt = 1180, DetailsOverlayAt = 960;

    private static readonly Rgb[] Colours =
    [
        new(255, 255, 255), new(255, 0, 0), new(255, 80, 0), new(255, 170, 0), new(255, 230, 0),
        new(0, 255, 60), new(0, 220, 200), new(0, 170, 255), new(0, 100, 255), new(101, 0, 255),
        new(170, 0, 255), new(255, 0, 170),
    ];

    /// <summary>A profile in the list. One that cannot be read has a problem and no history.</summary>
    private sealed class Entry(string? path, string name, ProfileHistory? history, string? problem)
    {
        /// <summary>Its file, or null for a new profile not saved yet.</summary>
        public string? Path { get; set; } = path;

        /// <summary>The file's name, for messages and for finding problems.</summary>
        public string File => Path is null ? "new profile" : System.IO.Path.GetFileName(Path);
        public string Name => Document?.Name ?? name;
        public string Detail => Document is null ? "Cannot be read" : Document.IsIdleLayout ? "Idle layout" : string.Join(", ", Document.Games);
        public ProfileHistory? History { get; } = history;
        public ProfileDocument? Document => History?.Document;
        public string? Problem { get; } = problem;
        /// <summary>True when there is something of the user's to lose, which an untouched new profile does not have.</summary>
        public bool IsEdited => History?.IsChanged == true || Path is null && IsImported;
        public bool IsImported { get; init; }
        /// <summary>What an import could not bring across, until it is dismissed.</summary>
        public IReadOnlyList<string>? Notes { get; set; }
        public bool IsChanged => IsEdited || Path is null;
        /// <summary>When the file was last written as far as the editor knows, to notice changes made elsewhere.</summary>
        public DateTime Written { get; set; }
        public ListViewItem? Item { get; set; }
        /// <summary>True once its file has been an idle layout while the editor was open, to say what giving it a game changes.</summary>
        public bool WasIdle { get; set; } = path is not null && history?.Document.IsIdleLayout == true;
    }

    private readonly Options _options;
    private readonly Microsoft.UI.System.ThemeSettings _windowsTheme; // kept, or its event stops
    private readonly Grid _root;
    private readonly ListView _profiles;
    private readonly StackPanel _details;
    private readonly KeyboardPreview _preview;
    private readonly SplitView _listSplit, _detailSplit;
    private readonly TextBlock _profileName, _status, _listHeading;
    private readonly TextBox _nameEdit;
    private readonly Button _showDetails;
    private KeyboardView _keyboard; // another one when the layout changes
    private readonly Button _undo, _redo, _save, _revert, _reset;
    private readonly ColorPicker _picker;
    private readonly Grid _selectionBar;
    private readonly StackPanel _inspector;
    private readonly Border _inspectorBox;
    private readonly Palette _colours;
    private bool _asking, _closing, _settingPicker;
    private Entry? _current;
    private bool? _listOpen, _detailsInline;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _measure; // kept, or it is collected before it fires

    /// <param name="task">What to start with, once the window is up.</param>
    /// <param name="showing">Whether the profile it opens on is the one the keyboard is showing.</param>
    public EditorWindow(Options options, EditorTask task = EditorTask.Edit, bool showing = false)
    {
        _options = options;
        _settings = EditorSettings.Load(AppFiles.DataFolder);
        _windowsTheme = Microsoft.UI.System.ThemeSettings.CreateForWindowId(AppWindow.Id);
        Editor.Stage.Use(_windowsTheme.HighContrast);
        _root = (Grid)XamlReader.Load(Shell);
        T Part<T>(string name) => (T)_root.FindName(name);
        Themed.UseHost(Part<Panel>("ThemeProbes"));
        _profiles = Part<ListView>("Profiles");
        _details = Part<StackPanel>("Details");
        _listSplit = Part<SplitView>("ListSplit");
        _detailSplit = Part<SplitView>("DetailSplit");
        _profileName = Part<TextBlock>("ProfileName");
        _nameEdit = Part<TextBox>("ProfileNameEdit");
        _profileName.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            BeginRename();
        };
        _nameEdit.KeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Enter or VirtualKey.Escape)
            {
                e.Handled = true;
                EndRename(keep: e.Key == VirtualKey.Enter);
            }
        };
        _nameEdit.LostFocus += (_, _) => EndRename(keep: true);
        // F2 in the profile list renames the profile; elsewhere it renames the open layer, as before.
        _profiles.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.F2 || _asking)
                return;
            e.Handled = true;
            BeginRename();
        };
        _status = Part<TextBlock>("Status");
        _listHeading = Part<TextBlock>("ListHeading");
        _showDetails = Part<Button>("ShowDetails");
        _keyboard = MakeKeyboard();
        _undo = Part<Button>("Undo");
        _redo = Part<Button>("Redo");
        _save = Part<Button>("Save");
        _revert = Part<Button>("Revert");
        _reset = Part<Button>("Reset");
        _picker = Part<ColorPicker>("Picker");
        _selectionBar = Part<Grid>("SelectionBar");
        _stage = Part<FrameworkElement>("Stage");
        _stageArea = Part<Grid>("StageArea");
        _stageScroll = Part<FrameworkElement>("StageScroll");
        _addEffect = Part<Button>("AddEffectHere");
        _addEffectText = Part<TextBlock>("AddEffectText");
        _inspector = Part<StackPanel>("Inspector");
        _inspectorBox = Part<Border>("InspectorBox");
        _colours = new Palette(Part<GridView>("Colours"));
        _colours.Show(Colours);

        Title = "Legion Lighting Profiles";
        SystemBackdrop = new MicaBackdrop();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        TaskbarIdentity.Set(handle, TaskbarIdentity.EditorId);
        Closed += (_, _) => TaskbarIdentity.Set(handle, null);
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
        UseTheme(options.Theme ?? _settings.Theme);
        SizeToScreen();

        _profiles.SelectionChanged += (_, _) =>
        {
            CloseSettings();
            Open((_profiles.SelectedItem as ListViewItem)?.Tag as Entry);
        };
        // Also for the profile that is open already, which is not a change of selection.
        _profiles.ItemClick += (_, _) => CloseSettings();
        Part<Button>("Settings").Click += (_, _) => OpenSettings();
        Part<Button>("Memory").Click += (_, _) => OpenMemory();
        FreshMenu(QuickSelectMenu, menu => Part<DropDownButton>("QuickSelect").Flyout = menu);
        _selectionBar.SizeChanged += (_, e) =>
        {
            FitSelectionBar();
            // Room under the keyboard is kept for the bar (see SizeKeyboard), as tall as it really is.
            if (e.NewSize.Height > 0 && e.NewSize.Height != _barHeight)
            {
                _barHeight = e.NewSize.Height;
                SizeKeyboard();
            }
        };
        _stageArea.SizeChanged += (_, _) => FitSelectionBar();
        if (_selectionBar.Children.OfType<FrameworkElement>().FirstOrDefault(c => Grid.GetColumn(c) == 0) is { } name)
            name.SizeChanged += (_, e) =>
            {
                if (e.NewSize.Width != e.PreviousSize.Width)
                    FitSelectionBar(); // the selection's name can be wider
            };
        Part<Button>("ClearSelection").Click += (_, _) =>
        {
            Finish();
            _keyboard.FocusLamp(); // the button is about to go
            _keyboard.Select([]);
        };
        // Esc clears the selection from anywhere in the window, but only when there is one,
        // so it still closes menus and leaves text boxes alone otherwise.
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            if (_asking || InPage || !_keyboard.Selection.Any() || FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox)
                return;
            e.Handled = true;
            Finish();
            for (var at = FocusManager.GetFocusedElement(_root.XamlRoot) as DependencyObject; at is not null; at = VisualTreeHelper.GetParent(at))
            {
                if (at == _selectionBar)
                {
                    _keyboard.FocusLamp(); // the bar is about to go
                    break;
                }
            }
            _keyboard.Select([]);
        };
        _root.KeyboardAccelerators.Add(escape);
        _colours.Chosen += ChooseColour;
        Part<Button>("Off").Click += (_, _) => ChooseColour(Rgb.Black);
        FreshFlyout(() => AddMenu(withColour: false), flyout => Part<Button>("AddEffectHere").Flyout = flyout);
        Part<Flyout>("CustomFlyout").Opening += (_, _) => SetPicker();
        Part<Flyout>("CustomFlyout").Closed += (_, _) => AfterColour();
        _picker.ColorChanged += (_, e) =>
        {
            if (!_settingPicker)
                UseColour(new Rgb(e.NewColor.R, e.NewColor.G, e.NewColor.B));
        };
        _undo.Click += (_, _) => { Finish(); Undo(); };
        _redo.Click += (_, _) => { Finish(); Redo(); };
        _revert.Click += (_, _) => { Finish(); Revert(); };
        _reset.Click += (_, _) => { Finish(); ResetColours(); };
        _save.Click += async (_, _) => { Finish(); await Save(_current); };
        Shortcut(VirtualKey.F6, VirtualKeyModifiers.None, () => NextPart(1));
        Shortcut(VirtualKey.F6, VirtualKeyModifiers.Shift, () => NextPart(-1));
        Shortcut((VirtualKey)188, VirtualKeyModifiers.Control, OpenSettings); // the comma
        Shortcut(VirtualKey.Z, VirtualKeyModifiers.Control, Undo, onProfile: true);
        Shortcut(VirtualKey.Y, VirtualKeyModifiers.Control, Redo, onProfile: true);
        Shortcut(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, Redo, onProfile: true);
        Shortcut(VirtualKey.G, VirtualKeyModifiers.Control, NewGroup, onProfile: true);
        Shortcut(VirtualKey.Up, VirtualKeyModifiers.Menu, () => MoveOpenLayer(1), onProfile: true);
        Shortcut(VirtualKey.Down, VirtualKeyModifiers.Menu, () => MoveOpenLayer(-1), onProfile: true);
        Shortcut(VirtualKey.L, VirtualKeyModifiers.Control, ToggleOpenLock, onProfile: true);
        Shortcut(VirtualKey.F2, VirtualKeyModifiers.None, RenameOpenLayer, onProfile: true);
        Shortcut(VirtualKey.D, VirtualKeyModifiers.Control, Deselect, onProfile: true);
        FreshMenu(NewMenu, menu => Part<Button>("New").Flyout = menu);
        _profiles.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Delete || _current is null)
                return;
            e.Handled = true;
            Delete(_current);
        };
        Shortcut(VirtualKey.N, VirtualKeyModifiers.Control, NewBlank);
        Shortcut(VirtualKey.S, VirtualKeyModifiers.Control, async () => await Save(_current));
        AppWindow.Closing += OnClosing;
        Log.To = options.Write;
        _preview = new KeyboardPreview(DispatcherQueue, options.Keyboard);
        _preview.StateChanged += ShowKeyboardState;
        Activated += (_, e) => _preview.InFront(e.WindowActivationState != WindowActivationState.Deactivated);
        Closed += (_, _) =>
        {
            ForgetTray();
            _preview.Dispose();
        };
        var live = Part<ToggleSwitch>("LiveOn");
        live.Toggled += (_, _) => _preview.IsOn = live.IsOn;
        Part<Button>("LiveFix").Click += (_, _) =>
        {
            if (_fixTarget is { } target)
                _ = Launcher.LaunchUriAsync(new Uri(target));
        };
        Part<Button>("LiveSettings").Click += (_, _) => _ = Launcher.LaunchUriAsync(new Uri("ms-settings:personalization-lighting"));
        Part<HyperlinkButton>("ChangeGames").Click += (_, _) => GoToGames();
        ShowKeyboardState();
        _keyboard.PaintColour = Colours[0];
        _windowsTheme.Changed += (_, _) => DispatcherQueue.TryEnqueue(UseContrast);
        _showDetails.Click += (_, _) => _detailSplit.IsPaneOpen = true;
        _root.SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        // The keyboard's size follows the window only (see SizeKeyboard).
        _stageScroll.SizeChanged += (_, _) => SizeKeyboard();
        _root.Loaded += (_, _) =>
        {
            Ready();
            if (task == EditorTask.SaveToKeyboard && !showing)
                Announce("No profile is showing now. Choose one, then Save to keyboard in its details.");
            else
                Do(task);
        };
        LoadProfiles();
    }

    /// <summary>1400 by 760 effective pixels, or most of the screen if that is smaller.</summary>
    private void SizeToScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var k = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int w = (int)Math.Min(1400 * k, area.Width * 0.92), h = (int)Math.Min(760 * k, area.Height * 0.92);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * k);
            presenter.PreferredMinimumHeight = (int)(560 * k);
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll"), System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static partial uint GetDpiForWindow(nint window);

    private void Adapt(double width)
    {
        var listOpen = width >= ListShrinksAt;
        if (listOpen != _listOpen)
        {
            _listOpen = listOpen;
            _listSplit.IsPaneOpen = listOpen;
            _listHeading.Visibility = listOpen ? Visibility.Visible : Visibility.Collapsed;
            ((Button)_root.FindName("New")).Margin = new Thickness(0, 0, listOpen ? 8 : 6, 0);
            foreach (var name in new[] { "MemoryText", "SettingsText" })
                ((TextBlock)_root.FindName(name)).Visibility = listOpen ? Visibility.Visible : Visibility.Collapsed;
            foreach (var item in _profiles.Items.OfType<ListViewItem>())
                ShowItem((Entry)item.Tag);
        }
        var inline = width >= DetailsOverlayAt;
        if (inline == _detailsInline)
            return;
        _detailsInline = inline;
        _detailSplit.DisplayMode = inline ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        _detailSplit.IsPaneOpen = inline;
        ((Border)_root.FindName("DetailBack")).Visibility = inline ? Visibility.Collapsed : Visibility.Visible; // it slides over the keyboard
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
                doc.ToLightingProfile(path); // finds problems loading leaves until the profile is shown
                doc.GroupLooseKeys(Editor.Stage.NameOf); // every coloured key is in a layer
                entry = new Entry(path, doc.Name, new ProfileHistory(doc), null) { Written = File.GetLastWriteTimeUtc(path) };
            }
            catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
            {
                entry = new Entry(path, Path.GetFileName(path), null, e.Message);
            }
            AddItem(entry);
        }
        if (_profiles.Items.Count == 0)
            Open(null);
        else
            _profiles.SelectedIndex = Math.Max(0, _profiles.Items.OfType<ListViewItem>().ToList().FindIndex(i =>
                string.Equals(Path.GetFileNameWithoutExtension(((Entry)i.Tag).Path), _options.Select, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Fills in a profile's place in the list: colours, name, games and whether it has unsaved changes.</summary>
    private void ShowItem(Entry entry)
    {
        var content = (Grid)XamlReader.Load(ItemTemplate);
        var detail = entry.IsChanged ? $"Not saved, {entry.Detail}" : entry.Detail;
        ((TextBlock)content.FindName("Name")).Text = entry.Name;
        ((TextBlock)content.FindName("Detail")).Text = detail;
        ((FrameworkElement)content.FindName("Text")).Visibility = _listOpen == false ? Visibility.Collapsed : Visibility.Visible;
        // The profile's colours as stripes: its base, then the most used.
        var swatch = (Grid)content.FindName("Swatch");
        var colours = entry.Document is { } d ? new[] { d.Base }.Concat(d.UsedColours()).Distinct().Take(4).ToList() : [];
        Stripes(swatch, colours);
        entry.Item!.Content = content;
        AutomationProperties.SetName(entry.Item, $"{entry.Name}, {detail}");
        ToolTipService.SetToolTip(entry.Item, $"{entry.Name}\n{detail}");
    }

    private void Open(Entry? entry)
    {
        Finish();
        _current = entry;
        _page = Page.Selection;
        _keyboard.Show(entry?.Document, entry?.File ?? "");
        ShowProfile();
    }

    /// <summary>Brings everything around the keyboard up to date with the profile.</summary>
    private void ShowProfile()
    {
        var history = _current?.History;
        _profileName.Text = _current?.Name ?? "No profiles";
        ShowWhen();
        Title = _current is null ? "Legion Lighting Profiles" : $"{_current.Name}{(_current.IsChanged ? " (not saved)" : "")} - Legion Lighting Profiles";
        ((Button)_root.FindName("Live")).Visibility = history is null ? Visibility.Collapsed : Visibility.Visible; // nothing to show on it
        void Enable(Button button, string action, string keys, string? step)
        {
            button.IsEnabled = step is not null;
            var what = step is null ? action : $"{action}: {char.ToLowerInvariant(step[0])}{step[1..]}";
            ToolTipService.SetToolTip(button, $"{what} ({keys})");
            AutomationProperties.SetName(button, what);
        }
        Enable(_undo, "Undo", "Ctrl+Z", _pending ?? history?.UndoStep);
        Enable(_redo, "Redo", "Ctrl+Y", history?.RedoStep);
        _save.IsEnabled = _current?.IsChanged == true || _pending is not null;
        _revert.IsEnabled = history?.IsChanged == true || _pending is not null;
        _reset.IsEnabled = history is not null;
        if (_current is not null)
            ShowItem(_current);
        ShowDetails();
        ShowStatus();
    }

    // ---- Editing ----

    /// <param name="onProfile">It changes what is drawn, so it does nothing while the settings hide that.</param>
    private void Shortcut(VirtualKey key, VirtualKeyModifiers modifiers, Action action, bool onProfile = false)
    {
        var shortcut = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        shortcut.Invoked += (_, e) =>
        {
            e.Handled = true;
            if (_asking || onProfile && InPage)
                return;
            Finish();
            action();
        };
        _root.KeyboardAccelerators.Add(shortcut);
        _root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    /// <summary>Records a drag, or a colour or text still being changed, before something else uses the profile.</summary>
    private void Finish()
    {
        _keyboard.EndGesture();
        Commit(_pending ?? ColourStep());
    }

    /// <summary>Records what has changed as one step to undo, if anything has.</summary>
    private void Commit(string step)
    {
        var pending = _pending is not null;
        _pending = null;
        if (_current?.History?.Commit(step) == true || pending)
            ShowProfile();
    }

    private void Undo()
    {
        var hidden = HiddenNow();
        if (_current?.History?.Undo() is { } step)
            AfterJump($"Undone: {step}", hidden);
    }

    private void Redo()
    {
        var hidden = HiddenNow();
        if (_current?.History?.Redo() is { } step)
            AfterJump($"Redone: {step}", hidden);
    }

    private void Revert()
    {
        var hidden = HiddenNow();
        var isNew = _current?.Path is null;
        if (_current?.History?.Revert(isNew ? "Start again" : "Discard changes") == true)
            AfterJump($"Changes discarded: back to {(isNew ? "how it started" : "the saved profile")}. Undo brings them back.", hidden);
    }

    /// <summary>
    /// The layers and effects hidden now. Hiding is not a step, so an undo, which brings
    /// back the profile as it was, would otherwise show them again.
    /// </summary>
    private (HashSet<string> Layers, HashSet<int> Effects) HiddenNow() => _current?.Document is not { } doc ? ([], [])
        : (doc.Groups.Where(g => g.Hidden).Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase), doc.Effects.Index().Where(e => e.Item.Hidden).Select(e => e.Index).ToHashSet());

    private void AfterJump(string message, (HashSet<string> Layers, HashSet<int> Effects) hidden)
    {
        var doc = _current!.Document!;
        foreach (var group in doc.Groups)
            group.Hidden = hidden.Layers.Contains(group.Name);
        foreach (var (i, effect) in doc.Effects.Index())
            effect.Hidden = hidden.Effects.Contains(i);
        _keyboard.Refresh(doc);
        ShowProfile();
        Announce(message);
    }

    /// <summary>Resets the selected keys and zones to the base colour, or with none selected, all of them.</summary>
    private void ResetColours()
    {
        if (_current?.Document is not { } doc)
            return;
        var selected = _keyboard.Selection.ToList();
        if (selected.Count == 0)
            doc.ResetColours();
        else
            ColourLamps(doc, selected, doc.Base);
        _keyboard.Refresh(doc);
        Commit(selected.Count == 0 ? "Reset all colours" : $"Reset {CountLamps(selected)}");
        TellLocked(selected);
    }

    /// <summary>Colours keys as layers do (see ProfileDocument.ColourKeys), and zones on their own.</summary>
    private static void ColourLamps(ProfileDocument doc, List<LampView> lamps, Rgb colour)
    {
        doc.ColourKeys(lamps.Select(l => l.Key).OfType<string>(), colour, Editor.Stage.NameOf);
        foreach (var lamp in lamps)
        {
            if (lamp.Zone is { } zone)
                doc.Paint(zone.Zone, colour);
        }
    }

    private void ChooseColour(Rgb colour)
    {
        UseColour(colour);
        AfterColour();
    }

    /// <summary>Colours the selected keys and zones without recording a step yet, as the picker does while it is dragged.</summary>
    private void UseColour(Rgb colour)
    {
        _keyboard.PaintColour = colour; // what new effects and colours start with
        var selected = _keyboard.Selection.ToList();
        if (selected.Count == 0 || _current?.Document is not { } doc)
            return;
        ColourLamps(doc, selected, colour);
        _keyboard.Refresh(doc);
    }

    /// <summary>Records the colouring as one step and, when the keys are now one layer, opens it.</summary>
    private void AfterColour()
    {
        Commit(ColourStep());
        TellLocked([.. _keyboard.Selection]);
        if (_current?.Document is not { } doc || _page == Page.Effect)
            return;
        var keys = Targets([.. _keyboard.Selection]).Keys;
        if (keys.Count > 0 && keys.Select(doc.GroupOf).Distinct().ToList() is [{ } layer] && layer.Keys.Count == keys.Count)
            OpenPage(Page.Group, doc.Groups.IndexOf(layer), null);
        else
            ShowStatus();
    }

    /// <summary>Says which locked layers kept their keys as they were, if any of these lamps are in one.</summary>
    private void TellLocked(List<LampView> lamps)
    {
        if (_current?.Document is not { } doc)
            return;
        var locked = lamps.Select(l => l.Key).OfType<string>().Select(doc.GroupOf).OfType<NamedKeyGroup>().Where(g => g.Locked).Distinct().ToList();
        foreach (var lamp in lamps.Where(l => l.Key is { } k && doc.GroupOf(k) is { Locked: true }))
            Motion.Shake(lamp);
        if (locked.Count > 0)
            TellLocked(locked.Count == 1 ? locked[0].Name : Any([.. locked.Select(g => g.Name)]), locked.Count == 1, keys: true);
    }

    /// <summary>A tip saying something is locked, by the selection when it is showing, and in the status for screen readers.</summary>
    private void TellLocked(string name, bool one, bool keys)
    {
        var tip = (TeachingTip)_root.FindName("LockedTip");
        tip.Title = $"{name} {(one ? "is" : "are")} locked";
        tip.Subtitle = keys
            ? $"{(one ? "Its" : "Their")} keys stay as they are. Unlock {(one ? "it" : "them")} from the layer's \u22ef menu, or open {(one ? "it" : "one")} and press Ctrl+L."
            : "Unlock it from its \u22ef menu, or press Ctrl+L, to change it.";
        tip.Target = _selectionBar.Visibility == Visibility.Visible ? (FrameworkElement)_root.FindName("SelectedCount") : null;
        tip.IsOpen = true;
        Announce($"{tip.Title}. {tip.Subtitle}");
        var timer = _tipTimer ??= DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(5);
        timer.IsRepeating = false;
        timer.Tick += Close;
        timer.Start();
        void Close(Microsoft.UI.Dispatching.DispatcherQueueTimer t, object o)
        {
            t.Tick -= Close;
            tip.IsOpen = false;
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _tipTimer; // kept, or it is collected before it fires

    private string ColourStep() => $"Colour {CountLamps([.. _keyboard.Selection])}";

    /// <summary>Alt+click or Enter on a key: opens the layer it is in, or the base colour.</summary>
    private void OpenLayerOf(LampView lamp)
    {
        if (_current?.Document is not { } doc)
            return;
        if (lamp.Key is { } key && doc.GroupOf(key) is { } group)
            OpenPage(Page.Group, doc.Groups.IndexOf(group), null);
        else if (lamp.Zone is null)
            OpenPage(Page.Base, 0, null);
    }

    /// <summary>Delete on keys: takes them out of their layers, back to the base colour.</summary>
    private void ResetLamps(IReadOnlyList<LampView> lamps)
    {
        if (_current?.Document is not { } doc || lamps.Count == 0)
            return;
        Finish();
        ColourLamps(doc, [.. lamps], doc.Base);
        _keyboard.Refresh(doc);
        Commit($"Reset {CountLamps([.. lamps])}");
        TellLocked([.. lamps]);
    }

    /// <summary>The colour most of the selected keys and zones show, or null with none selected.</summary>
    private Rgb? SelectedColour() => _current?.Document is not { } doc ? null
        : _keyboard.Selection.Select(l => l.Zone is { } z ? doc.ColourOf(z.Zone) : doc.ColourOf(l.Key!))
            .GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => (Rgb?)g.Key).FirstOrDefault();

    /// <summary>The bar under the keyboard while keys are selected: what they are, and colours for them.</summary>
    private void ShowSelectionBar()
    {
        var selected = _keyboard.Selection.ToList();
        var doc = _current?.Document;
        var showBar = selected.Count > 0 && doc is not null;
        var appearing = showBar && _selectionBar.Visibility == Visibility.Collapsed;
        _selectionBar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
        ((FrameworkElement)_root.FindName("Hint")).Visibility = doc is not null && selected.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (selected.Count == 0 || doc is null)
            return;
        ((TextBlock)_root.FindName("SelectedCount")).Text = selected.Count == 1 ? selected[0].Title : $"{CountLamps(selected)} selected";
        var keys = Targets(selected).Keys;
        var layers = keys.Select(doc.GroupOf).Distinct().ToList();
        ((TextBlock)_root.FindName("SelectedLayer")).Text = keys.Count == 0 ? "Light bar, vents and logo"
            : layers is [{ } one] ? $"{one.Name} layer"
            : layers is [null] ? "Base colour"
            : $"In {layers.Count} layers";
        _colours.Mark(SelectedColour() ?? _keyboard.PaintColour);
        if (appearing)
            Motion.Enter(BarParts());
    }

    /// <summary>The selection bar's parts from left to right, each swatch on its own.</summary>
    private IEnumerable<UIElement> BarParts()
    {
        foreach (var part in _selectionBar.Children.OfType<FrameworkElement>().OrderBy(Grid.GetColumn))
        {
            if (part is StackPanel { Orientation: Orientation.Horizontal } row && row.Children.OfType<GridView>().Any())
            {
                foreach (var inner in row.Children)
                {
                    if (inner is GridView swatches)
                        foreach (var item in swatches.Items.OfType<UIElement>())
                            yield return item;
                    else
                        yield return inner;
                }
            }
            else
                yield return part;
        }
    }

    private double _addEffectWide, _coloursWide;
    private double _barHeight = 44; // until the bar has been shown

    /// <summary>
    /// Room kept under the keyboard for a layer's settings: a colour layer's and the simpler effects'.
    /// The tallest effects scroll in it when the window is short.
    /// </summary>
    private const double SettingsRoom = 175;

    /// <summary>
    /// Sizes the keyboard from the window alone, keeping room under it for the selection bar and a
    /// layer's settings, so selecting keys or opening a layer never makes it jump or shrink.
    /// </summary>
    private void SizeKeyboard()
    {
        var view = _stageScroll.ActualHeight;
        if (view <= 0)
            return;
        var room = view - _barHeight - SettingsRoom - 2 * _stageArea.RowSpacing;
        // In a short window the keyboard keeps a usable size, and what is under it scrolls into view.
        _stage.MaxHeight = Math.Max(room, view * 0.6);
    }

    private readonly FrameworkElement _stage, _stageScroll;
    private readonly Grid _stageArea;
    private readonly Button _addEffect;
    private readonly TextBlock _addEffectText;

    /// <summary>
    /// When the window is too narrow for the whole selection bar, Add effect shows only its icon
    /// (its name stays in the tooltip), so nothing is cut off.
    /// </summary>
    private void FitSelectionBar()
    {
        if (_selectionBar.Visibility != Visibility.Visible || _selectionBar.ActualWidth <= 0)
            return;
        // The colours and Add effect never change width, so they are measured once, at their full width
        // (the bar's columns may have clipped them). Measuring on every change made dragging lag, as the
        // selection's name changes with each key.
        static double Natural(UIElement part)
        {
            part.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return part.DesiredSize.Width;
        }
        if (_addEffectWide == 0 || _coloursWide == 0)
        {
            if (_addEffectText.Visibility == Visibility.Visible)
                _addEffectWide = Natural(_addEffect);
            _coloursWide = _selectionBar.Children.OfType<FrameworkElement>().Where(c => Grid.GetColumn(c) == 1).Sum(Natural);
            _selectionBar.InvalidateMeasure();
        }
        // The selection's name is in the first column, which always gets the width it asks for.
        var children = _selectionBar.Children.OfType<FrameworkElement>().Where(c => Grid.GetColumn(c) == 0).Sum(c => c.DesiredSize.Width) + _coloursWide;
        // The area has the width there is; the bar itself reports what it asked for, and the
        // keyboard's box can be narrower than the area in a short window.
        var room = _stageArea.ActualWidth;
        var fits = children + _addEffectWide + 3 * _selectionBar.ColumnSpacing <= room;
        var show = fits ? Visibility.Visible : Visibility.Collapsed;
        if (_addEffectText.Visibility != show)
        {
            _addEffectText.Visibility = show;
            ToolTipService.SetToolTip(_addEffect, fits ? null : "Add effect");
            AutomationProperties.SetName(_addEffect, "Add effect");
        }
    }

    /// <summary>Selects keys by layer, or all of them, or the zones.</summary>
    private MenuFlyout QuickSelectMenu()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        // Filled as it opens: it is made before a profile is open, and layers change while it is closed.
        menu.Opening += (_, _) => FillQuickSelect(menu);
        return menu;
    }

    private void FillQuickSelect(MenuFlyout menu)
    {
        menu.Items.Clear();
        void Pick(string text, Func<IEnumerable<LampView>> lamps, string? keys = null)
        {
            var item = AddTo(menu, text, () =>
            {
                Finish();
                _keyboard.Select(lamps().ToArray());
                _keyboard.Selection.FirstOrDefault()?.Focus(FocusState.Programmatic);
            });
            if (keys is not null)
                item.KeyboardAcceleratorTextOverride = keys;
        }
        if (_current?.Document is not { } doc)
            return;
        Pick("All keys", () => _keyboard.Find(_keyboard.Layout.Keys.Select(k => k.Key).OfType<string>()), "Ctrl+A");
        Pick("Light bar, vents and logo", () => _keyboard.ZoneLamps);
        Pick("Keys not in a layer", () => _keyboard.Find(_keyboard.Layout.Keys.Select(k => k.Key).OfType<string>().Where(k => doc.GroupOf(k) is null)));
        if (doc.Groups.Count > 0)
            menu.Items.Add(new MenuFlyoutSeparator());
        for (var i = doc.Groups.Count - 1; i >= 0; i--)
        {
            var n = i;
            Pick(doc.Groups[n].Name, () => _keyboard.Find(Doc.Groups[n].Keys));
        }
    }

    /// <summary>Moves between the profiles, the keyboard and the side panel.</summary>
    private void NextPart(int by)
    {
        if (InPage)
            return;
        var at = FocusIn(_profiles) is not null ? 0 : FocusIn(_details) is not null ? 2 : 1;
        for (var i = 1; i <= 2; i++)
        {
            switch ((at + by * i + 6) % 3)
            {
                case 0 when _profiles.SelectedItem is ListViewItem item:
                    item.Focus(FocusState.Keyboard);
                    return;
                case 1 when _current?.Document is not null:
                    _keyboard.FocusLamp();
                    return;
                case 2 when _details.Children.Count > 0:
                    if (_showDetails.Visibility == Visibility.Visible)
                        _detailSplit.IsPaneOpen = true;
                    (FocusManager.FindFirstFocusableElement(_details) as Control)?.Focus(FocusState.Keyboard);
                    return;
            }
        }
    }

    private void SetPicker()
    {
        _settingPicker = true;
        _picker.Color = Editor.Stage.ToColor(SelectedColour() ?? _keyboard.PaintColour);
        _settingPicker = false;
    }

    // ---- The real keyboard ----

    private void Light(ProfileDocument? document)
    {
        try
        {
            _preview.Show(document?.WithoutHidden().ToLightingProfile(_current!.File));
        }
        catch (ProfileException)
        {
            // Not something the keyboard can show; it keeps what it had.
        }
    }

    /// <summary>Says whether the real keyboard is showing the profile and, when it is not, what to do.</summary>
    private void ShowKeyboardState()
    {
        ShowKeyboardState(null);
        if (_preview.State == KeyboardState.NotFound)
            _ = CheckDriver();
    }

    /// <summary>Asks Windows why the keyboard is missing, and says so in the status panel.</summary>
    private async Task CheckDriver()
    {
        var status = await DriverCheck.CheckAsync();
        if (status is { } found && _preview.State == KeyboardState.NotFound)
            ShowKeyboardState(DriverNotice.For(found));
    }

    private void ShowKeyboardState(DriverNotice? notice)
    {
        const string Good = "SystemFillColorSuccessBrush", Quiet = "SystemFillColorNeutralBrush", Caution = "SystemFillColorCautionBrush", Bad = "SystemFillColorCriticalBrush";
        var (dot, text, about) = _preview.State switch
        {
            KeyboardState.Live => (Good, "Live on keyboard", "Your edits show on the keyboard as you make them."),
            KeyboardState.Off => (Quiet, "Preview off", "The keyboard shows the profile in use, not your edits."),
            KeyboardState.Paused => (Caution, "Paused", "Another window is in front, so the keyboard shows what it usually would, such as the profile for the game in front. Your edits show again when you return."),
            KeyboardState.NotFound => (Bad, "Keyboard not found", notice?.Explanation ?? "Check that the LegionDynamicLighting driver is installed."),
            KeyboardState.NotGiven => (Caution, "Not given the keyboard", "Windows has not let this app light the keyboard. In Dynamic Lighting settings, turn on Dynamic Lighting and let apps in the foreground control it."),
            KeyboardState.WindowsTooOld => (Bad, "Keyboard not available", "Lighting the keyboard needs Windows 11 build 23466 or later."),
            _ => (Quiet, "Connecting", "Looking for the keyboard."),
        };
        if (_preview.State is KeyboardState.NotFound or KeyboardState.NotGiven or KeyboardState.WindowsTooOld)
            about += " You can still edit and save profiles.";
        if (_shownState is { } before && before != _preview.State)
            Motion.Pulse((UIElement)_root.FindName("LiveDot"));
        _shownState = _preview.State;
        var button = (Button)_root.FindName("Live");
        Themed.Set((Ellipse)_root.FindName("LiveDot"), Shape.FillProperty, dot);
        Themed.Set((Ellipse)_root.FindName("LiveDot2"), Shape.FillProperty, dot);
        ((TextBlock)_root.FindName("LiveText")).Text = text;
        ((TextBlock)_root.FindName("LiveTitle")).Text = text;
        ((TextBlock)_root.FindName("LiveAbout")).Text = about;
        var found = _preview.State is KeyboardState.Live or KeyboardState.Paused or KeyboardState.NotGiven or KeyboardState.Off && _preview.LampCount > 0;
        ((FrameworkElement)_root.FindName("LiveFacts")).Visibility = found ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)_root.FindName("LiveKeyboard")).Text = "LegionDynamicLighting";
        ((TextBlock)_root.FindName("LiveLamps")).Text = _preview.LampCount.ToString(System.Globalization.CultureInfo.CurrentCulture);
        var lamps = _preview.LampCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        ((FrameworkElement)_root.FindName("LiveLamps")).Visibility = lamps;
        ((FrameworkElement)_root.FindName("LiveLampsLabel")).Visibility = lamps;
        ((TextBlock)_root.FindName("LiveControl")).Text = _preview.State switch
        {
            KeyboardState.Live => "This app",
            KeyboardState.Off => "Windows, while the preview is off",
            _ => "Windows, or the app in front",
        };
        var fix = (Button)_root.FindName("LiveFix");
        _fixTarget = _preview.State == KeyboardState.NotFound ? (notice?.HelpTarget ?? DriverNotice.GuideUrl + "#-installation") : null;
        fix.Visibility = _fixTarget is null ? Visibility.Collapsed : Visibility.Visible;
        ((FrameworkElement)_root.FindName("LiveSettings")).Visibility = _preview.State is KeyboardState.WindowsTooOld || _fixTarget?.StartsWith("ms-settings:", StringComparison.Ordinal) == true ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(button, $"{text}. Keyboard options");
        ToolTipService.SetToolTip(button, about);
        FrameworkElementAutomationPeer.FromElement(button)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private string? _fixTarget;
    private KeyboardState? _shownState;

    /// <summary>Change: brings the games in the side panel into view, with the focus on Add game, and opens it if asked.</summary>
    private void GoToGames(bool open = false)
    {
        Finish();
        if (_showDetails.Visibility == Visibility.Visible)
            _detailSplit.IsPaneOpen = true;
        _details.UpdateLayout();
        if (Focusable().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "AddGame") is { } add)
        {
            add.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, VerticalAlignmentRatio = 0.3 });
            add.Focus(FocusState.Keyboard);
            if (open && add is DropDownButton { Flyout: { } list })
                list.ShowAt(add);
        }
    }

    /// <summary>The line under the profile's name: when it shows, and a way to change that.</summary>
    private void ShowWhen()
    {
        var line = (FrameworkElement)_root.FindName("WhenLine");
        if (_current?.Document is not { } doc)
        {
            line.Visibility = Visibility.Collapsed;
            return;
        }
        line.Visibility = Visibility.Visible;
        var when = (TextBlock)_root.FindName("When");
        when.Text = doc.IsIdleLayout ? "Shows when no game with a profile is in focus" : $"Shows while {Any(doc.Games)} is in focus";
        ToolTipService.SetToolTip(when, when.Text);
        var change = (HyperlinkButton)_root.FindName("ChangeGames");
        change.Content = doc.IsIdleLayout ? "Add a game" : "Change";
        AutomationProperties.SetName(change, doc.IsIdleLayout ? "Add a game to this profile" : "Change the games");
    }

    // ---- Saving ----

    private Task<ContentDialogResult> Ask(string title, string text, string primary, string? secondary = null, bool loses = false) =>
        Ask(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, primary, secondary, loses);

    private async Task<ContentDialogResult> Ask(string title, UIElement content, string primary, string? secondary = null, bool loses = false, string? close = null, Action<ContentDialog>? prepare = null)
    {
        if (_asking)
            return ContentDialogResult.None;
        _asking = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                RequestedTheme = _root.ActualTheme,
                Title = title,
                Content = content,
                PrimaryButtonText = primary,
                SecondaryButtonText = secondary ?? "",
                CloseButtonText = close ?? (primary == "OK" ? "" : "Cancel"),
                DefaultButton = loses ? ContentDialogButton.Close : ContentDialogButton.Primary,
            };
            prepare?.Invoke(dialog);
            return await dialog.ShowAsync();
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>Writes a profile to its file. False if it was not written.</summary>
    private async Task<bool> Save(Entry? entry)
    {
        if (entry is not { IsChanged: true, History: { } history })
            return false;
        // A new profile with no games would be a second idle layout, and only one is used, so its game is asked for first.
        if (entry.Path is null && entry == _current && history.Document.IsIdleLayout && OtherIdle() is { } idle)
        {
            var answer = await Ask("Which game is it for?",
                $"{entry.Name} has no games, so it would be a second idle layout beside {idle}, and only one of them is used. Add the game it is for, then save.",
                "Add a game", "Save without one");
            if (answer == ContentDialogResult.Primary)
                GoToGames(open: true);
            if (answer != ContentDialogResult.Secondary)
                return false;
        }
        var path = entry.Path ?? ProfileDocument.NewFileName(_options.ProfilesFolder, entry.Name);
        var file = Path.GetFileName(path);
        // Written beside the file and then moved over it, so a failure part way leaves the old one whole.
        var temporary = path + ".tmp";
        try
        {
            var reasons = new List<string>();
            if (entry.Path is not null && File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (File.GetLastWriteTimeUtc(path) != entry.Written)
                    reasons.Add("It was changed outside the editor after it was opened. Saving replaces those changes.");
                if (text.Contains("//", StringComparison.Ordinal) || text.Contains("/*", StringComparison.Ordinal))
                    reasons.Add("It has comments, which saving removes.");
            }
            if (reasons.Count > 0 && await Ask($"Replace {file}?", string.Join("\n\n", reasons), "Replace") != ContentDialogResult.Primary)
                return false;

            Directory.CreateDirectory(_options.ProfilesFolder);
            File.WriteAllText(temporary, history.Document.ToJson(KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>()));
            File.Move(temporary, path, overwrite: entry.Path is not null);
            entry.Path = path;
            entry.Written = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException)
            {
                // Left behind; the next save replaces it.
            }
            await Ask($"Could not save {file}", $"{e.Message}\n\nYour changes are still here. Check that the file is not open elsewhere or read-only, then save again.", "OK");
            return false;
        }
        history.MarkSaved();
        entry.WasIdle |= history.Document.IsIdleLayout;
        if (entry == _current)
            ShowProfile();
        else
            ShowItem(entry);
        Announce($"Saved {file}");
        return true;
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closing)
            return;
        Finish();
        args.Cancel = _savingToKeyboard; // a moment, and stopping halfway would hide how it went
        if (args.Cancel || !Entries.Any(e => e.IsEdited))
            return;
        args.Cancel = true;
        await RequestClose();
    }

    /// <summary>Brings the window to the front and closes it, asking first about unsaved changes. False if it stays open.</summary>
    public async Task<bool> RequestClose()
    {
        ToFront();
        Finish();
        if (_asking || _savingToKeyboard) // the question on screen is answered first
            return false;
        var changed = Entries.Where(e => e.IsEdited).ToList();
        if (changed.Count > 0 && !await MayClose(changed))
            return false;
        _closing = true;
        Close();
        return true;
    }

    public void ToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    /// <summary>Starts something chosen from the tray menu, unless a question is already on screen.</summary>
    public void Do(EditorTask task)
    {
        if (_asking || _savingToKeyboard)
            return;
        Finish();
        switch (task)
        {
            case EditorTask.Import: Import(); break;
            case EditorTask.SaveToKeyboard: SaveToKeyboard(); break;
            case EditorTask.RestoreKeyboard: RestoreKeyboard(); break;
        }
    }

    private async Task<bool> MayClose(List<Entry> changed)
    {
        var answer = await Ask(changed.Count == 1 ? $"Save changes to {changed[0].Name}?" : $"Save changes to {changed.Count} profiles?",
            changed.Count == 1 ? "Closing without saving loses them." : $"{string.Join("\n", changed.Select(e => e.Name))}\n\nClosing without saving loses the changes.",
            changed.Count == 1 ? "Save" : "Save all", "Don't save");
        if (answer == ContentDialogResult.None)
            return false;
        if (answer == ContentDialogResult.Primary)
        {
            foreach (var entry in changed)
            {
                if (!await Save(entry))
                    return false;
            }
        }
        return true;
    }

    // ---- Status ----

    /// <summary>Shows a message until the next thing happens, and has screen readers read it.</summary>
    private void Announce(string message)
    {
        _status.Text = message;
        FrameworkElementAutomationPeer.CreatePeerForElement(_status)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, message, "Status");
    }

    private void ShowStatus()
    {
        ShowSelectionBar();
        var selected = _keyboard.Selection.ToList();
        _reset.Content = selected.Count == 0 ? "Reset all colours" : "Reset selected";
        if (_current is null)
        {
            _status.Text = "Choose New profile to make or import your first layout.";
            return;
        }
        if (_current.Document is not { } doc)
        {
            _status.Text = "";
            return;
        }
        // Wave and the like replace the colours beneath, so colouring would seem to do nothing.
        var covered = doc.Effects.Any(e => EffectKinds.TryParse(e.Type, out var kind) && !EffectKinds.IsOverlay(kind));
        _status.Text = _keyboard.Hot is { } hot ? hot.SpokenName
            : _keyboard.Focused is { } at ? $"{at.SpokenName}. Space {(at.IsSelected ? "deselects" : "selects")} it, Enter opens its layer, Delete takes it back to the base colour, the Menu key adds it to a layer."
            : _page == Page.Group && _pageIndex < doc.Groups.Count ? $"Ctrl+click a key to add it to {doc.Groups[_pageIndex].Name} or take it out. Right-click a key for its layers."
            : _page == Page.Effect && _pageIndex < doc.Effects.Count ? $"Ctrl+click a key or zone to add it to {KindName(doc.Effects[_pageIndex])} or take it out. Right-click one for its layers."
            : _page == Page.Base ? "Ctrl+click a key to take it out of its layer, so it shows the base colour."
            : selected.Count > 0 ? $"{CountLamps(selected)} selected. Choose a colour for {(selected.Count == 1 ? "it" : "them")} or add an effect. Esc clears."
            : covered ? "This profile's effects cover some or all of its colours."
            : "";
    }

    // ---- Words ----

    private static string Stage(Rgb c) => c.IsOff ? "Off" : $"{Editor.Stage.NameOf(c)} ({c})";
    private static string CountLamps(List<LampView> lamps) =>
        lamps.All(l => l.Key is not null) ? Count(lamps.Count, "key", "keys")
        : lamps.All(l => l.Zone is not null) ? Count(lamps.Count, "zone", "zones")
        : Count(lamps.Count, "key or zone", "keys or zones");
    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
    private static string Any(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}";

    // ---- Measurements ----

    private void Ready()
    {
        if (_options.Import is { } export)
            ImportFile(export);
        if (_options.Keys is { } names)
        {
            var lamps = names.Split(',').Select(_keyboard.Find).OfType<LampView>().ToList();
            _keyboard.Select(lamps);
            lamps.FirstOrDefault()?.Focus(FocusState.Keyboard);
        }
        if (_options.Report is null)
            return;
        _options.Write($"Window ready {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the process started");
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
