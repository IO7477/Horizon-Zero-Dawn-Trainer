using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace HzdTrainer;

/// <summary>A stat on a modification, and where it sits in the save.</summary>
public record SaveStat(Guid? Type, int Rating);

/// <summary>One inventory entry. Offsets are only valid until the next edit.</summary>
public class SaveItem
{
    public int ObjectId;
    public string Type = "", Path = "";
    public Guid? Id;
    public float Amount;
    public int AmountAt, Start, End, StatsAt, StatsEnd;
    public bool Equipped, HoldsObjects;
    public List<SaveStat> Stats = [];
    public List<(Guid? Id, List<SaveStat> Stats, int At, int End)> Sockets = [];
}

/// <summary>
/// A Horizon Zero Dawn Remastered save, edited in memory. The layout is described in docs/save-format.md.
/// Every edit re-reads the inventory, so a mistake shows up as an error and never reaches the disk.
/// </summary>
public class SaveFile
{
    const int HashAt = 0x380, LengthAt = 0x390, DataAt = 0x394;
    const byte InInventory = 7; // flags the game stores with the resource of every carried item
    public const int MaxStats = 3;

    class StringTable { public int BlockCount, BlockSize, Used; public byte[] Data = []; public List<(uint Hash, int Offset)> Entries = []; }
    class ClassList { public (int, int) Name; public List<int> Ids = []; }
    class Layout { public (int, int) Name; public List<((int, int) Type, (int, int) Category, (int, int) Name)> Members = []; }

    readonly byte[] file;
    byte[] stream;
    readonly List<StringTable> strings = [];
    readonly List<byte[]> wide = [];
    readonly List<Guid>[] guids = new List<Guid>[256];
    readonly List<ClassList> classes = [];
    readonly List<(int Id, Guid Guid)> gameObjects = [];
    readonly List<Layout> layouts = [];
    readonly List<(int, int)> prefetch = [];

    int countAt, itemsEnd, inventoryAt, inventoryEnd;

    public List<SaveItem> Items { get; private set; } = [];

    public SaveFile(byte[] bytes)
    {
        file = bytes;
        stream = [];
        try { Load(); FindItems(); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException or KeyNotFoundException or OverflowException)
        {
            throw new TrainerException("This save could not be read. It may be from another game version.");
        }
    }

    // ---- reading ----

    ref struct Reader(ReadOnlySpan<byte> data, int at)
    {
        readonly ReadOnlySpan<byte> data = data;
        public int At = at;
        public byte Byte() => data[At++];
        public int Int32() { At += 4; return BinaryPrimitives.ReadInt32LittleEndian(data[(At - 4)..]); }
        public short Int16() { At += 2; return BinaryPrimitives.ReadInt16LittleEndian(data[(At - 2)..]); }
        public float Single() => BitConverter.Int32BitsToSingle(Int32());
        public byte[] Bytes(int n) { At += n; return data.Slice(At - n, n).ToArray(); }
        public int Var() { var b = (sbyte)Byte(); return b == -128 ? Int32() : b == -127 ? Int16() : b; }
        public int Count() { var n = Var(); return n >= 0 && n <= data.Length ? n : throw new InvalidOperationException(); }
        public (int, int) Text() { var table = Var(); return (table, Var()); }
    }

    void Load()
    {
        if (file.Length < DataAt + 8 || !file.AsSpan(0, 4).SequenceEqual("GGDS"u8)) throw new TrainerException("This is not a Horizon Zero Dawn Remastered save.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(LengthAt));
        if (length < 8 || length > file.Length - DataAt) throw new InvalidOperationException();
        var data = file.AsSpan(DataAt, length);
        if (!MD5.HashData(data).AsSpan().SequenceEqual(file.AsSpan(HashAt, 16))) throw new TrainerException("This save is damaged: its checksum is wrong.");
        var typesAt = BinaryPrimitives.ReadInt32LittleEndian(data[^8..]);
        var poolsAt = BinaryPrimitives.ReadInt32LittleEndian(data[^4..]);
        stream = data[..typesAt].ToArray();

        var r = new Reader(data, poolsAt);
        for (var n = r.Count(); n > 0; n--)
        {
            var t = new StringTable { BlockCount = r.Int32(), BlockSize = r.Int32() };
            t.Data = r.Bytes(checked(t.BlockCount * t.BlockSize));
            for (var e = r.Int32(); e > 0; e--) t.Entries.Add(((uint)r.Int32(), r.Int32()));
            t.Used = t.Entries.Count == 0 ? 0 : t.Entries.Max(e => e.Offset + Encoding.UTF8.GetByteCount(ReadText(t, e.Offset)) + 1);
            strings.Add(t);
        }
        for (var n = r.Count(); n > 0; n--) wide.Add(r.Bytes(r.Count() * 2));
        for (var i = 0; i < guids.Length; i++)
        {
            guids[i] = [];
            for (var n = r.Count(); n > 0; n--) guids[i].Add(new Guid(r.Bytes(16)));
        }
        if (r.At != data.Length - 8) throw new InvalidOperationException();

        r = new Reader(data, typesAt);
        for (var n = r.Count(); n > 0; n--)
        {
            var c = new ClassList { Name = r.Text() };
            for (var k = r.Count(); k > 0; k--) c.Ids.Add(r.Var());
            classes.Add(c);
        }
        for (var n = r.Count(); n > 0; n--) gameObjects.Add((r.Var(), new Guid(r.Bytes(16))));
        for (var n = r.Count(); n > 0; n--)
        {
            var l = new Layout { Name = r.Text() };
            for (var k = r.Count(); k > 0; k--) l.Members.Add((r.Text(), r.Text(), r.Text()));
            layouts.Add(l);
        }
        for (var n = r.Count(); n > 0; n--) prefetch.Add(r.Text());
        if (r.At != poolsAt) throw new InvalidOperationException();
    }

    static string ReadText(StringTable t, int offset) =>
        Encoding.UTF8.GetString(t.Data.AsSpan(offset)[..t.Data.AsSpan(offset).IndexOf((byte)0)]);

    string Text((int Table, int Offset) at) => ReadText(strings[at.Table], at.Offset);

    Guid? Lookup(short index) => index == -1 ? null : guids[(index >> 8) & 0xFF][index & 0xFF];

    int LayoutIndex(string name) => layouts.FindIndex(l => Text(l.Name) == name);

    // ---- walking the inventory, using the class layouts stored in the save itself ----

    class Node { public string Type = ""; public int ObjectId, Start, End; public bool HoldsObjects; public Dictionary<string, (object? Value, int At, int End)> Fields = []; }
    record GameRef(Guid Id);

    Dictionary<int, string> objectTypes = [];
    readonly HashSet<int> seen = [], repeated = [];

    object? Value(ref Reader r, string type)
    {
        if (type is "int" or "uint" or "int32" or "uint32") return r.Var();
        if (type == "float") return r.Single();
        if (type == "bool") return r.Byte() is var b and < 2 ? b == 1 : throw new InvalidOperationException();
        if (type == "GGUUID") return Lookup(r.Int16());
        if (type.StartsWith("StreamingRef_")) { var path = Text(r.Text()); var id = Lookup(r.Int16()); r.Byte(); return (path, id); }
        if (type.StartsWith("Array_"))
        {
            var list = new List<object?>();
            for (var n = r.Count(); n > 0; n--) list.Add(Value(ref r, type[6..]));
            return list;
        }
        if (!type.StartsWith("Ref_")) return Struct(ref r, type, 0);
        var start = r.At;
        var o = r.Var();
        if (o == 0) return null;
        if ((o & 1) == 0) return new GameRef(gameObjects.First(g => g.Id == o).Guid);
        var load = r.Byte();
        if (!seen.Add(o)) { repeated.Add(o); return null; } // already read where it first appeared
        if (load != 1) throw new InvalidOperationException();
        var before = seen.Count;
        var node = Struct(ref r, objectTypes[o], o);
        (node.Start, node.End, node.HoldsObjects) = (start, r.At, seen.Count != before);
        return node;
    }

    Node Struct(ref Reader r, string type, int objectId)
    {
        var layout = layouts[r.Var()];
        if (Text(layout.Name) != type) throw new InvalidOperationException();
        var node = new Node { Type = type, ObjectId = objectId };
        foreach (var m in layout.Members)
        {
            var at = r.At;
            var name = Text(m.Name);
            var value = Value(ref r, Text(m.Type));
            node.Fields[name] = (value, at, r.At);
        }
        return node;
    }

    void FindItems()
    {
        seen.Clear();
        repeated.Clear();
        objectTypes = classes.SelectMany(c => c.Ids.Select(i => (i, Name: Text(c.Name)))).ToDictionary(x => x.i, x => x.Name);
        const string root = "InventoryRestoreState";
        var id = objectTypes.Single(o => o.Value == root).Key;
        byte[] start = [.. Var(id), 1, .. Var(LayoutIndex(root))];
        var at = stream.AsSpan().IndexOf(start);
        if (at < 0 || stream.AsSpan(at + 1).IndexOf(start) >= 0) throw new InvalidOperationException();
        var r = new Reader(stream, at);
        var inventory = (Node)Value(ref r, "Ref_" + root)!;
        (inventoryAt, inventoryEnd) = (at, r.At);
        var list = (Node)inventory.Fields["InventoryItemList"].Value!;
        (var items, countAt, itemsEnd) = list.Fields["Items"];
        Items = ((List<object?>)items!).OfType<Node>().Select(ToItem).ToList();
    }

    static SaveItem ToItem(Node n)
    {
        var (path, id) = ((string, Guid?))n.Fields["ItemResource"].Value!;
        var (amount, at, _) = n.Fields["Amount"];
        var item = new SaveItem { ObjectId = n.ObjectId, Type = n.Type, Path = path, Id = id, Amount = (float)amount!, AmountAt = at,
            Start = n.Start, End = n.End, HoldsObjects = n.HoldsObjects, Equipped = (int)n.Fields["EquipIndex"].Value! != -1 };
        if (n.Fields.TryGetValue("Modifications", out var m)) (item.Stats, item.StatsAt, item.StatsEnd) = (Stats(m.Value), m.At, m.End);
        foreach (var s in ((List<object?>)n.Fields["SocketedModifications"].Value!).Cast<Node>())
        {
            var list = s.Fields["Modifications"];
            item.Sockets.Add(((((string, Guid?))s.Fields["ItemResource"].Value!).Item2, Stats(list.Value), list.At, list.End));
        }
        return item;
    }

    static List<SaveStat> Stats(object? list) => ((List<object?>)list!).Cast<Node>().Select(s =>
        new SaveStat((s.Fields["Type"].Value as GameRef)?.Id, (int)s.Fields["Rating"].Value!)).ToList();

    // ---- editing ----

    public void SetAmount(int objectId, float amount)
    {
        if (!(amount >= 1 && amount <= 999_999)) throw new TrainerException("The amount must be between 1 and 999,999.");
        BinaryPrimitives.WriteSingleLittleEndian(stream.AsSpan(Item(objectId).AmountAt), amount);
        FindItems();
    }

    /// <summary>Replaces all stats of one modification. Socket -1 means the item itself is the modification.</summary>
    public void SetStats(int objectId, int socket, List<SaveStat> stats)
    {
        var item = Item(objectId);
        var type = socket < 0 ? item.Type : ElementType(item.Type, "SocketedModifications");
        var record = new MemoryStream();
        if ((socket < 0 ? item.Stats : item.Sockets[socket].Stats).Count == 0 || !WriteStats(record, type, stats)) throw new TrainerException("This item's stats cannot be changed.");
        var (at, end) = socket < 0 ? (item.StatsAt, item.StatsEnd) : (item.Sockets[socket].At, item.Sockets[socket].End);
        Splice(at, end - at, record.ToArray());
        FindItems();
        item = Item(objectId);
        if (!(socket < 0 ? item.Stats : item.Sockets[socket].Stats).SequenceEqual(stats)) throw new TrainerException("The stats could not be changed in this save.");
    }

    /// <summary>Writes a list of stats for a record of the given class. False when the save has no layout for it.</summary>
    bool WriteStats(MemoryStream o, string owner, List<SaveStat> stats)
    {
        if (stats.Count is 0 or > MaxStats) throw new TrainerException($"A modification needs 1 to {MaxStats} stats.");
        foreach (var s in stats) CheckRating(s.Rating);
        var index = LayoutIndex(ElementType(owner, "Modifications"));
        if (index < 0 || !layouts[index].Members.Select(m => Text(m.Name)).SequenceEqual(["Rating", "Type"])) return false;
        o.Write(Var(stats.Count));
        foreach (var s in stats)
        {
            o.Write(Var(index));
            o.Write(Var(s.Rating));
            o.Write(Var(s.Type is { } type ? GameObject(type) : 0));
        }
        return true;
    }

    /// <summary>
    /// Takes an item out of the inventory. Its number stays in the class list, because the game numbers objects
    /// without gaps in every save seen so far. How the game treats an entry nothing refers to is not confirmed.
    /// </summary>
    public void Remove(int objectId)
    {
        var item = Item(objectId);
        if (item.Equipped) throw new TrainerException("This item is equipped. Unequip or swap it in the game, save, and try again.");
        // Outside the inventory, look for the bytes of a reference: the item's number followed by 0.
        byte[] reference = [.. Var(objectId), 0];
        var used = repeated.Contains(objectId) || stream.AsSpan(0, inventoryAt).IndexOf(reference) >= 0 || stream.AsSpan(inventoryEnd).IndexOf(reference) >= 0;
        if (used || item.HoldsObjects) throw new TrainerException("Another part of the save may refer to this item, so it cannot be deleted safely.");
        var before = Items.Count;
        Splice(item.Start, item.End - item.Start, []);
        Splice(countAt, VarSize(countAt), Var(before - 1));
        FindItems();
        if (Items.Count != before - 1 || Items.Any(i => i.ObjectId == objectId)) throw new TrainerException("The item could not be deleted from this save.");
    }

    static readonly Guid OutfitSlot = new("6edd5a50-196c-6d46-903b-9d0cd1ca983a"), WeaponSlot = new("df747775-5d57-304b-a916-2f90c9fb688f"),
        ToolSlot = new("626ca115-8b6b-3b4d-9358-06834d3a0943");

    public int Add(Item item, float amount, IReadOnlyList<(Guid Type, int Rating)> stats)
    {
        if (string.IsNullOrEmpty(item.Id) || string.IsNullOrEmpty(item.GamePath)) throw new TrainerException($"{item.Name} has no ID or game path in items.json.");
        if (!item.CanAdd) throw new TrainerException($"{item.Name} cannot be added. Only its amount can be changed.");
        if (!(amount >= 1 && amount <= 999_999)) throw new TrainerException("The amount must be between 1 and 999,999.");
        if (!item.Stacks) amount = 1;
        var type = item.Category switch { "weapon" => "WeaponRestoreState", "modification" => "ModificationItemRestoreState", "potion" or "trap" => "ToolRestoreState", _ => "ItemRestoreState" };
        if (item.Category == "modification")
        {
            if (stats.Count is 0 or > MaxStats) throw new TrainerException($"A modification needs 1 to {MaxStats} stats.");
            foreach (var s in stats) CheckRating(s.Rating);
        }
        var owners = classes.FirstOrDefault(c => Text(c.Name) == type);
        var layout = LayoutIndex(type);
        if (owners == null || layout < 0) throw Missing(item);

        Dictionary<string, Action<MemoryStream>> special = new()
        {
            ["ItemUUID"] = o => Put16(o, AddGuid(Guid.NewGuid())),
            ["EquipIndex"] = o => o.Write(Var(-1)),
            ["EquipSlots"] = o =>
            {
                Guid? slot = item.Category switch { "weapon" => WeaponSlot, "outfit" => OutfitSlot, "potion" or "trap" => ToolSlot, _ => null };
                o.WriteByte(slot == null ? (byte)0 : (byte)1);
                if (slot != null) o.Write(Var(GameObject(slot.Value)));
            },
            ["ItemResource"] = o => { Put(o, AddText(item.GamePath)); Put16(o, AddGuid(Guid.Parse(item.Id))); o.WriteByte(InInventory); },
            ["Amount"] = o => o.Write(BitConverter.GetBytes(amount)),
            ["SocketedModifications"] = o =>
            {
                o.Write(Var(item.Sockets));
                var element = item.Sockets == 0 ? "" : ElementType(type, "SocketedModifications");
                for (var i = 0; i < item.Sockets; i++) Default(o, element, item);
            },
            ["Modifications"] = o => { if (!WriteStats(o, type, stats.Select(s => new SaveStat(s.Type, s.Rating)).ToList())) throw Missing(item); },
        };
        string[] zero = ["ObjectUUID", "IsSceneObject", "IsCurrent", "CurrentEquipSlot", "PermanentModifications", "QuestId", "HeavyAmmoAmount"];

        var id = classes.SelectMany(c => c.Ids).Max() + 2;
        var record = new MemoryStream();
        record.Write(Var(id));
        record.WriteByte(1);
        record.Write(Var(layout));
        foreach (var m in layouts[layout].Members)
        {
            var name = Text(m.Name);
            if (special.TryGetValue(name, out var write)) write(record);
            else if (zero.Contains(name)) Default(record, Text(m.Type), item);
            else throw new TrainerException($"This save has an unknown field ({name}), so items cannot be added safely.");
        }

        Splice(itemsEnd, 0, record.ToArray());
        Splice(countAt, VarSize(countAt), Var(new Reader(stream, countAt).Var() + 1));
        owners.Ids.Add(id);
        var path = AddText(item.GamePath);
        if (!prefetch.Contains(path)) prefetch.Add(path);
        var before = Items.Count;
        FindItems();
        if (Items.Count != before + 1 || Items[^1].ObjectId != id) throw new TrainerException($"{item.Name} could not be added to this save.");
        return id;
    }

    static TrainerException Missing(Item item) => new(
        $"This save has no {item.Category} to copy the structure from. Pick up any {item.Category} in the game, save, and try again.");

    string ElementType(string type, string member) =>
        Text(layouts[LayoutIndex(type)].Members.First(m => Text(m.Name) == member).Type)["Array_".Length..];

    void Default(MemoryStream o, string type, Item item)
    {
        if (type == "float") o.Write(new byte[4]);
        else if (type == "GGUUID") Put16(o, -1);
        else if (type.StartsWith("StreamingRef_")) { Put(o, AddText("")); Put16(o, -1); o.WriteByte(0); }
        else if (type is "int" or "uint" or "int32" or "uint32" or "bool" || type.StartsWith("Array_") || type.StartsWith("Ref_")) o.WriteByte(0);
        else
        {
            var index = LayoutIndex(type);
            if (index < 0) throw Missing(item);
            o.Write(Var(index));
            foreach (var m in layouts[index].Members) Default(o, Text(m.Type), item);
        }
    }

    public const int MaxRating = 300; // where the game's own stat curves go flat; its own items go up to 101

    static void CheckRating(int rating)
    {
        if (rating is < 1 or > MaxRating) throw new TrainerException($"A stat must be between 1 and {MaxRating}. The game's bonuses stop growing there.");
    }

    SaveItem Item(int objectId) => Items.FirstOrDefault(i => i.ObjectId == objectId) ?? throw new TrainerException("That item is no longer in the save.");

    int GameObject(Guid guid)
    {
        var i = gameObjects.FindIndex(g => g.Guid == guid);
        if (i >= 0) return gameObjects[i].Id;
        var id = gameObjects.Count == 0 ? 2 : gameObjects.Max(g => g.Id) + 2;
        gameObjects.Add((id, guid));
        return id;
    }

    short AddGuid(Guid guid)
    {
        for (var t = 0; t < guids.Length; t++)
            if (guids[t].IndexOf(guid) is >= 0 and var i) return (short)(t << 8 | i);
        var table = Array.IndexOf(guids, guids.MinBy(g => g.Count));
        if (guids[table].Count >= 255) throw new TrainerException("This save has no room for more items.");
        guids[table].Add(guid);
        return (short)(table << 8 | guids[table].Count - 1);
    }

    (int, int) AddText(string text)
    {
        for (var t = 0; t < strings.Count; t++)
            foreach (var (_, offset) in strings[t].Entries)
                if (ReadText(strings[t], offset) == text) return (t, offset);
        var bytes = Encoding.UTF8.GetBytes(text);
        var table = strings.FindIndex(t => t.BlockCount == 1 && t.Used + bytes.Length + 1 <= t.Data.Length);
        if (table < 0) throw new TrainerException("This save has no room for more item types. Write these changes, save in the game, and add the rest later.");
        var s = strings[table];
        var at = s.Used;
        bytes.CopyTo(s.Data, at);
        s.Entries.Add((Hash(bytes), at));
        s.Used += bytes.Length + 1;
        return (table, at);
    }

    /// <summary>CRC-32C without the usual inversion, top bit cleared.</summary>
    public static uint Hash(ReadOnlySpan<byte> bytes)
    {
        uint c = 0;
        foreach (var b in bytes)
        {
            c ^= b;
            for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? c >> 1 ^ 0x82F63B78 : c >> 1;
        }
        return c & 0x7FFFFFFF;
    }

    void Splice(int at, int remove, ReadOnlySpan<byte> insert) => stream = [.. stream.AsSpan(0, at), .. insert, .. stream.AsSpan(at + remove)];

    int VarSize(int at) => (sbyte)stream[at] switch { -128 => 5, -127 => 3, _ => 1 };

    // ---- writing ----

    static byte[] Var(int n) =>
        n is >= -126 and <= 127 ? [(byte)n]
        : n is >= short.MinValue and <= short.MaxValue ? [0x81, (byte)n, (byte)(n >> 8)]
        : [0x80, .. BitConverter.GetBytes(n)];

    static void Put(MemoryStream o, (int, int) text) { o.Write(Var(text.Item1)); o.Write(Var(text.Item2)); }
    static void Put16(MemoryStream o, short n) => o.Write(BitConverter.GetBytes(n));

    /// <summary>The complete save file, with its tables, length and checksum rebuilt.</summary>
    public byte[] ToBytes()
    {
        var o = new MemoryStream();
        o.Write(stream);
        var typesAt = (int)o.Position;
        o.Write(Var(classes.Count));
        foreach (var c in classes) { Put(o, c.Name); o.Write(Var(c.Ids.Count)); c.Ids.ForEach(i => o.Write(Var(i))); }
        o.Write(Var(gameObjects.Count));
        foreach (var (id, guid) in gameObjects) { o.Write(Var(id)); o.Write(guid.ToByteArray()); }
        o.Write(Var(layouts.Count));
        foreach (var l in layouts)
        {
            Put(o, l.Name);
            o.Write(Var(l.Members.Count));
            foreach (var m in l.Members) { Put(o, m.Type); Put(o, m.Category); Put(o, m.Name); }
        }
        o.Write(Var(prefetch.Count));
        prefetch.ForEach(p => Put(o, p));

        var poolsAt = (int)o.Position;
        o.Write(Var(strings.Count));
        foreach (var t in strings)
        {
            o.Write(BitConverter.GetBytes(t.BlockCount));
            o.Write(BitConverter.GetBytes(t.BlockSize));
            o.Write(t.Data);
            o.Write(BitConverter.GetBytes(t.Entries.Count));
            foreach (var (hash, offset) in t.Entries) { o.Write(BitConverter.GetBytes(hash)); o.Write(BitConverter.GetBytes(offset)); }
        }
        o.Write(Var(wide.Count));
        foreach (var w in wide) { o.Write(Var(w.Length / 2)); o.Write(w); }
        foreach (var t in guids) { o.Write(Var(t.Count)); t.ForEach(g => o.Write(g.ToByteArray())); }
        o.Write(BitConverter.GetBytes(typesAt));
        o.Write(BitConverter.GetBytes(poolsAt));

        var data = o.ToArray();
        var result = new byte[file.Length];
        if (data.Length > result.Length - DataAt) throw new TrainerException("The edited save would be too large.");
        file.AsSpan(0, HashAt).CopyTo(result);
        MD5.HashData(data).CopyTo(result, HashAt);
        BitConverter.GetBytes(data.Length).CopyTo(result, LengthAt);
        data.CopyTo(result, DataAt);
        return result;
    }
}
