using System.ComponentModel;
using System.Drawing.Drawing2D;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>
/// Draws a profile on the keyboard, with the vents and logo behind it and the light
/// bar along the front, where they are on the laptop. The keyboard sits on a dark
/// stage in both themes, as the laptop itself is dark. Left-click or drag paints keys and
/// zones with PaintColour, right-click or drag resets them to the base colour,
/// Alt+click picks a colour. In select mode, or with Ctrl held, clicking and dragging
/// select keys instead; Esc clears the selection and Ctrl+A selects every key.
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
    private readonly Tween _hoverFade;

    // The glow under the lamps is worked out at a quarter of the size: it is soft anyway.
    private const int GlowScale = 4;
    private Bitmap? _glow;

    // Stage colours: fixed, as the stage is dark whatever the window theme.
    private static readonly Color StageMuted = Color.FromArgb(150, 155, 165);

    public KeyboardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Window;
        Cursor = Cursors.Cross;
        _hoverFade = new Tween(this, 0, 0.35f);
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
        set
        {
            _document = value;
            _selection.Clear();
            Invalidate();
            SelectionChanged?.Invoke();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Rgb PaintColour { get; set; } = new(255, 255, 255);

    /// <summary>Raised after keys or zones change.</summary>
    public event Action? Changed;

    /// <summary>Raised when Alt+click picks a colour.</summary>
    public event Action<Rgb>? ColourPicked;

    /// <summary>Raised with a description of what is under the mouse, or null.</summary>
    public event Action<string?>? HoverChanged;

    /// <summary>Raised when the selected keys change.</summary>
    public event Action? SelectionChanged;

    // ---- Selection ----

    private readonly HashSet<string> _selection = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _selectionBefore;   // during a drag, what was selected when it began
    private Point _dragStart;
    private Rectangle? _marquee;
    private bool _selecting;

    /// <summary>When on, clicking and dragging select keys rather than paint them.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SelectMode { get; set; }

    /// <summary>The selected keys, by canonical name.</summary>
    public IReadOnlyCollection<string> Selection => _selection;

    public void Select(IEnumerable<string> keys)
    {
        _selection.Clear();
        _selection.UnionWith(keys);
        Invalidate();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (_selection.Count == 0)
            return;
        Select([]);
    }

    private IEnumerable<KeyCap> SelectableKeys => _layout.Keys.Where(k => k.Key is not null);

    /// <summary>The keys any part of which lies in a rectangle on screen.</summary>
    private IEnumerable<string> KeysIn(Rectangle r)
    {
        foreach (var cap in SelectableKeys)
        {
            if (cap.Parts.Any(part => ToScreen(part, KeyGap).IntersectsWith(r)))
                yield return cap.Key!;
        }
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Escape || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Lets Ripple and Reactive be tried in the preview by typing on the keyboard.
        _engine?.Press((ushort)e.KeyCode, _effectClock.Elapsed.TotalSeconds);
        if (e.KeyCode == Keys.Escape && _selection.Count > 0)
        {
            ClearSelection();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.A && _document is not null)
        {
            Select(SelectableKeys.Select(k => k.Key!));
            e.Handled = true;
        }
    }

    // ---- Geometry, in key units (the keys span 0..Width by 0..Height) ----

    private const float RearTop = -1.2f, RearHeight = 0.6f;
    private const float DeckPad = 0.2f;
    private const float BarTop = 0.45f, BarHeight = 0.45f;

    /// <summary>Room around the drawing for the glow to fade out in, in key units.</summary>
    private const float Halo = 0.45f;

    // ---- Effects preview ----

    private EffectEngine? _engine;
    private object[] _lampTargets = [];
    private Dictionary<string, Rgb>? _shownKeys;
    private Dictionary<LightingZone, Rgb>? _shownZones;
    // 10 frames a second: a full repaint of the drawn keyboard is costly, and the real keyboard runs at its own rate.
    private readonly System.Windows.Forms.Timer _effectTimer = new() { Interval = 100 };
    private readonly System.Diagnostics.Stopwatch _effectClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// Shows a profile's effects over its colours, animating while they move; null, or a
    /// profile without effects, shows the profile's own colours.
    /// </summary>
    public void ShowEffects(LightingProfile? profile)
    {
        _effectTimer.Stop();
        _engine = null;
        _shownKeys = null;
        _shownZones = null;
        if (profile is { Effects.Count: > 0 })
        {
            var (layout, positions, targets) = PreviewLamps();
            _engine = new EffectEngine(profile, layout, positions);
            _lampTargets = targets;
            if (_effectTimer.Tag is null)
            {
                _effectTimer.Tag = true;
                _effectTimer.Tick += (_, _) => NextEffectFrame();
            }
            NextEffectFrame();
            if (_engine.IsAnimated && SystemInformation.UIEffectsEnabled)
                _effectTimer.Start();
        }
        Invalidate();
    }

    private void NextEffectFrame()
    {
        if (_engine is null)
            return;
        var frame = _engine.Frame(_effectClock.Elapsed.TotalSeconds);
        var keys = new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase);
        var zones = new Dictionary<LightingZone, Rgb>();
        for (var i = 0; i < frame.Length; i++)
        {
            if (_lampTargets[i] is KeyCap cap)
                keys[cap.Key!] = frame[i];
            else if (_lampTargets[i] is LightingZone zone && !zones.ContainsKey(zone))
                zones[zone] = frame[i];
        }
        _shownKeys = keys;
        _shownZones = zones;
        Invalidate();
    }

    private Rgb Shown(string key) => _shownKeys is not null && _shownKeys.TryGetValue(key, out var c) ? c : _document!.ColourOf(key);

    private Rgb Shown(LightingZone zone) => _shownZones is not null && _shownZones.TryGetValue(zone, out var c) ? c : _document!.ColourOf(zone);

    /// <summary>The drawn keys and zones as lamps, with centres in keyboard widths, for the effects engine.</summary>
    private (ILampLayout Layout, (float X, float Y)[] Positions, object[] Targets) PreviewLamps()
    {
        var targets = new List<object>();
        var centres = new List<(float X, float Y)>();
        var byKey = new Dictionary<ushort, List<int>>();
        var zoneLamps = new Dictionary<int, LightingZone>();
        foreach (var cap in _layout.Keys.Where(k => k.Key is not null))
        {
            var b = cap.Bounds;
            var i = targets.Count;
            targets.Add(cap);
            centres.Add((b.X + b.W / 2, b.Y + b.H / 2));
            if (KeyNames.TryResolve(cap.Key!, out var target) && target.VirtualKeyChoices.Count > 0)
            {
                foreach (var vk in target.VirtualKeyChoices[0])
                {
                    if (!byKey.TryGetValue(vk, out var list))
                        byKey[vk] = list = [];
                    list.Add(i);
                }
            }
        }
        foreach (var (zone, part) in ZoneParts())
        {
            zoneLamps[targets.Count] = zone;
            targets.Add(zone);
            centres.Add((part.X + part.W / 2, part.Y + part.H / 2));
        }
        var left = centres.Min(c => c.X);
        var top = centres.Min(c => c.Y);
        var width = Math.Max(centres.Max(c => c.X) - left, 1e-3f);
        var positions = centres.Select(c => ((c.X - left) / width, (c.Y - top) / width)).ToArray();
        return (new PreviewLayout(targets.Count, byKey, zoneLamps), positions, [.. targets]);
    }

    private sealed class PreviewLayout(int count, Dictionary<ushort, List<int>> byKey, Dictionary<int, LightingZone> zones) : ILampLayout
    {
        public int LampCount => count;
        public IReadOnlyList<int> IndicesForKey(ushort virtualKey) => byKey.TryGetValue(virtualKey, out var l) ? l : [];
        public IReadOnlyList<int> AccentIndices => zones.Keys.ToArray();
        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => zones;
    }

    /// <summary>The parts of each zone.</summary>
    private IEnumerable<(LightingZone Zone, KeyRect Part)> ZoneParts()
    {
        var w = _layout.Width;
        var h = _layout.Height;
        yield return (LightingZone.Vents, new KeyRect(0, RearTop, 3.6f, RearHeight));
        yield return (LightingZone.Vents, new KeyRect(w - 3.6f, RearTop, 3.6f, RearHeight));
        yield return (LightingZone.Logo, new KeyRect(w / 2 - 1.6f, RearTop, 3.2f, RearHeight));
        // The light bar runs along the front, as wide as the deck.
        yield return (LightingZone.LightBar, new KeyRect(-DeckPad, h + BarTop, w + 2 * DeckPad, BarHeight));
    }

    private RectangleF Extent => RectangleF.FromLTRB(-DeckPad - Halo, RearTop - Halo, _layout.Width + DeckPad + Halo, _layout.Height + BarTop + BarHeight + Halo);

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
        // The keyboard is drawn once into a picture, kept until a colour, the brightness
        // or the size changes; hovering only draws an outline over it.
        e.Graphics.DrawImageUnscaled(Scene(), 0, 0);
        if (_document is null)
            return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = UnitSize;
        var k = DeviceDpi / 96f;

        // Selected keys: a white wash and a dashed outline, so their own colour still shows.
        if (_selection.Count > 0)
        {
            using var wash = new SolidBrush(Color.FromArgb(46, Color.White));
            using var outline = new Pen(Color.White, 2f * k) { DashStyle = DashStyle.Dash };
            foreach (var selected in SelectableKeys.Where(c => _selection.Contains(c.Key!)))
            {
                using var path = KeyPath(selected, s);
                g.FillPath(wash, path);
                g.DrawPath(outline, path);
            }
        }
        if (_marquee is { } m)
        {
            using var fill = new SolidBrush(Color.FromArgb(36, Color.White));
            using var edge = new Pen(Color.FromArgb(200, Color.White), k) { DashStyle = DashStyle.Dash };
            g.FillRectangle(fill, m);
            g.DrawRectangle(edge, m);
        }

        if (_hover is null || _hoverFade.Value < 0.01f)
            return;
        using var ring = new Pen(Color.FromArgb((int)(230 * _hoverFade.Value), Theme.KeyHover), 2.5f * DeviceDpi / 96f);
        if (_hover is KeyCap cap)
        {
            using var path = KeyPath(cap, s);
            g.DrawPath(ring, path);
        }
        else if (_hover is LightingZone zone)
        {
            foreach (var (_, part) in ZoneParts().Where(p => p.Zone == zone))
            {
                using var path = Rounded(ToScreen(part, 0.02f), s * 0.12f);
                g.DrawPath(ring, path);
            }
        }
    }

    private Bitmap? _scene;
    private string? _sceneKey;

    private Bitmap Scene()
    {
        var key = $"{SceneKey()}|{Theme.Current.IsDark}|{BackColor.ToArgb()}|{DeviceDpi}";
        if (_scene is not null && key == _sceneKey && _scene.Size == ClientSize)
            return _scene;
        _scene?.Dispose();
        _scene = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        _sceneKey = key;
        using var g = Graphics.FromImage(_scene);
        DrawScene(g);
        return _scene;
    }

    /// <summary>Everything the picture depends on, besides the theme and size.</summary>
    private string SceneKey()
    {
        if (_document is not { } doc)
            return $"none|{Width}x{Height}";
        return string.Join(",", ZoneParts().Select(p => Shown(p.Zone).ToString()))
            + "|" + string.Join(",", _layout.Keys.Where(k => k.Key is not null).Select(k => Shown(k.Key!).ToString()))
            + $"|{doc.Brightness}|{Width}x{Height}|{_layout.Width}|{_layout.Keys.Count}|{_layout.Keys[0].Label}";
    }

    private void DrawScene(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var k = DeviceDpi / 96f;
        using (var stagePath = Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.CardCorner * k))
        {
            using (var stage = new SolidBrush(Theme.Stage))
                g.FillPath(stage, stagePath);
            using var stageEdge = new Pen(Theme.Current.IsDark ? Theme.Line : Theme.Stage);
            g.DrawPath(stageEdge, stagePath);
        }
        if (_document is null)
            return;

        var s = UnitSize;
        using var font = new Font(Theme.Body.FontFamily, Math.Max(7, s * 0.26f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallFont = new Font(Theme.Body.FontFamily, Math.Max(7, s * 0.19f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var zoneFont = new Font(Theme.Body.FontFamily, Math.Max(7, s * 0.2f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        // The chassis behind the keys.
        var deck = ToScreen(new KeyRect(-DeckPad, -DeckPad, _layout.Width + 2 * DeckPad, _layout.Height + 2 * DeckPad), 0);
        using (var deckPath = Rounded(deck, s * 0.22f))
        {
            using (var deckBrush = new SolidBrush(Theme.Deck))
                g.FillPath(deckBrush, deckPath);
            using var edge = new Pen(Theme.StageLine);
            g.DrawPath(edge, deckPath);
        }

        // Light first: a soft halo under every lit lamp, so neighbouring colours blend on the deck.
        var parts = ZoneParts().ToList();
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(GlowLayer(parts, s), new Rectangle(0, 0, Width, Height));

        // Then the caps and their legends.
        foreach (var cap in _layout.Keys)
        {
            var rgb = cap.Key is not null ? Shown(cap.Key) : (Rgb?)null;
            using var path = KeyPath(cap, s);
            DrawCap(g, path, rgb, diffuser: false);
            if (cap.Label.Length > 0)
            {
                var r = ToScreen(cap.Parts[0], KeyGap);
                using var text = new SolidBrush(Legend(rgb));
                g.DrawString(cap.Label, cap.Label.Length > 3 ? smallFont : font, text, r, centre);
            }
        }

        foreach (var group in parts.GroupBy(z => z.Zone))
        {
            var zone = group.Key;
            var rgb = Shown(zone);
            foreach (var (_, part) in group)
            {
                var r = ToScreen(part, 0.02f);
                using var path = Rounded(r, s * 0.12f);
                DrawCap(g, path, rgb, diffuser: zone == LightingZone.LightBar);
                if (zone == LightingZone.Vents)
                    Slats(g, r, rgb);
            }
            var label = LightingZones.DisplayName(zone) + (rgb.IsOff ? " (off)" : "");
            foreach (var (_, part) in group.Where(z => z.Part.W > 1))
            {
                var r = ToScreen(part, 0);
                var colour = zone == LightingZone.LightBar && !rgb.IsOff ? OnBright(Lit(rgb)) : Legend(rgb);
                if (zone == LightingZone.Vents)
                {
                    // Under the slats, on a band of the stage colour, so the label stays readable.
                    var size = g.MeasureString(label, zoneFont);
                    var band = new RectangleF(r.X + (r.Width - size.Width) / 2f - 6 * k, r.Y + (r.Height - size.Height) / 2f - k, size.Width + 12 * k, size.Height + 2 * k);
                    using var bandPath = Rounded(band, 4 * k);
                    using var bandBrush = new SolidBrush(Theme.Mix(Theme.Stage, Theme.Deck, 0.5));
                    g.FillPath(bandBrush, bandPath);
                }
                using var text = new SolidBrush(colour);
                g.DrawString(label, zoneFont, text, r, centre);
            }
        }
    }

    /// <summary>
    /// The light spilling onto the deck: each lit lamp's colour, drawn small and blurred,
    /// then stretched over the keyboard.
    /// </summary>
    private Bitmap GlowLayer(List<(LightingZone Zone, KeyRect Part)> parts, float s)
    {
        var doc = _document!;
        var size = new Size(Math.Max(1, Width / GlowScale), Math.Max(1, Height / GlowScale));
        if (_glow is null || _glow.Size != size)
        {
            _glow?.Dispose();
            _glow = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        }
        using (var g = Graphics.FromImage(_glow))
        {
            g.Clear(Color.Transparent);
            g.ScaleTransform((float)size.Width / Width, (float)size.Height / Height);
            void Light(RectangleF r, Rgb colour, int alpha)
            {
                if (colour.IsOff)
                    return;
                using var brush = new SolidBrush(Color.FromArgb(alpha, Lit(colour)));
                g.FillRectangle(brush, r);
            }
            foreach (var (zone, part) in parts)
            {
                var r = ToScreen(part, 0);
                Light(zone == LightingZone.LightBar ? RectangleF.Inflate(r, s * 0.1f, s * 0.12f) : r, Shown(zone), zone == LightingZone.LightBar ? 150 : 125);
            }
            foreach (var cap in _layout.Keys.Where(k => k.Key is not null))
            {
                foreach (var part in cap.Parts)
                    Light(ToScreen(part, KeyGap), Shown(cap.Key!), 110);
            }
        }
        Blur(_glow, Math.Max(1, (int)Math.Round(s * 0.2f / GlowScale)));
        return _glow;
    }

    /// <summary>Three box blurs each way, close to a Gaussian, on premultiplied pixels.</summary>
    private static void Blur(Bitmap bitmap, int radius)
    {
        var rect = new Rectangle(Point.Empty, bitmap.Size);
        var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            var a = new byte[data.Stride * data.Height];
            var b = new byte[a.Length];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, a, 0, a.Length);
            for (var pass = 0; pass < 3; pass++)
            {
                BoxBlur(a, b, data.Width, data.Height, data.Stride, radius, horizontal: true);
                BoxBlur(b, a, data.Width, data.Height, data.Stride, radius, horizontal: false);
            }
            System.Runtime.InteropServices.Marshal.Copy(a, 0, data.Scan0, a.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void BoxBlur(byte[] src, byte[] dst, int width, int height, int stride, int radius, bool horizontal)
    {
        var lines = horizontal ? height : width;
        var length = horizontal ? width : height;
        var div = 2 * radius + 1;
        for (var line = 0; line < lines; line++)
        {
            int Index(int i) => horizontal ? line * stride + i * 4 : i * stride + line * 4;
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var i = 0; i <= radius && i < length; i++)
                    sum += src[Index(i) + c];
                for (var i = 0; i < length; i++)
                {
                    dst[Index(i) + c] = (byte)(sum / div);
                    if (i + radius + 1 < length)
                        sum += src[Index(i + radius + 1) + c];
                    if (i - radius >= 0)
                        sum -= src[Index(i - radius) + c];
                }
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glow?.Dispose();
            _scene?.Dispose();
            _effectTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>A colour as the keyboard shows it, with the profile's brightness applied.</summary>
    private Color Lit(Rgb c)
    {
        var b = _document?.Brightness ?? 1.0;
        var f = 0.35 + 0.65 * b; // keep some colour at low brightness so keys stay readable
        return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
    }

    private static double Luma(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    private static Color OnBright(Color c) => Luma(c) > 150 ? Color.FromArgb(24, 24, 28) : Color.FromArgb(240, 240, 244);

    /// <summary>The legend colour: white on lit keys and zones, grey on off and unbound ones so they read as unlit.</summary>
    private static Color Legend(Rgb? rgb)
    {
        if (rgb is not { } c)
            return Theme.Mix(StageMuted, Theme.Cap, 0.35);
        if (c.IsOff)
            return Theme.Mix(StageMuted, Theme.Off, 0.45);
        return Color.White;
    }

    private void DrawCap(Graphics g, GraphicsPath path, Rgb? rgb, bool diffuser)
    {
        Color fill, edge;
        var dashed = false;
        if (rgb is not { } c)
        {
            fill = Theme.Cap;
            edge = Theme.StageLine;
        }
        else if (c.IsOff)
        {
            fill = Theme.Off;
            edge = Theme.StageLine;
            dashed = true;
        }
        else
        {
            var lit = Lit(c);
            fill = Theme.Mix(Theme.Cap, lit, diffuser ? 0.8 : 0.34);
            edge = Theme.Mix(Theme.Cap, lit, 0.65);
        }
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        using var pen = new Pen(edge, 1f);
        if (dashed)
            pen.DashStyle = DashStyle.Dash;
        g.DrawPath(pen, path);
    }

    private void Slats(Graphics g, RectangleF r, Rgb rgb)
    {
        var colour = rgb.IsOff ? Theme.StageLine : Theme.Mix(Theme.Cap, Lit(rgb), 0.85);
        using var pen = new Pen(Color.FromArgb(150, colour), Math.Max(1.5f, r.Height * 0.08f));
        var step = Math.Max(6f, r.Height * 0.32f);
        for (var x = r.X + step * 0.6f; x < r.Right - step * 0.4f; x += step)
            g.DrawLine(pen, x, r.Y + r.Height * 0.22f, x, r.Bottom - r.Height * 0.22f);
    }

    private GraphicsPath KeyPath(KeyCap cap, float scale)
    {
        if (cap.Parts.Count != 2)
            return Rounded(ToScreen(cap.Parts[0], KeyGap), scale * 0.1f);

        // The ISO Enter: a wide top over a narrower lower part, sharing the right edge,
        // drawn as one L-shaped outline so no line shows where the parts meet.
        var top = ToScreen(cap.Parts[0], KeyGap);
        var bottom = ToScreen(cap.Parts[1], KeyGap);
        PointF[] corners =
        [
            new(top.Left, top.Top), new(top.Right, top.Top), new(top.Right, bottom.Bottom),
            new(bottom.Left, bottom.Bottom), new(bottom.Left, top.Bottom), new(top.Left, top.Bottom),
        ];
        return RoundedPolygon(corners, scale * 0.1f);
    }

    /// <summary>A closed outline through the corners, each corner rounded.</summary>
    private static GraphicsPath RoundedPolygon(PointF[] corners, float radius)
    {
        static PointF Towards(PointF from, PointF to, float distance)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = MathF.Sqrt(dx * dx + dy * dy);
            var t = length == 0 ? 0 : Math.Min(distance, length / 2) / length;
            return new PointF(from.X + dx * t, from.Y + dy * t);
        }
        var path = new GraphicsPath();
        for (var i = 0; i < corners.Length; i++)
        {
            var corner = corners[i];
            var before = Towards(corner, corners[(i + corners.Length - 1) % corners.Length], radius);
            var after = Towards(corner, corners[(i + 1) % corners.Length], radius);
            if (i > 0)
                path.AddLine(path.GetLastPoint(), before);
            path.AddBezier(before, corner, corner, after);
        }
        path.CloseFigure();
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
        var hit = Hit(e.Location);
        if (e.Button == MouseButtons.Left && ModifierKeys.HasFlag(Keys.Alt))
        {
            if (hit is not null)
                ColourPicked?.Invoke(ColourOf(hit));
            return;
        }
        var control = ModifierKeys.HasFlag(Keys.Control);
        if (e.Button == MouseButtons.Left && (SelectMode || control))
        {
            // Selecting: Ctrl+click adds or removes a key, a click picks one key, and a
            // drag draws a box. Ctrl keeps what was already selected.
            _selecting = true;
            _dragStart = e.Location;
            Capture = true;
            var key = hit is KeyCap cap ? cap.Key! : null;
            if (control)
            {
                if (key is not null && !_selection.Remove(key))
                    _selection.Add(key);
            }
            else
            {
                _selection.Clear();
                if (key is not null)
                    _selection.Add(key);
            }
            _selectionBefore = new HashSet<string>(_selection, StringComparer.OrdinalIgnoreCase);
            Invalidate();
            SelectionChanged?.Invoke();
            return;
        }
        if (hit is not { } target)
        {
            if (e.Button == MouseButtons.Left)
                ClearSelection(); // a click on the empty deck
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
        if (_selecting && _selectionBefore is not null)
        {
            var box = Rectangle.FromLTRB(Math.Min(_dragStart.X, e.X), Math.Min(_dragStart.Y, e.Y), Math.Max(_dragStart.X, e.X), Math.Max(_dragStart.Y, e.Y));
            if (_marquee is null && box.Width < 4 && box.Height < 4)
                return;
            _marquee = box;
            _selection.Clear();
            _selection.UnionWith(_selectionBefore);
            _selection.UnionWith(KeysIn(box));
            Invalidate();
            SelectionChanged?.Invoke();
            return;
        }
        var target = Hit(e.Location);
        if (!Equals(target, _hover))
        {
            _hover = target;
            _hoverFade.Set(0);
            _hoverFade.To(1);
            HoverChanged?.Invoke(Describe(target));
        }
        if (_dragging != MouseButtons.None && target is not null)
            PaintTarget(target);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_selecting)
        {
            _selecting = false;
            _selectionBefore = null;
            _marquee = null;
            Invalidate();
        }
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
                LightingZone.LightBar => "front edge",
                LightingZone.Vents => "rear left and right",
                _ => "back of the lid",
            };
            var own = _document.Zones.ContainsKey(zone) ? "" : " (follows the base colour)";
            return $"{LightingZones.DisplayName(zone)}, {where}: {Describe(_document.ColourOf(zone))}{own}";
        }
        var cap = (KeyCap)target;
        var label = cap.Label.Length == 0 ? cap.Key : cap.Label;
        var group = _document.GroupOf(cap.Key!) is { } g ? $", in {g.Name}" : "";
        return $"{label} (\"{cap.Key}\"): {Describe(_document.ColourOf(cap.Key!))}{group}";
    }
}
