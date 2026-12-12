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
            AddTo(menu, "Duplicate", () => Duplicate(entry)).Icon = new FontIcon { Glyph = "\uE8C8" };
        AddTo(menu, "Delete", () => Delete(entry)).Icon = new FontIcon { Glyph = "\uE74D" };
        return menu;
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
        var menu = make();
        menu.Closed += (_, _) => FreshMenu(make, give);
        give(menu);
    }

    // ---- New ----

    private MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
        AddTo(menu, "Blank, with every light off", NewBlank);
        var copy = AddTo(menu, "Copy", () => Duplicate(_current!));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddTo(menu, "Example game layout", () => NewFromExample("example-game.json"));
        AddTo(menu, "Example idle layout", () => NewFromExample("example-idle.json"));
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

    private void NewFromExample(string name)
    {
        using var reader = new StreamReader(typeof(EditorWindow).Assembly.GetManifestResourceStream(name)!);
        var doc = ProfileDocument.Parse(reader.ReadToEnd(), name);
        AddNew(doc, doc.Name);
    }

    /// <summary>Adds a profile to the list and opens it with its name ready to type over.</summary>
    private void AddNew(ProfileDocument doc, string name)
    {
        Finish();
        doc.Name = ProfileDocument.UniqueName(Entries.Select(e => e.Name), name);
        var entry = new Entry(null, doc.Name, new ProfileHistory(doc), null);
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
