using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// One key or zone panel: a real control, so it takes focus, shows the Windows focus
/// ring and is read out by screen readers.
/// </summary>
internal sealed partial class LampView : UserControl
{
    private const float KeyGap = 0.08f, ZoneGap = 0.02f;

    private readonly IReadOnlyList<KeyRect> _parts;
    private readonly XamlPath _cap = new() { StrokeThickness = 1 };
    private readonly XamlPath _outline = new() { Stroke = new SolidColorBrush(Stage.Selection), Fill = Stage.Contrast ? null : new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), StrokeThickness = Stage.Contrast ? 4 : 2, StrokeDashArray = [3, 2], Visibility = Visibility.Collapsed };
    private readonly TextBlock _legend = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight, IsTextScaleFactorEnabled = false }; // it has to fit the key, which grows with the window
    private readonly Border _legendBox = new();
    private readonly SolidColorBrush? _label; // behind the name in a contrast theme
    private readonly SolidColorBrush _fill = new(Stage.Cap), _edge = new(Stage.Line), _ink = new(Stage.Muted);
    private SolidColorBrush HotEdge => field ??= new SolidColorBrush(Stage.Text);
    private Color? _shown;
    private bool _known;

    /// <summary>The profile key name, or null for a zone or a key Windows cannot light (Fn).</summary>
    public string? Key { get; }
    public ZonePart? Zone { get; }
    public string Title { get; }
    public KeyRect Bounds { get; }
    public bool CanLight => Key is not null || Zone is not null;

    /// <summary>What a screen reader says after the name: colour and group.</summary>
    public string Description
    {
        get;
        set
        {
            if (value == field)
                return;
            var old = SpokenName;
            field = value;
            // Read out when the focused key is painted.
            if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, old, SpokenName);
        }
    } = "";

    public string SpokenName => Description.Length == 0 ? Title : $"{Title}, {Description}";

    /// <summary>True while the mouse is over the lamp, which brightens its edge.</summary>
    public bool IsHot
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            _cap.Stroke = value ? HotEdge : _edge;
            _cap.StrokeThickness = value ? 2 : 1;
        }
    }

    /// <summary>The selection outline, for fading it in.</summary>
    public UIElement SelectionOutline => _outline;

    public bool IsSelected
    {
        get => _outline.Visibility == Visibility.Visible;
        set
        {
            if (value == IsSelected)
                return;
            _outline.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (_label is not null)
            {
                _label.Color = value ? Stage.Selection : Stage.Back;
                _legend.Foreground = value ? new SolidColorBrush(Stage.SelectionText) : _ink;
            }
            if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !value, value);
        }
    }

    /// <summary>Raised when a screen reader asks for what Space does: to paint it or, in select mode, select it.</summary>
    public event Action<LampView>? InvokeRequested;

    /// <summary>Raised when a screen reader asks for this lamp to be selected.</summary>
    public event Action<LampView>? SelectRequested;

    /// <summary>Raised when a screen reader asks for this lamp to be added to the selection, or taken out.</summary>
    public event Action<LampView, bool>? SelectionChangeRequested;

    public LampView(KeyCap cap) : this(cap.Label, cap.Parts)
    {
        Key = cap.Key;
        Bounds = cap.Bounds;
        Title = Speak(cap);
        _legend.Opacity = cap.Key is null ? 0.6 : 1;
        IsTabStop = cap.Key is not null;
    }

    public LampView(ZonePart zone) : this(zone.Zone == LightingZone.Vents ? "Vent" : zone.Name, new[] { zone.Bounds })
    {
        Zone = zone;
        Bounds = zone.Bounds;
        Title = zone.Name;
        _legend.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
    }

    private LampView(string label, IReadOnlyList<KeyRect> parts)
    {
        _parts = parts;
        Title = label;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        _legend.Text = label;
        _legend.Foreground = _ink;
        if (Stage.Contrast)
        {
            _legend.HighContrastAdjustment = ElementHighContrastAdjustment.None;
            _label = new SolidColorBrush(Stage.Back);
            _legendBox.Child = new Border { Visibility = label.Length == 0 ? Visibility.Collapsed : Visibility.Visible, Background = _label, Padding = new Thickness(3, 2, 3, 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = _legend };
        }
        else
        {
            _legendBox.Child = _legend;
        }
        _legendBox.HorizontalAlignment = HorizontalAlignment.Left;
        _legendBox.VerticalAlignment = VerticalAlignment.Top;
        _cap.Fill = _fill;
        _cap.Stroke = _edge;
        var grid = new Grid();
        grid.Children.Add(_cap);
        grid.Children.Add(_outline);
        grid.Children.Add(_legendBox);
        Content = grid;
    }

    /// <summary>Whether a point, in key units, is on the lamp. The ISO Enter key is not a rectangle.</summary>
    public bool Contains(double x, double y) => _parts.Any(p => x >= p.X && x < p.X + p.W && y >= p.Y && y < p.Y + p.H);

    /// <summary>Places the lamp for a size of one key, in effective pixels.</summary>
    public void Arrange(float unit, Point origin)
    {
        Width = Bounds.W * unit;
        Height = Bounds.H * unit;
        Canvas.SetLeft(this, origin.X + Bounds.X * unit);
        Canvas.SetTop(this, origin.Y + Bounds.Y * unit);
        var gap = Zone is null ? KeyGap : ZoneGap;
        _cap.Data = Outline(unit, gap, 0.5);
        _outline.Data = Outline(unit, gap, 1);
        _legendBox.Width = _parts[0].W * unit;
        _legendBox.Height = _parts[0].H * unit;
        _legend.FontSize = Math.Max(8, unit * (Zone is not null ? 0.2 : _legend.Text.Length > 3 ? 0.19 : 0.26));
        // A long name on a small keyboard would run into the next key: it is made smaller to fit.
        if (_legend.Text.Length > 0)
        {
            _legend.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var room = _legendBox.Width - Math.Max(4, unit * 0.16);
            if (_legend.DesiredSize.Width > room && room > 0)
                _legend.FontSize = Math.Max(6, _legend.FontSize * room / _legend.DesiredSize.Width);
        }
        FocusVisualMargin = new Thickness(-1);
        CornerRadius = new CornerRadius(unit * 0.1);
    }

    /// <summary>Shows a colour; null is a key that cannot be lit.</summary>
    public void Show(Rgb? rgb, double brightness)
    {
        Color? lit = rgb is { IsOff: false } c ? Stage.Lit(c, brightness) : null;
        if (_known && _shown == lit)
            return;
        var wasLit = _shown is not null;
        _shown = lit;
        if (lit is { } colour)
        {
            // In a contrast theme the name has a plain box behind it, so the colour itself can be shown in full.
            _fill.Color = Stage.Contrast ? colour : Stage.Mix(Stage.Cap, colour, Zone?.Zone == LightingZone.LightBar ? 0.8 : 0.34);
            _edge.Color = Stage.Contrast ? Stage.Line : Stage.Mix(Stage.Cap, colour, 0.65);
            _ink.Color = Stage.Contrast ? Stage.Text : Stage.InkOn(_fill.Color);
        }
        if (_known && wasLit == lit.HasValue)
            return;
        _known = true;
        // Off is shown by a darker cap and a dashed edge as well as by having no colour.
        if (lit is null)
        {
            _fill.Color = rgb is null ? Stage.Cap : Stage.Off;
            _edge.Color = Stage.Line;
            _ink.Color = Stage.Muted;
        }
        _cap.StrokeDashArray = lit is null && rgb is not null ? [3, 2] : null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static string Speak(KeyCap cap) => cap.Key switch
    {
        null => cap.Label,
        "Space" => "Space",
        "Up" => "Up arrow", "Down" => "Down arrow", "Left" => "Left arrow", "Right" => "Right arrow",
        "LeftShift" => "Left Shift", "RightShift" => "Right Shift",
        "LeftCtrl" => "Left Ctrl", "RightCtrl" => "Right Ctrl",
        "LeftAlt" => "Left Alt", "RightAlt" => cap.Label == "AltGr" ? "Alt Gr" : "Right Alt",
        "LeftWin" => "Windows key",
        var k when k.StartsWith("Num", StringComparison.Ordinal) => $"Numpad {cap.Label}",
        _ => cap.Label,
    };

    private PathGeometry Outline(float unit, float gap, double inset)
    {
        Rect Local(KeyRect r) => new(
            (r.X - Bounds.X + gap) * unit + inset, (r.Y - Bounds.Y + gap) * unit + inset,
            Math.Max(1, (r.W - 2 * gap) * unit - 2 * inset), Math.Max(1, (r.H - 2 * gap) * unit - 2 * inset));

        var top = Local(_parts[0]);
        if (_parts.Count != 2)
            return Rounded([new(top.Left, top.Top), new(top.Right, top.Top), new(top.Right, top.Bottom), new(top.Left, top.Bottom)], unit * 0.1);
        // The ISO Enter key is one L-shaped outline, so no line shows where its parts meet.
        var bottom = Local(_parts[1]);
        return Rounded(
        [
            new(top.Left, top.Top), new(top.Right, top.Top), new(top.Right, bottom.Bottom),
            new(bottom.Left, bottom.Bottom), new(bottom.Left, top.Bottom), new(top.Left, top.Bottom),
        ], unit * 0.1);
    }

    private static PathGeometry Rounded(Point[] corners, double radius)
    {
        static Point Towards(Point from, Point to, double distance)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            var t = length == 0 ? 0 : Math.Min(distance, length / 2) / length;
            return new Point(from.X + dx * t, from.Y + dy * t);
        }
        var figure = new PathFigure { IsClosed = true };
        for (var i = 0; i < corners.Length; i++)
        {
            var corner = corners[i];
            var before = Towards(corner, corners[(i + corners.Length - 1) % corners.Length], radius);
            var after = Towards(corner, corners[(i + 1) % corners.Length], radius);
            if (i == 0)
                figure.StartPoint = before;
            else
                figure.Segments.Add(new LineSegment { Point = before });
            figure.Segments.Add(new QuadraticBezierSegment { Point1 = corner, Point2 = after });
        }
        return new PathGeometry { Figures = [figure] };
    }

    private sealed partial class Peer(LampView owner) : FrameworkElementAutomationPeer(owner), ISelectionItemProvider, IInvokeProvider
    {
        private LampView Lamp => (LampView)Owner;

        protected override string GetNameCore() => Lamp.SpokenName;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override string GetClassNameCore() => Lamp.Zone is null ? "Key" : "LightingZone";
        protected override IList<AutomationPeer> GetChildrenCore() => [];
        protected override object? GetPatternCore(PatternInterface pattern) =>
            pattern is PatternInterface.SelectionItem or PatternInterface.Invoke && Lamp.CanLight ? this : base.GetPatternCore(pattern);

        public bool IsSelected => Lamp.IsSelected;
        public IRawElementProviderSimple? SelectionContainer => GetParent() is { } keyboard ? ProviderFromPeer(keyboard) : null;
        public void Invoke() => Lamp.InvokeRequested?.Invoke(Lamp);
        public void Select() => Lamp.SelectRequested?.Invoke(Lamp);
        public void AddToSelection() => Lamp.SelectionChangeRequested?.Invoke(Lamp, true);
        public void RemoveFromSelection() => Lamp.SelectionChangeRequested?.Invoke(Lamp, false);
    }
}
