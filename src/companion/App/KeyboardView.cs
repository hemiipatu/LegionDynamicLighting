using System.ComponentModel;
using System.Drawing.Drawing2D;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>
/// Draws a profile on the keyboard, with the vents and logo behind it and the light
/// bar in front, where they are on the laptop. Left-click or drag paints keys and
/// zones with PaintColour, right-click or drag resets them to the base colour,
/// Alt+click picks a colour.
/// </summary>
internal sealed class KeyboardView : Control
{
    private const float Edge = 14;
    private const float KeyGap = 0.08f;

    private KeyboardLayout _layout = KeyboardLayout.Uk;
    private ProfileDocument? _document;
    private object? _hover;          // a KeyCap or a LightingZone
    private MouseButtons _dragging = MouseButtons.None;
    private readonly HashSet<object> _dragged = [];

    public KeyboardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Window;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public KeyboardLayout KeyboardLayout
    {
        get => _layout;
        set { _layout = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ProfileDocument? Document
    {
        get => _document;
        set { _document = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Rgb PaintColour { get; set; } = new(255, 255, 255);

    /// <summary>Raised after keys or zones change.</summary>
    public event Action? Changed;

    /// <summary>Raised when Alt+click picks a colour.</summary>
    public event Action<Rgb>? ColourPicked;

    /// <summary>Raised with a description of what is under the mouse, or null.</summary>
    public event Action<string?>? HoverChanged;

    // ---- Geometry, in key units (the keys span 0..Width by 0..Height) ----

    private const float RearTop = -1.2f, RearHeight = 0.6f;
    private const float DeckPad = 0.2f;
    private const float BarTop = 0.45f, BarHeight = 0.45f, BarSide = 0.3f, BarRise = 1.6f;
    private const float BarLeft = -DeckPad - BarSide - 0.1f;

    /// <summary>The parts of each zone.</summary>
    private IEnumerable<(LightingZone Zone, KeyRect Part)> ZoneParts()
    {
        var w = _layout.Width;
        var h = _layout.Height;
        yield return (LightingZone.Vents, new KeyRect(0, RearTop, 3.6f, RearHeight));
        yield return (LightingZone.Vents, new KeyRect(w - 3.6f, RearTop, 3.6f, RearHeight));
        yield return (LightingZone.Logo, new KeyRect(w / 2 - 1.6f, RearTop, 3.2f, RearHeight));
        // The light bar runs along the front and a little way up each side.
        yield return (LightingZone.LightBar, new KeyRect(BarLeft, h + BarTop, w - 2 * BarLeft, BarHeight));
        yield return (LightingZone.LightBar, new KeyRect(BarLeft, h + BarTop - BarRise, BarSide, BarRise));
        yield return (LightingZone.LightBar, new KeyRect(w - BarLeft - BarSide, h + BarTop - BarRise, BarSide, BarRise));
    }

    private RectangleF Extent => RectangleF.FromLTRB(BarLeft, RearTop, _layout.Width - BarLeft, _layout.Height + BarTop + BarHeight);

    private float UnitSize => Math.Max(1, Math.Min((Width - 2 * Edge) / Extent.Width, (Height - 2 * Edge) / Extent.Height));

    private PointF Origin
    {
        get
        {
            var s = UnitSize;
            var e = Extent;
            return new PointF((Width - e.Width * s) / 2 - e.X * s, (Height - e.Height * s) / 2 - e.Y * s);
        }
    }

    private RectangleF ToScreen(KeyRect r, float inset)
    {
        var s = UnitSize;
        var o = Origin;
        return new RectangleF(o.X + (r.X + inset) * s, o.Y + (r.Y + inset) * s, (r.W - 2 * inset) * s, (r.H - 2 * inset) * s);
    }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(BackColor);
        if (_document is null)
            return;

        var s = UnitSize;
        using var font = new Font(Font.FontFamily, Math.Max(7, s * 0.27f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallFont = new Font(Font.FontFamily, Math.Max(7, s * 0.21f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        // The chassis behind the keys.
        var deck = ToScreen(new KeyRect(-DeckPad, -DeckPad, _layout.Width + 2 * DeckPad, _layout.Height + 2 * DeckPad), 0);
        using (var deckPath = Rounded(deck, s * 0.2f))
        using (var deckBrush = new SolidBrush(Theme.Deck))
            g.FillPath(deckBrush, deckPath);

        foreach (var cap in _layout.Keys)
        {
            var lit = cap.Key is not null;
            var rgb = lit ? _document.ColourOf(cap.Key!) : (Rgb?)null;
            using var path = KeyPath(cap, s);
            DrawLamp(g, path, rgb, ReferenceEquals(cap, _hover) && lit);
            if (cap.Label.Length > 0)
            {
                var r = ToScreen(cap.Parts[0], KeyGap);
                using var text = new SolidBrush(TextOn(rgb));
                g.DrawString(cap.Label, cap.Label.Length > 3 ? smallFont : font, text, r, centre);
            }
        }

        foreach (var group in ZoneParts().GroupBy(z => z.Zone))
        {
            var zone = group.Key;
            var rgb = _document.ColourOf(zone);
            var hovered = _hover is LightingZone h && h == zone;
            foreach (var (_, part) in group)
            {
                using var path = Rounded(ToScreen(part, 0.02f), s * 0.12f);
                DrawLamp(g, path, rgb, hovered);
            }
            // Label every wide part (both vents, the logo, the front of the bar).
            var label = LightingZones.DisplayName(zone) + (rgb.IsOff ? " (off)" : "");
            using var text = new SolidBrush(TextOn(rgb));
            foreach (var (_, part) in group.Where(z => z.Part.W > 1))
                g.DrawString(label, smallFont, text, ToScreen(part, 0), centre);
        }
    }

    private void DrawLamp(Graphics g, GraphicsPath path, Rgb? rgb, bool hovered)
    {
        var off = rgb is { IsOff: true };
        using (var brush = new SolidBrush(rgb is { } c ? (off ? Theme.Off : Shown(c)) : Theme.UnlitKey))
            g.FillPath(brush, path);
        using var pen = new Pen(hovered ? Theme.Highlight : off ? Theme.Border : Color.FromArgb(70, 0, 0, 0), hovered ? 2.5f : 1f);
        if (off && !hovered)
            pen.DashStyle = DashStyle.Dash;
        g.DrawPath(pen, path);
    }

    /// <summary>A colour as the keyboard shows it, with the profile's brightness applied.</summary>
    private Color Shown(Rgb c)
    {
        var b = _document?.Brightness ?? 1.0;
        // Keep a little of the colour visible at low brightness so keys stay readable.
        var f = 0.25 + 0.75 * b;
        return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
    }

    private Color TextOn(Rgb? rgb)
    {
        if (rgb is not { } c || c.IsOff)
            return Theme.DimText;
        var shown = Shown(c);
        return 0.299 * shown.R + 0.587 * shown.G + 0.114 * shown.B > 140 ? Color.FromArgb(20, 20, 24) : Color.FromArgb(235, 235, 240);
    }

    private GraphicsPath KeyPath(KeyCap cap, float scale)
    {
        if (cap.Parts.Count == 1)
            return Rounded(ToScreen(cap.Parts[0], KeyGap), scale * 0.1f);

        // Join the parts (the ISO Enter) into one outline.
        var path = new GraphicsPath { FillMode = FillMode.Winding };
        using var region = new Region(ToScreen(cap.Parts[0], KeyGap));
        foreach (var part in cap.Parts.Skip(1))
        {
            var r = ToScreen(part, KeyGap);
            r.Y -= 2 * KeyGap * scale;  // close the gap between the two rows
            r.Height += 2 * KeyGap * scale;
            region.Union(r);
        }
        foreach (var r in region.GetRegionScans(new Matrix()))
            path.AddRectangle(r);
        return path;
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 1)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ---- Mouse ----

    /// <summary>The key or zone under a point, or null.</summary>
    private object? Hit(Point p)
    {
        var s = UnitSize;
        var o = Origin;
        var x = (p.X - o.X) / s;
        var y = (p.Y - o.Y) / s;
        foreach (var (zone, r) in ZoneParts())
        {
            if (x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H)
                return zone;
        }
        return _layout.HitTest(x, y) is { Key: not null } cap ? cap : null;
    }

    private Rgb ColourOf(object target) =>
        target is LightingZone z ? _document!.ColourOf(z) : _document!.ColourOf(((KeyCap)target).Key!);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_document is null)
            return;
        Focus();
        if (Hit(e.Location) is not { } target)
            return;
        if (e.Button == MouseButtons.Left && ModifierKeys.HasFlag(Keys.Alt))
        {
            ColourPicked?.Invoke(ColourOf(target));
            return;
        }
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right))
            return;
        _dragging = e.Button;
        _dragged.Clear();
        Capture = true;
        PaintTarget(target);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var target = Hit(e.Location);
        if (!Equals(target, _hover))
        {
            _hover = target;
            Invalidate();
            HoverChanged?.Invoke(Describe(target));
        }
        if (_dragging != MouseButtons.None && target is not null)
            PaintTarget(target);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = MouseButtons.None;
        _dragged.Clear();
        Capture = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
        HoverChanged?.Invoke(null);
    }

    private void PaintTarget(object target)
    {
        if (_document is null || !_dragged.Add(target))
            return;
        var colour = _dragging == MouseButtons.Right ? _document.Base : PaintColour;
        if (ColourOf(target) == colour)
            return;
        if (target is LightingZone zone)
            _document.Paint(zone, colour);
        else
            _document.Paint(((KeyCap)target).Key!, colour);
        Invalidate();
        Changed?.Invoke();
        HoverChanged?.Invoke(Describe(target));
    }

    private static string Describe(Rgb c) => c.IsOff ? "off" : c.ToString();

    private string? Describe(object? target)
    {
        if (_document is null || target is null)
            return null;
        if (target is LightingZone zone)
        {
            var where = zone switch
            {
                LightingZone.LightBar => "front edge and corners",
                LightingZone.Vents => "rear left and right",
                _ => "back of the lid",
            };
            var own = _document.Zones.ContainsKey(zone) ? "" : " (follows the base colour)";
            return $"{LightingZones.DisplayName(zone)}, {where}: {Describe(_document.ColourOf(zone))}{own}";
        }
        var cap = (KeyCap)target;
        var label = cap.Label.Length == 0 ? cap.Key : cap.Label;
        return $"{label} (\"{cap.Key}\"): {Describe(_document.ColourOf(cap.Key!))}";
    }
}
