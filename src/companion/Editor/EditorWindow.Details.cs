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
/// The side panel: settings of the profile, the selected keys, a group or an effect.
/// It is built again only when the controls it needs change; otherwise they are brought
/// up to date where they are, so typing and dragging are not interrupted.
/// </summary>
internal sealed partial class EditorWindow
{
    private enum Page { Selection, Group, Effect }

    private Page _page;
    private int _pageIndex; // which group or effect; an undo replaces the objects themselves
    private string? _shownDetails;
    private string? _focusNext;
    private int _focusAt; // its place among the panel's controls, for when it has gone
    private string? _pending; // the step being typed or dragged, not recorded yet
    private bool _syncing, _selecting;
    private readonly List<Action> _sync = [];

    // ---- Showing ----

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
            var focused = FocusIn(_details);
            _focusAt = focused is null ? 0 : All(_details).OfType<Control>().Where(c => c.IsEnabled && c.IsTabStop && AutomationProperties.GetAutomationId(c) is { Length: > 0 }).ToList().FindIndex(c => AutomationProperties.GetAutomationId(c) == focused);
            _details.Children.Clear();
            _sync.Clear();
            if (_current?.Problem is { } problem)
                ShowProblem(problem);
            else if (doc is not null && _page == Page.Group)
                ShowGroup(_pageIndex);
            else if (doc is not null && _page == Page.Effect)
                ShowEffect(_pageIndex, selected);
            else if (doc is not null && selected.Count > 0)
                ShowSelected(doc, selected);
            else if (doc is not null)
                ShowProfileDetails(doc);
            Sync();
            if (_focusNext is not null || focused is not null)
                Refocus(_focusNext ?? focused!, _focusNext is not null);
        }
        _focusNext = null;
        Sync();
    }

    /// <summary>
    /// Puts the focus back after the panel was built again: on the same control, or the
    /// nearest before it if that has gone.
    /// </summary>
    private void Refocus(string id, bool opened)
    {
        _details.UpdateLayout();
        var controls = All(_details).OfType<Control>().Where(c => c.IsEnabled && c.IsTabStop && AutomationProperties.GetAutomationId(c).Length > 0).ToList();
        var target = controls.FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id)
            ?? (_focusAt > 0 && !opened ? controls.ElementAtOrDefault(Math.Min(_focusAt, controls.Count) - 1) : null)
            ?? controls.FirstOrDefault();
        if (target is null)
            return;
        target.Focus(FocusState.Programmatic);
        if (target is TextBox box && opened)
            box.SelectAll();
        if (opened && _page != Page.Selection)
            _detailScroll.ChangeView(null, 0, null, true);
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

    /// <summary>What decides which controls the panel has. Values that controls show are left out.</summary>
    private string Signature(ProfileDocument? doc, List<LampView> selected)
    {
        if (doc is null)
            return $"none {_current?.Path}";
        var page = _page switch
        {
            Page.Group => $"group {_pageIndex} {string.Join(",", doc.Groups[_pageIndex].Keys)}",
            Page.Effect => EffectSignature(doc, doc.Effects[_pageIndex], selected),
            _ when selected.Count > 0 => $"selected {string.Join(",", selected.Select(l => l.Title))} {string.Join(",", selected.Select(l => l.Key is null ? -1 : doc.Groups.FindIndex(g => g.Contains(l.Key))))} {string.Join("|", doc.Groups.Select(g => g.Name))}",
            _ => $"profile {string.Join("|", doc.Games)} {doc.Groups.Count} {doc.Effects.Count} {OtherIdle()} {HasIdle} {_current?.Notes?.Count}",
        };
        return $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_current!)} {page}";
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
            _selecting = true; // its keys are shown on the keyboard, without leaving this page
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
        if (_page == Page.Group)
            _page = Page.Selection;
        ShowDetails();
        ShowStatus();
    }

    private void Back(string focus)
    {
        _page = Page.Selection;
        _focusNext = focus;
        if (_keyboard.Selection.Any())
            _keyboard.Select(Array.Empty<LampView>());
        else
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

        Heading("Profile");
        TextField("Name", "ProfileNameBox", "Rename the profile", d => d.Name, (d, v) => d.Name = v);

        Heading("Games");
        var when = Text("");
        _sync.Add(() => when.Text = Doc.IsIdleLayout ? "Idle layout: shows when no game with a profile is in focus. Add a game to show it for that game instead." : $"Shows while {Any(Doc.Games)} is in focus.");
        if (OtherIdle() is { } other)
            Text($"{other} is also an idle layout. Only the first one by file name is used.");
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
            _details.Children.Add(row);
        }
        _details.Children.Add(GameButton());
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
            _details.Children.Add(priority);
            Text("When several profiles list the same game, the highest priority shows.", tight: true);
            if (!HasIdle)
            {
                Heading("When the game is not in focus");
                Text("Windows shows its own lighting, and this layout can take up to 30 seconds to appear when you start or switch back to the game. With an idle layout, it appears within a second.");
                ActionButton("Create an idle layout", "CreateIdle", NewIdle, "Start from the example idle layout");
            }
        }

        Heading("Lighting");
        ColourField("Base colour", "BaseColour", "Change the base colour", () => Doc.Base, (d, c) => d.SetBase(c));
        Text("Shown by every key and zone you have not painted.", tight: true);
        var own = Named(new ToggleSwitch { Header = "Brightness", OnContent = "Set by this profile", OffContent = "Default" }, "OwnBrightness");
        own.Toggled += (_, _) =>
        {
            if (!_syncing && own.IsOn != Doc.Brightness is not null)
                Change(own.IsOn ? "Set the brightness" : "Use the default brightness", d => d.Brightness = own.IsOn ? 1 : null);
        };
        _details.Children.Add(own);
        var level = SliderField("Brightness level", "Brightness", "Change the brightness", Percentages, () => Doc.Brightness ?? 1, (d, v) => d.Brightness = v, v => $"{v * 100:0}%");
        _sync.Add(() =>
        {
            own.IsOn = Doc.Brightness is not null;
            level.Visibility = own.IsOn ? Visibility.Visible : Visibility.Collapsed;
        });

        Heading("Groups");
        for (var i = 0; i < doc.Groups.Count; i++)
        {
            var n = i;
            Row($"Group{n}", () => (Doc.Groups[n].Name, Count(Doc.Groups[n].Keys.Count, "key", "keys"), new[] { Doc.Groups[n].Colour }), () => OpenPage(Page.Group, n, "GroupName"));
        }
        if (doc.Groups.Count == 0)
            Text("To make a group, select some keys.");

        Heading("Effects");
        for (var i = 0; i < doc.Effects.Count; i++)
        {
            var n = i;
            Row($"Effect{n}", () => (KindName(Doc.Effects[n]), Doc.Covers(Doc.Effects[n]), ColoursOf(Doc.Effects[n]).ToArray()), () => OpenPage(Page.Effect, n, "EffectType"));
        }
        if (doc.Effects.Count > 1)
            Text("Each is drawn over the ones above it.", tight: true);
        ActionButton("Add effect", "AddEffect", () => AddEffect([]));

        Heading("This profile");
        ActionButton("Save to keyboard\u2026", "SaveToKeyboard", SaveToKeyboard, "Store its colours in the keyboard itself, for when this app is not running");
        ActionButton("Duplicate profile", "DuplicateProfile", () => Duplicate(_current!));
        ActionButton("Delete profile", "DeleteProfile", () => Delete(_current!));
    }

    private void ShowSelected(ProfileDocument doc, List<LampView> selected)
    {
        var (keys, zones) = Targets(selected);
        Heading(selected.Count == 1 ? selected[0].Title : $"{CountLamps(selected)} selected");
        var colours = new Func<List<Rgb>>(() => _keyboard.Selection.Select(l => l.Zone is { } z ? Doc.ColourOf(z.Zone) : Doc.ColourOf(l.Key!))
            .GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList());
        ColourField("Colour", "SelectedColour", ColourStep(), () => colours().FirstOrDefault(), (d, c) => PaintLamps(d, _keyboard.Selection.ToList(), c),
            () => colours() is { Count: > 1 } many ? $"{many.Count} different colours" : null);
        ActionButton("Paint with this colour", "PickUpColour", () => PickUp(colours().FirstOrDefault()), "Use it as the paint colour (Alt+click a key, or Enter on it)");

        if (keys.Count > 0)
        {
            Heading("Group");
            var inside = doc.Groups.Where(g => keys.Any(g.Contains)).ToList();
            foreach (var group in inside)
            {
                var n = doc.Groups.IndexOf(group);
                var here = keys.Count(group.Contains);
                Row($"Group{n}", () => (Doc.Groups[n].Name, here == group.Keys.Count ? Count(here, "key", "keys") : $"{here} of its {group.Keys.Count} keys", new[] { Doc.Groups[n].Colour }), () => OpenPage(Page.Group, n, "GroupName"));
            }
            if (inside.Count == 0)
                Text(keys.Count == 1 ? "Not in a group." : "Not in a group. Keys in a group share its colour.");
            ActionButton("New group", "NewGroup", NewGroup, "Make a group of these keys (Ctrl+G)");
            var others = doc.Groups.Where(g => !keys.All(g.Contains)).ToList();
            if (others.Count > 0)
            {
                var button = Named(new DropDownButton { Content = "Add to group", HorizontalAlignment = HorizontalAlignment.Stretch }, "AddToGroup");
                FreshMenu(() =>
                {
                    var menu = new MenuFlyout();
                    foreach (var group in others)
                    {
                        var n = doc.Groups.IndexOf(group);
                        AddTo(menu, group.Name, () => Change($"Add {Count(keys.Count, "key", "keys")} to {group.Name}", d => d.AddToGroup(d.Groups[n], keys)));
                    }
                    return menu;
                }, menu => button.Flyout = menu);
                _details.Children.Add(button);
            }
            if (inside.Count > 0)
            {
                ActionButton(inside.Count == 1 ? $"Remove from {inside[0].Name}" : "Remove from their groups", "RemoveFromGroup", () => Change(
                    inside.Count == 1 ? $"Remove {Count(keys.Count(inside[0].Contains), "key", "keys")} from {inside[0].Name}" : "Remove keys from their groups",
                    d =>
                    {
                        foreach (var g in d.Groups)
                            d.RemoveFromGroup(g, keys);
                    }), "They keep their colour");
            }
        }

        Heading("Effect");
        ActionButton("Add effect here", "AddEffect", () => AddEffect(_keyboard.Selection.ToList()), "Add an effect to the selected keys and zones only");
    }

    private void ShowGroup(int n)
    {
        BackButton($"Group{n}");
        Heading("Group");
        TextField("Name", "GroupName", "Rename the group", d => d.Groups[n].Name, (d, v) => d.RenameGroup(d.Groups[n], v));
        ColourField("Colour", "GroupColour", "Change the group's colour", () => Doc.Groups[n].Colour, (d, c) => d.Groups[n].Colour = c);
        var keys = Doc.Groups[n].Keys;
        Heading(Count(keys.Count, "key", "keys"));
        if (keys.Count > 0)
            Text(string.Join(", ", keys.Select(k => _keyboard.Find(new[] { k }).FirstOrDefault()?.Title ?? k)));
        Text("To add or remove keys, select them on the keyboard.", tight: true);
        ActionButton("Delete group", "DeleteGroup", () =>
        {
            _page = Page.Selection;
            _focusNext = "ProfileNameBox";
            _selecting = true;
            _keyboard.Select(Array.Empty<LampView>());
            _selecting = false;
            Change($"Delete {Doc.Groups[n].Name}", d => d.DeleteGroup(d.Groups[n]));
            Announce("Group deleted. Its keys keep their colour.");
        }, "Its keys keep their colour");
    }

    private void ShowEffect(int n, List<LampView> selected)
    {
        var effect = Doc.Effects[n];
        EffectKinds.TryParse(effect.Type, out var kind);
        var (keys, zones) = Targets(selected);
        BackButton($"Effect{n}");
        Heading("Effect");

        var type = Named(new ComboBox { Header = "Type", HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectType");
        foreach (var k in EffectKinds.All)
            type.Items.Add(EffectKinds.DisplayName(k));
        type.SelectedIndex = Array.IndexOf(EffectKinds.All, kind);
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedIndex >= 0 && EffectKinds.All[type.SelectedIndex] is var k && k != kind)
                Change($"Change the effect to {EffectKinds.DisplayName(k).ToLower(CultureInfo.CurrentCulture)}", d => d.Effects[n].SetKind(k, _keyboard.PaintColour));
        };
        _details.Children.Add(type);
        Text(About(kind), tight: true);

        var choices = Doc.Coverages(effect, keys, zones);
        var covers = Named(new ComboBox { Header = "Covers", HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectCovers");
        foreach (var c in choices)
            covers.Items.Add(c.Label);
        covers.SelectionChanged += (_, _) =>
        {
            if (!_syncing && covers.SelectedIndex >= 0 && choices[covers.SelectedIndex] is var c && !c.Matches(Doc.Effects[n]))
                Change("Change what the effect covers", d => d.Effects[n].Cover(c));
        };
        _sync.Add(() => covers.SelectedIndex = choices.FindIndex(c => c.Matches(Doc.Effects[n])));
        _details.Children.Add(covers);
        Text("For other keys, select them on the keyboard, then choose Selected here.", tight: true);

        Heading("Colours");
        var count = effect.Colours?.Count ?? 0;
        if (count == 0)
            Text(kind == EffectKind.Rain ? "None chosen, so the drops are blue." : "None chosen, so it uses a rainbow.");
        for (var i = 0; i < count; i++)
        {
            var at = i;
            ColourField($"Colour {at + 1}", $"EffectColour{at}", "Change the effect's colours", () => ParseColour(Doc.Effects[n].Colours![at]), (d, c) => d.Effects[n].Colours![at] = c.ToProfileText(),
                remove: count == 1 && EffectEditing.NeedsColour(kind) ? null : () => Change("Remove a colour from the effect", d =>
                {
                    d.Effects[n].Colours!.RemoveAt(at);
                    if (d.Effects[n].Colours!.Count == 0)
                        d.Effects[n].Colours = null;
                }));
        }
        if (count < EffectEditing.MaxColours)
        {
            ActionButton("Add colour", "AddEffectColour", () =>
            {
                _focusNext = $"EffectColour{count}";
                Change("Add a colour to the effect", d => (d.Effects[n].Colours ??= []).Add(_keyboard.PaintColour.ToProfileText()));
            }, "Adds the paint colour, which you can then change");
        }

        if (EffectKinds.IsAnimated(kind) || EffectKinds.HasDirection(kind))
            Heading(EffectKinds.IsAnimated(kind) ? "Movement" : "Direction");
        if (EffectKinds.IsAnimated(kind))
            SliderField("Speed", "EffectSpeed", "Change the effect's speed", EffectEditing.Speeds, () => Doc.Effects[n].Speed ?? LightingEffect.DefaultSpeed, (d, v) => d.Effects[n].SetSpeed(v), v => $"{v:0.##}x");
        if (EffectKinds.HasSize(kind))
            SliderField(SizeName(kind), "EffectSize", $"Change the effect's {SizeName(kind).ToLower(CultureInfo.CurrentCulture)}", EffectEditing.Sizes, () => Doc.Effects[n].Size ?? LightingEffect.DefaultSize, (d, v) => d.Effects[n].SetSize(v), v => $"{v:0.##}");
        if (EffectKinds.HasDirection(kind))
        {
            var angles = new List<(string Name, double Angle, string? Text)> { ("Right", 0, null), ("Left", 180, "left"), ("Up", 270, "up"), ("Down", 90, "down") };
            var own = LightingEffect.AngleOf(effect.Direction);
            if (!angles.Any(a => a.Angle == own))
                angles.Add(($"{own:0.#} degrees", own, effect.Direction));
            var direction = Named(new ComboBox { Header = "Direction", HorizontalAlignment = HorizontalAlignment.Stretch }, "EffectDirection");
            foreach (var a in angles)
                direction.Items.Add(a.Name);
            direction.SelectionChanged += (_, _) =>
            {
                if (!_syncing && direction.SelectedIndex >= 0 && angles[direction.SelectedIndex] is var a && a.Angle != LightingEffect.AngleOf(Doc.Effects[n].Direction))
                    Change("Change the effect's direction", d => d.Effects[n].Direction = a.Text);
            };
            _sync.Add(() => direction.SelectedIndex = angles.FindIndex(a => a.Angle == LightingEffect.AngleOf(Doc.Effects[n].Direction)));
            _details.Children.Add(direction);
        }

        var total = Doc.Effects.Count;
        if (total > 1)
        {
            Heading("Order");
            Text(n == 0 ? "Drawn first, under the others." : $"Drawn over {KindName(Doc.Effects[n - 1]).ToLower(CultureInfo.CurrentCulture)}.");
            void Move(int by)
            {
                _pageIndex = n + by;
                Change("Change the order of the effects", d =>
                {
                    var moved = d.Effects[n];
                    d.Effects.RemoveAt(n);
                    d.Effects.Insert(n + by, moved);
                });
            }
            if (n > 0)
                ActionButton("Move under", "EffectEarlier", () => Move(-1));
            if (n < total - 1)
                ActionButton("Move over", "EffectLater", () => Move(1));
        }
        ActionButton("Delete effect", "DeleteEffect", () =>
        {
            _page = Page.Selection;
            _focusNext = "AddEffect";
            Change($"Delete {KindName(Doc.Effects[n]).ToLower(CultureInfo.CurrentCulture)}", d => d.Effects.RemoveAt(n));
            Announce("Effect deleted.");
        });
    }

    private void NewGroup()
    {
        var keys = Targets(_keyboard.Selection.ToList()).Keys;
        if (keys.Count == 0 || _current?.Document is not { } doc)
        {
            Announce("Select the keys for the group first.");
            return;
        }
        Change($"Group {Count(keys.Count, "key", "keys")}", d => d.CreateGroup(d.UniqueGroupName("Group"), keys));
        OpenPage(Page.Group, doc.Groups.Count - 1, "GroupName");
    }

    private void AddEffect(List<LampView> lamps)
    {
        if (_current?.Document is not { } doc)
            return;
        var (keys, zones) = Targets(lamps);
        _page = Page.Effect;
        _pageIndex = doc.Effects.Count;
        _focusNext = "EffectType";
        Change("Add an effect", d => d.Effects.Add(new ProfileEffect
        {
            Type = EffectKinds.FileName(EffectKind.Wave),
            Keys = keys.Count == 0 ? null : keys,
            Zones = zones.Count == 0 ? null : zones.Select(LightingZones.FieldName).ToList(),
        }));
    }

    /// <summary>Whether any profile, saved or not, shows when no game with a profile is in focus.</summary>
    private bool HasIdle => Entries.Any(e => e.Document is { IsIdleLayout: true });

    /// <summary>Another profile with no games, if this one has none either.</summary>
    private string? OtherIdle() => _current?.Document is not { IsIdleLayout: true } ? null
        : _profiles.Items.OfType<ListViewItem>().Select(i => (Entry)i.Tag).FirstOrDefault(e => e != _current && e.Document is { IsIdleLayout: true })?.Name;

    private static string KindName(ProfileEffect e) => EffectKinds.TryParse(e.Type, out var kind) ? EffectKinds.DisplayName(kind) : e.Type ?? "Unknown";

    private static Rgb ParseColour(string text) => Rgb.TryParse(text, out var c) ? c : Rgb.Black;

    private static List<Rgb> ColoursOf(ProfileEffect e) => e.Colours is { Count: > 0 } own ? own.Select(ParseColour).ToList()
        : EffectKinds.TryParse(e.Type, out var kind) && kind == EffectKind.Rain ? [new Rgb(0, 160, 255)]
        : Enumerable.Range(0, 6).Select(i => EffectEngine.Hue(i / 6.0)).ToList();

    private static readonly double[] Percentages = Enumerable.Range(0, 101).Select(i => i / 100.0).ToArray();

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
        if (_details.Children.Count > 0)
            heading.Margin = new Thickness(0, 12, 0, -4);
        _details.Children.Add(heading);
    }

    private TextBlock Text(string text, bool tight = false)
    {
        var block = Load<TextBlock>("""<TextBlock Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextWrapping="Wrap"/>""");
        block.Text = text;
        if (tight)
            block.Margin = new Thickness(0, -6, 0, 0);
        _details.Children.Add(block);
        return block;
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
        _details.Children.Add(button);
    }

    private void BackButton(string focus)
    {
        var back = Named(Load<Button>("""
            <Button Style="{ThemeResource SubtleButtonStyle}" Margin="-10,-6,0,-4" Padding="10,6">
              <StackPanel Orientation="Horizontal" Spacing="8"><FontIcon Glyph="&#xE72B;" FontSize="12"/><TextBlock Text="Profile"/></StackPanel>
            </Button>
            """), "BackToProfile", "Back to profile");
        back.Click += (_, _) =>
        {
            Finish();
            Back(focus);
        };
        _details.Children.Add(back);
    }

    private void TextField(string label, string id, string step, Func<ProfileDocument, string> get, Action<ProfileDocument, string> set)
    {
        var box = Named(new TextBox { Header = label, MaxLength = 100 }, id);
        var typing = false;
        box.TextChanged += (_, _) =>
        {
            // Also raised, later, for text set by the program; that is already the profile's.
            var text = box.Text.Trim();
            if (text.Length == 0 || text == get(Doc))
                return;
            typing = true;
            Change(step, d => set(d, text), done: false);
            typing = false;
        };
        void Done()
        {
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
        _details.Children.Add(box);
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
        _details.Children.Add(field);
        return field;
    }

    /// <summary>A colour with its name, which opens the palette and the picker. Closing them records one step.</summary>
    private void ColourField(string label, string id, string step, Func<Rgb> get, Action<ProfileDocument, Rgb> set, Func<string?>? mixed = null, Action? remove = null)
    {
        var field = Load<StackPanel>("""
            <StackPanel Spacing="4">
              <TextBlock x:Name="Label"/>
              <DropDownButton x:Name="Button" HorizontalAlignment="Stretch" HorizontalContentAlignment="Left">
                <StackPanel Orientation="Horizontal" Spacing="8">
                  <Border x:Name="Chip"/>
                  <TextBlock x:Name="Name" VerticalAlignment="Center" MaxWidth="190" TextTrimming="CharacterEllipsis"/>
                </StackPanel>
                <DropDownButton.Flyout>
                  <Flyout x:Name="Flyout" Placement="LeftEdgeAlignedTop">
                    <StackPanel x:Name="Choices" Width="312" Spacing="12">
                      <GridView x:Name="Colours" SelectionMode="Single" SingleSelectionFollowsFocus="False" IsItemClickEnabled="True" AutomationProperties.Name="Colours"/>
                      <ColorPicker x:Name="Picker" IsAlphaEnabled="False" IsMoreButtonVisible="False" IsColorChannelTextInputVisible="False" ColorSpectrumShape="Box"/>
                    </StackPanel>
                  </Flyout>
                </DropDownButton.Flyout>
              </DropDownButton>
            </StackPanel>
            """);
        ((TextBlock)field.FindName("Label")).Text = label;
        var button = Named((DropDownButton)field.FindName("Button"), id);
        var flyout = (Flyout)button.Flyout;
        var content = (StackPanel)flyout.Content;
        var picker = (ColorPicker)content.Children[1];
        var palette = new Palette((GridView)content.Children[0]);
        palette.Show(Colours);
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
            var button2 = Named(new Button { Content = "Remove this colour", HorizontalAlignment = HorizontalAlignment.Stretch }, "RemoveColour");
            button2.Click += (_, _) =>
            {
                flyout.Hide();
                Finish();
                remove();
            };
            content.Children.Add(button2);
        }
        _sync.Add(() =>
        {
            var name = mixed?.Invoke() ?? Stage(get());
            ((TextBlock)field.FindName("Name")).Text = name;
            ((Border)field.FindName("Chip")).Child = Palette.Chip(get(), 20);
            AutomationProperties.SetName(button, $"{label}: {name}");
        });
        _details.Children.Add(field);
    }

    /// <summary>A group or effect in a list, which opens its own page.</summary>
    private void Row(string id, Func<(string Name, string Detail, Rgb[] Colours)> get, Action open)
    {
        var row = Named(Load<Button>("""
            <Button HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" Padding="11,7">
              <Grid ColumnSpacing="12">
                <Grid.ColumnDefinitions><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                <Border Width="24" Height="24" CornerRadius="4" BorderThickness="1" BorderBrush="{ThemeResource ControlStrongStrokeColorDefaultBrush}"><Grid x:Name="Swatch"/></Border>
                <StackPanel Grid.Column="1">
                  <TextBlock x:Name="Name" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
                  <TextBlock x:Name="Detail" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
                </StackPanel>
                <FontIcon Grid.Column="2" Glyph="&#xE76C;" FontSize="12" Foreground="{ThemeResource TextFillColorSecondaryBrush}"/>
              </Grid>
            </Button>
            """), id);
        row.Click += (_, _) => open();
        _sync.Add(() =>
        {
            var (name, detail, colours) = get();
            ((TextBlock)row.FindName("Name")).Text = name;
            ((TextBlock)row.FindName("Detail")).Text = detail;
            Stripes((Grid)row.FindName("Swatch"), colours);
            AutomationProperties.SetName(row, $"{name}, {detail}");
        });
        _details.Children.Add(row);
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

    /// <summary>The games to choose from are the programs with a window, with typing and browsing for the rest.</summary>
    private DropDownButton GameButton()
    {
        var button = Named(Load<DropDownButton>("""
            <DropDownButton Content="Add game" HorizontalAlignment="Stretch">
              <DropDownButton.Flyout>
                <Flyout Placement="LeftEdgeAlignedTop">
                  <StackPanel Width="312" Spacing="12">
                    <TextBlock Text="Running now" Style="{ThemeResource BodyStrongTextBlockStyle}"/>
                    <TextBlock Text="Start the game first and it is listed here." Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Margin="0,-8,0,0"/>
                    <ListView x:Name="Running" MaxHeight="260" SelectionMode="None" IsItemClickEnabled="True" Margin="-12,0" AutomationProperties.AutomationId="RunningPrograms" AutomationProperties.Name="Running now"/>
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
            foreach (var (program, title) in await Task.Run(RunningPrograms))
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
                running.Items.Add(item);
            }
        };
        // Clicking an item made here reports what is in it rather than the item.
        running.ItemClick += (_, e) =>
        {
            var item = running.Items.OfType<ListViewItem>().FirstOrDefault(i => ReferenceEquals(i, e.ClickedItem) || ReferenceEquals(i.Content, e.ClickedItem));
            if (item?.Tag is string program)
                Use(program);
        };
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

    private static readonly HashSet<string> WindowsPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost",
    };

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
        return found.Values.ToList();
    }
}
