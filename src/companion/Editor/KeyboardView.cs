using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using LegionLightingProfiles.Core;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Draws a profile on the keyboard, animating its effects, and paints and selects on it.
/// With the mouse: click or drag paints, right-click or drag resets to the base colour,
/// Alt+click picks up a colour, and Ctrl or select mode selects, with a box when dragging.
/// With the keyboard: Tab reaches it, the arrow keys move around it, Space paints or
/// selects, Enter picks up a colour and Delete resets.
/// </summary>
internal sealed partial class KeyboardView : UserControl
{
    private const double Edge = 12;
    // The glow is soft, so it is worked out small and stretched.
    private const int GlowPerKey = 8;

    private readonly Canvas _canvas = new();
    private readonly Border _deck = new() { Background = new SolidColorBrush(Stage.Deck), BorderBrush = new SolidColorBrush(Stage.Line), BorderThickness = new Thickness(1) };
    private readonly Image _glow = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    // Effects are drawn from WinUI's render event, at most this often, which gives a steady 33 frames a
    // second; a 33 ms timer gave about 23. The event makes WinUI render every frame, so it is only hooked while animating.
    private static readonly TimeSpan FrameGap = TimeSpan.FromMilliseconds(30);
    private TimeSpan _lastFrame;
    private bool _animating;
    private readonly DrawnKeyboard _keyboard;
    private readonly List<LampView> _lamps = [];
    private readonly List<LampView> _lit;
    private readonly WriteableBitmap _glowBitmap;
    private readonly byte[] _glowPixels, _glowScratch;
    private readonly Rgb[] _colours;
    private ProfileDocument? _document;
    private EffectEngine? _engine;
    private string _path = "";
    private (ILampLayout Layout, (float X, float Y)[] Positions)? _engineLamps;
    private float _unit = 1;
    private bool _picture;
    private Point _origin;

    private enum Gesture { None, Paint, Reset, Select }

    private Gesture _gesture;
    private Point _from, _last;
    private LampView? _hot;
    private readonly HashSet<object> _touched = [], _changed = []; // lamps passed over, and those that changed colour
    private HashSet<LampView> _selectedBefore = [];
    private readonly Rectangle _box = new()
    {
        Stroke = new SolidColorBrush(Stage.Selection), StrokeDashArray = [3, 2], Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(36, 255, 255, 255)),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    /// <summary>The key or zone under the mouse, or null.</summary>
    public LampView? Hot => _hot;

    /// <summary>The colour painting uses.</summary>
    public Rgb PaintColour { get; set; } = new(255, 255, 255);

    /// <summary>When on, clicking, dragging and Space select instead of painting.</summary>
    public bool SelectMode { get; set; }

    /// <summary>What is drawn of a profile, such as it without the layers hidden while editing.</summary>
    public Func<ProfileDocument, ProfileDocument> View { get; set; } = d => d;

    /// <summary>Raised when the selected keys or zones change.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when a drag across the keys ends, so work put off during it can be done.</summary>
    public event Action? GestureEnded;

    /// <summary>While a drag across the keys is selecting or painting them.</summary>
    public bool InGesture => _gesture != Gesture.None;

    /// <summary>Raised when a click, drag or key press has changed the profile, with what it did, for example "Paint W".</summary>
    public event Action<string>? Edited;

    /// <summary>Raised when Alt+click or Enter picks a key or zone, to open what colours it.</summary>
    public event Action<LampView>? Picked;

    /// <summary>Ctrl+click on a key or zone, before the selection changes; returns true when the click was used for something else.</summary>
    public Func<LampView, bool>? CtrlClicked { get; set; }

    /// <summary>Raised by a right-click on a key or zone in select mode, with where it was on the keyboard, for its menu.</summary>
    public event Action<LampView, UIElement, Point>? MenuWanted;

    /// <summary>Delete on a key, or on the selection it is in: they are to go back to the base colour.</summary>
    public event Action<IReadOnlyList<LampView>>? ResetWanted;

    /// <summary>Raised with the key or zone under the mouse, or null.</summary>
    public event Action<LampView?>? HotChanged;

    /// <summary>The key or zone the focus was moved to with the keyboard, or null.</summary>
    public LampView? Focused { get; private set; }

    /// <summary>Raised when that changes.</summary>
    public event Action? FocusedChanged;

    /// <summary>Raised each time the drawing changes, also part way through a drag, with the profile shown.</summary>
    public event Action<ProfileDocument?>? Drawn;

    public IEnumerable<LampView> Selection => _lamps.Where(l => l.IsSelected);

    /// <summary>Time spent on the UI thread working out and setting each animation frame, in milliseconds.</summary>
    public List<double> FrameTimes { get; } = [];

    /// <summary>The Windows layout the keys are named for.</summary>
    public KeyboardLayout Layout { get; }

    public KeyboardView(KeyboardLayout layout)
    {
        Layout = layout;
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
            lamp.KeyDown += OnLampKeyDown;
            lamp.GotFocus += (_, _) =>
            {
                // Tab comes back to the key last used, as it does in a list.
                foreach (var other in _lamps)
                    other.IsTabStop = other == lamp;
                SetFocused(lamp.FocusState == FocusState.Keyboard ? lamp : null);
            };
            lamp.LostFocus += (_, _) => SetFocused(null);
            lamp.IsTabStop = _lamps.Count == 1;
            lamp.InvokeRequested += Act;
            lamp.SelectRequested += l => Select(new[] { l });
            lamp.SelectionChangeRequested += (l, on) => Select(on ? Selection.Append(l).ToArray() : [.. Selection.Where(o => o != l)]);
        }
        _canvas.Children.Add(_box);
        // The engine's order: the keys (Fn too), then the zones as DrawnKeyboard lists them.
        _lit = [.. _lamps.Where(l => l.Zone is null), .. _keyboard.Zones.Select(z => _lamps.First(l => l.Zone == z))];
        _colours = new Rgb[_lit.Count];

        _glowBitmap = new WriteableBitmap((int)(_keyboard.Extent.W * GlowPerKey), (int)(_keyboard.Extent.H * GlowPerKey));
        _glow.Source = _glowBitmap;
        _glowPixels = new byte[_glowBitmap.PixelWidth * _glowBitmap.PixelHeight * 4];
        _glowScratch = new byte[_glowPixels.Length];

        // Dark whatever the window's theme, so focus rings and text suit the stage.
        RequestedTheme = ElementTheme.Dark;
        var stage = new Border { Background = new SolidColorBrush(Stage.Back), CornerRadius = new CornerRadius(8), Child = _canvas };
        Content = stage;
        stage.PointerPressed += OnPointerPressed;
        stage.PointerMoved += OnPointerMoved;
        stage.PointerReleased += (_, e) =>
        {
            // The last move can be left out when the mouse is quick, so the drag ends where it was let go.
            MoveTo(e.GetCurrentPoint(_canvas).Position);
            stage.ReleasePointerCapture(e.Pointer);
        };
        stage.PointerCaptureLost += (_, _) => EndGesture();
        stage.PointerExited += (_, _) => SetHot(null);
        AutomationProperties.SetName(this, "Keyboard");
        AutomationProperties.SetHelpText(this, "The arrow keys move around it. Space paints a key, or selects it in select mode. Enter picks up its colour and Delete resets it.");
        IsTabStop = false;
        SizeChanged += (_, _) => ArrangeLamps();
        Unloaded += (_, _) => Animate(false);
        KeyDown += OnKeyDown;
        // Ripple and Reactive follow keys pressed here, as they do on the real keyboard. Nothing is kept of what is typed.
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (!e.KeyStatus.WasKeyDown)
                _engine?.Press((ushort)e.Key, Stopwatch.GetElapsedTime(0).TotalSeconds);
        }), true);
    }

    /// <summary>Shows another profile, with nothing selected.</summary>
    public void Show(ProfileDocument? document, string path)
    {
        _gesture = Gesture.None;
        _path = path;
        _document = document is null ? null : View(document);
        Refresh();
        Select([]);
    }

    /// <summary>Makes it a picture only: no clicks, no focus, and one name for screen readers.</summary>
    public void ShowOnly()
    {
        _picture = true;
        IsHitTestVisible = false;
        foreach (var lamp in _lamps)
        {
            lamp.IsTabStop = false;
            AutomationProperties.SetAccessibilityView(lamp, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        }
    }

    /// <summary>Draws the same profile again after it changed; after an undo it is another document.</summary>
    public void Refresh(ProfileDocument? document)
    {
        _document = document is null ? null : View(document);
        Refresh();
    }

    private void Refresh()
    {
        foreach (var lamp in _lamps)
            lamp.Description = Describe(lamp);
        ShowColours();
    }

    private void ShowColours()
    {
        _engine = null;
        if (_document is { Effects.Count: > 0 } doc)
        {
            try
            {
                var (layout, positions) = _engineLamps ??= _keyboard.Lamps();
                _engine = new EffectEngine(doc.ToLightingProfile(_path), layout, positions);
            }
            catch (ProfileException)
            {
                // Shown without its effects; the window says what is wrong.
            }
        }
        Draw();
        Drawn?.Invoke(_document);
        // Animation follows Settings > Accessibility > Visual effects > Animation effects.
        Animate(_engine is { IsAnimated: true } && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled);
    }

    /// <summary>
    /// Only as large as the drawing needs: as wide as there is room for, unless the height limits it,
    /// when the box is no wider than the keyboard rather than leaving empty space either side.
    /// </summary>
    protected override Size MeasureOverride(Size available)
    {
        var extent = _keyboard.Extent;
        var unit = Math.Min((available.Width - 2 * Edge) / extent.W, (available.Height - 2 * Edge) / extent.H);
        if (double.IsInfinity(unit))
            unit = 40;
        var size = new Size(Math.Min(available.Width, extent.W * unit + 2 * Edge), Math.Max(1, extent.H * unit + 2 * Edge));
        base.MeasureOverride(size);
        return size;
    }

    private string Describe(LampView lamp)
    {
        if (!lamp.CanLight)
            return "lit in the base colour, as it cannot have a colour of its own";
        if (_document is not { } doc)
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
        _unit = unit;
        _origin = origin;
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
        var now = Stopwatch.GetElapsedTime(0);
        if (now - _lastFrame < FrameGap)
            return;
        _lastFrame = now;
        Draw();
        if (FrameTimes.Count < 10_000)
            FrameTimes.Add((Stopwatch.GetElapsedTime(0) - now).TotalMilliseconds);
    }

    private void Draw()
    {
        if (_engine is not null)
        {
            _engine.Frame(Stopwatch.GetElapsedTime(0).TotalSeconds).CopyTo(_colours, 0);
        }
        else
        {
            for (var i = 0; i < _lit.Count; i++)
                _colours[i] = _document is null ? Rgb.Black : _lit[i].Zone is { } z ? _document.ColourOf(z.Zone)
                    : _lit[i].Key is { } key ? _document.ColourOf(key) : _document.Base;
        }
        var brightness = _document?.Brightness ?? 1;
        for (var i = 0; i < _lit.Count; i++)
            _lit[i].Show(_colours[i], brightness);
        if (!Stage.Contrast)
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
        var changed = false;
        var added = 0;
        foreach (var lamp in _lamps)
        {
            var selected = lamp.CanLight && lamps.Contains(lamp);
            changed |= selected != lamp.IsSelected;
            if (selected && !lamp.IsSelected && !_picture)
                Motion.FadeIn(lamp.SelectionOutline, TimeSpan.FromMilliseconds(Math.Min(added++ * 8, 150))); // a few milliseconds apart along a drag
            lamp.IsSelected = selected;
        }
        if (changed)
            SelectionChanged?.Invoke();
    }

    /// <summary>The lamps of these keys, by profile name. A key the drawing does not have is left out.</summary>
    public IEnumerable<LampView> Find(IEnumerable<string> keys)
    {
        var names = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _lamps.Where(l => l.Key is not null && names.Contains(ProfileDocument.Canonical(l.Key) ?? l.Key)).ToArray();
    }

    /// <summary>Every key and zone that can be lit.</summary>
    public IEnumerable<LampView> Lamps => _lamps.Where(l => l.CanLight).ToArray();

    /// <summary>The light bar, vents and logo.</summary>
    public IEnumerable<LampView> ZoneLamps => _lamps.Where(l => l.Zone is not null && l.CanLight).ToArray();

    public LampView? Find(string keyOrZone) =>
        _lamps.FirstOrDefault(l => string.Equals(l.Key ?? l.Title, keyOrZone, StringComparison.OrdinalIgnoreCase));

    public static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void Toggle(LampView lamp)
    {
        lamp.IsSelected = !lamp.IsSelected;
        SelectionChanged?.Invoke();
    }

    private LampView? Hit(Point p)
    {
        double x = (p.X - _origin.X) / _unit, y = (p.Y - _origin.Y) / _unit;
        return _lit.FirstOrDefault(l => l.Contains(x, y));
    }

    /// <summary>Moves the focus to the key last used, or the first.</summary>
    public void FocusLamp() => _lit.FirstOrDefault(l => l.IsTabStop)?.Focus(FocusState.Keyboard);

    private static void FocusOn(LampView lamp, FocusState how)
    {
        lamp.IsTabStop = true; // or it cannot take the focus
        lamp.Focus(how);
    }

    private void SetFocused(LampView? lamp)
    {
        if (lamp == Focused)
            return;
        Focused = lamp;
        FocusedChanged?.Invoke();
    }

    private void SetHot(LampView? lamp)
    {
        if (lamp == _hot)
            return;
        _hot?.IsHot = false;
        _hot = lamp;
        lamp?.IsHot = true;
        HotChanged?.Invoke(lamp);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_document is null || _gesture != Gesture.None)
            return;
        var point = e.GetCurrentPoint(_canvas);
        var right = point.Properties.IsRightButtonPressed;
        if (right && SelectMode)
        {
            // Selecting has no use for a right-drag; a right-click opens the key's menu.
            if (Hit(point.Position) is { } clicked)
            {
                e.Handled = true;
                FocusOn(clicked, FocusState.Pointer);
                MenuWanted?.Invoke(clicked, _canvas, point.Position);
            }
            return;
        }
        if (!right && !point.Properties.IsLeftButtonPressed)
            return;
        e.Handled = true;
        var hit = Hit(point.Position);
        if (hit is not null)
            FocusOn(hit, FocusState.Pointer);
        if (!right && e.KeyModifiers.HasFlag(VirtualKeyModifiers.Menu))
        {
            if (hit is not null)
                Picked?.Invoke(hit);
            return;
        }
        var add = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control);
        if (!right && add && hit is not null && CtrlClicked?.Invoke(hit) == true)
            return;
        _from = _last = point.Position;
        _touched.Clear();
        _changed.Clear();
        if (!right && (SelectMode || add))
        {
            // Ctrl keeps what was selected, and takes out a key clicked again.
            _gesture = Gesture.Select;
            var selected = add ? Selection.ToHashSet() : [];
            if (hit is not null && !selected.Remove(hit))
                selected.Add(hit);
            _selectedBefore = selected;
            Select(selected);
        }
        else
        {
            _gesture = right ? Gesture.Reset : Gesture.Paint;
            if (hit is null && !right)
                Select([]); // a click on the empty deck
            else
                Paint(hit);
        }
        ((UIElement)sender).CapturePointer(e.Pointer);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var position = e.GetCurrentPoint(_canvas).Position;
        SetHot(_document is null ? null : Hit(position));
        // Newest first: the positions Windows bundled into this move, so a quick curve keeps its shape.
        if (_gesture is Gesture.Paint or Gesture.Reset)
        {
            foreach (var point in e.GetIntermediatePoints(_canvas).Reverse())
                MoveTo(point.Position);
        }
        MoveTo(position);
    }

    private void MoveTo(Point position)
    {
        if (_gesture == Gesture.None)
            return;
        if (_gesture == Gesture.Select)
        {
            SelectBox(position);
            return;
        }
        // Along the line from the last point, so a fast drag does not skip keys.
        double dx = position.X - _last.X, dy = position.Y - _last.Y;
        var steps = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / Math.Max(1, _unit * 0.25));
        for (var i = 1; i <= steps; i++)
            Paint(Hit(new Point(_last.X + dx * i / steps, _last.Y + dy * i / steps)));
        _last = position;
    }

    private void SelectBox(Point to)
    {
        double x0 = Math.Min(_from.X, to.X), x1 = Math.Max(_from.X, to.X), y0 = Math.Min(_from.Y, to.Y), y1 = Math.Max(_from.Y, to.Y);
        if (_box.Visibility == Visibility.Collapsed && x1 - x0 < 4 && y1 - y0 < 4)
            return;
        _box.Visibility = Visibility.Visible;
        Canvas.SetLeft(_box, x0);
        Canvas.SetTop(_box, y0);
        _box.Width = x1 - x0;
        _box.Height = y1 - y0;
        double left = (x0 - _origin.X) / _unit, right = (x1 - _origin.X) / _unit, top = (y0 - _origin.Y) / _unit, bottom = (y1 - _origin.Y) / _unit;
        Select(_lit.Where(l => _selectedBefore.Contains(l)
            || l.Bounds.X < right && l.Bounds.X + l.Bounds.W > left && l.Bounds.Y < bottom && l.Bounds.Y + l.Bounds.H > top).ToHashSet());
    }

    /// <summary>Ends a click or drag, however it ended, as one step to undo.</summary>
    public void EndGesture()
    {
        var gesture = _gesture;
        _gesture = Gesture.None;
        _box.Visibility = Visibility.Collapsed;
        if (gesture is Gesture.Paint or Gesture.Reset && _changed.Count > 0)
            Edited?.Invoke(StepName(gesture));
        if (gesture != Gesture.None)
            GestureEnded?.Invoke();
    }

    private string StepName(Gesture gesture)
    {
        var what = _changed.Count == 1
            ? _changed.First() is LightingZone z ? LightingZones.DisplayName(z) : _lamps.First(l => l.Key == (string)_changed.First()).Title
            : _changed.All(c => c is string) ? $"{_changed.Count} keys" : $"{_changed.Count} keys and zones";
        return $"{(gesture == Gesture.Reset ? "Reset" : "Paint")} {what}";
    }

    private Rgb ColourOf(LampView lamp) => lamp.Zone is { } z ? _document!.ColourOf(z.Zone) : _document!.ColourOf(lamp.Key!);

    private void Paint(LampView? lamp)
    {
        if (_document is null || lamp is null)
            return;
        // Both vents are one zone, and both Enter keys one key.
        object target = lamp.Zone is { } z ? z.Zone : lamp.Key!;
        if (!_touched.Add(target))
            return;
        var colour = _gesture == Gesture.Reset ? _document.Base : PaintColour;
        if (ColourOf(lamp) == colour)
            return;
        if (lamp.Zone is { } zone)
            _document.Paint(zone.Zone, colour);
        else
            _document.Paint(lamp.Key!, colour);
        _changed.Add(target);
        ShowColours();
        foreach (var l in _lamps.Where(l => lamp.Zone is null ? l.Key == lamp.Key : l.Zone?.Zone == lamp.Zone.Zone))
            l.Description = Describe(l);
    }

    /// <summary>Paints or resets lamps from the keyboard, as one step.</summary>
    private void PaintNow(Gesture gesture, IEnumerable<LampView> lamps)
    {
        if (_gesture != Gesture.None)
            return; // the mouse is in the middle of a drag
        _touched.Clear();
        _changed.Clear();
        _gesture = gesture;
        foreach (var lamp in lamps)
            Paint(lamp);
        EndGesture();
    }

    /// <summary>What Space does: paints a lamp or, in select mode, selects it.</summary>
    private void Act(LampView lamp)
    {
        if (_document is null)
            return;
        if (SelectMode)
            Toggle(lamp);
        else
            PaintNow(Gesture.Paint, new[] { lamp });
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
            FocusOn(next, FocusState.Keyboard);
        else if (e.Key == VirtualKey.Space && _document is not null && IsDown(VirtualKey.Control))
        {
            if (CtrlClicked?.Invoke(lamp) != true)
                Toggle(lamp);
        }
        else if (e.Key == VirtualKey.Application || e.Key == VirtualKey.F10 && IsDown(VirtualKey.Shift))
        {
            if (_document is null || !SelectMode)
                return;
            MenuWanted?.Invoke(lamp, _canvas, lamp.TransformToVisual(_canvas).TransformPoint(new Point(lamp.ActualWidth / 2, lamp.ActualHeight / 2)));
        }
        else if (e.Key == VirtualKey.Space)
            Act(lamp);
        else if (e.Key == VirtualKey.Enter && _document is not null)
            Picked?.Invoke(lamp);
        else if (e.Key == VirtualKey.Delete)
            ResetWanted?.Invoke(lamp.IsSelected ? [.. Selection] : new[] { lamp });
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
            Select([]);
        else if (e.Key == VirtualKey.A && IsDown(VirtualKey.Control))
            SelectAllKeys();
        else
            return;
        e.Handled = true;
    }

    public void SelectAllKeys()
    {
        if (_document is not null)
            Select(_lamps.Where(l => l.Key is not null).ToArray());
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>A list of keys and zones, of which several can be selected.</summary>
    private sealed partial class Peer(KeyboardView owner) : FrameworkElementAutomationPeer(owner), ISelectionProvider
    {
        private KeyboardView View => (KeyboardView)Owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetClassNameCore() => "Keyboard";
        protected override object? GetPatternCore(PatternInterface pattern) =>
            pattern == PatternInterface.Selection ? this : base.GetPatternCore(pattern);

        public bool CanSelectMultiple => true;
        public bool IsSelectionRequired => false;
        public IRawElementProviderSimple[] GetSelection() => [.. View.Selection.Select(l => ProviderFromPeer(CreatePeerForElement(l)))];
    }
}
