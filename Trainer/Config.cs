using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HzdTrainer;

public class ValueEntry
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "int32";
    [JsonPropertyName("module_offset")] public string? ModuleOffset { get; set; }
    [JsonPropertyName("pointer_offsets")] public List<string> PointerOffsets { get; set; } = [];
    [JsonPropertyName("verified")] public bool Verified { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

public class AddressConfig
{
    [JsonPropertyName("process_name")] public string ProcessName { get; set; } = "";
    [JsonPropertyName("game_version")] public string GameVersion { get; set; } = "";
    [JsonPropertyName("values")] public List<ValueEntry> Values { get; set; } = [];
}

public class Item
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("game_path")] public string? GamePath { get; set; }
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("verified")] public bool Verified { get; set; }
}

class ItemFile { [JsonPropertyName("items")] public List<Item> Items { get; set; } = []; }

/// <summary>Loads the JSON files in the config folder, creating them on first run.</summary>
public static class Config
{
    static readonly JsonSerializerOptions Json = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static AddressConfig LoadAddresses(string folder)
    {
        var c = Load<AddressConfig>(folder, "addresses.json");
        if (c.ProcessName == "" || c.GameVersion == "") throw new TrainerException("addresses.json needs process_name and game_version.");
        foreach (var v in c.Values)
        {
            if (v.Type is not ("int32" or "float")) throw new TrainerException($"addresses.json, {v.Name}: type must be int32 or float.");
            if (v.ModuleOffset != null) Hex(v.ModuleOffset);
            v.PointerOffsets.ForEach(o => Hex(o));
        }
        return c;
    }

    public static List<Item> LoadItems(string folder)
    {
        var items = Load<ItemFile>(folder, "items.json").Items;
        foreach (var i in items)
        {
            if (i.Name == "") throw new TrainerException("items.json: every item needs a name.");
            if (!string.IsNullOrEmpty(i.Id) && !Guid.TryParse(i.Id, out _)) throw new TrainerException($"items.json, {i.Name}: '{i.Id}' is not a valid ID.");
            i.Verified &= !string.IsNullOrEmpty(i.Id);
        }
        return items;
    }

    /// <summary>Offsets are hex text such as "0x1A2B".</summary>
    public static long Hex(string text)
    {
        var digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        return long.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n)
            ? n : throw new TrainerException($"'{text}' is not a hex offset such as 0x1A2B.");
    }

    static T Load<T>(string folder, string name)
    {
        try
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(folder);
                using var source = typeof(Config).Assembly.GetManifestResourceStream(name)!;
                using var target = File.Create(path);
                source.CopyTo(target);
            }
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new TrainerException($"{name} is empty.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new TrainerException($"{name}: {e.Message}");
        }
    }
}
