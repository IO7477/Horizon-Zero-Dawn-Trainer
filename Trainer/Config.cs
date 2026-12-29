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
    /// <summary>"dlc" for The Frozen Wilds, otherwise "base".</summary>
    [JsonPropertyName("origin")] public string? Origin { get; set; }
    [JsonPropertyName("game_path")] public string? GamePath { get; set; }
    [JsonPropertyName("id")] public string? Id { get; set; }
    /// <summary>Empty modification slots a new weapon or outfit starts with.</summary>
    [JsonPropertyName("sockets")] public int Sockets { get; set; }
    /// <summary>Default stats for a modification: stat name and rating.</summary>
    [JsonPropertyName("stats")] public Dictionary<string, int> Stats { get; set; } = [];

    [JsonIgnore] public bool CanAdd => Category is "weapon" or "outfit" or "modification" || Stacks;
    /// <summary>Kept as one entry with an amount.</summary>
    [JsonIgnore] public bool Stacks => Category is "resource" or "ammo" or "potion" or "trap";
    [JsonIgnore] public bool IsDlc => Origin == "dlc" || Origin == null && IsDlcPath(GamePath);

    public static bool IsDlcPath(string? path) => path?.Contains("/dlc1/") == true;
}

public class ItemFile
{
    public const int CurrentVersion = 3;
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("stats")] public Dictionary<string, Guid> Stats { get; set; } = [];
    [JsonPropertyName("items")] public List<Item> Items { get; set; } = [];

    public string StatName(Guid? id) => Stats.FirstOrDefault(s => s.Value == id).Key ?? "Unknown stat";
}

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

    public static ItemFile LoadItems(string folder)
    {
        var file = Load<ItemFile>(folder, "items.json");
        if (file.Version < ItemFile.CurrentVersion)
        {
            // The list grew since that version. Keep the old file and start from the new list.
            var path = Path.Combine(folder, "items.json");
            try { File.Move(path, Path.Combine(folder, $"items.old-{DateTime.Now:yyyyMMdd-HHmmss}.json")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException($"items.json: {e.Message}"); }
            file = Load<ItemFile>(folder, "items.json");
        }
        foreach (var i in file.Items)
        {
            if (i.Name == "") throw new TrainerException("items.json: every item needs a name.");
            if (!string.IsNullOrEmpty(i.Id) && !Guid.TryParse(i.Id, out _)) throw new TrainerException($"items.json, {i.Name}: '{i.Id}' is not a valid ID.");
            if (i.Sockets is < 0 or > 4) throw new TrainerException($"items.json, {i.Name}: sockets must be 0 to 4.");
            foreach (var s in i.Stats)
                if (!file.Stats.ContainsKey(s.Key)) throw new TrainerException($"items.json, {i.Name}: '{s.Key}' is not in the stats list.");
        }
        return file;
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
