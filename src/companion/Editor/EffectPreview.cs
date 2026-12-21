using LegionLightingProfiles.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// A tile's picture of an effect: a small keyboard lit by the same engine as the big one, with the
/// effect over every key. Still until the pointer is on its tile, then it plays, unless Windows'
/// Animation effects are off.
/// </summary>
internal sealed class EffectPreview : Grid
{
    private const int PixelScale = 2; // pixels for each unit of the bitmap's size, for sharp edges at 200%

    /// <summary>Keys "typed" for the effects that answer key presses: F, J, D, K and others nearby, spread out.</summary>
    private static readonly ushort[] PressKeys = [0x46, 0x4A, 0x44, 0x4B, 0x47, 0x53, 0x48, 0x4C, 0x41, 0x52, 0x55];

    private readonly EffectEngine? _engine;
    private readonly DrawnKeyboard _keyboard;
    private readonly KeyRect[] _rects;
    private readonly WriteableBitmap _bitmap;
    private readonly byte[] _pixels;
    private readonly float _unit;
    private readonly double _start;
    private bool _playing;
    private double _nextPress, _lastFrame;

    public EffectPreview(EffectKind kind, KeyboardLayout layout, double width, double height)
    {
        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(4);
        Background = new SolidColorBrush(Stage.Deck);
        _keyboard = new DrawnKeyboard(layout);
        _rects = [.. _keyboard.Layout.Keys.Select(k => k.Bounds), .. _keyboard.Zones.Select(z => z.Bounds)];
        var extent = _keyboard.Extent;
        _unit = (float)Math.Min(width * PixelScale / extent.W, height * PixelScale / extent.H);
        _bitmap = new WriteableBitmap((int)Math.Ceiling(width * PixelScale), (int)Math.Ceiling(height * PixelScale));
        _pixels = new byte[_bitmap.PixelWidth * _bitmap.PixelHeight * 4];
        Children.Add(new Image { Source = _bitmap, Stretch = Stretch.Fill });
        IsHitTestVisible = false;

        var doc = ProfileDocument.Parse("""{ "name": "Preview", "base": "#000000" }""", "preview.json");
        var effect = new ProfileEffect();
        effect.SetKind(kind, new Rgb(0x33, 0x99, 0xFF));
        // Colours that show each effect off; the rest keep the colours an added effect starts with.
        string[]? colours = kind switch
        {
            EffectKind.Gradient => ["#3399FF", "#AA33FF", "#FF3366"],
            EffectKind.Breathing => ["#3399FF"],
            EffectKind.Ripple => ["#33CCFF"],
            EffectKind.Reactive => ["#66DDFF"],
            _ => null,
        };
        if (colours is not null)
            effect.Colours = [.. colours];
        doc.Effects.Add(effect);
        try
        {
            var (lamps, positions) = _keyboard.Lamps();
            _engine = new EffectEngine(doc.ToLightingProfile("preview.json"), lamps, positions);
        }
        catch (ProfileException)
        {
            _engine = null;
        }
        _start = Stopwatch.GetElapsedTime(0).TotalSeconds;
        if (_engine?.UsesKeyPresses == true)
        {
            // A still picture taken just after a few presses, so the rings and glows show.
            var at = kind == EffectKind.Ripple ? new[] { 0.3, 0.6 } : new[] { 0.45, 0.6, 0.72, 0.8, 0.86 };
            for (var i = 0; i < at.Length; i++)
                _engine.Press(PressKeys[i], at[i]);
        }
        Draw(_engine?.UsesKeyPresses == true ? 0.9 : 1.2);
    }

    /// <summary>Plays the effect while the pointer is on the tile.</summary>
    public void Play(bool on)
    {
        on &= _engine?.IsAnimated == true && Motion.On;
        if (on == _playing)
            return;
        _playing = on;
        if (on)
        {
            _nextPress = 0;
            CompositionTarget.Rendering += OnRendering;
        }
        else
            CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var now = Stopwatch.GetElapsedTime(0).TotalSeconds - _start + 2;
        if (now - _lastFrame < 1.0 / 30)
            return;
        _lastFrame = now;
        if (_engine!.UsesKeyPresses && now >= _nextPress)
        {
            _engine.Press(PressKeys[Random.Shared.Next(PressKeys.Length)], now);
            _nextPress = now + 0.45 + Random.Shared.NextDouble() * 0.35;
        }
        Draw(now);
    }

    private void Draw(double time)
    {
        var colours = _engine?.Frame(time) ?? [];
        var off = Stage.Off;
        Array.Clear(_pixels);
        int w = _bitmap.PixelWidth, h = _bitmap.PixelHeight;
        var extent = _keyboard.Extent;
        // Centred, as the keyboard is narrower or wider than the tile.
        var dx = (w - extent.W * _unit) / 2 - extent.X * _unit;
        var dy = (h - extent.H * _unit) / 2 - extent.Y * _unit;
        var gap = Math.Max(1f, _unit * 0.12f);
        for (var i = 0; i < _rects.Length; i++)
        {
            var r = _rects[i];
            var c = i < colours.Length && !colours[i].IsOff ? Stage.Lit(colours[i], 1) : off;
            int x0 = Math.Max(0, (int)(r.X * _unit + dx + gap / 2)), x1 = Math.Min(w, (int)((r.X + r.W) * _unit + dx - gap / 2));
            int y0 = Math.Max(0, (int)(r.Y * _unit + dy + gap / 2)), y1 = Math.Min(h, (int)((r.Y + r.H) * _unit + dy - gap / 2));
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    var p = (y * w + x) * 4; // premultiplied BGRA, opaque
                    _pixels[p] = c.B;
                    _pixels[p + 1] = c.G;
                    _pixels[p + 2] = c.R;
                    _pixels[p + 3] = 255;
                }
            }
        }
        using (var stream = _bitmap.PixelBuffer.AsStream())
            stream.Write(_pixels);
        _bitmap.Invalidate();
    }
}
