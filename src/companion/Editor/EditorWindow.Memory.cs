using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LegionLightingProfiles.Editor;

/// <summary>The Keyboard memory page: the keyboard's own six profiles, what this app put in them, and saving or restoring one.</summary>
internal sealed partial class EditorWindow
{
    private const string MemoryMarkup = """
        <ScrollViewer VerticalScrollBarVisibility="Auto">
          <Grid Padding="24,18,24,24">
          <Grid.ColumnDefinitions><ColumnDefinition Width="*" MaxWidth="1100"/></Grid.ColumnDefinitions>
          <StackPanel Spacing="16">
            <Grid ColumnSpacing="8" RowSpacing="12">
              <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
              <Button x:Name="Back" Style="{ThemeResource SubtleButtonStyle}" Padding="8" Margin="-8,0,0,0" ToolTipService.ToolTip="Back to the profile (Esc)" AutomationProperties.Name="Back to the profile" AutomationProperties.AutomationId="MemoryBack"><FontIcon Glyph="&#xE72B;" FontSize="16"/></Button>
              <TextBlock Grid.Column="1" Text="Keyboard memory" Style="{ThemeResource SubtitleTextBlockStyle}" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level1"/>
              <StackPanel x:Name="MemoryActions" Grid.Column="2" Orientation="Horizontal" Spacing="8">
                <Button x:Name="Restore" AutomationProperties.AutomationId="RestoreKeyboard">
                  <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE777;" FontSize="14"/><TextBlock Text="Restore from a backup…"/></StackPanel>
                </Button>
                <Button x:Name="Save" Style="{ThemeResource AccentButtonStyle}" AutomationProperties.AutomationId="SaveToKeyboardPage">
                  <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE74E;" FontSize="14"/><TextBlock Text="Save a profile to the keyboard…"/></StackPanel>
                </Button>
              </StackPanel>
            </Grid>
            <TextBlock TextWrapping="Wrap" MaxWidth="820" HorizontalAlignment="Left" Foreground="{ThemeResource TextFillColorSecondaryBrush}"
                       Text="The keyboard keeps six profiles of its own, separate from the profiles in this app. It shows the one in use whenever this app isn't lighting it, for example while Windows starts. Only fixed colours can be stored, so effects are left out."/>
            <InfoBar x:Name="Unreachable" Severity="Warning" IsClosable="False" Title="The keyboard cannot be reached" Message="Which profile is in use is not known. Close Lenovo Vantage and Lenovo Legion Toolkit, which may be using it."/>
            <Grid x:Name="Slots" ColumnSpacing="12" RowSpacing="12">
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
              <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
            </Grid>
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="8" Padding="14,12">
              <Grid ColumnSpacing="12">
                <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                <FontIcon Glyph="&#xE946;" FontSize="16" VerticalAlignment="Top" Margin="0,2,0,0" Foreground="{ThemeResource AccentTextFillColorPrimaryBrush}"/>
                <TextBlock Grid.Column="1" TextWrapping="Wrap" Text="Before anything is replaced, the app keeps a copy of what the keyboard held, so you can put it back with Restore from a backup. Lenovo Vantage and Lenovo Legion Toolkit may also write here, which this page can't see."/>
              </Grid>
            </Border>
          </StackPanel>
          </Grid>
        </ScrollViewer>
        """;

    private ScrollViewer? _memoryPage;

    private void OpenMemory()
    {
        Finish();
        CloseSettings();
        _memoryPage ??= MakeMemoryPage();
        _memoryPage.Visibility = Visibility.Visible;
        Motion.Rise(_memoryPage);
        _detailSplit.Visibility = Visibility.Collapsed;
        _ = ShowMemory();
        _memoryPage.UpdateLayout();
        ((Button)_memoryPage.FindName("Save")).Focus(FocusState.Programmatic);
    }

    private void CloseMemory(bool focus = false)
    {
        if (_memoryPage?.Visibility != Visibility.Visible)
            return;
        _detailSplit.Visibility = Visibility.Visible;
        if (focus)
            ((Button)_root.FindName("Memory")).Focus(FocusState.Programmatic);
        _memoryPage.Visibility = Visibility.Collapsed;
        ((Grid)_memoryPage.FindName("Slots")).Children.Clear(); // the pictures are drawn again next time
    }

    private ScrollViewer MakeMemoryPage()
    {
        var page = Load<ScrollViewer>(MemoryMarkup);
        ((Button)page.FindName("Back")).Click += (_, _) => CloseMemory(focus: true);
        ((Button)page.FindName("Save")).Click += (_, _) => SaveToKeyboard(null, null);
        ((Button)page.FindName("Restore")).Click += (_, _) => RestoreKeyboard();
        page.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape)
                return;
            e.Handled = true;
            CloseMemory(focus: true);
        };
        // In a narrow window the buttons go under the title, and the profiles into two columns.
        page.SizeChanged += (_, _) => FitMemoryPage(page);
        ((Grid)_root.FindName("Content")).Children.Add(page);
        return page;
    }

    private static void FitMemoryPage(ScrollViewer page)
    {
        var narrow = page.ActualWidth < 860;
        var actions = (FrameworkElement)page.FindName("MemoryActions");
        Grid.SetRow(actions, narrow ? 1 : 0);
        Grid.SetColumn(actions, narrow ? 1 : 2);
        Grid.SetColumnSpan(actions, narrow ? 2 : 1);
        var slots = (Grid)page.FindName("Slots");
        var columns = narrow ? 2 : 3;
        while (slots.ColumnDefinitions.Count > columns)
            slots.ColumnDefinitions.RemoveAt(slots.ColumnDefinitions.Count - 1);
        while (slots.ColumnDefinitions.Count < columns)
            slots.ColumnDefinitions.Add(new ColumnDefinition());
        while (slots.RowDefinitions.Count < 6 / columns)
            slots.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        while (slots.RowDefinitions.Count > 6 / columns)
            slots.RowDefinitions.RemoveAt(slots.RowDefinitions.Count - 1);
        foreach (var card in slots.Children.OfType<FrameworkElement>())
        {
            if (card.Tag is not int slot)
                continue;
            Grid.SetColumn(card, (slot - 1) % columns);
            Grid.SetRow(card, (slot - 1) / columns);
        }
    }

    /// <summary>Draws the six slots: what this app last put in each, and which is in use.</summary>
    private async Task ShowMemory(int? written = null)
    {
        if (_memoryPage is not { } page)
            return;
        var records = _options.Memory.Records();
        var slots = (Grid)page.FindName("Slots");
        slots.Children.Clear();
        var cards = new Dictionary<int, Border>();
        for (var slot = SpectrumProtocol.FirstSlot; slot <= SpectrumProtocol.LastSlot; slot++)
        {
            var card = SlotCard(slot, records.For(slot));
            Grid.SetColumn(card, (slot - 1) % 3);
            Grid.SetRow(card, (slot - 1) / 3);
            slots.Children.Add(card);
            cards[slot] = card;
            if (slot == written && card.FindName("Picture") is FrameworkElement picture)
                picture.Loaded += (_, _) => Motion.Sweep(picture); // the new colours sweep across, as they were written
        }
        FitMemoryPage(page);
        var unreachable = (InfoBar)page.FindName("Unreachable");
        unreachable.IsOpen = false;
        if (_savingToKeyboard)
            return;
        _savingToKeyboard = true; // the keyboard answers one question at a time
        int? current;
        try
        {
            current = await _options.Memory.CurrentSlot();
        }
        finally
        {
            _savingToKeyboard = false;
        }
        if (_memoryPage.Visibility != Visibility.Visible || !ReferenceEquals(slots.Children.FirstOrDefault(), cards[SpectrumProtocol.FirstSlot]))
            return; // drawn again meanwhile
        unreachable.IsOpen = current is null;
        if (current is { } now && cards.TryGetValue(now, out var inUse))
            MarkInUse(inUse);
    }

    private Border SlotCard(int slot, KeyboardSlotRecord? record)
    {
        var card = Load<Border>("""
            <Border Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="8" Padding="14">
              <StackPanel Spacing="10">
                <StackPanel Orientation="Horizontal" Spacing="8">
                  <TextBlock x:Name="Title" Style="{ThemeResource BodyStrongTextBlockStyle}" AutomationProperties.HeadingLevel="Level2"/>
                  <Border x:Name="Badge" Visibility="Collapsed" Background="{ThemeResource AccentFillColorDefaultBrush}" CornerRadius="9" Padding="8,1" VerticalAlignment="Center">
                    <TextBlock Text="In use" FontSize="11" Foreground="{ThemeResource TextOnAccentFillColorPrimaryBrush}"/>
                  </Border>
                </StackPanel>
                <Border x:Name="Picture" Height="110" CornerRadius="6" Background="#FF101014">
                  <TextBlock x:Name="Unknown" Text="Contents not known" HorizontalAlignment="Center" VerticalAlignment="Center" Foreground="#99FFFFFF" FontSize="12"/>
                </Border>
                <TextBlock x:Name="About" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
                <HyperlinkButton x:Name="SaveHere" Content="Save a profile here…" Padding="0,2"/>
              </StackPanel>
            </Border>
            """);
        ((TextBlock)card.FindName("Title")).Text = $"Keyboard profile {slot}";
        var about = record is null ? "Not changed by this app"
            : record.Restored == true ? $"Restored from {record.Name[..1].ToLowerInvariant()}{record.Name[1..]}, on {record.Saved.ToLocalTime():d MMMM yyyy}"
            : $"Saved from {record.Name} on {record.Saved.ToLocalTime():d MMMM yyyy}";
        ((TextBlock)card.FindName("About")).Text = about;
        var picture = (Border)card.FindName("Picture");
        if (record?.ToDocument() is { } doc)
        {
            var drawing = new KeyboardView(ChosenLayout);
            drawing.Show(doc, "");
            drawing.ShowOnly();
            picture.Child = drawing;
            picture.Height = double.NaN;
        }
        else if (record is not null)
            ((TextBlock)card.FindName("Unknown")).Text = "Effects that can't be drawn";
        AutomationProperties.SetName(picture, record?.Colours is null ? "No picture" : $"Picture of {record.Name}");
        var here = (HyperlinkButton)card.FindName("SaveHere");
        AutomationProperties.SetName(here, $"Save a profile to keyboard profile {slot}");
        AutomationProperties.SetAutomationId(here, $"SaveToSlot{slot}");
        here.Click += (_, _) => SaveToKeyboard(null, slot);
        card.Tag = slot;
        return card;
    }

    private static void MarkInUse(Border card)
    {
        ((FrameworkElement)card.FindName("Badge")).Visibility = Visibility.Visible;
        card.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        card.BorderThickness = new Thickness(2);
        card.Padding = new Thickness(13);
        var title = (TextBlock)card.FindName("Title");
        AutomationProperties.SetName(title, $"{title.Text}, in use");
    }
}
