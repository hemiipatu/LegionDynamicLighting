using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using LegionLightingProfiles.Core;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Draws a profile on the keyboard, animating its effects. Every key is a control: Tab
/// reaches the keyboard, the arrow keys move around it and Space selects.
/// </summary>
internal sealed partial class KeyboardView : UserControl
{
    private const double Edge = 12;
    // The glow is soft, so it is worked out small and stretched.
    private const int GlowPerKey = 8;

    private readonly Canvas _canvas = new() { TabFocusNavigation = KeyboardNavigationMode.Once };
    private readonly Border _deck = new() { Background = new SolidColorBrush(Stage.Deck), BorderBrush = new SolidColorBrush(Stage.Line), BorderThickness = new Thickness(1) };
    private readonly Image _glow = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    // Effects are drawn from WinUI's render event, at most this often, which gives a steady 33 frames a
    // second; a 33 ms timer gave about 23. The event makes WinUI render every frame, so it is only hooked while animating.
    private static readonly TimeSpan FrameGap = TimeSpan.FromMilliseconds(30);
    private TimeSpan _lastFrame;
    private bool _animating;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DrawnKeyboard _keyboard;
    private readonly List<LampView> _lamps = [];
    private readonly List<LampView> _lit;
    private readonly WriteableBitmap _glowBitmap;
    private readonly byte[] _glowPixels, _glowScratch;
    private readonly Rgb[] _colours;
    private ProfileDocument? _document;
    private EffectEngine? _engine;

    /// <summary>Raised when the selected keys or zones change.</summary>
    public event Action? SelectionChanged;

    public IEnumerable<LampView> Selection => _lamps.Where(l => l.IsSelected);

    /// <summary>Time spent on the UI thread working out and setting each animation frame, in milliseconds.</summary>
    public List<double> FrameTimes { get; } = [];

    public KeyboardView(KeyboardLayout layout)
    {
        _keyboard = new DrawnKeyboard(layout);
        _canvas.Children.Add(_deck);
        _canvas.Children.Add(_glow);
        // Reading order: along the back, the keys row by row, then the light bar.
        var rear = _keyboard.Zones.Where(z => z.Bounds.Y < 0).Select(z => new LampView(z));
        var front = _keyboard.Zones.Where(z => z.Bounds.Y >= 0).Select(z => new LampView(z));
        foreach (var lamp in rear.Concat(layout.Keys.Select(k => new LampView(k))).Concat(front))
        {
            _lamps.Add(lamp);
            _canvas.Children.Add(lamp);
            if (!lamp.CanLight)
                continue;
            lamp.PointerPressed += OnPointerPressed;
            lamp.KeyDown += OnLampKeyDown;
            lamp.SelectRequested += l => Select(new[] { l });
        }
        // The engine's order: the keys, then the zones as DrawnKeyboard lists them.
        _lit = [.. _lamps.Where(l => l.Key is not null), .. _keyboard.Zones.Select(z => _lamps.First(l => l.Zone == z))];
        _colours = new Rgb[_lit.Count];

        _glowBitmap = new WriteableBitmap((int)(_keyboard.Extent.W * GlowPerKey), (int)(_keyboard.Extent.H * GlowPerKey));
        _glow.Source = _glowBitmap;
        _glowPixels = new byte[_glowBitmap.PixelWidth * _glowBitmap.PixelHeight * 4];
        _glowScratch = new byte[_glowPixels.Length];

        // Dark whatever the window's theme, so focus rings and text suit the stage.
        RequestedTheme = ElementTheme.Dark;
        Content = new Border { Background = new SolidColorBrush(Stage.Back), CornerRadius = new CornerRadius(8), Child = _canvas };
        AutomationProperties.SetName(_canvas, "Keyboard");
        AutomationProperties.SetName(this, "Keyboard");
        IsTabStop = false;
        SizeChanged += (_, _) => ArrangeLamps();
        Unloaded += (_, _) => Animate(false);
        KeyDown += OnKeyDown;
    }

    public void Show(ProfileDocument? document, LightingProfile? profile)
    {
        Animate(false);
        _document = document;
        _engine = null;
        Select(Array.Empty<LampView>());
        if (profile is { Effects.Count: > 0 })
        {
            var (layout, positions) = _keyboard.Lamps();
            _engine = new EffectEngine(profile, layout, positions);
        }
        foreach (var lamp in _lamps)
            lamp.Description = Describe(lamp);
        Draw();
        // Animation follows Settings > Accessibility > Visual effects > Animation effects.
        if (_engine is { IsAnimated: true } && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            Animate(true);
    }

    /// <summary>As wide as there is room for, and only as tall as the drawing needs.</summary>
    protected override Size MeasureOverride(Size available)
    {
        var extent = _keyboard.Extent;
        var unit = Math.Min((available.Width - 2 * Edge) / extent.W, (available.Height - 2 * Edge) / extent.H);
        if (double.IsInfinity(unit))
            unit = 40;
        var size = new Size(double.IsInfinity(available.Width) ? extent.W * unit + 2 * Edge : available.Width, Math.Max(1, extent.H * unit + 2 * Edge));
        base.MeasureOverride(size);
        return size;
    }

    private string Describe(LampView lamp)
    {
        if (_document is not { } doc || !lamp.CanLight)
            return "";
        if (lamp.Zone is { } zone)
            return Stage.NameOf(doc.ColourOf(zone.Zone));
        var colour = Stage.NameOf(doc.ColourOf(lamp.Key!));
        return doc.GroupOf(lamp.Key!) is { } group ? $"{colour}, in group {group.Name}" : colour;
    }

    // ---- Drawing ----

    private void ArrangeLamps()
    {
        var extent = _keyboard.Extent;
        var unit = (float)Math.Max(1, Math.Min((ActualWidth - 2 * Edge) / extent.W, (ActualHeight - 2 * Edge) / extent.H));
        var origin = new Point((ActualWidth - extent.W * unit) / 2 - extent.X * unit, (ActualHeight - extent.H * unit) / 2 - extent.Y * unit);
        void Place(FrameworkElement element, KeyRect r)
        {
            element.Width = r.W * unit;
            element.Height = r.H * unit;
            Canvas.SetLeft(element, origin.X + r.X * unit);
            Canvas.SetTop(element, origin.Y + r.Y * unit);
        }
        const float Pad = DrawnKeyboard.DeckPad;
        Place(_deck, new KeyRect(-Pad, -Pad, _keyboard.Layout.Width + 2 * Pad, _keyboard.Layout.Height + 2 * Pad));
        _deck.CornerRadius = new CornerRadius(unit * 0.22);
        Place(_glow, extent);
        foreach (var lamp in _lamps)
            lamp.Arrange(unit, origin);
    }

    private void Animate(bool on)
    {
        if (on == _animating)
            return;
        _animating = on;
        if (on)
            CompositionTarget.Rendering += OnRendering;
        else
            CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = _clock.Elapsed;
        if (now - _lastFrame < FrameGap)
            return;
        _lastFrame = now;
        Draw();
        if (FrameTimes.Count < 10_000)
            FrameTimes.Add((_clock.Elapsed - now).TotalMilliseconds);
    }

    private void Draw()
    {
        if (_engine is not null)
        {
            _engine.Frame(_clock.Elapsed.TotalSeconds).CopyTo(_colours, 0);
        }
        else
        {
            for (var i = 0; i < _lit.Count; i++)
                _colours[i] = _document is null ? Rgb.Black : _lit[i].Zone is { } z ? _document.ColourOf(z.Zone) : _document.ColourOf(_lit[i].Key!);
        }
        var brightness = _document?.Brightness ?? 1;
        for (var i = 0; i < _lit.Count; i++)
            _lit[i].Show(_colours[i], brightness);
        DrawGlow(brightness);
    }

    /// <summary>The light spilling onto the deck: each lit lamp's colour, drawn small and blurred.</summary>
    private void DrawGlow(double brightness)
    {
        Array.Clear(_glowPixels);
        int w = _glowBitmap.PixelWidth, h = _glowBitmap.PixelHeight;
        for (var i = 0; i < _lit.Count; i++)
        {
            if (_colours[i].IsOff)
                continue;
            var c = Stage.Lit(_colours[i], brightness);
            var r = _lit[i].Bounds;
            var alpha = _lit[i].Zone is null ? 110 : 140;
            int x0 = Math.Max(0, (int)((r.X - _keyboard.Extent.X) * GlowPerKey)), x1 = Math.Min(w, (int)((r.X + r.W - _keyboard.Extent.X) * GlowPerKey));
            int y0 = Math.Max(0, (int)((r.Y - _keyboard.Extent.Y) * GlowPerKey)), y1 = Math.Min(h, (int)((r.Y + r.H - _keyboard.Extent.Y) * GlowPerKey));
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    var p = (y * w + x) * 4; // premultiplied BGRA
                    _glowPixels[p] = (byte)(c.B * alpha / 255);
                    _glowPixels[p + 1] = (byte)(c.G * alpha / 255);
                    _glowPixels[p + 2] = (byte)(c.R * alpha / 255);
                    _glowPixels[p + 3] = (byte)alpha;
                }
            }
        }
        for (var pass = 0; pass < 2; pass++)
        {
            BoxBlur(_glowPixels, _glowScratch, w, h, 2, horizontal: true);
            BoxBlur(_glowScratch, _glowPixels, w, h, 2, horizontal: false);
        }
        using (var stream = _glowBitmap.PixelBuffer.AsStream())
            stream.Write(_glowPixels);
        _glowBitmap.Invalidate();
    }

    private static void BoxBlur(byte[] src, byte[] dst, int width, int height, int radius, bool horizontal)
    {
        var lines = horizontal ? height : width;
        var length = horizontal ? width : height;
        var step = (horizontal ? 1 : width) * 4;
        var div = 2 * radius + 1;
        for (var line = 0; line < lines; line++)
        {
            var first = line * (horizontal ? width : 1) * 4;
            for (var c = first; c < first + 4; c++)
            {
                var sum = 0;
                for (var i = 0; i <= radius && i < length; i++)
                    sum += src[c + i * step];
                for (var i = 0; i < length; i++)
                {
                    dst[c + i * step] = (byte)(sum / div);
                    if (i + radius + 1 < length)
                        sum += src[c + (i + radius + 1) * step];
                    if (i - radius >= 0)
                        sum -= src[c + (i - radius) * step];
                }
            }
        }
    }

    // ---- Selecting ----

    public void Select(IReadOnlyCollection<LampView> lamps)
    {
        foreach (var lamp in _lamps)
            lamp.IsSelected = lamps.Contains(lamp);
        SelectionChanged?.Invoke();
    }

    public LampView? Find(string keyOrZone) =>
        _lamps.FirstOrDefault(l => string.Equals(l.Key ?? l.Title, keyOrZone, StringComparison.OrdinalIgnoreCase));

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void Toggle(LampView lamp)
    {
        lamp.IsSelected = !lamp.IsSelected;
        SelectionChanged?.Invoke();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var lamp = (LampView)sender;
        lamp.Focus(FocusState.Pointer);
        if (IsDown(VirtualKey.Control))
            Toggle(lamp);
        else
            Select(new[] { lamp });
        e.Handled = true;
    }

    private void OnLampKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var lamp = (LampView)sender;
        var next = e.Key switch
        {
            VirtualKey.Left => Neighbour(lamp, -1, 0),
            VirtualKey.Right => Neighbour(lamp, 1, 0),
            VirtualKey.Up => Neighbour(lamp, 0, -1),
            VirtualKey.Down => Neighbour(lamp, 0, 1),
            _ => null,
        };
        if (next is not null)
            next.Focus(FocusState.Keyboard);
        else if (e.Key == VirtualKey.Space)
            Toggle(lamp);
        else if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down))
            return;
        e.Handled = true;
    }

    /// <summary>
    /// The nearest lamp in a direction: in the next row or column along, the one closest across.
    /// WinUI's own arrow navigation skips rows, because the keys in each row are offset.
    /// </summary>
    private LampView? Neighbour(LampView from, int dx, int dy)
    {
        static double Gap(double a, double aSize, double b, double bSize) => Math.Max(0, Math.Max(b - (a + aSize), a - (b + bSize)));
        var f = from.Bounds;
        double fx = f.X + f.W / 2, fy = f.Y + f.H / 2;
        return _lit.Where(l => l != from)
            .Select(l => (Lamp: l, B: l.Bounds, Along: (l.Bounds.X + l.Bounds.W / 2 - fx) * dx + (l.Bounds.Y + l.Bounds.H / 2 - fy) * dy))
            .Where(c => c.Along > 0.01)
            .Select(c => (c.Lamp,
                Ahead: dx != 0 ? Gap(f.X, f.W, c.B.X, c.B.W) : Gap(f.Y, f.H, c.B.Y, c.B.H),
                Across: dx != 0 ? Gap(f.Y, f.H, c.B.Y, c.B.H) : Gap(f.X, f.W, c.B.X, c.B.W),
                Centre: dx != 0 ? Math.Abs(c.B.Y + c.B.H / 2 - fy) : Math.Abs(c.B.X + c.B.W / 2 - fx)))
            // Left and right stay in the row; up and down take the nearest row, then the closest key in it.
            .Where(c => dx == 0 || c.Across < 0.01 && c.Centre < 0.8)
            .OrderBy(c => Math.Round(c.Ahead, 1)).ThenBy(c => c.Centre)
            .Select(c => c.Lamp).FirstOrDefault();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
            Select(Array.Empty<LampView>());
        else if (e.Key == VirtualKey.A && IsDown(VirtualKey.Control))
            Select(_lamps.Where(l => l.Key is not null).ToArray());
        else
            return;
        e.Handled = true;
    }
}
