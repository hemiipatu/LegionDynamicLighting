using LegionLightingProfiles.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.VisualBasic.FileIO;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Making and deleting profiles. A new one is only in the window until it is saved, which
/// is when its file gets its name; a deleted one goes to the Recycle Bin.
/// </summary>
internal sealed partial class EditorWindow
{
    private IEnumerable<Entry> Entries => _profiles.Items.OfType<ListViewItem>().Select(i => (Entry)i.Tag);

    private void AddItem(Entry entry)
    {
        entry.Item = new ListViewItem { Tag = entry, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        FreshMenu(() => ItemMenu(entry), menu => entry.Item.ContextFlyout = menu);
        ShowItem(entry);
        _profiles.Items.Add(entry.Item);
    }

    private MenuFlyout ItemMenu(Entry entry)
    {
        var menu = new MenuFlyout();
        if (entry.History is not null)
        {
            var rename = AddTo(menu, "Rename", () => Rename(entry));
            rename.Icon = new FontIcon { Glyph = "\uE8AC" };
            rename.KeyboardAcceleratorTextOverride = "F2";
            AddTo(menu, "Duplicate", () => Duplicate(entry)).Icon = new FontIcon { Glyph = "\uE8C8" };
        }
        AddTo(menu, "Delete", () => Delete(entry)).Icon = new FontIcon { Glyph = "\uE74D" };
        return menu;
    }

    /// <summary>Opens a profile, then lets its name be typed over in the header.</summary>
    private void Rename(Entry entry)
    {
        CloseSettings();
        if (_current != entry)
            _profiles.SelectedItem = entry.Item;
        // After the menu has closed and given focus back to the list, or that would end the rename at once.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, BeginRename);
    }

    /// <summary>Turns the name at the top into a box to type a new one: Enter or clicking away keeps it, Esc does not.</summary>
    private void BeginRename()
    {
        if (_current?.Document is null || InPage || _nameEdit.Visibility == Visibility.Visible)
            return;
        Finish();
        _nameEdit.Text = _current.Name;
        _profileName.Visibility = Visibility.Collapsed;
        _nameEdit.Visibility = Visibility.Visible;
        _nameEdit.Focus(FocusState.Programmatic);
        _nameEdit.SelectAll();
    }

    private void EndRename(bool keep)
    {
        if (_nameEdit.Visibility != Visibility.Visible)
            return;
        var text = _nameEdit.Text.Trim();
        _nameEdit.Visibility = Visibility.Collapsed;
        _profileName.Visibility = Visibility.Visible;
        if (keep && text.Length > 0 && _current?.Document is { } doc && text != doc.Name)
        {
            Change("Rename the profile", d => d.Name = text);
            Announce($"Renamed to {text}.");
        }
        if (_current?.Item is { } item)
            item.Focus(FocusState.Programmatic);
    }

    private static MenuFlyoutItem AddTo(MenuFlyout menu, string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }

    /// <summary>Gives something a menu, and a new one each time it closes: WinUI ignores the first mouse click in a menu opened again.</summary>
    private static void FreshMenu(Func<MenuFlyout> make, Action<MenuFlyout> give)
    {
        var menu = Down(make());
        menu.Closed += (_, _) => FreshMenu(make, give);
        give(menu);
    }

    /// <summary>
    /// Lets a menu or flyout open below its button even near the bottom of the window: WinUI keeps
    /// them inside the window otherwise, so they flip upwards. Windows still flips one that would
    /// go off the screen.
    /// </summary>
    private static T Down<T>(T flyout) where T : FlyoutBase
    {
        flyout.ShouldConstrainToRootBounds = false;
        return flyout;
    }

    // ---- New ----

    private MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        AddTo(menu, "Blank, with every light off", NewBlank);
        var copy = AddTo(menu, "Copy", () => Duplicate(_current!));
        menu.Items.Add(new MenuFlyoutSeparator());
        var examples = new MenuFlyoutSubItem { Text = "Example" };
        foreach (var file in ExampleProfiles.Files)
        {
            var item = new MenuFlyoutItem { Text = ProfileDocument.Parse(ExampleProfiles.Read(file), file).Name };
            item.Click += (_, _) => NewFromExample(file);
            examples.Items.Add(item);
        }
        menu.Items.Add(examples);
        menu.Items.Add(new MenuFlyoutSeparator());
        AddTo(menu, "Import from Lenovo Legion Toolkit\u2026", Import);
        menu.Opening += (_, _) =>
        {
            copy.Text = $"Copy of {_current?.Name}";
            copy.Visibility = _current?.Document is null ? Visibility.Collapsed : Visibility.Visible;
        };
        return menu;
    }

    private void NewBlank() => AddNew(new ProfileDocument { Base = Rgb.Black }, "New profile");

    private void Duplicate(Entry entry)
    {
        Finish();
        if (entry.Document is { } doc)
            AddNew(doc.Clone(), $"{doc.Name} copy");
    }

    private void NewIdle()
    {
        NewFromExample(ExampleProfiles.Idle);
        Announce("Made an idle layout from the example. Change it as you like, then save it to use it.");
    }

    private void NewFromExample(string name)
    {
        var doc = ProfileDocument.Parse(ExampleProfiles.Read(name), name);
        AddNew(doc, doc.Name);
    }

    /// <summary>Adds a profile to the list and opens it with its name ready to type over.</summary>
    private void AddNew(ProfileDocument doc, string name, IReadOnlyList<string>? notes = null, bool imported = false)
    {
        Finish();
        doc.Name = ProfileDocument.UniqueName(Entries.Select(e => e.Name), name);
        doc.GroupLooseKeys(Editor.Stage.NameOf);
        var entry = new Entry(null, doc.Name, new ProfileHistory(doc), null) { IsImported = imported, Notes = notes };
        AddItem(entry);
        _profiles.SelectedItem = entry.Item;
        _profiles.ScrollIntoView(entry.Item);
        // After the menu has closed, as closing gives the focus back to the button that opened it.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_current != entry)
                return;
            _detailSplit.IsPaneOpen = true;
            Refocus("ProfileNameBox", opened: true);
        });
    }

    // ---- Import ----

    private async void Import()
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id) { CommitButtonText = "Import" };
        picker.FileTypeFilter.Add(".json");
        if (await picker.PickSingleFileAsync() is { } file)
            ImportFile(file.Path);
    }

    /// <summary>Opens a layout exported from Lenovo Legion Toolkit as a new profile, to name, give a game and save like any other.</summary>
    private async void ImportFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var warnings = new List<string>();
        ProfileDocument doc;
        try
        {
            // The same names for the punctuation keys as the drawing of the keyboard uses.
            doc = ProfileDocument.FromFile(LltConverter.Convert(File.ReadAllText(path), name, Array.Empty<string>(), DrawnLayout, warnings), name);
        }
        catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
        {
            await Ask($"Could not import {Path.GetFileName(path)}", $"{e.Message.TrimEnd('.')}.\n\nChoose a layout exported from the Keyboard page of Lenovo Legion Toolkit, with at least one effect that has its own colours.", "OK");
            return;
        }
        AddNew(doc, doc.Name, warnings.Count > 0 ? warnings : null, imported: true);
        // The panel lists them, but a narrow window hides it.
        Announce($"Imported {Path.GetFileName(path)}{(warnings.Count > 0 ? ", but not everything in it. The details say what." : "")}");
    }

    private void ShowNotes(Entry entry, IReadOnlyList<string> notes)
    {
        const int most = 3;
        var lines = notes.Take(most).ToList();
        if (notes.Count > most)
            lines.Add($"And {notes.Count - most} more.");
        var bar = new InfoBar
        {
            IsOpen = true,
            Severity = InfoBarSeverity.Warning,
            Title = "Not everything was imported",
            Message = string.Join("\n", lines.Select(l => l.TrimEnd('.') + ".")),
        };
        bar.Closed += (_, _) =>
        {
            entry.Notes = null;
            if (entry == _current)
                ShowDetails();
        };
        _details.Children.Add(Named(bar, "ImportNotes"));
    }

    // ---- Delete ----

    private async void Delete(Entry entry)
    {
        Finish();
        if (_asking)
            return;
        // Nothing is lost with a new profile that was never changed.
        if (entry.Path is null && !entry.IsEdited)
        {
            Remove(entry);
            Announce($"Deleted {entry.Name}");
            return;
        }
        var text = entry.Path is null ? "It has not been saved, so you cannot get it back."
            : $"{entry.File} goes to the Recycle Bin.{(entry.IsEdited ? " Changes you have not saved are lost." : "")}";
        if (await Ask($"Delete {entry.Name}?", text, "Delete", loses: true) != ContentDialogResult.Primary)
            return;
        if (!await BackUpBeforeDelete(entry))
            return;
        if (entry.Path is { } path)
        {
            try
            {
                if (File.Exists(path))
                    FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                await Ask($"Could not delete {entry.File}", $"{e.Message}\n\nCheck that the file is not open elsewhere, then try again.", "OK");
                return;
            }
        }
        Remove(entry);
        Announce(entry.Path is null ? $"Deleted {entry.Name}" : $"Moved {entry.File} to the Recycle Bin");
    }

    /// <summary>Takes a profile off the list, opening the next one if it was open.</summary>
    private void Remove(Entry entry)
    {
        if (entry == _current)
        {
            var at = _profiles.Items.IndexOf(entry.Item);
            if (_profiles.Items.Count > 1)
                _profiles.SelectedIndex = at + 1 < _profiles.Items.Count ? at + 1 : at - 1;
        }
        _profiles.Items.Remove(entry.Item);
        if (_profiles.Items.Count == 0)
        {
            if (_current is not null)
                Open(null);
            ((Button)_root.FindName("New")).Focus(FocusState.Programmatic);
            return;
        }
        ShowProfile(); // the other profiles decide whether there is a second idle layout
        _profiles.UpdateLayout();
        (_profiles.SelectedItem as ListViewItem)?.Focus(FocusState.Programmatic);
    }
}
