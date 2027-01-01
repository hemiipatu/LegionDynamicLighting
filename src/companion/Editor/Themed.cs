using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Theme brushes set from code. <c>Application.Current.Resources[key]</c> gives the brush for Windows' app theme,
/// so an editor set to the other theme got the wrong ones, such as a grey that was nearly white in the light
/// theme. Here each brush comes from a hidden element in the window that takes it with {ThemeResource}, which
/// follows the window's theme, and set brushes change with it.
/// </summary>
internal static class Themed
{
    private static readonly ConditionalWeakTable<FrameworkElement, Dictionary<DependencyProperty, string>> Keys = [];
    private static readonly Dictionary<string, Border> Probes = [];
    private static Panel? _host;

    /// <summary>Gives the hidden panel the probes go in; it must be in the window, and stay collapsed.</summary>
    public static void UseHost(Panel host)
    {
        _host = host;
        Probes.Clear(); // those of a window closed before no longer follow the theme
    }

    /// <summary>Sets a brush property from a theme resource, and again whenever the element's theme changes.</summary>
    public static void Set(FrameworkElement element, DependencyProperty property, string key)
    {
        if (!Keys.TryGetValue(element, out var keys))
        {
            keys = [];
            Keys.Add(element, keys);
            // After the theme has changed everywhere, so the probes have their new brushes.
            element.ActualThemeChanged += (_, _) => element.DispatcherQueue.TryEnqueue(() => Apply(element, keys));
        }
        keys[property] = key;
        element.SetValue(property, Brush(key));
    }

    private static void Apply(FrameworkElement element, Dictionary<DependencyProperty, string> keys)
    {
        foreach (var (property, key) in keys)
            element.SetValue(property, Brush(key));
    }

    private static Brush Brush(string key)
    {
        if (_host is null)
            return (Brush)Application.Current.Resources[key];
        if (!Probes.TryGetValue(key, out var probe))
        {
            probe = (Border)XamlReader.Load($"<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Background=\"{{ThemeResource {key}}}\"/>");
            _host.Children.Add(probe);
            Probes[key] = probe;
        }
        return probe.Background;
    }
}
