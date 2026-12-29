namespace HzdTrainer;

/// <summary>The Save editor tab. Changes are collected in memory until "Write to save" is confirmed.</summary>
public partial class MainForm
{
    readonly ComboBox slots = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
    readonly TextBox filter = new() { Width = 140 };
    readonly ListView owned = Table("Name", "Category", "Amount", "Stats and slots");
    readonly Button amount = Button("Change amount..."), stats = Button("Edit stats..."), add = Button("Add item..."),
        remove = Button("Delete"), discard = Button("Discard changes"), write = Button("Write to save...");
    readonly ComboBox origin = Dialogs.OriginBox();
    readonly List<string> pending = [];

    ItemFile itemList = new();
    SaveFile? save;
    byte[] original = [];
    int shownSlot = -1;

    record Slot(string Path, DateTime Time)
    {
        public override string ToString() => $"{System.IO.Path.GetFileNameWithoutExtension(Path)}   {Time:yyyy-MM-dd HH:mm}";
    }

    TabPage BuildSaveTab()
    {
        var refresh = Button("Refresh");
        var restore = Button("Restore a backup...");
        refresh.Click += (_, _) => { if (DiscardAllowed()) Try(LoadSlots); };
        restore.Click += (_, _) => Try(RestoreBackup);
        amount.Click += (_, _) => Try(ChangeAmount);
        stats.Click += (_, _) => Try(EditStats);
        add.Click += (_, _) => Try(AddItem);
        remove.Click += (_, _) => Try(RemoveItems);
        origin.SelectedIndexChanged += (_, _) => ShowSave();
        discard.Click += (_, _) => Try(LoadSlot);
        write.Click += (_, _) => Try(WriteSave);
        filter.TextChanged += (_, _) => ShowSave();
        owned.SelectedIndexChanged += (_, _) => UpdateSaveButtons();
        slots.SelectedIndexChanged += (_, _) =>
        {
            if (slots.SelectedIndex == shownSlot) return;
            if (!DiscardAllowed()) { slots.SelectedIndex = shownSlot; return; }
            Try(LoadSlot);
        };
        (owned.Columns[0].Width, owned.Columns[1].Width, owned.Columns[2].Width, owned.Columns[3].Width) = (270, 100, 80, 380);

        var page = new TabPage("Save editor");
        page.Controls.Add(owned);
        page.Controls.Add(Row(add, remove, amount, stats, Caption("Show:"), origin, Caption("Find:"), filter));
        page.Controls.Add(Row(Caption("Save:"), slots, refresh, restore, discard, write));
        page.Enter += (_, _) => { if (slots.Items.Count == 0) Try(LoadSlots); };
        UpdateSaveButtons();
        return page;
    }

    static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };

    bool DiscardAllowed() => pending.Count == 0 || Dialogs.Confirm(this, $"{pending.Count} change(s) are not written to the save yet. Discard them?");

    void LoadSlots()
    {
        var path = (slots.SelectedItem as Slot)?.Path;
        save = null;
        pending.Clear();
        shownSlot = -1;
        slots.Items.Clear();
        ShowSave();
        foreach (var f in Backup.Saves(Backup.SaveFolder)) slots.Items.Add(new Slot(f.FullName, f.LastWriteTime));
        if (slots.Items.Count == 0) throw new TrainerException($"No save files found in {Backup.SaveFolder}");
        slots.SelectedIndex = Math.Max(0, slots.Items.Cast<Slot>().ToList().FindIndex(s => s.Path == path));
    }

    void LoadSlot()
    {
        save = null;
        pending.Clear();
        shownSlot = slots.SelectedIndex;
        try
        {
            if (slots.SelectedItem is not Slot slot) return;
            try { original = File.ReadAllBytes(slot.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException($"The save could not be opened: {e.Message}"); }
            save = new SaveFile(original);
            message.Text = $"Loaded {slot}. Nothing is written until you press Write to save.";
        }
        finally { ShowSave(); }
    }

    Item? Known(Guid? id) => itemList.Items.FirstOrDefault(i => Guid.TryParse(i.Id, out var g) && g == id);

    string NameOf(SaveItem i) => Known(i.Id)?.Name ?? i.Path[(i.Path.LastIndexOf('/') + 1)..];

    string CategoryOf(SaveItem i) => i.Stats.Count > 0 ? "modification" : Known(i.Id)?.Category ?? "other";

    string Describe(IEnumerable<SaveStat> list) => string.Join(", ", list.Select(s => $"{itemList.StatName(s.Type)} {s.Rating}"));

    string Details(SaveItem i) => i.Stats.Count > 0 ? Describe(i.Stats)
        : string.Join("; ", i.Sockets.Select((s, n) => $"Slot {n + 1}: {(s.Stats.Count == 0 ? "empty" : Describe(s.Stats))}"));

    void ShowSave(int select = 0)
    {
        owned.BeginUpdate();
        owned.Items.Clear();
        foreach (var i in (save?.Items ?? []).Where(i => Dialogs.OriginMatches(origin, Known(i.Id)?.IsDlc ?? Item.IsDlcPath(i.Path)) && NameOf(i).Contains(filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(i => CategoryOf(i) == "other").ThenBy(CategoryOf).ThenBy(NameOf))
        {
            var row = new ListViewItem([NameOf(i), CategoryOf(i), i.Amount.ToString("0.##"), Details(i)]) { Tag = i.ObjectId };
            owned.Items.Add(row);
            if (i.ObjectId == select) { row.Selected = true; row.EnsureVisible(); }
        }
        owned.EndUpdate();
        UpdateSaveButtons();
    }

    SaveItem? Selected => owned.SelectedItems.Count == 1 ? save?.Items.FirstOrDefault(i => i.ObjectId == (int)owned.SelectedItems[0].Tag!) : null;

    // Weapons, outfits and modifications are always stored one per entry.
    bool HasAmount(SaveItem i) => i.Type is "ItemRestoreState" or "ToolRestoreState" && (Known(i.Id)?.Stacks ?? true) && CategoryOf(i) is not ("weapon" or "outfit" or "modification") && i.Sockets.Count == 0;

    void UpdateSaveButtons()
    {
        var item = Selected;
        amount.Enabled = item != null && HasAmount(item);
        stats.Enabled = item != null && (item.Stats.Count > 0 || item.Sockets.Any(s => s.Stats.Count > 0));
        add.Enabled = save != null;
        remove.Enabled = save != null && owned.SelectedItems.Count > 0;
        discard.Enabled = write.Enabled = pending.Count > 0;
        write.Text = pending.Count > 0 ? $"Write to save ({pending.Count})..." : "Write to save...";
    }

    void Changed(string text, int select)
    {
        pending.Add(text);
        message.Text = text + ". Not written to the save yet.";
        ShowSave(select);
    }

    void ChangeAmount()
    {
        if (Selected is not { } i) return;
        var text = Dialogs.Ask(this, "Change amount", $"New amount of {NameOf(i)}:", i.Amount.ToString("0.##"));
        if (text == null) return;
        var n = Scanner.Parse(text, "int32");
        save!.SetAmount(i.ObjectId, n);
        Changed($"{NameOf(i)}: {i.Amount:0.##} to {n}", i.ObjectId);
    }

    void RemoveItems()
    {
        var chosen = owned.SelectedItems.Cast<ListViewItem>().Select(r => save!.Items.First(i => i.ObjectId == (int)r.Tag!)).ToList();
        var special = chosen.Where(i => CategoryOf(i) == "other").Select(NameOf).ToList();
        if (special.Count > 0 && !Dialogs.Confirm(this, $"These may be story or collectible items:\n\n{string.Join("\n", special.Take(15))}\n\nDeleting them could block a quest. Continue?")) return;
        var kept = new List<string>();
        var done = 0;
        foreach (var i in chosen)
            try
            {
                save!.Remove(i.ObjectId);
                pending.Add($"Delete {NameOf(i)}" + (i.Amount > 1 ? $" x{i.Amount:0.##}" : ""));
                done++;
            }
            catch (TrainerException e) { kept.Add($"{NameOf(i)}: {e.Message}"); }
        ShowSave();
        message.Text = kept.Count > 0 ? $"{done} deleted. Not deleted: {string.Join(" ", kept.Take(3))}" : $"{done} item(s) deleted. Not written to the save yet.";
    }

    void EditStats()
    {
        if (Selected is not { } i) return;
        var rows = i.Stats.Select((s, n) => (Socket: -1, Index: n, Stat: s))
            .Concat(i.Sockets.SelectMany((s, k) => s.Stats.Select((t, n) => (Socket: k, Index: n, Stat: t)))).ToList();
        var edited = Dialogs.Stats(this, NameOf(i), itemList.Stats, rows.Select(r => (r.Socket < 0 ? $"Stat {r.Index + 1}" : $"Slot {r.Socket + 1}, stat {r.Index + 1}", r.Stat)).ToList());
        if (edited == null) return;
        var done = new List<string>();
        for (var n = 0; n < rows.Count; n++)
        {
            var (socket, index, old) = rows[n];
            var (type, rating) = edited[n];
            if (type == old.Type && rating == old.Rating) continue;
            save!.SetStat(i.ObjectId, socket, index, type, rating);
            done.Add($"{itemList.StatName(old.Type)} {old.Rating} to {itemList.StatName(type)} {rating}");
        }
        if (done.Count > 0) Changed($"{NameOf(i)}: {string.Join(", ", done)}", i.ObjectId);
    }

    void AddItem()
    {
        if (Dialogs.PickItem(this, itemList) is not var (item, count)) return;
        var id = Guid.Parse(item.Id!);
        if (item.Stacks && save!.Items.FirstOrDefault(i => i.Id == id && HasAmount(i)) is { } have)
        {
            save.SetAmount(have.ObjectId, have.Amount + count);
            Changed($"{item.Name}: {have.Amount:0.##} to {have.Amount + count:0.##}", have.ObjectId);
            return;
        }
        var added = save!.Add(item, count, item.Stats.Select(s => (itemList.Stats[s.Key], s.Value)).ToList());
        filter.Clear();
        origin.SelectedIndex = 0;
        Changed(item.Stacks ? $"Add {item.Name} x{count}" : $"Add {item.Name}", added);
    }

    void WriteSave()
    {
        if (save == null || config == null || slots.SelectedItem is not Slot slot) return;
        var shown = pending.Take(15).Select(p => $"   - {p}").ToList();
        if (pending.Count > shown.Count) shown.Add($"   - and {pending.Count - shown.Count} more");
        var steps = $"1. Copy all your saves to a new folder in {Path.Combine(Root, "backups")}\n2. Change {Path.GetFileName(slot.Path)}:\n{string.Join("\n", shown)}\n3. Read the save back and check it.\n\nContinue?";
        if (!Dialogs.Confirm(this, steps)) return;
        var backup = Backup.Replace(slot.Path, original, save.ToBytes(), Backup.SaveFolder, Path.Combine(Root, "backups"), config.ProcessName);
        LoadSlots();
        message.Text = $"Written and checked. Load {Path.GetFileNameWithoutExtension(slot.Path)} in the game to try it. Backup: {backup}";
    }

    void RestoreBackup()
    {
        if (config == null || slots.SelectedItem is not Slot slot) throw new TrainerException("Choose the save to restore first.");
        if (!DiscardAllowed()) return;
        var name = Path.GetFileName(slot.Path);
        using var open = new OpenFileDialog { Title = $"Choose the backup of {name}", Filter = $"{name}|{name}", InitialDirectory = Path.Combine(Root, "backups") };
        if (open.ShowDialog(this) != DialogResult.OK) return;
        byte[] bytes, now;
        try { (bytes, now) = (File.ReadAllBytes(open.FileName), File.ReadAllBytes(slot.Path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new TrainerException(e.Message); }
        if (!Dialogs.Confirm(this, $"1. Copy all your saves to a new backup folder.\n2. Replace {name} with\n   {open.FileName}\n3. Read it back and check it.\n\nContinue?")) return;
        Backup.Replace(slot.Path, now, bytes, Backup.SaveFolder, Path.Combine(Root, "backups"), config.ProcessName);
        LoadSlots();
        message.Text = $"Restored {name}.";
    }
}
