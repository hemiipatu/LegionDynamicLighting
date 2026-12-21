using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace LegionLightingProfiles.Editor;

/// <summary>A row of colours to choose from, as a standard Windows list: arrow keys move, Space or Enter chooses.</summary>
internal sealed class Palette
{
    private readonly GridView _view;
    private List<Rgb> _colours = [];
    private bool _loading;

    /// <summary>Raised when a colour is chosen, including the one already chosen, so it can be used on keys selected since.</summary>
    public event Action<Rgb>? Chosen;

    public Palette(GridView view)
    {
        _view = view;
        // The list's own entrance only plays when its swatches are first made; whoever shows the list
        // plays one each time instead (Motion.Enter).
        view.ItemContainerTransitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
        view.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: Rgb colour })
                Chosen?.Invoke(colour);
        };
        view.SelectionChanged += (_, _) =>
        {
            if (!_loading && view.SelectedItem is GridViewItem { Tag: Rgb colour })
                Chosen?.Invoke(colour);
        };
    }

    public void Show(IReadOnlyList<Rgb> colours)
    {
        if (colours.SequenceEqual(_colours))
            return;
        _colours = colours.ToList();
        _loading = true;
        _view.Items.Clear();
        foreach (var colour in colours)
        {
            var item = new GridViewItem { Content = Chip(colour, 28), Tag = colour, Margin = new Thickness(0, 2, 4, 2), MinWidth = 0, MinHeight = 0 };
            var name = colour.IsOff ? "Off" : $"{Stage.NameOf(colour)} ({colour})";
            AutomationProperties.SetName(item, name);
            ToolTipService.SetToolTip(item, colour.IsOff ? "Off: turns the light off" : name);
            _view.Items.Add(item);
        }
        _loading = false;
    }

    /// <summary>Marks the colour in use, if it is here, without raising Chosen.</summary>
    public void Mark(Rgb colour)
    {
        _loading = true;
        _view.SelectedIndex = _colours.IndexOf(colour);
        _loading = false;
    }

    /// <summary>A square of a colour; off is dark with a slash, so it does not depend on colour alone.</summary>
    public static Grid Chip(Rgb colour, double size)
    {
        var chip = new Grid { Width = size, Height = size, Tag = colour, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(colour.IsOff ? Stage.Off : Stage.ToColor(colour)) };
        // Shows the edge of white on a light window and of off on a dark one.
        chip.Children.Add(new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 128, 128, 128)) });
        if (colour.IsOff)
            chip.Children.Add(new Line { X1 = size * 0.25, Y1 = size * 0.75, X2 = size * 0.75, Y2 = size * 0.25, Stroke = new SolidColorBrush(Stage.Text), StrokeThickness = 2 });
        return chip;
    }
}
