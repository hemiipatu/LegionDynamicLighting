using System.Globalization;
using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The side panel, with the profile's layers and settings, and the settings of the open
/// layer under the keyboard. They are built again only when the controls they need change;
/// otherwise they are brought up to date where they are, so typing and dragging are not interrupted.
/// </summary>
internal sealed partial class EditorWindow
{
    /// <summary>What the layer settings under the keyboard show.</summary>
    private enum Page { Selection, Group, Effect, Base }

    private Page _page;
    private int _pageIndex; // which layer or effect; an undo replaces the objects themselves
    private string? _shownDetails;
    private string? _focusNext;
    private int _focusAt; // its place among the panels' controls, for when it has gone
    private string? _pending; // the step being typed or dragged, not recorded yet
    private bool _syncing, _selecting;
    private readonly List<Action> _sync = [];

    /// <summary>Where the control builders put what they make: the side panel unless set.</summary>
    private Panel? _intoPanel;
    private Panel Into => _intoPanel ?? _details;

    /// <summary>The controls of the side panel and the layer settings, in tab order, that can take the focus.</summary>
    private List<Control> Focusable() => [.. new UIElement[] { _details, _inspector }.SelectMany(All).OfType<Control>().Where(c => c.IsEnabled && c.IsTabStop && AutomationProperties.GetAutomationId(c) is { Length: > 0 })];

    // ---- Showing ----

    private (object? Profile, Page Page, int Index) _openedPage;

    private void ShowDetails()
    {
        var doc = _current?.Document;
        if (doc is null || _page == Page.Group && _pageIndex >= doc.Groups.Count || _page == Page.Effect && _pageIndex >= doc.Effects.Count)
            _page = Page.Selection;
        var selected = _keyboard.Selection.ToList();
        var wanted = Signature(doc, selected);
        if (wanted != _shownDetails)
        {
            _shownDetails = wanted;
            var focused = FocusIn(_details) ?? FocusIn(_inspector);
            _focusAt = focused is null ? 0 : Focusable().FindIndex(c => AutomationProperties.GetAutomationId(c) == focused);
            _details.Children.Clear();
            _inspector.Children.Clear();
            _sync.Clear();
            if (_current?.Problem is { } problem)
            {
                ShowProblem(problem);
            }
            else if (doc is not null)
            {
                ShowProfileDetails(doc);
                _intoPanel = _inspector;
                try
                {
                    switch (_page)
                    {
                        case Page.Group: ShowGroup(_pageIndex); break;
                        case Page.Effect: ShowEffect(_pageIndex, selected); break;
                        case Page.Base: ShowBase(); break;
                    }
                }
                finally
                {
                    _intoPanel = null;
                }
            }
            _inspectorBox.Visibility = _inspector.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            // A layer's settings come in as the selection bar does, but only when another layer is
            // opened: not each time a setting is changed and they are built again.
            var opened = _inspector.Children.Count > 0 ? (_current, _page, _pageIndex) : default;
            if (_inspector.Children.Count > 0 && !Equals(opened, _openedPage))
                Motion.Enter(_inspector.Children);
            _openedPage = opened;
            Sync();
            if (_focusNext is not null || focused is not null)
                Refocus(_focusNext ?? focused!, _focusNext is not null);
        }
        else if (_focusNext is not null)
            Refocus(_focusNext, opened: true); // already shown, such as a layer opened again to rename it
        _focusNext = null;
        Sync();
    }

    /// <summary>
    /// Puts the focus back after the panels were built again: on the same control, or the
    /// nearest before it if that has gone.
    /// </summary>
    private void Refocus(string id, bool opened)
    {
        _details.UpdateLayout();
        var controls = Focusable();
        var target = controls.FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id)
            ?? (_focusAt > 0 && !opened ? controls.ElementAtOrDefault(Math.Min(_focusAt, controls.Count) - 1) : null)
            ?? controls.FirstOrDefault();
        if (target is null)
            return;
        target.Focus(FocusState.Programmatic);
        if (target is TextBox box && opened)
            box.SelectAll();
    }

    private void Sync()
    {
        if (_current?.Document is null)
            return;
        _syncing = true;
        foreach (var update in _sync.ToArray())
            update();
        _syncing = false;
    }

    /// <summary>What decides which controls the panels have. Values that controls show are left out.</summary>
    private string Signature(ProfileDocument? doc, List<LampView> selected)
    {
        if (doc is null)
            return $"none {_current?.Path}";
        var page = _page switch
        {
            Page.Group => $"group {_pageIndex}",
            Page.Effect => EffectSignature(doc, doc.Effects[_pageIndex], selected),
            Page.Base => "base",
            _ => "",
        };
        var zones = LightingZones.All.Any(z => doc.ColourOf(z) != doc.Base);
        var locks = string.Concat(doc.Groups.Select(g => g.Locked ? 'L' : '-')) + string.Concat(doc.Effects.Select(e => e.Locked == true ? 'L' : '-'));
        return $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_current!)} {string.Join("|", doc.Games)} {doc.Groups.Count} {doc.Effects.Count} {zones} {OtherIdle()} {HasIdle} {_current?.Notes?.Count} {locks} {page}";
    }

    private string EffectSignature(ProfileDocument doc, ProfileEffect effect, List<LampView> selected)
    {
        var (keys, zones) = Targets(selected);
        return $"effect {_pageIndex} of {doc.Effects.Count} {effect.Type} {effect.Colours?.Count ?? 0} {LightingEffect.AngleOf(effect.Direction)} {string.Join("|", doc.Coverages(effect, keys, zones).Select(c => $"{c.Label} {string.Join(",", c.Keys)}"))}";
    }

    private static (List<string> Keys, List<LightingZone> Zones) Targets(List<LampView> selected) =>
        (selected.Select(l => l.Key).OfType<string>().Distinct().ToList(), selected.Where(l => l.Zone is not null).Select(l => l.Zone!.Zone).Distinct().ToList());

    private void OpenPage(Page page, int index, string? focus)
    {
        Finish();
        _page = page;
        _pageIndex = index;
        _focusNext = focus;
        if (page == Page.Group && _current?.Document is { } doc)
        {
            _selecting = true; // its keys are shown on the keyboard, without closing the layer
            _keyboard.Select(_keyboard.Find(doc.Groups[index].Keys).ToArray());
            _selecting = false;
        }
        ShowDetails();
        ShowStatus();
    }

    private void OnSelectionChanged()
    {
        if (_selecting)
            return;
        // An effect stays open, as selecting keys is how to choose what it covers.
        var was = _page;
        if (_page is Page.Group or Page.Base)
            _page = Page.Selection;
        ShowStatus();
        if (_page != was)
        {
            ShowDetails();
            return;
        }
        // The panels can be rebuilt for each key a drag passes over (an open effect lists the selected
        // keys it could cover), which made dragging lag. During a drag they wait until it ends; otherwise
        // they catch up once the selection stops changing, as when holding Shift and an arrow key.
        if (_keyboard.InGesture)
        {
            _detailsLater?.Stop();
            _detailsStale = true;
            return;
        }
        if (_detailsLater is null)
        {
            _detailsLater = DispatcherQueue.CreateTimer();
            _detailsLater.IsRepeating = false;
            _detailsLater.Interval = TimeSpan.FromMilliseconds(120);
            _detailsLater.Tick += (_, _) =>
            {
                _detailsStale = false;
                ShowDetails();
            };
        }
        _detailsLater.Stop();
        _detailsLater.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _detailsLater;
    private bool _detailsStale;

    /// <summary>After a drag: the panels it put off.</summary>
    private void AfterGesture()
    {
        if (!_detailsStale)
            return;
        _detailsStale = false;
        ShowDetails();
    }

    // ---- Changing ----

    /// <summary>
    /// Changes the profile from the panel. While something is being typed or dragged, done
    /// is false and the change is shown but not yet a step to undo.
    /// </summary>
    private void Change(string step, Action<ProfileDocument> change, bool done = true)
    {
        if (_syncing || _current?.Document is not { } doc)
            return;
        if (_pending is not null && _pending != step)
            Finish();
        change(doc);
        _keyboard.Refresh(doc);
        if (!done)
        {
            _pending = step;
            ShowProfile();
            return;
        }
        _pending = null;
        _current.History!.Commit(step);
        ShowProfile();
    }

    // ---- Pages ----

    private void ShowProblem(string problem)
    {
        Heading("This profile cannot be read");
        Text(problem);
        Text($"Correct {_current!.File} in a text editor, then open the editor again.");
        ActionButton("Delete profile", "DeleteProfile", () => Delete(_current));
    }

    private void ShowProfileDetails(ProfileDocument doc)
    {
        if (_current!.Notes is { } notes)
            ShowNotes(_current, notes);

        ShowLayers(doc);

        // Brightness: from Windows, or this profile's own, as two buttons side by side.
        var brightness = Load<StackPanel>("""
            <StackPanel Spacing="6" Margin="0,8,0,0">
              <TextBlock Text="Brightness"/>
              <Grid ColumnSpacing="4">
                <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
                <ToggleButton x:Name="Windows" Content="Windows" HorizontalAlignment="Stretch" ToolTipService.ToolTip="Use the brightness set in Windows' Dynamic Lighting settings"/>
                <ToggleButton x:Name="Own" Grid.Column="1" Content="This profile" HorizontalAlignment="Stretch" ToolTipService.ToolTip="Set a brightness for this profile"/>
              </Grid>
            </StackPanel>
            """);
        var windows = Named((ToggleButton)brightness.FindName("Windows"), "WindowsBrightness", "Brightness: as set in Windows");
        var own = Named((ToggleButton)brightness.FindName("Own"), "OwnBrightness", "Brightness: set by this profile");
        void Use(bool mine)
        {
            if (!_syncing && mine != Doc.Brightness is not null)
                Change(mine ? "Set the brightness" : "Use the brightness set in Windows", d => d.Brightness = mine ? 1 : null);
            else
                Sync(); // a click on the one already chosen keeps it chosen
        }
        windows.Click += (_, _) => Use(false);
        own.Click += (_, _) => Use(true);
        Into.Children.Add(brightness);
        var level = SliderField("Level", "Brightness", "Change the brightness", Percentages, () => Doc.Brightness ?? 1, (d, v) => d.Brightness = v, v => $"{v * 100:0}%");
        _sync.Add(() =>
        {
            var mine = Doc.Brightness is not null;
            own.IsChecked = mine;
            windows.IsChecked = !mine;
            level.Visibility = mine ? Visibility.Visible : Visibility.Collapsed;
        });

        Heading("Profile");
        TextField("Name", "ProfileNameBox", "Rename the profile", d => d.Name, (d, v) => d.Name = v);

        Heading("Games");
        if (doc.IsIdleLayout)
            Text("With no games, this is the idle layout. Add a game to show it for that game instead.");
        if (OtherIdle() is { } other)
            Text($"{other} is also an idle layout. Only the first one by file name is used.");
        // Said here, by the game just added: the section below is easily missed, and the keyboard still shows this profile.
        var lostIdle = _current!.WasIdle && !HasIdle;
        if (lostIdle)
            LostIdleNote();
        for (var i = 0; i < doc.Games.Count; i++)
        {
            var game = doc.Games[i];
            var row = Load<Grid>("""
                <Grid ColumnSpacing="8" Margin="0,-4">
                  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                  <TextBlock x:Name="Name" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
                  <Button x:Name="Remove" Grid.Column="1" Style="{ThemeResource SubtleButtonStyle}" Padding="8"><FontIcon Glyph="&#xE711;" FontSize="12"/></Button>
                </Grid>
                """);
            ((TextBlock)row.FindName("Name")).Text = game;
            ToolTipService.SetToolTip(row, game);
            var remove = Named((Button)row.FindName("Remove"), $"RemoveGame{i}", $"Remove {game}");
            ToolTipService.SetToolTip(remove, $"Remove {game}");
            remove.Click += (_, _) => Change($"Remove {game}", d => d.Games.Remove(game));
            Into.Children.Add(row);
        }
        Into.Children.Add(GameButton());
        if (!doc.IsIdleLayout)
        {
            var priority = Named(new NumberBox
            {
                Header = "Priority", Minimum = -100, Maximum = 100, SmallChange = 1, LargeChange = 10,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
            }, "Priority");
            priority.ValueChanged += (_, e) =>
            {
                if (_syncing)
                    return;
                if (double.IsNaN(e.NewValue))
                    Sync();
                else
                    Change("Change the priority", d => d.Priority = (int)Math.Round(e.NewValue));
            };
            _sync.Add(() => priority.Value = Doc.Priority);
            Into.Children.Add(priority);
            Text("When several profiles list the same game, the highest priority shows.", tight: true);
            if (!HasIdle && !lostIdle)
            {
                Heading("When the game is not in focus");
                Text("Windows shows its own lighting, and this layout can take up to 30 seconds to appear when you start or switch back to the game. With an idle layout, it appears within a second.");
                ActionButton("Create an idle layout", "CreateIdle", NewIdle, "Start from the example idle layout");
            }
        }

        Heading("This profile");
        ActionButton("Save to keyboard\u2026", "SaveToKeyboard", SaveToKeyboard, "Store its colours and effects in the keyboard itself, for when this app is not running");
        ActionButton("Duplicate profile", "DuplicateProfile", () => Duplicate(_current!));
        ActionButton("Delete profile", "DeleteProfile", () => Delete(_current!));
    }

    /// <summary>Warns that the profile was the only idle layout and has a game now, with a way to get one back.</summary>
    private void LostIdleNote()
    {
        var create = Named(new Button { Content = "Create an idle layout", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, -4, 45, 16) }, "CreateIdle");
        create.Click += (_, _) =>
        {
            Finish();
            NewIdle();
        };
        Into.Children.Add(Named(new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = "Nothing will light the desktop",
            Message = "This was your idle layout, and now shows only in its game. Remove the game to keep it for the desktop, or create another.",
            Content = create, // not ActionButton, which cannot be as wide as the text
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        }, "LostIdle"));
    }

    /// <summary>The layers, top first: effects, then colours, then the base colour under them all.</summary>
    private void ShowLayers(ProfileDocument doc)
    {
        // Layers not seen in this document before are new, and glow; an undo or another profile is another document.
        var fresh = !ReferenceEquals(doc, _seenDoc);
        _seenDoc = doc;
        bool IsNew(object layer) => !fresh && !_seenLayers.Contains(layer);
        var heading = Load<Grid>("""
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <TextBlock Text="Layers" Style="{ThemeResource SubtitleTextBlockStyle}" VerticalAlignment="Center" AutomationProperties.HeadingLevel="Level2"/>
              <Button x:Name="Add" Grid.Column="1" Style="{ThemeResource SubtleButtonStyle}" Padding="8,5" Foreground="{ThemeResource AccentTextFillColorPrimaryBrush}" ToolTipService.ToolTip="Add a colour or an effect">
                <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE710;" FontSize="14"/><TextBlock Text="Add"/><FontIcon Glyph="&#xE70D;" FontSize="10"/></StackPanel>
              </Button>
            </Grid>
            """);
        var add = Named((Button)heading.FindName("Add"), "AddLayer", "Add layer");
        FreshFlyout(() => AddMenu(withColour: true), flyout => add.Flyout = flyout);
        Into.Children.Add(heading);
        Text("Upper layers are drawn over lower ones.", tight: true);

        var list = new StackPanel { Spacing = 2 };
        _intoPanel = list;
        try
        {
            if (doc.Effects.Count > 0)
                SubHeading("Effects");
            var effectRows = new List<Grid>();
            var groupRows = new List<Grid>();
            for (var i = doc.Effects.Count - 1; i >= 0; i--)
            {
                var n = i;
                Row($"Effect{n}", () => (KindName(Doc.Effects[n]), Doc.Covers(Doc.Effects[n]), ColoursOf(Doc.Effects[n]).ToArray()), () => OpenPage(Page.Effect, n, "EffectType"), () => _page == Page.Effect && _pageIndex == n,
                    () => (Doc.Effects[n].Locked == true, Doc.Effects[n].Hidden), () => LayerMenu(Layer.Effect, n), IsNew(doc.Effects[n]), effectRows, rows => MoveLayer(Layer.Effect, n, -rows));
            }
            SubHeading("Colours");
            for (var i = doc.Groups.Count - 1; i >= 0; i--)
            {
                var n = i;
                Row($"Group{n}", () => (Doc.Groups[n].Name, KeyList(Doc.Groups[n].Keys), new[] { Doc.Groups[n].Colour }), () => OpenPage(Page.Group, n, "GroupName"), () => _page == Page.Group && _pageIndex == n,
                    () => (Doc.Groups[n].Locked, Doc.Groups[n].Hidden), () => LayerMenu(Layer.Colour, n), IsNew(doc.Groups[n]), groupRows, rows => MoveLayer(Layer.Colour, n, -rows));
            }
            if (LightingZones.All.Any(z => doc.ColourOf(z) != doc.Base))
            {
                Row("Zones", () => ("Light bar, vents and logo", string.Join(", ", LightingZones.All.Select(Doc.ColourOf).Distinct().Select(Editor.Stage.NameOf)), LightingZones.All.Select(Doc.ColourOf).ToArray()),
                    () => { Finish(); _keyboard.Select(_keyboard.ZoneLamps.ToArray()); }, () => false);
            }
            Row("BaseLayer", () => (Editor.Stage.NameOf(Doc.Base), BaseDetail(), new[] { Doc.Base }), () => OpenPage(Page.Base, 0, "BaseColour"), () => _page == Page.Base);
        }
        finally
        {
            _intoPanel = null;
        }
        _seenLayers = new HashSet<object>(doc.Groups.Cast<object>().Concat(doc.Effects), ReferenceEqualityComparer.Instance);
        Into.Children.Add(list);
    }

    private enum Layer { Colour, Effect }

    private ProfileDocument? _seenDoc;
    private HashSet<object> _seenLayers = [with(ReferenceEqualityComparer.Instance)];

    /// <summary>Makes a layer's row glow, as after it moved, so you can see where it went.</summary>
    private void GlowRow(string id) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        if (Focusable().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id) is { } row && VisualTreeHelper.GetParent(row) is Grid holder)
            Glow(holder);
    });

    /// <summary>A soft accent glow over a row that fades away.</summary>
    private static void Glow(Grid holder)
    {
        var glow = new Border
        {
            CornerRadius = new CornerRadius(4),
            IsHitTestVisible = false,
            Opacity = 0,
        };
        Themed.Set(glow, Border.BackgroundProperty, "AccentFillColorDefaultBrush");
        Grid.SetColumnSpan(glow, 2);
        holder.Children.Insert(0, glow); // under the row, so its text stays readable
        Motion.Glow(glow);
    }

    /// <summary>The ⋯ menu of a layer, and the menu its row shows on a right-click.</summary>
    private MenuFlyout LayerMenu(Layer layer, int n)
    {
        var menu = new MenuFlyout();
        var effect = layer == Layer.Effect;
        var count = effect ? Doc.Effects.Count : Doc.Groups.Count;
        var locked = effect ? Doc.Effects[n].Locked == true : Doc.Groups[n].Locked;
        var hidden = effect ? Doc.Effects[n].Hidden : Doc.Groups[n].Hidden;
        MenuFlyoutItem Item(string text, string glyph, Action act, VirtualKey? key = null, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            if (key is { } k)
                item.KeyboardAcceleratorTextOverride = Keys(k, modifiers);
            item.Click += (_, _) =>
            {
                Finish();
                act();
            };
            menu.Items.Add(item);
            return item;
        }
        Item("Move up", "\uE74A", () => MoveLayer(layer, n, 1), VirtualKey.Up, VirtualKeyModifiers.Menu, enabled: n < count - 1);
        Item("Move down", "\uE74B", () => MoveLayer(layer, n, -1), VirtualKey.Down, VirtualKeyModifiers.Menu, enabled: n > 0);
        menu.Items.Add(new MenuFlyoutSeparator());
        if (!effect)
            Item("Rename", "\uE8AC", () => RenameLayer(n), VirtualKey.F2, enabled: !locked);
        Item(locked ? "Unlock" : "Lock", locked ? "\uE785" : "\uE72E", () => ToggleLock(layer, n), VirtualKey.L, VirtualKeyModifiers.Control);
        Item(hidden ? "Show" : "Hide while editing", hidden ? "\uE7B3" : "\uED1A", () => ToggleHidden(layer, n));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Delete", "\uE74D", () => DeleteLayerAt(layer, n), enabled: !locked);
        return menu;
    }

    private static string Keys(VirtualKey key, VirtualKeyModifiers modifiers) =>
        (modifiers.HasFlag(VirtualKeyModifiers.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(VirtualKeyModifiers.Menu) ? "Alt+" : "") + key switch
        {
            VirtualKey.Up => "Up",
            VirtualKey.Down => "Down",
            var k => k.ToString(),
        };

    /// <summary>The layer whose settings are open, for the shortcuts.</summary>
    private (Layer Layer, int N)? OpenLayer => _current?.Document is null ? null : _page switch
    {
        Page.Group => (Layer.Colour, _pageIndex),
        Page.Effect => (Layer.Effect, _pageIndex),
        _ => null,
    };

    /// <summary>Alt+Up and Alt+Down.</summary>
    private void MoveOpenLayer(int by)
    {
        if (OpenLayer is { } open)
            MoveLayer(open.Layer, open.N, by);
        else
            Announce("Open a layer first, from the list of layers.");
    }

    /// <summary>Ctrl+L.</summary>
    private void ToggleOpenLock()
    {
        if (OpenLayer is { } open)
            ToggleLock(open.Layer, open.N);
        else
            Announce("Open a layer first, from the list of layers. The base colour can't be locked.");
    }

    /// <summary>F2.</summary>
    private void RenameOpenLayer()
    {
        if (OpenLayer is { Layer: Layer.Colour } open)
            RenameLayer(open.N);
    }

    /// <summary>Opens a colour layer with its name selected to type over.</summary>
    private void RenameLayer(int n)
    {
        OpenPage(Page.Group, n, "GroupName");
        // Again once a menu has closed and given the focus back to its button, which would take it from the name.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_page == Page.Group && _pageIndex == n)
                Refocus("GroupName", opened: true);
        });
    }

    /// <summary>Moves a layer up (drawn later, over the others) or down, and keeps its settings open.</summary>
    private void MoveLayer(Layer layer, int n, int by)
    {
        var name = LayerName(layer, n);
        var count = layer == Layer.Effect ? Doc.Effects.Count : Doc.Groups.Count;
        if (n + by < 0 || n + by >= count)
        {
            Announce($"{name} is already at the {(by > 0 ? "top" : "bottom")} of the {(layer == Layer.Effect ? "effects" : "colours")}.");
            return;
        }
        _page = layer == Layer.Effect ? Page.Effect : Page.Group;
        _pageIndex = n + by;
        Change($"Move {name} {(by > 0 ? "up" : "down")}", d =>
        {
            if (layer == Layer.Effect)
                ProfileDocument.Move(d.Effects, n, by);
            else
                ProfileDocument.Move(d.Groups, n, by);
        });
        Announce($"{name} moved {(by > 0 ? "up" : "down")}.");
        GlowRow($"{(layer == Layer.Effect ? "Effect" : "Group")}{n + by}");
    }

    /// <summary>Locks or unlocks a layer. It is a step, as it is saved.</summary>
    private void ToggleLock(Layer layer, int n)
    {
        var name = LayerName(layer, n);
        var locked = layer == Layer.Effect ? Doc.Effects[n].Locked == true : Doc.Groups[n].Locked;
        Change($"{(locked ? "Unlock" : "Lock")} {name}", d =>
        {
            if (layer == Layer.Effect)
                d.Effects[n].Locked = locked ? null : true;
            else
                d.Groups[n].Locked = !locked;
        });
        Announce(locked ? $"{name} unlocked." : $"{name} locked. {(layer == Layer.Effect ? "Its settings" : "Its colour and keys")} stay as they are until you unlock it.");
    }

    /// <summary>Hides a layer, or shows it again, on the drawing and the keyboard while editing. Not a step and not saved.</summary>
    private void ToggleHidden(Layer layer, int n)
    {
        var doc = Doc;
        var name = LayerName(layer, n);
        bool hidden;
        if (layer == Layer.Effect)
            hidden = doc.Effects[n].Hidden = !doc.Effects[n].Hidden;
        else
            hidden = doc.Groups[n].Hidden = !doc.Groups[n].Hidden;
        _keyboard.Refresh(doc);
        Light(doc);
        ShowDetails();
        Announce(hidden ? $"{name} hidden while you edit. It is still saved and shown when the editor is closed." : $"{name} shown.");
    }

    private void DeleteLayerAt(Layer layer, int n)
    {
        var name = LayerName(layer, n);
        if (layer == Layer.Effect ? Doc.Effects[n].Locked == true : Doc.Groups[n].Locked)
        {
            TellLocked(name, one: true, keys: false);
            return;
        }
        _page = Page.Selection;
        _focusNext = "AddLayer";
        if (layer == Layer.Colour)
        {
            _selecting = true;
            _keyboard.Select([]);
            _selecting = false;
        }
        Change($"Delete {name}", d =>
        {
            if (layer == Layer.Effect)
                d.Effects.RemoveAt(n);
            else
                d.DeleteLayer(d.Groups[n]);
        });
        Announce(layer == Layer.Effect ? "Effect deleted." : "Layer deleted. Its keys show the base colour again.");
    }

    /// <summary>Ctrl+D: clears the selection, as Esc and the × beside it do.</summary>
    private void Deselect()
    {
        if (!_keyboard.Selection.Any())
            return;
        _keyboard.Select([]);
        Announce("Nothing selected.");
    }

    /// <summary>
    /// Ctrl+click (or Ctrl+Space) on a key while a layer is open changes that layer instead of the selection:
    /// a colour layer gains the key or loses it, an effect covers it or stops covering it, and with the base
    /// colour open the key leaves its layer. Anywhere else it changes the selection as usual.
    /// </summary>
    private bool CtrlClickInLayer(LampView lamp)
    {
        if (_current?.Document is not { } doc)
            return false;
        var key = lamp.Key is { } k ? ProfileDocument.Canonical(k) ?? k : null;
        switch (_page)
        {
            case Page.Group when _pageIndex < doc.Groups.Count:
                var group = doc.Groups[_pageIndex];
                if (key is null)
                    Announce("Only keys are in colour layers. The light bar, vents and logo are coloured on their own, or by effects.");
                else if (group.Locked)
                    Announce($"{group.Name} is locked. Unlock it from the \u22ef menu, or press Ctrl+L.");
                else
                    KeysToLayer(_pageIndex, [key], add: !group.Contains(key));
                return true;
            case Page.Effect when _pageIndex < doc.Effects.Count:
                if (doc.Effects[_pageIndex].Locked == true)
                    Announce($"{KindName(doc.Effects[_pageIndex])} is locked. Unlock it from the \u22ef menu, or press Ctrl+L.");
                else
                    LampsToEffect(_pageIndex, [lamp], add: !Covers(doc.Effects[_pageIndex], lamp));
                return true;
            case Page.Base:
                if (key is null || doc.GroupOf(key) is not { } layer)
                    Announce($"{lamp.Title} already shows the base colour.");
                else if (layer.Locked)
                    Announce($"{lamp.Title} is in {layer.Name}, which is locked.");
                else
                    KeysToLayer(doc.Groups.IndexOf(layer), [key], add: false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether an effect covers a key or zone. With no keys and no zones it covers everything.</summary>
    private static bool Covers(ProfileEffect effect, LampView lamp) =>
        effect.Keys is not { Count: > 0 } && effect.Zones is not { Count: > 0 }
        || lamp.Key is { } key && (effect.Keys?.Contains(ProfileDocument.Canonical(key) ?? key, StringComparer.OrdinalIgnoreCase) ?? false)
        || lamp.Zone is { } zone && (effect.Zones?.Contains(LightingZones.FieldName(zone.Zone), StringComparer.OrdinalIgnoreCase) ?? false);

    /// <summary>
    /// A right-click on a key or zone: a menu to add it to a layer, or take it out of the layers it is in.
    /// Colour layers hold keys only; effects cover keys and zones. On a key in the selection it is for all the
    /// selected ones; on another it selects that one first.
    /// </summary>
    private void ShowKeyMenu(LampView lamp, UIElement target, Windows.Foundation.Point at)
    {
        if (_current?.Document is not { } doc)
            return;
        if (!lamp.IsSelected)
            _keyboard.Select(new[] { lamp });
        var lamps = _keyboard.Selection.ToList();
        var keys = Targets(lamps).Keys.Select(k => ProfileDocument.Canonical(k) ?? k).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var menu = new MenuFlyout();
        var add = new MenuFlyoutSubItem { Text = "Add to layer", Icon = new FontIcon { Glyph = "\uE710" } };
        var remove = new List<MenuFlyoutItem>();
        // Top first, as the layers are listed: effects above colours.
        for (var i = doc.Effects.Count - 1; i >= 0; i--)
        {
            var effect = doc.Effects[i];
            var n = i;
            var covered = lamps.Count(l => Covers(effect, l));
            if (effect.Locked != true && covered < lamps.Count)
                add.Items.Add(Item(KindName(effect), new FontIcon { Glyph = "\uE945" }, () => LampsToEffect(n, lamps, add: true)));
            if (covered > 0)
                remove.Add(Item(effect.Locked == true ? $"{KindName(effect)} is locked" : covered == lamps.Count ? $"Remove from {KindName(effect)}" : $"Remove {Count(covered, "of them", "of them")} from {KindName(effect)}",
                    new FontIcon { Glyph = "\uE738" }, () => LampsToEffect(n, lamps, add: false), effect.Locked != true));
        }
        if (add.Items.Count > 0 && keys.Count > 0 && doc.Groups.Count > 0)
            add.Items.Add(new MenuFlyoutSeparator());
        for (var i = doc.Groups.Count - 1; i >= 0; i--)
        {
            var group = doc.Groups[i];
            var n = i;
            var inIt = keys.Count(group.Contains);
            if (!group.Locked && keys.Count > 0 && inIt < keys.Count)
                add.Items.Add(Item(group.Name, Swatch(group.Colour), () => KeysToLayer(n, keys, add: true)));
            if (inIt > 0)
                remove.Add(Item(group.Locked ? $"{group.Name} is locked" : inIt == keys.Count ? $"Remove from {group.Name}" : $"Remove {Count(inIt, "key", "keys")} from {group.Name}",
                    new FontIcon { Glyph = "\uE738" }, () => KeysToLayer(n, keys, add: false), !group.Locked));
        }
        if (add.Items.Count > 0)
            menu.Items.Add(add);
        foreach (var item in remove)
            menu.Items.Add(item);
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuFlyoutItem { Text = "No layers yet: choose a colour or add an effect", IsEnabled = false });
        menu.ShowAt(target, new FlyoutShowOptions { Position = at });

        static MenuFlyoutItem Item(string text, IconElement icon, Action click, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = icon, IsEnabled = enabled };
            item.Click += (_, _) => click();
            return item;
        }
    }

    /// <summary>
    /// Makes an effect cover keys and zones too, or stop covering them. One covering the whole keyboard then
    /// covers every other key and zone. An effect keeps at least one: to take its last away, delete it.
    /// </summary>
    private void LampsToEffect(int n, List<LampView> lamps, bool add)
    {
        Finish();
        var name = KindName(Doc.Effects[n]);
        var keys = Targets(lamps).Keys.Select(k => ProfileDocument.Canonical(k) ?? k).ToList();
        var zones = lamps.Where(l => l.Zone is not null).Select(l => LightingZones.FieldName(l.Zone!.Zone)).ToList();
        var allKeys = _keyboard.Lamps.Select(l => l.Key).OfType<string>().Select(k => ProfileDocument.Canonical(k) ?? k).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var allZones = _keyboard.ZoneLamps.Select(l => LightingZones.FieldName(l.Zone!.Zone)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!Doc.Clone().Effects[n].ChangeCover(keys, zones, add, allKeys, allZones))
        {
            Announce($"{name} has to cover at least one key or zone. To take it away, delete the effect.");
            return;
        }
        var what = lamps.Count == 1 ? lamps[0].Title : CountLamps(lamps);
        Change(add ? $"Add {what} to {name}" : $"Remove {what} from {name}", d => d.Effects[n].ChangeCover(keys, zones, add, allKeys, allZones));
        ShowSelectionBar();
        Announce(add ? $"{name} now covers {what} too." : $"{name} no longer covers {what}.");
    }

    private static IconElement Swatch(Rgb colour) => new FontIcon
    {
        Glyph = "\uE91F", // a filled circle
        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, colour.R, colour.G, colour.B)),
    };

    /// <summary>
    /// Adds keys to a colour layer, where they take its colour, or takes them out, where they show the base
    /// colour again. A layer they leave with no keys goes. An open layer stays open, with its keys selected.
    /// </summary>
    private void KeysToLayer(int n, List<string> keys, bool add)
    {
        Finish();
        var name = Doc.Groups[n].Name;
        var moved = add ? keys.Count(k => !Doc.Groups[n].Contains(k)) : keys.Count(Doc.Groups[n].Contains);
        void Apply(ProfileDocument d)
        {
            var target = d.Groups[n];
            if (!add)
            {
                d.TakeFromLayer(target, keys);
                return;
            }
            var emptied = d.Groups.Where(g => g != target && !g.Locked && g.Keys.Count > 0 && g.Keys.All(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase))).ToList();
            d.AddToGroup(target, keys);
            d.Groups.RemoveAll(emptied.Contains);
        }
        // Worked out first, so the open layer is still the right one while the change is shown.
        var after = Doc.Clone();
        Apply(after);
        var open = _page == Page.Group && _pageIndex < Doc.Groups.Count ? Doc.Groups[_pageIndex].Name : null;
        if (open is not null)
        {
            var still = after.Groups.FindIndex(g => g.Name == open);
            _page = still < 0 ? Page.Selection : Page.Group;
            _pageIndex = Math.Max(still, 0);
        }
        var gone = !after.Groups.Any(g => g.Name == name);
        if (gone)
        {
            _selecting = true;
            _keyboard.Select([]);
            _selecting = false;
        }
        Change(add ? $"Add {Count(moved, "key", "keys")} to {name}" : $"Remove {Count(moved, "key", "keys")} from {name}", Apply);
        if (_page == Page.Group)
        {
            _selecting = true; // the open layer's keys stay shown as selected
            _keyboard.Select(_keyboard.Find(Doc.Groups[_pageIndex].Keys).ToArray());
            _selecting = false;
        }
        ShowSelectionBar();
        Announce(add ? $"Added {Count(moved, "key", "keys")} to {name}."
            : gone ? $"Removed the last keys from {name}, so the layer has gone. They show the base colour again."
            : $"Removed {Count(moved, "key", "keys")} from {name}. They show the base colour again.");
    }

    private string LayerName(Layer layer, int n) => layer == Layer.Effect ? KindName(Doc.Effects[n]) : Doc.Groups[n].Name;

    /// <summary>What the base colour row says: what it is for, or which effect hides it.</summary>
    private string BaseDetail() =>
        Doc.Effects.LastOrDefault(e => e.Keys is not { Count: > 0 } && e.Zones is not { Count: > 0 } && EffectKinds.TryParse(e.Type, out var kind) && !EffectKinds.IsOverlay(kind)) is { } over
            ? $"Base colour, covered by {KindName(over)}"
            : "Base colour, for every other key";

    /// <summary>Keys by the names on them: "W, A, S, D".</summary>
    private string KeyList(IEnumerable<string> keys) => string.Join(", ", keys.Select(k => _keyboard.Find(new[] { k }).FirstOrDefault()?.Title ?? k));

    private void ShowGroup(int n)
    {
        var locked = Doc.Groups[n].Locked;
        InspectorHeading(() => (Doc.Groups[n].Name, $"Colour layer, {Count(Doc.Groups[n].Keys.Count, "key", "keys")}{State(Doc.Groups[n].Locked, Doc.Groups[n].Hidden)}", new[] { Doc.Groups[n].Colour }),
            () => LayerMenu(Layer.Colour, n));
        LockedNote(locked);
        Cells(3,
            () => TextField("Name", "GroupName", "Rename the layer", d => d.Groups[n].Name, (d, v) => d.RenameGroup(d.Groups[n], v)),
            () => ColourField("Colour", "GroupColour", "Change the layer's colour", () => Doc.Groups[n].Colour, (d, c) => d.Recolour(d.Groups[n], c, Editor.Stage.NameOf)),
            () =>
            {
                Label("Keys");
                var keys = Text("");
                _sync.Add(() => keys.Text = KeyList(Doc.Groups[n].Keys));
            });
        if (locked)
            Lock();
    }

    /// <summary>", locked" and ", hidden" after what a layer is.</summary>
    private static string State(bool locked, bool hidden) => (locked ? ", locked" : "") + (hidden ? ", hidden while editing" : "");

    /// <summary>Says a layer is locked, above its settings, with the way to unlock it.</summary>
    private void LockedNote(bool locked)
    {
        if (!locked)
            return;
        var bar = Named(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = "Locked", Message = "Its settings stay as they are. Unlock it from the \u22ef menu, or press Ctrl+L." }, "LockedNote");
        Into.Children.Add(bar);
    }

    /// <summary>Greys the settings just added under a locked layer's heading and note.</summary>
    private void Lock()
    {
        foreach (var cells in Into.Children.OfType<Grid>().Where(g => g.ColumnDefinitions.Count > 0 && g.FindName("Swatch") is null))
            foreach (var control in Descendants(cells).OfType<Control>())
                control.IsEnabled = false;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        if (parent is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                yield return child;
                foreach (var below in Descendants(child))
                    yield return below;
            }
        }
        else if (parent is ContentControl { Content: DependencyObject content })
        {
            yield return content;
            foreach (var below in Descendants(content))
                yield return below;
        }
        else if (parent is Border { Child: { } child })
        {
            yield return child;
            foreach (var below in Descendants(child))
                yield return below;
        }
    }

    private void ShowBase()
    {
        InspectorHeading(() => (Editor.Stage.NameOf(Doc.Base), "Base colour, for every key and zone not in a layer", new[] { Doc.Base }), null);
        Cells(3, () => ColourField("Colour", "BaseColour", "Change the base colour", () => Doc.Base, (d, c) => d.SetBase(c)));
    }

    private void ShowEffect(int n, List<LampView> selected)
    {
        var effect = Doc.Effects[n];
        _ = EffectKinds.TryParse(effect.Type, out var kind); // an unknown type shows as the first kind
        var (keys, zones) = Targets(selected);
        var total = Doc.Effects.Count;

        var locked = effect.Locked == true;
        InspectorHeading(() => (KindName(Doc.Effects[n]), $"Effect layer{State(Doc.Effects[n].Locked == true, Doc.Effects[n].Hidden)}", ColoursOf(Doc.Effects[n]).ToArray()), () => LayerMenu(Layer.Effect, n));
        LockedNote(locked);

        void Type()
        {
            var kinds = EffectKinds.ToAdd.Contains(kind) ? EffectKinds.ToAdd : [kind, .. EffectKinds.ToAdd];
            var type = Named(new ComboBox { Header = "Type", HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectType");
            foreach (var k in kinds)
                type.Items.Add(EffectKinds.DisplayName(k));
            type.SelectedIndex = Array.IndexOf(kinds, kind);
            ToolTipService.SetToolTip(type, About(kind));
            type.SelectionChanged += (_, _) =>
            {
                if (type.SelectedIndex >= 0 && kinds[type.SelectedIndex] is var k && k != kind)
                    Change($"Change the effect to {EffectKinds.DisplayName(k).ToLower(CultureInfo.CurrentCulture)}", d => d.Effects[n].SetKind(k, _keyboard.PaintColour));
            };
            Into.Children.Add(type);
        }

        void Covers()
        {
            var choices = Doc.Coverages(effect, keys, zones);
            var covers = Named(new ComboBox { Header = "Covers", HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectCovers");
            foreach (var c in choices)
                covers.Items.Add(c.Label);
            ToolTipService.SetToolTip(covers, "For other keys, select them on the keyboard, then choose Selected here.");
            covers.SelectionChanged += (_, _) =>
            {
                if (!_syncing && covers.SelectedIndex >= 0 && choices[covers.SelectedIndex] is var c && !c.Matches(Doc.Effects[n]))
                    Change("Change what the effect covers", d => d.Effects[n].Cover(c));
            };
            _sync.Add(() => covers.SelectedIndex = choices.FindIndex(c => c.Matches(Doc.Effects[n])));
            Into.Children.Add(covers);
        }

        void Direction()
        {
            var angles = new List<(string Name, double Angle, string? Text, string Glyph)> { ("Left", 180, "left", "\uE72B"), ("Right", 0, null, "\uE72A"), ("Up", 270, "up", "\uE74A"), ("Down", 90, "down", "\uE74B") };
            var own = LightingEffect.AngleOf(effect.Direction);
            Label("Direction");
            if (!angles.Any(a => a.Angle == own))
            {
                // An angle of its own from the file, kept until another direction is chosen.
                var combo = Named(new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectDirection", "Direction");
                foreach (var a in angles)
                    combo.Items.Add(a.Name);
                combo.Items.Add($"{own:0.#} degrees");
                combo.SelectedIndex = angles.Count;
                combo.SelectionChanged += (_, _) =>
                {
                    if (!_syncing && combo.SelectedIndex is var i && i >= 0 && i < angles.Count)
                        Change("Change the effect's direction", d => d.Effects[n].Direction = angles[i].Text);
                };
                Into.Children.Add(combo);
                return;
            }
            var row = new Grid { ColumnSpacing = 2, Margin = new Thickness(0, 1, 0, 0) }; // level with the boxes beside it
            for (var i = 0; i < angles.Count; i++)
            {
                var a = angles[i];
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var button = Named(new ToggleButton { Content = new FontIcon { Glyph = a.Glyph, FontSize = 14 }, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 32, Padding = new Thickness(0) }, $"EffectDirection{a.Name}", $"Direction: {a.Name.ToLower(CultureInfo.CurrentCulture)}");
                ToolTipService.SetToolTip(button, a.Name);
                Grid.SetColumn(button, i);
                button.Click += (_, _) => Change("Change the effect's direction", d => d.Effects[n].Direction = a.Text);
                _sync.Add(() => button.IsChecked = LightingEffect.AngleOf(Doc.Effects[n].Direction) == a.Angle);
                row.Children.Add(button);
            }
            Into.Children.Add(row);
        }

        void Colours()
        {
            Label("Colours");
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var count = effect.Colours?.Count ?? 0;
            if (count == 0)
                row.Children.Add(new TextBlock { Text = kind == EffectKind.Rain ? "Blue" : "A rainbow", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            for (var i = 0; i < count; i++)
            {
                var at = i;
                var chip = Named(Load<Button>("""<Button Padding="0" Width="32" Height="32"/>"""), $"EffectColour{at}");
                chip.Flyout = ColourFlyout("Change the effect's colours", () => ParseColour(Doc.Effects[n].Colours![at]), (d, c) => d.Effects[n].Colours![at] = c.ToProfileText(),
                    count == 1 && EffectEditing.NeedsColour(kind) ? null : () => Change("Remove a colour from the effect", d =>
                    {
                        d.Effects[n].Colours!.RemoveAt(at);
                        if (d.Effects[n].Colours!.Count == 0)
                            d.Effects[n].Colours = null;
                    }));
                _sync.Add(() =>
                {
                    var c = ParseColour(Doc.Effects[n].Colours![at]);
                    chip.Content = Palette.Chip(c, 28);
                    AutomationProperties.SetName(chip, $"Colour {at + 1}: {Stage(c)}");
                    ToolTipService.SetToolTip(chip, $"{Stage(c)}. Click to change or remove it.");
                });
                row.Children.Add(chip);
            }
            if (count < EffectEditing.MaxColours)
            {
                var more = Named(Load<Button>("""<Button Padding="0" Width="32" Height="32"><FontIcon Glyph="&#xE710;" FontSize="12"/></Button>"""), "AddEffectColour", "Add colour");
                ToolTipService.SetToolTip(more, "Add a colour, which you can then change");
                more.Click += (_, _) =>
                {
                    _focusNext = $"EffectColour{count}";
                    Change("Add a colour to the effect", d => (d.Effects[n].Colours ??= []).Add(_keyboard.PaintColour.ToProfileText()));
                };
                row.Children.Add(more);
            }
            Into.Children.Add(row);
        }

        Action? Speed() => EffectKinds.IsAnimated(kind) ? () => SliderField("Speed", "EffectSpeed", "Change the effect's speed", EffectEditing.Speeds, () => Doc.Effects[n].Speed ?? LightingEffect.DefaultSpeed, (d, v) => d.Effects[n].SetSpeed(v), v => $"{v:0.##}\u00d7") : null;
        Action? Size() => EffectKinds.HasSize(kind) ? () => SliderField(SizeName(kind), "EffectSize", $"Change the effect's {SizeName(kind).ToLower(CultureInfo.CurrentCulture)}", EffectEditing.Sizes, () => Doc.Effects[n].Size ?? LightingEffect.DefaultSize, (d, v) => d.Effects[n].SetSize(v), v => $"{v:0.##}") : null;

        Cells(3, Type, Covers, EffectKinds.HasDirection(kind) ? Direction : null, Colours, Speed(), Size());
        if (EffectKinds.UsesKeyPresses(kind))
            Text("It lights up as you type. The app sees that a key was pressed, and never keeps what you type.");
        if (locked)
            Lock();
    }

    /// <summary>The name of a layer, what it is, and buttons for it.</summary>
    private void InspectorHeading(Func<(string Name, string Detail, Rgb[] Colours)> get, Func<MenuFlyout>? menu)
    {
        var row = Load<Grid>("""
            <Grid ColumnSpacing="12">
              <Grid.ColumnDefinitions><ColumnDefinition Width="28"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <Border Width="28" Height="28" CornerRadius="4" BorderThickness="1" BorderBrush="{ThemeResource ControlStrongStrokeColorDefaultBrush}" VerticalAlignment="Center"><Grid x:Name="Swatch"/></Border>
              <StackPanel Grid.Column="1" VerticalAlignment="Center">
                <TextBlock x:Name="Name" Style="{ThemeResource BodyStrongTextBlockStyle}" TextTrimming="CharacterEllipsis" AutomationProperties.HeadingLevel="Level2"/>
                <TextBlock x:Name="Detail" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
              </StackPanel>
              <StackPanel x:Name="Actions" Grid.Column="2" Orientation="Horizontal" Spacing="4" VerticalAlignment="Center"/>
            </Grid>
            """);
        if (menu is not null)
            ((StackPanel)row.FindName("Actions")).Children.Add(MoreButton("LayerMenu", "Layer options: move, lock, hide or delete", menu));
        _sync.Add(() =>
        {
            var (name, detail, colours) = get();
            ((TextBlock)row.FindName("Name")).Text = name;
            ((TextBlock)row.FindName("Detail")).Text = detail;
            Stripes((Grid)row.FindName("Swatch"), colours);
        });
        Into.Children.Add(row);
    }

    /// <summary>Lays out what the builders make in columns, a cell each, left to right; a null leaves its cell empty.</summary>
    private void Cells(int columns, params Action?[] fills)
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 14 };
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        var outer = _intoPanel;
        try
        {
            for (var i = 0; i < fills.Length; i++)
            {
                if (i % columns == 0)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (fills[i] is not { } fill)
                    continue;
                var cell = new StackPanel { Spacing = 4 };
                Grid.SetColumn(cell, i % columns);
                Grid.SetRow(cell, i / columns);
                grid.Children.Add(cell);
                _intoPanel = cell;
                fill();
            }
        }
        finally
        {
            _intoPanel = outer;
        }
        Into.Children.Add(grid);
    }

    /// <summary>The Add menu: a colour for the selected keys, or an effect for them or the whole keyboard.</summary>
    private Flyout AddMenu(bool withColour)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var content = Load<StackPanel>("""
            <StackPanel Width="400" Spacing="8">
              <TextBlock x:Name="For" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
              <Button x:Name="Colour" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left" Padding="12,8" AutomationProperties.AutomationId="AddColourLayer">
                <StackPanel Orientation="Horizontal" Spacing="12">
                  <Border x:Name="Chip" VerticalAlignment="Center"/>
                  <StackPanel><TextBlock Text="Colour"/><TextBlock x:Name="ColourAbout" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/></StackPanel>
                </StackPanel>
              </Button>
              <TextBlock Text="Effects" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Margin="0,4,0,0"/>
              <Grid x:Name="Tiles" ColumnSpacing="4" RowSpacing="4"/>
              <!-- What the effect under the pointer does: here rather than in a tooltip, which covered its picture. -->
              <TextBlock x:Name="TileAbout" TextWrapping="Wrap" MinHeight="40" Text="Point at an effect to see it play."/>
              <TextBlock Text="Ripple and Reactive light up as you type. The app sees that a key was pressed, and never keeps what you type." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>
            </StackPanel>
            """);
        var colour = (Button)content.FindName("Colour");
        colour.Visibility = withColour ? Visibility.Visible : Visibility.Collapsed;
        colour.Click += (_, _) =>
        {
            flyout.Hide();
            Finish();
            if (_keyboard.Selection.Any())
                ChooseColour(_keyboard.PaintColour);
            else
                OpenPage(Page.Base, 0, "BaseColour");
        };
        var tiles = (Grid)content.FindName("Tiles");
        for (var c = 0; c < 4; c++)
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < EffectKinds.ToAdd.Length; i++)
        {
            var kind = EffectKinds.ToAdd[i];
            if (i % 4 == 0)
                tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var tile = Named(Load<Button>("""<Button Style="{ThemeResource SubtleButtonStyle}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" Padding="6"/>"""), $"Add{kind}", $"Add {EffectKinds.DisplayName(kind)}");
            var stack = new StackPanel { Spacing = 6 };
            var preview = new EffectPreview(kind, ChosenLayout, 84, 34);
            stack.Children.Add(preview);
            var about = (TextBlock)content.FindName("TileAbout");
            void Point(bool on)
            {
                preview.Play(on);
                about.Text = on ? $"{EffectKinds.DisplayName(kind)}: {About(kind)}" : "Point at an effect to see it play.";
            }
            tile.PointerEntered += (_, _) => Point(true);
            tile.PointerExited += (_, _) => Point(false);
            tile.GotFocus += (_, _) => Point(true);
            tile.LostFocus += (_, _) => Point(false);
            flyout.Closed += (_, _) => preview.Play(false);
            stack.Children.Add(new TextBlock { Text = EffectKinds.DisplayName(kind), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 });
            tile.Content = stack;
            AutomationProperties.SetHelpText(tile, About(kind));
            tile.Click += (_, _) =>
            {
                flyout.Hide();
                Finish();
                AddEffect(kind, [.. _keyboard.Selection]);
            };
            Grid.SetColumn(tile, i % 4);
            Grid.SetRow(tile, i / 4);
            tiles.Children.Add(tile);
        }
        flyout.Opening += (_, _) =>
        {
            var selected = _keyboard.Selection.ToList();
            ((TextBlock)content.FindName("For")).Text = selected.Count == 0 ? "For the whole keyboard"
                : selected.Count == 1 ? $"For {selected[0].Title}" : $"For the {CountLamps(selected)} selected";
            ((TextBlock)content.FindName("ColourAbout")).Text = selected.Count == 0 ? "Change the base colour" : "One fixed colour";
            ((Border)content.FindName("Chip")).Child = Palette.Chip(selected.Count == 0 ? Doc.Base : _keyboard.PaintColour, 28);
        };
        flyout.Content = content;
        return flyout;
    }

    /// <summary>Gives a button a flyout, and a new one each time it closes, as FreshMenu does for menus.</summary>
    private static void FreshFlyout(Func<Flyout> make, Action<Flyout> give)
    {
        var flyout = Down(make());
        flyout.Closed += (_, _) => FreshFlyout(make, give);
        give(flyout);
    }

    /// <summary>Ctrl+G: makes a layer of the selected keys, in the colour most of them have.</summary>
    private void NewGroup()
    {
        var keys = Targets([.. _keyboard.Selection]).Keys;
        if (keys.Count == 0 || _current?.Document is not { } doc)
        {
            Announce("Select the keys for the layer first.");
            return;
        }
        var colour = keys.GroupBy(doc.ColourOf).OrderByDescending(g => g.Count()).First().Key;
        Change($"Make a layer of {Count(keys.Count, "key", "keys")}", d => d.CreateGroup(d.UniqueGroupName(Editor.Stage.NameOf(colour)), keys));
        OpenPage(Page.Group, doc.Groups.Count - 1, "GroupName");
    }

    private void AddEffect(EffectKind kind, List<LampView> lamps)
    {
        if (_current?.Document is not { } doc)
            return;
        var (keys, zones) = Targets(lamps);
        _page = Page.Effect;
        _pageIndex = doc.Effects.Count;
        _focusNext = "EffectType";
        var effect = new ProfileEffect
        {
            Keys = keys.Count == 0 ? null : keys,
            Zones = zones.Count == 0 ? null : [.. zones.Select(LightingZones.FieldName)],
        };
        effect.SetKind(kind, _keyboard.PaintColour);
        Change($"Add {EffectKinds.DisplayName(kind).ToLower(CultureInfo.CurrentCulture)}", d => d.Effects.Add(effect));
    }

    /// <summary>Whether any profile, saved or not, shows when no game with a profile is in focus.</summary>
    private bool HasIdle => Entries.Any(e => e.Document is { IsIdleLayout: true });

    /// <summary>Another profile with no games, if this one has none either.</summary>
    private string? OtherIdle() => _current?.Document is not { IsIdleLayout: true } ? null
        : _profiles.Items.OfType<ListViewItem>().Select(i => (Entry)i.Tag).FirstOrDefault(e => e != _current && e.Document is { IsIdleLayout: true })?.Name;

    private static string KindName(ProfileEffect e) => EffectKinds.TryParse(e.Type, out var kind) ? EffectKinds.DisplayName(kind) : e.Type ?? "Unknown";

    private static Rgb ParseColour(string text) => Rgb.TryParse(text, out var c) ? c : Rgb.Black;

    private static List<Rgb> ColoursOf(ProfileEffect e) => e.Colours is { Count: > 0 } own ? [.. own.Select(ParseColour)]
        : EffectKinds.TryParse(e.Type, out var kind) && kind == EffectKind.Rain ? [new Rgb(0, 160, 255)]
        : [.. Enumerable.Range(0, 6).Select(i => EffectEngine.Hue(i / 6.0))];

    private static readonly double[] Percentages = [.. Enumerable.Range(0, 101).Select(i => i / 100.0)];

    private static string SizeName(EffectKind kind) => kind switch
    {
        EffectKind.Wave => "Band width",
        EffectKind.Ripple => "Ring width",
        EffectKind.Starlight => "How many",
        _ => "Trail length",
    };

    private static string About(EffectKind kind) => kind switch
    {
        EffectKind.Solid => "One fixed colour.",
        EffectKind.Gradient => "A fixed blend of the colours across the keys.",
        EffectKind.Wave => "Bands of colour moving across the keys.",
        EffectKind.Breathing => "Fades in and out, through each colour in turn.",
        EffectKind.ColourCycle => "Every key moves through the colours together.",
        EffectKind.Ripple => "A ring spreads out from each key you press. The app sees that a key was pressed, and never keeps what you type.",
        EffectKind.Reactive => "A key lights when you press it, then fades. The app sees that a key was pressed, and never keeps what you type.",
        EffectKind.Starlight => "Random keys twinkle over the colours beneath.",
        _ => "Drops fall down the keyboard over the colours beneath.",
    };

    // ---- Controls ----

    private ProfileDocument Doc => _current!.Document!;

    private static T Load<T>(string xaml)
    {
        var end = xaml.IndexOfAny([' ', '>', '/'], 1);
        return (T)XamlReader.Load($"{xaml[..end]} xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"{xaml[end..]}");
    }

    private static T Named<T>(T control, string id, string? name = null) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(control, id);
        if (name is not null)
            AutomationProperties.SetName(control, name);
        return control;
    }

    private static IEnumerable<DependencyObject> All(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            yield return child;
            foreach (var below in All(child))
                yield return below;
        }
    }

    /// <summary>The id of the panel's control that has the focus, or null when it is elsewhere.</summary>
    private string? FocusIn(UIElement parent)
    {
        string? id = null;
        for (var at = _root.XamlRoot is null ? null : FocusManager.GetFocusedElement(_root.XamlRoot) as DependencyObject; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at == parent)
                return id ?? "";
            if (id is null && AutomationProperties.GetAutomationId(at) is { Length: > 0 } own)
                id = own;
        }
        return null;
    }

    private void Heading(string text)
    {
        var heading = Load<TextBlock>("""<TextBlock Style="{ThemeResource BodyStrongTextBlockStyle}" TextWrapping="Wrap" AutomationProperties.HeadingLevel="Level2"/>""");
        heading.Text = text;
        if (Into.Children.Count > 0)
            heading.Margin = new Thickness(0, 12, 0, -4);
        Into.Children.Add(heading);
    }

    private TextBlock Text(string text, bool tight = false)
    {
        var block = Load<TextBlock>("""<TextBlock Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>""");
        block.Text = text;
        if (tight)
            block.Margin = new Thickness(0, -6, 0, 0);
        Into.Children.Add(block);
        return block;
    }

    /// <summary>A field's name, above it, for fields made of several controls.</summary>
    private void Label(string text) =>
        Into.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, HeaderGap - ((Into as StackPanel)?.Spacing ?? 0)) });

    /// <summary>The space under a control's header in WinUI, which the editor's own labels match.</summary>
    private const double HeaderGap = 8;

    /// <summary>A small heading with a line after it, between parts of a list.</summary>
    private void SubHeading(string text)
    {
        var line = Load<Grid>("""
            <Grid ColumnSpacing="8" Margin="0,10,0,4">
              <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
              <TextBlock x:Name="Text" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" AutomationProperties.HeadingLevel="Level3"/>
              <Border Grid.Column="1" Height="1" VerticalAlignment="Center" Background="{ThemeResource DividerStrokeColorDefaultBrush}"/>
            </Grid>
            """);
        ((TextBlock)line.FindName("Text")).Text = text;
        Into.Children.Add(line);
    }

    private void ActionButton(string text, string id, Action action, string? tip = null)
    {
        var button = Named(new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch }, id);
        if (tip is not null)
            ToolTipService.SetToolTip(button, tip);
        button.Click += (_, _) =>
        {
            Finish();
            action();
        };
        Into.Children.Add(button);
    }

    private void TextField(string label, string id, string step, Func<ProfileDocument, string> get, Action<ProfileDocument, string> set)
    {
        var box = Named(new TextBox { Header = label, MaxLength = 100 }, id);
        var typing = false;
        string? before = null; // the name before this edit, to go back to if it is left blank
        box.TextChanged += (_, _) =>
        {
            // Also raised, later, for text set by the program; that is already the profile's.
            var text = box.Text.Trim();
            if (text.Length == 0 || text == get(Doc))
                return;
            if (_pending != step)
                before = get(Doc);
            typing = true;
            Change(step, d => set(d, text), done: false);
            typing = false;
        };
        void Done()
        {
            // Left blank: it keeps the name it had, and the edit leaves nothing to undo.
            if (box.Text.Trim().Length == 0 && _pending == step && before is not null)
            {
                var name = before;
                Change(step, d => set(d, name), done: false);
            }
            before = null;
            if (_pending == step)
                Finish();
            Sync();
        }
        box.LostFocus += (_, _) =>
        {
            if (box.IsLoaded)
                Done();
        };
        // A text box has an undo of its own, which would leave Ctrl+Z doing nothing to the profile.
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Z or VirtualKey.Y) || !KeyboardView.IsDown(VirtualKey.Control) || KeyboardView.IsDown(VirtualKey.Menu))
                return;
            e.Handled = true;
            Finish();
            if (e.Key == VirtualKey.Y || KeyboardView.IsDown(VirtualKey.Shift))
                Redo();
            else
                Undo();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter)
                return;
            e.Handled = true;
            Done();
        };
        _sync.Add(() =>
        {
            if (!typing && box.Text != get(Doc))
                box.Text = get(Doc);
        });
        Into.Children.Add(box);
    }

    private FrameworkElement SliderField(string label, string id, string step, IReadOnlyList<double> values, Func<double> get, Action<ProfileDocument, double> set, Func<double, string> show)
    {
        var field = Load<StackPanel>("""
            <StackPanel>
              <Grid><TextBlock x:Name="Label"/><TextBlock x:Name="Value" HorizontalAlignment="Right" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/></Grid>
              <Slider x:Name="Slider" StepFrequency="1" IsThumbToolTipEnabled="False"/>
            </StackPanel>
            """);
        ((TextBlock)field.FindName("Label")).Text = label;
        var value = (TextBlock)field.FindName("Value");
        var slider = Named((Slider)field.FindName("Slider"), id);
        slider.Maximum = values.Count - 1;
        slider.LargeChange = Math.Max(2, values.Count / 10);
        slider.ValueChanged += (_, e) => Change(step, d => set(d, values[(int)Math.Round(e.NewValue)]), done: false);
        void Done()
        {
            if (_pending == step)
                Finish();
        }
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Done()), true);
        // With the keyboard, the step ends on leaving the slider, so holding or tapping an arrow is one step.
        slider.LostFocus += (_, _) => Done();
        _sync.Add(() =>
        {
            // A value from the file that is between two steps is shown at the nearest, and kept until the slider is moved.
            slider.Value = values.Index().MinBy(v => Math.Abs(v.Item - get())).Index;
            value.Text = show(get());
            AutomationProperties.SetName(slider, $"{label}, {value.Text}");
        });
        Into.Children.Add(field);
        return field;
    }

    /// <summary>A colour with its name, which opens the palette and the picker. Closing them records one step.</summary>
    private void ColourField(string label, string id, string step, Func<Rgb> get, Action<ProfileDocument, Rgb> set)
    {
        var field = Load<StackPanel>("""
            <StackPanel Spacing="8">
              <TextBlock x:Name="Label"/>
              <DropDownButton x:Name="Button" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left">
                <StackPanel Orientation="Horizontal" Spacing="8">
                  <Border x:Name="Chip"/>
                  <TextBlock x:Name="Name" VerticalAlignment="Center" MaxWidth="190" TextTrimming="CharacterEllipsis"/>
                </StackPanel>
              </DropDownButton>
            </StackPanel>
            """);
        ((TextBlock)field.FindName("Label")).Text = label;
        var button = Named((DropDownButton)field.FindName("Button"), id);
        button.Flyout = ColourFlyout(step, get, set);
        _sync.Add(() =>
        {
            var name = Stage(get());
            ((TextBlock)field.FindName("Name")).Text = name;
            ((Border)field.FindName("Chip")).Child = Palette.Chip(get(), 20);
            AutomationProperties.SetName(button, $"{label}: {name}");
        });
        Into.Children.Add(field);
    }

    /// <summary>The palette and the picker for one colour, with a button to remove it when it may go. Closing them records one step.</summary>
    private Flyout ColourFlyout(string step, Func<Rgb> get, Action<ProfileDocument, Rgb> set, Action? remove = null)
    {
        var flyout = Load<Flyout>("""
            <Flyout>
              <StackPanel Width="312" Spacing="12">
                <GridView SelectionMode="Single" SingleSelectionFollowsFocus="False" IsItemClickEnabled="True" AutomationProperties.Name="Colours"/>
                <ColorPicker IsAlphaEnabled="False" IsMoreButtonVisible="False" IsColorChannelTextInputVisible="False" ColorSpectrumShape="Box"/>
              </StackPanel>
            </Flyout>
            """);
        flyout.Placement = FlyoutPlacementMode.Bottom;
        Down(flyout);
        var content = (StackPanel)flyout.Content;
        var picker = (ColorPicker)content.Children[1];
        var palette = new Palette((GridView)content.Children[0]);
        palette.Show(Colours.Append(Rgb.Black).ToList());
        var setting = false;
        void Use(Rgb colour)
        {
            if (!setting)
                Change(step, d => set(d, colour), done: false);
        }
        void Point()
        {
            setting = true;
            if (picker.Color != Editor.Stage.ToColor(get()))
                picker.Color = Editor.Stage.ToColor(get());
            palette.Mark(get());
            setting = false;
        }
        flyout.Opening += (_, _) => Point();
        flyout.Closed += (_, _) => Finish();
        picker.ColorChanged += (_, e) =>
        {
            var colour = new Rgb(e.NewColor.R, e.NewColor.G, e.NewColor.B);
            Use(colour);
            palette.Mark(colour);
        };
        palette.Chosen += c =>
        {
            Use(c);
            Point();
        };
        if (remove is not null)
        {
            var button = Named(new Button { Content = "Remove this colour", HorizontalAlignment = HorizontalAlignment.Stretch }, "RemoveColour");
            button.Click += (_, _) =>
            {
                flyout.Hide();
                Finish();
                remove();
            };
            content.Children.Add(button);
        }
        return flyout;
    }

    /// <summary>A layer in the list, which opens its settings under the keyboard. The open one is marked; a locked or hidden one says so.</summary>
    private void Row(string id, Func<(string Name, string Detail, Rgb[] Colours)> get, Action open, Func<bool> current, Func<(bool Locked, bool Hidden)>? state = null, Func<MenuFlyout>? menu = null, bool glow = false, List<Grid>? section = null, Action<int>? moveBy = null)
    {
        // Pulled left by the row's padding, so its swatch lines up with the headings, as profiles do with theirs.
        var holder = Load<Grid>("""
            <Grid Margin="-20,0,0,0">
              <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <Button x:Name="Row" Style="{ThemeResource SubtleButtonStyle}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" Padding="8,6">
                <Grid ColumnSpacing="12">
                  <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                  <Border x:Name="SwatchBox" Grid.Column="1" Width="24" Height="24" CornerRadius="4" BorderThickness="1" BorderBrush="{ThemeResource ControlStrongStrokeColorDefaultBrush}"><Grid x:Name="Swatch"/></Border>
                  <StackPanel x:Name="Words" Grid.Column="2">
                    <TextBlock x:Name="Name" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
                    <TextBlock x:Name="Detail" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
                  </StackPanel>
                  <StackPanel Grid.Column="3" Orientation="Horizontal" Spacing="6" VerticalAlignment="Center">
                    <FontIcon x:Name="Hidden" Glyph="&#xED1A;" FontSize="14" Foreground="{ThemeResource TextFillColorSecondaryBrush}" ToolTipService.ToolTip="Hidden while editing"/>
                    <FontIcon x:Name="Locked" Glyph="&#xE72E;" FontSize="14" Foreground="{ThemeResource TextFillColorSecondaryBrush}" ToolTipService.ToolTip="Locked"/>
                  </StackPanel>
                </Grid>
              </Button>
              <!-- At the very left, so the drag handle fits between it and the swatch. -->
              <Border x:Name="Mark" Width="3" Height="16" CornerRadius="2" HorizontalAlignment="Left" VerticalAlignment="Center" IsHitTestVisible="False" Background="{ThemeResource AccentFillColorDefaultBrush}"/>
            </Grid>
            """);
        var row = Named((Button)holder.FindName("Row"), id);
        row.Click += (_, _) => open();
        if (menu is not null)
        {
            var more = MoreButton($"{id}Menu", "Layer options", menu);
            Grid.SetColumn(more, 1);
            holder.Children.Add(more);
            row.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                Finish();
                var flyout = Down(menu());
                if (e.TryGetPosition(row, out var at))
                    flyout.ShowAt(row, at);
                else
                    flyout.ShowAt(row);
            };
        }
        _sync.Add(() =>
        {
            var (name, detail, colours) = get();
            var on = current();
            var (locked, hidden) = state?.Invoke() ?? (false, false);
            ((TextBlock)row.FindName("Name")).Text = name;
            ((TextBlock)row.FindName("Detail")).Text = detail;
            ((FrameworkElement)holder.FindName("Mark")).Opacity = on ? 1 : 0;
            ((FrameworkElement)row.FindName("Locked")).Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
            ((FrameworkElement)row.FindName("Hidden")).Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
            ((FrameworkElement)row.FindName("SwatchBox")).Opacity = hidden ? 0.4 : 1;
            ((FrameworkElement)row.FindName("Words")).Opacity = hidden ? 0.6 : 1;
            Stripes((Grid)row.FindName("Swatch"), colours);
            AutomationProperties.SetName(row, $"{name}, {detail}{(locked ? ", locked" : "")}{(hidden ? ", hidden while editing" : "")}{(on ? ", open" : "")}");
            ToolTipService.SetToolTip(row, $"{name}\n{detail}");
        });
        if (section is not null && moveBy is not null)
            Grip(holder, current, section, moveBy);
        Into.Children.Add(holder);
        if (glow)
            Glow(holder);
    }

    /// <summary>
    /// The ⋮⋮ handle in a layer row's left edge, shown while the pointer is over the row and on the open
    /// layer. Dragging it slides the row within its section, the others making room; letting go moves the
    /// layer as Alt+Up and Alt+Down do, as one step to undo.
    /// </summary>
    private void Grip(Grid holder, Func<bool> current, List<Grid> section, Action<int> moveBy)
    {
        // Six dots in two columns, in the strip left of the swatch: after the open layer's mark, before the swatch.
        var dots = new Grid { RowSpacing = 2, ColumnSpacing = 2, Margin = new Thickness(7, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 3; i++)
            dots.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < 2; i++)
            dots.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 6; i++)
        {
            var dot = new Ellipse { Width = 3, Height = 3 };
            Themed.Set(dot, Shape.FillProperty, "TextFillColorSecondaryBrush");
            Grid.SetRow(dot, i / 2);
            Grid.SetColumn(dot, i % 2);
            dots.Children.Add(dot);
        }
        var grip = new Border
        {
            Width = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), // so the whole strip can be grabbed
            Child = dots,
            Opacity = 0,
        };
        ToolTipService.SetToolTip(grip, "Drag to move (Alt+Up, Alt+Down)");
        AutomationProperties.SetAccessibilityView(grip, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // Alt+Up and Alt+Down do this from the keyboard
        var list = Into; // the layer list: rows move within it
        holder.Children.Add(grip);
        section.Add(holder);
        bool pointerOver = false, dragging = false;
        void Show() => grip.Opacity = section.Count > 1 && (pointerOver || dragging || current()) ? 1 : 0;
        holder.PointerEntered += (_, _) => { pointerOver = true; Show(); };
        holder.PointerExited += (_, _) => { pointerOver = false; Show(); };
        _sync.Add(Show);

        double start = 0, step = 0;
        int from = 0, rows = 0;
        grip.PointerPressed += (_, e) =>
        {
            if (section.Count < 2 || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                return;
            Finish();
            dragging = grip.CapturePointer(e.Pointer);
            if (!dragging)
                return;
            e.Handled = true;
            from = section.IndexOf(holder);
            start = e.GetCurrentPoint(list).Position.Y;
            step = holder.ActualHeight + ((list as StackPanel)?.Spacing ?? 0);
            rows = 0;
            Canvas.SetZIndex(holder, 1);
            Show();
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!dragging || step <= 0)
                return;
            var y = Math.Clamp(e.GetCurrentPoint(list).Position.Y - start, -from * step, (section.Count - 1 - from) * step);
            Motion.Move(holder).Y = y;
            rows = (int)Math.Round(y / step);
            // The rows between where it was and where it would go slide over by one, to show the gap.
            for (var i = 0; i < section.Count; i++)
            {
                if (section[i] == holder)
                    continue;
                var shift = rows > 0 && i > from && i <= from + rows ? -step
                    : rows < 0 && i < from && i >= from + rows ? step
                    : 0;
                Motion.SlideTo(section[i], shift);
            }
            e.Handled = true;
        };
        void Drop(bool keep)
        {
            if (!dragging)
                return;
            dragging = false;
            Canvas.SetZIndex(holder, 0);
            foreach (var other in section)
                Motion.Move(other).Y = 0;
            Show();
            if (keep && rows != 0)
                moveBy(rows);
        }
        grip.PointerReleased += (_, e) =>
        {
            Drop(keep: true);
            grip.ReleasePointerCaptures();
            e.Handled = true;
        };
        grip.PointerCaptureLost += (_, _) => Drop(keep: true);
        grip.PointerCanceled += (_, _) => Drop(keep: false);
    }

    /// <summary>A ⋯ button that opens a menu made when it is clicked, so it always shows the layer as it is now.</summary>
    private Button MoreButton(string id, string name, Func<MenuFlyout> menu)
    {
        var button = Named(Load<Button>("""
            <Button Style="{ThemeResource SubtleButtonStyle}" Padding="8" VerticalAlignment="Center">
              <FontIcon Glyph="&#xE712;" FontSize="16"/>
            </Button>
            """), id, name);
        ToolTipService.SetToolTip(button, "More options");
        button.Click += (_, _) =>
        {
            Finish();
            Down(menu()).ShowAt(button, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
        };
        return button;
    }

    private static void Stripes(Grid swatch, IReadOnlyList<Rgb> colours)
    {
        swatch.Children.Clear();
        swatch.ColumnDefinitions.Clear();
        for (var i = 0; i < colours.Count; i++)
        {
            swatch.ColumnDefinitions.Add(new ColumnDefinition());
            var stripe = new Border { Background = new SolidColorBrush(colours[i].IsOff ? Editor.Stage.Off : Editor.Stage.ToColor(colours[i])) };
            Grid.SetColumn(stripe, i);
            swatch.Children.Add(stripe);
        }
    }

    // ---- Adding a game ----

    /// <summary>The games to choose from are the programs with a window and the games Windows knows, with typing and browsing for the rest.</summary>
    private DropDownButton GameButton()
    {
        var button = Named(Load<DropDownButton>("""
            <DropDownButton Content="Add game" HorizontalAlignment="Stretch">
              <DropDownButton.Flyout>
                <Flyout Placement="LeftEdgeAlignedTop" ShouldConstrainToRootBounds="False">
                  <StackPanel Width="312" Spacing="12">
                    <TextBlock Text="Running now" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                    <TextBlock Text="Start the game first and it is listed here." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Margin="0,-8,0,0"/>
                    <ListView x:Name="Running" MaxHeight="200" SelectionMode="None" IsItemClickEnabled="True" Margin="-12,0" AutomationProperties.AutomationId="RunningPrograms" AutomationProperties.Name="Running now"/>
                    <StackPanel x:Name="KnownPart" Spacing="12" Visibility="Collapsed">
                      <TextBlock Text="Played on this PC" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                      <TextBlock Text="Games Windows has recognised." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Margin="0,-8,0,0"/>
                      <ListView x:Name="Known" MaxHeight="200" SelectionMode="None" IsItemClickEnabled="True" Margin="-12,0" AutomationProperties.AutomationId="KnownGames" AutomationProperties.Name="Played on this PC"/>
                    </StackPanel>
                    <Grid ColumnSpacing="8">
                      <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                      <TextBox x:Name="Typed" Header="Or type its program name" PlaceholderText="game.exe" AutomationProperties.AutomationId="GameName"/>
                      <Button x:Name="Add" Grid.Column="1" Content="Add" VerticalAlignment="Bottom" IsEnabled="False" AutomationProperties.AutomationId="AddTypedGame"/>
                    </Grid>
                    <Button x:Name="Browse" Content="Browse for the program" HorizontalAlignment="Stretch" AutomationProperties.AutomationId="BrowseGame"/>
                  </StackPanel>
                </Flyout>
              </DropDownButton.Flyout>
            </DropDownButton>
            """), "AddGame");
        var flyout = (Flyout)button.Flyout;
        var running = (ListView)button.FindName("Running");
        var known = (ListView)button.FindName("Known");
        var knownPart = (StackPanel)button.FindName("KnownPart");
        var typed = (TextBox)button.FindName("Typed");
        var add = (Button)button.FindName("Add");
        void Use(string program)
        {
            flyout.Hide();
            _focusNext = "AddGame";
            var name = System.IO.Path.GetFileName(program.Trim().Trim('"'));
            if (Doc.Clone().AddGame(program))
                Change($"Add {name}", d => d.AddGame(program));
            else
                Announce($"{name} is already in this profile.");
            _focusNext = null;
        }
        flyout.Opening += async (_, _) =>
        {
            typed.Text = "";
            running.Items.Clear();
            known.Items.Clear();
            var used = Doc.Games.ToList();
            var (now, others) = await Task.Run(() =>
            {
                var programs = RunningPrograms();
                return (programs, GamesWindowsKnows([.. used, .. programs.Select(p => p.Program)]));
            });
            // Opened again meanwhile: only the last look fills the lists.
            running.Items.Clear();
            known.Items.Clear();
            foreach (var (program, title) in now)
                running.Items.Add(ProgramRow(program, title));
            foreach (var (program, title) in others)
                known.Items.Add(ProgramRow(program, title));
            knownPart.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        foreach (var list in new[] { running, known })
        {
            // Clicking an item made here reports what is in it rather than the item.
            list.ItemClick += (_, e) =>
            {
                var item = list.Items.OfType<ListViewItem>().FirstOrDefault(i => ReferenceEquals(i, e.ClickedItem) || ReferenceEquals(i.Content, e.ClickedItem));
                if (item?.Tag is string program)
                    Use(program);
            };
        }
        typed.TextChanged += (_, _) => add.IsEnabled = new ProfileDocument().AddGame(typed.Text);
        typed.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || !add.IsEnabled)
                return;
            e.Handled = true;
            Use(typed.Text);
        };
        add.Click += (_, _) => Use(typed.Text);
        ((Button)button.FindName("Browse")).Click += async (_, _) =>
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id) { CommitButtonText = "Choose game" };
            picker.FileTypeFilter.Add(".exe");
            var entry = _current;
            if (await picker.PickSingleFileAsync() is { } file && entry == _current)
                Use(file.Path);
        };
        return button;
    }

    private static ListViewItem ProgramRow(string program, string title)
    {
        var row = Load<StackPanel>("""
            <StackPanel Padding="0,6">
              <TextBlock x:Name="Title" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
              <TextBlock x:Name="Program" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis"/>
            </StackPanel>
            """);
        ((TextBlock)row.FindName("Title")).Text = title;
        ((TextBlock)row.FindName("Program")).Text = program;
        var item = new ListViewItem { Content = row, Tag = program, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, $"{title}, {program}");
        return item;
    }

    private static readonly HashSet<string> WindowsPrograms =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost",
    ];

    private static List<(string Program, string Title)> RunningPrograms()
    {
        var found = new SortedDictionary<string, (string, string)>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || WindowsPrograms.Contains(process.ProcessName) || process.MainWindowHandle == 0 || string.IsNullOrWhiteSpace(process.MainWindowTitle))
                        continue;
                    found.TryAdd(process.ProcessName, (process.ProcessName + ".exe", process.MainWindowTitle.Trim()));
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It closed, or Windows does not let the editor look at it.
                }
            }
        }
        return [.. found.Values];
    }

    /// <summary>The games Windows has noted for this user (Game Bar and Game Mode go by the same list). It is only read.</summary>
    private static List<(string Program, string Title)> GamesWindowsKnows(List<string> listed)
    {
        var paths = new List<string?>();
        try
        {
            using var store = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (var name in store?.GetSubKeyNames() ?? [])
            {
                using var game = store!.OpenSubKey(name);
                paths.Add(game?.GetValue("MatchedExeFullPath") as string);
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The rest of the list still works.
        }
        return KnownGames.Choose(paths, listed, System.IO.File.Exists, path =>
        {
            try
            {
                return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductName;
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
    }
}
