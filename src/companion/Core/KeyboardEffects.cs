namespace LegionLightingProfiles.Core;

/// <summary>
/// The effects the keyboard runs by itself, and the nearest ones here. The numbers are the ones Lenovo
/// Legion Toolkit uses (credited in THIRD_PARTY_NOTICES.md). A light has one effect in the keyboard, so
/// there is nothing beneath it: Ripple, Reactive and Rain there light keys that are otherwise dark.
/// </summary>
public static class KeyboardEffects
{
    private const byte ScrewRainbow = 1, RainbowWave = 2, ColourChange = 3, ColourPulse = 4, ColourWave = 5, Smooth = 6, Rain = 7, Ripple = 8, Type = 12;
    private const byte RandomColours = 1;

    /// <summary>How many colours an effect takes: as many as Lenovo Legion Toolkit offers.</summary>
    public const int MaxColours = 3;

    // Right, down, left and up, in the order of their angles.
    private static readonly byte[] Directions = [4, 2, 3, 1];
    private static readonly string[] DirectionNames = ["right", "down", "left", "up"];

    /// <summary>The keyboard's version of a moving effect over these lights, or null if it has none (Starlight).</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="keys">The key codes it covers.</param>
    /// <param name="level">The profile's brightness, multiplied into its colours.</param>
    public static SpectrumEffect? From(LightingEffect effect, IReadOnlyList<ushort> keys, double level)
    {
        IReadOnlyList<Rgb> colours = effect.Kind == EffectKind.Rain && effect.Colours.Count == 0 ? [EffectEngine.RainColour] : effect.Colours;
        byte type = effect.Kind switch
        {
            EffectKind.Wave => colours.Count == 0 ? RainbowWave : ColourWave,
            EffectKind.Breathing => ColourPulse,
            EffectKind.ColourCycle => Smooth,
            EffectKind.Rain => Rain,
            EffectKind.Ripple => Ripple,
            EffectKind.Reactive => Type,
            _ => 0,
        };
        if (type == 0)
            return null;
        var speed = (byte)(effect.Speed < 0.75 ? 1 : effect.Speed < 1.5 ? 2 : 3);
        var turn = (int)Math.Round(effect.Angle / 90) % 4;
        var direction = effect.Kind == EffectKind.Wave ? Directions[turn < 0 ? turn + 4 : turn] : (byte)0;
        var mode = type == RainbowWave ? (byte)0 : colours.Count == 0 ? RandomColours : SpectrumProtocol.ColourList;
        return new SpectrumEffect(type, speed, 0, direction, mode, [.. colours.Take(MaxColours).Select(c => EffectEngine.Mix(Rgb.Black, c, level))], keys);
    }

    /// <summary>The nearest effect here to one of the keyboard's, for a picture of it, without what it covers; null if it cannot be drawn.</summary>
    public static ProfileEffect? ToProfile(SpectrumEffect effect)
    {
        EffectKind? kind = effect.Type switch
        {
            ScrewRainbow or RainbowWave or ColourWave => EffectKind.Wave,
            ColourChange or Smooth => EffectKind.ColourCycle,
            ColourPulse => EffectKind.Breathing,
            Rain => EffectKind.Rain,
            Ripple => EffectKind.Ripple,
            Type => EffectKind.Reactive,
            _ => null,
        };
        if (kind is not { } k)
            return null;
        var direction = Array.IndexOf(Directions, effect.Direction);
        return new ProfileEffect
        {
            Type = EffectKinds.FileName(k),
            Colours = effect.Colours.Count == 0 ? null : [.. effect.Colours.Select(c => c.ToString())],
            Speed = effect.Speed switch { 1 => 0.5, 3 => 2, _ => null },
            Direction = k == EffectKind.Wave && direction > 0 ? DirectionNames[direction] : null,
        };
    }
}
