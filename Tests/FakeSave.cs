using System.Security.Cryptography;
using System.Text;
using HzdTrainer;

/// <summary>Builds a tiny save in the game's format, so the tests need nobody's real save.</summary>
class FakeSave
{
    readonly List<string> text = [""];
    readonly List<int> offsets = [0];
    readonly List<Guid> ids = [];
    readonly byte[] block = new byte[8192];
    int used = 1;
    public static readonly Guid Shards = new("0edad8f7-2421-1a36-81be-39251b2be0ec"), Ranged = new("3616b80b-f89c-9748-b8b0-fbca4a54d102");

    static byte[] Var(int n) => n is >= -126 and <= 127 ? [(byte)n] : [0x81, (byte)n, (byte)(n >> 8)];
    byte[] T(string s)
    {
        var i = text.IndexOf(s);
        if (i < 0) { i = text.Count; text.Add(s); offsets.Add(used); Encoding.UTF8.GetBytes(s).CopyTo(block, used); used += s.Length + 1; }
        return [0, .. Var(offsets[i])];
    }
    byte[] G(Guid g) { if (!ids.Contains(g)) ids.Add(g); return [(byte)ids.IndexOf(g), 0]; }

    public static byte[] Build(float shards)
    {
        var f = new FakeSave();
        (string Name, (string Type, string Name)[] Members)[] layouts =
        [
            ("InventoryRestoreState", [("Ref_ItemListRestoreState", "InventoryItemList"), ("Ref_ItemListRestoreState", "RememberedItemList")]),
            ("ItemListRestoreState", [("Array_Ref_ItemRestoreState", "Items"), ("GGUUID", "ActiveItemId")]),
            ("ItemRestoreState", Item()), ("WeaponRestoreState", [.. Item(), ("float", "HeavyAmmoAmount")]),
            ("ModificationItemRestoreState", [.. Item(), ("Array_StatModification", "Modifications")]),
            ("SocketedModification", [("StreamingRef_ItemResource", "ItemResource"), ("Array_StatModification", "Modifications")]),
            ("StatModification", [("int", "Rating"), ("Ref_StatType", "Type")]), ("ToolRestoreState", Item()),
        ];
        static (string, string)[] Item() => [("GGUUID", "ObjectUUID"), ("GGUUID", "ItemUUID"), ("bool", "IsSceneObject"), ("bool", "IsCurrent"), ("int", "EquipIndex"),
            ("Array_Ref_EquipSlot", "EquipSlots"), ("Ref_EquipSlot", "CurrentEquipSlot"), ("StreamingRef_ItemResource", "ItemResource"), ("float", "Amount"),
            ("Array_SocketedModification", "SocketedModifications"), ("Array_PermanentModification", "PermanentModifications"), ("GGUUID", "QuestId")];
        byte[] Record(int id, int layout, string path, Guid item, float amount) => [(byte)id, 1, (byte)layout, 255, 255, .. f.G(Guid.NewGuid()), 0, 0, 255, 0, 0,
            .. f.T(path), .. f.G(item), 7, .. BitConverter.GetBytes(amount), 0, 0, 255, 255];
        const string loot = "entities/lootdrops/robot_loot_items";
        byte[] stream = [.. new byte[24], 101, 1, 0,
            3, 1, 1, 3, .. Record(7, 2, loot, Shards, shards), .. Record(9, 3, "entities/weapons/bows_and_arrows/hunterbow", Guid.NewGuid(), 1), 0, 0, 0, 0,
            .. Record(11, 4, "entities/armor/outfits/outfitmodificationitems", Guid.NewGuid(), 1), 1, 6, 45, 2, 255, 255,
            5, 1, 1, 0, 255, 255, .. Enumerable.Repeat((byte)0xAB, 300)];

        List<byte> types = [7];
        foreach (var (name, id) in new[] { ("InventoryRestoreState", 101), ("ItemRestoreState", 7), ("WeaponRestoreState", 9), ("ModificationItemRestoreState", 11), ("ToolRestoreState", 15) }) types.AddRange([.. f.T(name), 1, (byte)id]);
        types.AddRange([.. f.T("ItemListRestoreState"), 2, 3, 5, .. f.T("Other"), 1, 13, 1, 2, .. Ranged.ToByteArray(), (byte)layouts.Length]);
        foreach (var l in layouts)
        {
            types.AddRange([.. f.T(l.Name), (byte)l.Members.Length]);
            foreach (var m in l.Members) types.AddRange([.. f.T(m.Type), .. f.T("StateSaving"), .. f.T(m.Name)]);
        }
        types.AddRange([1, .. f.T(loot)]);

        List<byte> pools = [1, .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(8192), .. f.block, .. BitConverter.GetBytes(f.text.Count)];
        for (var i = 0; i < f.text.Count; i++) pools.AddRange([.. BitConverter.GetBytes(SaveFile.Hash(Encoding.UTF8.GetBytes(f.text[i]))), .. BitConverter.GetBytes(f.offsets[i])]);
        pools.AddRange([1, 2, (byte)'H', 0, (byte)'i', 0, (byte)f.ids.Count, .. f.ids.SelectMany(g => g.ToByteArray()), .. new byte[255]]);
        byte[] data = [.. stream, .. types, .. pools, .. BitConverter.GetBytes(stream.Length), .. BitConverter.GetBytes(stream.Length + types.Count)];
        var file = new byte[1048980];
        "GGDS"u8.CopyTo(file);
        MD5.HashData(data).CopyTo(file, 0x380);
        BitConverter.GetBytes(data.Length).CopyTo(file, 0x390);
        data.CopyTo(file, 0x394);
        return file;
    }
}
