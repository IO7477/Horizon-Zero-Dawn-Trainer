using HzdTrainer;

static class SaveTests
{
    /// <summary>Runs on the made-up save, and on real saves when a folder is given. Real saves are only read.</summary>
    public static void Run(Action<string, bool> ok, Func<Action, bool> throws, ItemFile list, string tmp, string? realSaves)
    {
        (Guid, int)[] Stats(Item i) => i.Stats.Select(s => (list.Stats[s.Key], s.Value)).ToArray();
        var saves = new List<(string Name, byte[] Bytes)> { ("made-up save", FakeSave.Build(278)) };
        if (realSaves != null) saves.AddRange(Backup.Saves(realSaves).Select(f => (f.Name, File.ReadAllBytes(f.FullName))));
        foreach (var (name, bytes) in saves)
        {
            var s = new SaveFile(bytes);
            var count = s.Items.Count;
            var good = s.ToBytes().AsSpan().SequenceEqual(bytes);
            var shards = s.Items.Single(i => i.Id == FakeSave.Shards);
            s.SetAmount(shards.ObjectId, 54321);
            var skipped = 0;
            var added = new List<(int Id, Item Item)>();
            foreach (var i in list.Items.Where(i => i.CanAdd))
                try { added.Add((s.Add(i, 3, Stats(i)), i)); } catch (TrainerException) { skipped++; }
            var again = new SaveFile(s.ToBytes());
            good &= again.Items.Count == count + added.Count && again.Items[..count].Zip(new SaveFile(bytes).Items).All(p => p.First.ObjectId == p.Second.ObjectId && p.First.Id == p.Second.Id);
            good &= again.Items.Single(i => i.ObjectId == shards.ObjectId).Amount == 54321;
            good &= added.All(a => again.Items.Single(i => i.ObjectId == a.Id) is var n && n.Id == Guid.Parse(a.Item.Id!) && n.Path == a.Item.GamePath && n.Sockets.Count == a.Item.Sockets
                && n.Stats.Select(x => (x.Type!.Value, x.Rating)).SequenceEqual(Stats(a.Item)) && n.Amount == (a.Item.Stacks ? 3 : 1));
            var kept = 0;
            foreach (var i in again.Items.ToList()) try { again.Remove(i.ObjectId); } catch (TrainerException) { kept++; }
            var left = new SaveFile(again.ToBytes());
            good &= left.Items.Count == kept && left.Items.Count(i => !i.Equipped && added.Any(a => a.Id == i.ObjectId)) <= 3; // a few numbers match unrelated bytes by chance and are refused
            var refused = string.Join(", ", left.Items.Where(i => !i.Equipped).Select(i => list.Items.FirstOrDefault(l => l.Id == i.Id.ToString())?.Name ?? i.Path));
            var undone = new SaveFile(bytes);
            undone.Remove(undone.Add(list.Items.First(i => i.Category == "weapon"), 1, []));
            good &= undone.Items.Select(i => (i.ObjectId, i.Id, i.Amount)).SequenceEqual(new SaveFile(bytes).Items.Select(i => (i.ObjectId, i.Id, i.Amount)));
            var max = new SaveFile(bytes);
            var stats = max.Items.SelectMany(i => new[] { i.Stats }.Concat(i.Sockets.Select(x => x.Stats)).SelectMany((list, n) => list.Select((x, k) => (i.ObjectId, Socket: n - 1, Index: k, x.Type, x.Rating))))
                .Where(x => x.Type != null).ToList();
            List<int> Ratings(SaveFile f) => f.Items.SelectMany(i => i.Stats.Concat(i.Sockets.SelectMany(x => x.Stats))).Where(x => x.Type != null).Select(x => x.Rating).ToList();
            foreach (var v in stats) max.SetStat(v.ObjectId, v.Socket, v.Index, v.Type!.Value, SaveFile.MaxRating);
            max = new SaveFile(max.ToBytes());
            good &= Ratings(max).Count == stats.Count && Ratings(max).All(r => r == 300);
            foreach (var v in stats) max.SetStat(v.ObjectId, v.Socket, v.Index, v.Type!.Value, v.Rating);
            good &= max.ToBytes().AsSpan().SequenceEqual(bytes); // setting the old values again gives the same file
            ok($"{name}: {stats.Count} stats to 300 and back, {count} items, {added.Count} added, {skipped} refused, {left.Items.Count(i => i.Equipped)} equipped, others kept: {refused}", good && skipped == 0);
        }

        var fake = saves[0].Bytes;
        var m = new SaveFile(fake);
        var mod = m.Items.Single(i => i.Stats.Count == 1);
        m.SetStat(mod.ObjectId, -1, 0, list.Stats["Stealth"], 300);
        ok("stat changed", new SaveFile(m.ToBytes()).Items.Single(i => i.ObjectId == mod.ObjectId).Stats[0] is { Rating: 300 } x && x.Type == list.Stats["Stealth"]);
        var other = new SaveFile(FakeSave.Build(5));
        other.Remove(other.Items.Single(i => i.Id == FakeSave.Shards).ObjectId);
        ok("item deleted", new SaveFile(other.ToBytes()).Items.Count == 2 && throws(() => other.SetAmount(7, 1)));
        ok("limits", throws(() => m.SetStat(mod.ObjectId, -1, 0, list.Stats["Stealth"], 301)) && throws(() => m.SetAmount(mod.ObjectId, 0)) && throws(() => m.SetAmount(mod.ObjectId, float.NaN)));
        var broken = fake.ToArray(); broken[0x400] ^= 1;
        ok("damaged or foreign files refused", throws(() => new SaveFile(broken)) && throws(() => new SaveFile(new byte[10])) && throws(() => new SaveFile(new byte[1048980])));

        var root = Path.Combine(tmp, "saves"); var dir = Path.Combine(root, "1"); Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "quicksave1.dat"); File.WriteAllBytes(file, fake); File.WriteAllText(Path.Combine(dir, "profile.dat"), "x");
        var target = Path.Combine(tmp, "backups"); var edited = m.ToBytes();
        ok("refused while the game runs", throws(() => Backup.Replace(file, fake, edited, root, target, "HzdDummy.exe")) && File.ReadAllBytes(file).SequenceEqual(fake) && !Directory.Exists(target));
        ok("refused when the save changed", throws(() => Backup.Replace(file, edited, edited, root, target, "NoSuchGame.exe")) && File.ReadAllBytes(file).SequenceEqual(fake));
        ok("refused when the new data is bad", throws(() => Backup.Replace(file, fake, broken, root, target, "NoSuchGame.exe")) && File.ReadAllBytes(file).SequenceEqual(fake));
        var backup = Backup.Replace(file, fake, edited, root, target, "NoSuchGame.exe");
        ok("backed up, then written", File.ReadAllBytes(file).SequenceEqual(edited) && File.ReadAllBytes(Path.Combine(backup, "1", "quicksave1.dat")).SequenceEqual(fake) && Directory.GetFiles(dir).Length == 2);
        ok("save list skips the profile", Backup.Saves(root).Count == 1);
    }
}
