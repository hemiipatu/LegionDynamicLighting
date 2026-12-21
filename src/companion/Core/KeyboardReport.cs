using System.Globalization;
using System.Text;

namespace LegionLightingProfiles.Core;

/// <summary>One HID collection of the lighting controller (vendor 048D), as Windows describes it.</summary>
public sealed record LightingCollection(ushort ProductId, ushort Version, ushort UsagePage, ushort Usage, int FeatureLength)
{
    public override string ToString() => $"048D:{ProductId:X4} version {Version:X4} usage {UsagePage:X4}:{Usage:X4} feature {FeatureLength}";
}

/// <summary>
/// What a laptop's keyboard says about itself, as a short text file its owner can read and share, so that model
/// can be tested without having one. It holds nothing about the owner: no serial numbers, names or paths.
/// The files in tests/keyboards are these reports; tests/test_core.c reads the same rows.
/// </summary>
public sealed record KeyboardReport(string Laptop, IReadOnlyList<LightingCollection> Collections, IReadOnlyList<string> Replies, SpectrumKeyMap? KeyMap, string? Problem)
{
    public string ToText()
    {
        var text = new StringBuilder("# Legion keyboard report: the lights this keyboard says it has. Nothing here identifies you or this laptop.\n");
        text.Append($"laptop: {Laptop}\n");
        foreach (var collection in Collections)
            text.Append($"hid: {collection}\n");
        foreach (var reply in Replies)
            text.Append($"reply: {reply}\n");
        if (Problem is not null)
            text.Append($"problem: {Problem}\n");
        if (KeyMap is not null)
        {
            text.Append($"# {Summary()}\n");
            foreach (var row in KeyMap.Rows)
                text.Append($"row: {Codes(row)}\n");
            text.Append($"extra: {Codes(KeyMap.Extra)}\n");
        }
        return text.ToString();
    }

    /// <summary>The lights by kind, and any codes the app does not know.</summary>
    public string Summary() => KeyMap is null ? Problem ?? "No key map" : $"{KeyMap.LampCodes().Count} lights: {Kinds()}. Unknown codes: {Unknown()}";

    /// <summary>How many lights there are of each kind; empty without a key map.</summary>
    public string Kinds()
    {
        if (KeyMap is null)
            return "";
        var codes = KeyMap.LampCodes();
        var parts = new List<string> { $"{codes.Count(c => c < SpectrumProtocol.FirstZoneCode)} keys" };
        foreach (var zone in LightingZones.All)
            parts.Add($"{LightingZones.DisplayName(zone).ToLowerInvariant()} {codes.Count(c => LightingZones.ForSpectrumCode(c) == zone)}");
        return string.Join(", ", parts);
    }

    /// <summary>The codes in <see cref="UnknownCodes"/>, or "none".</summary>
    public string Unknown() => UnknownCodes() is { Count: > 0 } unknown ? Codes(unknown) : "none";

    /// <summary>Codes that are neither a key the app knows nor part of a zone.</summary>
    public IReadOnlyList<ushort> UnknownCodes() => KeyMap is null ? [] :
        [.. KeyMap.LampCodes().Where(c => c >= SpectrumProtocol.FirstZoneCode
            ? LightingZones.ForSpectrumCode(c) is null
            : c != LltConverter.FnCode && LltConverter.UsageFor(c, KeyMap.IsIso) == 0)];

    /// <summary>Reads the key map back out of a report.</summary>
    public static SpectrumKeyMap ParseKeyMap(string text)
    {
        var rows = new List<ushort[]>();
        ushort[]? extra = null;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("row:", StringComparison.Ordinal))
                rows.Add(ParseCodes(line["row:".Length..]));
            else if (line.StartsWith("extra:", StringComparison.Ordinal))
                extra = ParseCodes(line["extra:".Length..]);
        }
        if (rows.Count == 0 || extra is null || rows.Any(r => r.Length != extra.Length))
            throw new FormatException("The report has no whole key map");
        return new SpectrumKeyMap(rows, extra);
    }

    private static string Codes(IEnumerable<ushort> codes) => string.Join(' ', codes.Select(c => c.ToString("X3", CultureInfo.InvariantCulture)));

    private static ushort[] ParseCodes(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => ushort.Parse(c, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];
}
