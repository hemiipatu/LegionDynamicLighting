using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The editor's own small animations, timed as WinUI's are (83, 167 and 250 ms). Each shows
/// what changed and none loops. With Windows' Animation effects off, they all end at once.
/// </summary>
internal static class Motion
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(83), Normal = TimeSpan.FromMilliseconds(167), Slow = TimeSpan.FromMilliseconds(250);

    private static readonly Windows.UI.ViewManagement.UISettings Settings = new();

    /// <summary>Whether Windows' Animation effects setting is on, read each time as it can change.</summary>
    public static bool On => Settings.AnimationsEnabled;

    private static readonly EasingFunctionBase Decelerate = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Fades something in, after a delay, as a selection outline appears.</summary>
    public static void FadeIn(UIElement element, TimeSpan delay)
    {
        if (!On)
        {
            element.Opacity = 1;
            return;
        }
        element.Opacity = 0;
        Run(element, "Opacity", (0, 0), (delay.TotalMilliseconds, 0), (delay.TotalMilliseconds + Fast.TotalMilliseconds, 1));
    }

    /// <summary>A small shake from side to side, for something that refused a change.</summary>
    public static void Shake(UIElement element)
    {
        if (!On)
            return;
        var move = Move(element);
        Run(move, "X", (0, 0), (50, -5), (110, 5), (170, -3), (230, 3), (290, 0));
    }

    /// <summary>One pulse, larger then back, so a change of state is noticed. It never repeats.</summary>
    public static void Pulse(UIElement element)
    {
        if (!On)
            return;
        var scale = Scale(element);
        Run(scale, "ScaleX", (0, 1), (Normal.TotalMilliseconds, 1.8), (2 * Slow.TotalMilliseconds, 1));
        Run(scale, "ScaleY", (0, 1), (Normal.TotalMilliseconds, 1.8), (2 * Slow.TotalMilliseconds, 1));
    }

    /// <summary>A page rises into place.</summary>
    public static void Rise(UIElement element)
    {
        if (!On)
            return;
        var move = Move(element);
        Run(move, "Y", (0, 24), (Slow.TotalMilliseconds, 0));
        Run(element, "Opacity", (0, 0), (Normal.TotalMilliseconds, 1));
    }

    /// <summary>Something new slides in from the left, as an update that appears.</summary>
    public static void SlideIn(UIElement element)
    {
        if (!On)
            return;
        var move = Move(element);
        Run(move, "X", (0, -16), (Slow.TotalMilliseconds, 0));
        Run(element, "Opacity", (0, 0), (Slow.TotalMilliseconds, 1));
    }

    /// <summary>
    /// A row coming into view: its parts slide in from the right and fade in, one just after another,
    /// as WinUI's own entrance does for a list.
    /// </summary>
    public static void Enter(IEnumerable<UIElement> parts)
    {
        var i = 0;
        foreach (var part in parts)
        {
            if (!On)
            {
                part.Opacity = 1;
                continue;
            }
            var delay = Math.Min(i++ * 20, 240);
            part.Opacity = 0;
            Run(Move(part), "X", (0, 40), (delay, 40), (delay + 300, 0));
            Run(part, "Opacity", (0, 0), (delay, 0), (delay + Normal.TotalMilliseconds, 1));
        }
    }

    /// <summary>
    /// Moves something up or down to a place, quickly, as a layer row making room for one dragged
    /// past it. It can be sent somewhere else at once, mid-way.
    /// </summary>
    public static void SlideTo(UIElement element, double y)
    {
        var move = Move(element);
        if (move.Y == y)
            return;
        var from = move.Y;
        move.Y = y;
        if (!On)
            return;
        // Runs from where it was, then stops, leaving the value set here, which can be changed again.
        var slide = new DoubleAnimation { From = from, To = y, Duration = Fast, FillBehavior = FillBehavior.Stop, EasingFunction = Decelerate };
        Storyboard.SetTarget(slide, move);
        Storyboard.SetTargetProperty(slide, "Y");
        var story = new Storyboard();
        story.Children.Add(slide);
        story.Begin();
    }

    /// <summary>A glow over something just made, which fades away: the layer that was added.</summary>
    public static void Glow(UIElement glow)
    {
        glow.Opacity = 0;
        if (!On)
            return;
        Run(glow, "Opacity", (0, 0), (Slow.TotalMilliseconds, 0.45), (900, 0.45), (1400, 0));
    }

    /// <summary>
    /// Reveals a picture from left to right, as colours being written across the keyboard's
    /// memory. Takes about as long as a save does.
    /// </summary>
    public static void Sweep(FrameworkElement element)
    {
        if (!On || element.ActualWidth <= 0)
            return;
        var shift = new TranslateTransform { X = -element.ActualWidth };
        element.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight + 1), Transform = shift };
        var story = Run(shift, "X", (0, -element.ActualWidth), (700, 0));
        story.Completed += (_, _) => element.Clip = null;
    }

    /// <summary>The element's own move, made the first time it is needed.</summary>
    public static TranslateTransform Move(UIElement element) =>
        element.RenderTransform as TranslateTransform ?? (TranslateTransform)(element.RenderTransform = new TranslateTransform());

    private static ScaleTransform Scale(UIElement element)
    {
        if (element.RenderTransform is ScaleTransform scale)
            return scale;
        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        return (ScaleTransform)(element.RenderTransform = new ScaleTransform());
    }

    /// <summary>Plays key frames (milliseconds, value) on one property.</summary>
    private static Storyboard Run(DependencyObject target, string property, params (double At, double Value)[] frames)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        foreach (var (at, value) in frames)
            animation.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(at)), Value = value, EasingFunction = Decelerate });
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        var story = new Storyboard();
        story.Children.Add(animation);
        story.Begin();
        return story;
    }
}
