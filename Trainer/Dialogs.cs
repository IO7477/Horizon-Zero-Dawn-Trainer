namespace HzdTrainer;

static class Dialogs
{
    public static bool Confirm(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "Please confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    static (Form Form, TableLayoutPanel Body, Button Ok) Create(string title, int columns)
    {
        var body = new TableLayoutPanel { AutoSize = true, ColumnCount = columns, Padding = new Padding(10), Dock = DockStyle.Fill };
        var form = new Form
        {
            Text = title, AutoScaleMode = AutoScaleMode.Dpi, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent
        };
        form.Controls.Add(body);
        return (form, body, new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK });
    }

    static bool Show(IWin32Window owner, Form form, TableLayoutPanel body, Button ok)
    {
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var row = new FlowLayoutPanel { AutoSize = true };
        row.Controls.AddRange([ok, cancel]);
        body.Controls.Add(row);
        body.SetColumnSpan(row, body.ColumnCount);
        (form.AcceptButton, form.CancelButton) = (ok, cancel);
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    static Label Label(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };

    public static ComboBox OriginBox()
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
        box.Items.AddRange(["All", "Base game", "DLC"]);
        box.SelectedIndex = 0;
        return box;
    }

    public static bool OriginMatches(ComboBox box, bool isDlc) => box.SelectedIndex <= 0 || isDlc == (box.SelectedIndex == 2);

    public static string? Ask(IWin32Window owner, string title, string question, string value)
    {
        var (form, body, ok) = Create(title, 1);
        using var _ = form;
        var box = new TextBox { Width = 260, Text = value };
        body.Controls.Add(Label(question));
        body.Controls.Add(box);
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return Show(owner, form, body, ok) ? box.Text : null;
    }

    /// <summary>Edits the stats of one or more modifications. A row set to "(none)" is left out.</summary>
    public static List<List<SaveStat>>? Stats(IWin32Window owner, string title, Dictionary<string, Guid> types, List<(string Label, List<SaveStat> Stats)> mods)
    {
        const string none = "(none)", unknown = "Unknown stat";
        var (form, body, ok) = Create(title, 3);
        using var _ = form;
        var edits = mods.Select(_ => new List<Func<SaveStat?>>()).ToList();
        for (var m = 0; m < mods.Count; m++)
            for (var n = 0; n < Math.Max(SaveFile.MaxStats, mods[m].Stats.Count); n++)
            {
                var stat = mods[m].Stats.ElementAtOrDefault(n);
                var known = types.FirstOrDefault(t => t.Value == stat?.Type).Key;
                var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
                type.Items.AddRange([none, .. types.Keys]);
                if (stat != null && known == null) type.Items.Add(unknown);
                type.SelectedItem = stat == null ? none : known ?? unknown;
                var rating = new NumericUpDown { Minimum = 1, Maximum = SaveFile.MaxRating, Value = Math.Clamp(stat?.Rating ?? 50, 1, SaveFile.MaxRating), Width = 70, Enabled = stat != null };
                type.SelectedIndexChanged += (_, _) => rating.Enabled = (string)type.SelectedItem! != none;
                body.Controls.Add(Label($"{mods[m].Label} {n + 1}"));
                body.Controls.Add(type);
                body.Controls.Add(rating);
                edits[m].Add(() => (string)type.SelectedItem! switch
                {
                    none => null,
                    unknown => new SaveStat(stat!.Type, (int)rating.Value),
                    var name => new SaveStat(types[name], (int)rating.Value)
                });
            }
        var hint = Label($"Choose a stat in an empty row to add it, or {none} to remove it.\nThe game's own items go up to 101. Higher values are untested in the game.\nBonuses stop growing at 300 in total, or 200 for Spear damage.");
        body.Controls.Add(hint);
        body.SetColumnSpan(hint, body.ColumnCount);
        return Show(owner, form, body, ok) ? edits.Select(e => e.Select(read => read()).OfType<SaveStat>().ToList()).ToList() : null;
    }

    public static (Item Item, int Count)? PickItem(IWin32Window owner, ItemFile items)
    {
        var (form, body, ok) = Create("Add item", 2);
        using var _ = form;
        var category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        category.Items.AddRange(["all", "weapon", "outfit", "modification", "ammo", "potion", "trap", "resource"]);
        var origin = OriginBox();
        var search = new TextBox { Width = 300 };
        var list = new ListBox { Width = 300, Height = 260, DisplayMember = nameof(Item.Name) };
        var details = new Label { AutoSize = false, Width = 300, Height = 40 };
        var count = new NumericUpDown { Minimum = 1, Maximum = 99_999, Width = 100 };
        void Fill()
        {
            list.Items.Clear();
            list.Items.AddRange(items.Items.Where(i => i.CanAdd && !string.IsNullOrEmpty(i.Id) && (category.SelectedIndex == 0 || i.Category == (string?)category.SelectedItem) && OriginMatches(origin, i.IsDlc)
                && i.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderBy(i => i.Name).ToArray<object>());
            if (list.Items.Count > 0) list.SelectedIndex = 0; else Pick();
        }
        void Pick()
        {
            var item = list.SelectedItem as Item;
            ok.Enabled = item != null;
            count.Enabled = item?.Stacks == true;
            if (!count.Enabled) count.Value = 1;
            details.Text = item == null ? "" : item.Stats.Count > 0 ? string.Join(", ", item.Stats.Select(s => $"{s.Key} {s.Value}"))
                : item.Stacks ? "" : $"{item.Sockets} empty modification slot(s)";
        }
        category.SelectedIndexChanged += (_, _) => Fill();
        origin.SelectedIndexChanged += (_, _) => Fill();
        search.TextChanged += (_, _) => Fill();
        list.SelectedIndexChanged += (_, _) => Pick();
        foreach (var (label, control) in new (string, Control)[] { ("Show:", origin), ("Category:", category), ("Find:", search), ("Item:", list), ("", details), ("Amount:", count) })
        {
            body.Controls.Add(Label(label));
            body.Controls.Add(control);
        }
        category.SelectedIndex = 0;
        return Show(owner, form, body, ok) && list.SelectedItem is Item picked ? (picked, (int)count.Value) : null;
    }
}
