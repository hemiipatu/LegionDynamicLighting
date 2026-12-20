using System.Text.Json;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

/// <summary>
/// What this app last wrote into one of the keyboard's own profiles, so the editor can show
/// it. The keyboard cannot be read back as a picture of its keys, so this is the app's note.
/// </summary>
public sealed class KeyboardSlotRecord
{
    [JsonPropertyName("slot")] public int Slot { get; set; }
    [JsonPropertyName("saved")] public DateTimeOffset Saved { get; set; }

    /// <summary>The profile saved there, or for a restore, what was restored.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>True when a backup was put back rather than a profile saved.</summary>
    [JsonPropertyName("restored")] public bool? Restored { get; set; }

    /// <summary>Key names, and lightBar, vents and logo, with their colours. Null when it holds effects that are not fixed colours.</summary>
    [JsonPropertyName("colours")] public Dictionary<string, string>? Colours { get; set; }

    /// <summary>
    /// A record of the effects written to a keyboard profile. Each lamp code is named the way
    /// profiles name keys, on the layout the profile was saved for.
    /// </summary>
    public static KeyboardSlotRecord From(int slot, string name, IEnumerable<SpectrumEffect> effects, bool iso, bool ukLayout, bool restored = false)
    {
        var record = new KeyboardSlotRecord { Slot = slot, Saved = DateTimeOffset.Now, Name = name, Restored = restored ? true : null };
        var colours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var effect in effects)
        {
            if (effect.Type != SpectrumProtocol.EffectAlways || effect.Colours.Count != 1)
                return record; // an animated effect: no picture
            foreach (var code in effect.Keys)
            {
                var key = code >= SpectrumProtocol.FirstZoneCode
                    ? LightingZones.ForSpectrumCode(code) is { } zone ? LightingZones.FieldName(zone) : null
                    : KeyNames.CanonicalName(LltConverter.VirtualKeyFor(LltConverter.UsageFor(code, iso), ukLayout));
                if (key is not null)
                    colours[key] = effect.Colours[0].ToString();
            }
        }
        record.Colours = colours;
        return record;
    }

    /// <summary>The colours as a profile, every other key off, for drawing; null with no picture.</summary>
    public ProfileDocument? ToDocument()
    {
        if (Colours is null)
            return null;
        var doc = new ProfileDocument { Name = Name, Base = Rgb.Black };
        foreach (var (key, text) in Colours)
        {
            if (!Rgb.TryParse(text, out var colour))
                continue;
            var zones = LightingZones.All.Where(z => LightingZones.FieldName(z).Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (zones.Count > 0)
                doc.Zones[zones[0]] = colour;
            else
                doc.KeyColours[key] = colour;
        }
        return doc;
    }
}

/// <summary>The records of all six keyboard profiles, kept in one file next to the app.</summary>
public sealed class KeyboardSlotRecords
{
    public const string FileName = "keyboard-memory.json";

    [JsonPropertyName("slots")] public List<KeyboardSlotRecord> Slots { get; set; } = [];

    public KeyboardSlotRecord? For(int slot) => Slots.FirstOrDefault(r => r.Slot == slot);

    /// <summary>Replaces the record of that slot.</summary>
    public void Set(KeyboardSlotRecord record)
    {
        Slots.RemoveAll(r => r.Slot == record.Slot);
        Slots.Add(record);
        Slots.Sort((a, b) => a.Slot.CompareTo(b.Slot));
    }

    /// <summary>The records in a folder; none if the file is missing or cannot be read.</summary>
    public static KeyboardSlotRecords Load(string folder)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder, FileName)), KeyboardSlotRecordsJsonContext.Default.KeyboardSlotRecords) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <exception cref="IOException">It could not be written.</exception>
    public void Save(string folder)
    {
        var path = Path.Combine(folder, FileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, KeyboardSlotRecordsJsonContext.Default.KeyboardSlotRecords) + Environment.NewLine);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Notes what was written to a slot, in the records in a folder.</summary>
    public static void Note(string folder, KeyboardSlotRecord record)
    {
        var records = Load(folder);
        records.Set(record);
        records.Save(folder);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(KeyboardSlotRecords))]
internal sealed partial class KeyboardSlotRecordsJsonContext : JsonSerializerContext;
