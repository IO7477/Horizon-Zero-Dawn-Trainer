namespace HzdTrainer;

public partial class MainForm : Form
{
    const int MaxShown = 200;
    static readonly string Root = AppContext.BaseDirectory;

    readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = true, Font = new Font("Segoe UI", 12, FontStyle.Bold), Text = "Looking for the game..." };
    readonly Label message = new() { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 6, 0, 6) };
    readonly TextBox input = new() { Width = 140 };
    readonly ComboBox type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    readonly Button first = Button("First scan"), next = Button("Next scan"), stop = Button("Cancel"), reset = Button("Start over"), change = Button("Change value..."), undo = Button("Undo change");
    readonly ListView matches = Table("Address", "Current value", "Location");
    readonly ListView values = Table("Name", "Value", "Address", "Verified");
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };

    AddressConfig? config;
    (ulong Address, int Old, int New, string Type)? lastChange;
    Game? game;
    Scanner? scanner;
    CancellationTokenSource? scan;

    string Type => type.SelectedIndex == 1 ? "float" : "int32";

    public MainForm()
    {
        Text = "HZD Remastered Trainer 0.4.1";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(760, 460);
        type.Items.AddRange(["Whole number", "Decimal"]);
        type.SelectedIndex = 0;

        var reload = Button("Reload config");
        var read = Button("Read values");
        var backup = Button("Back up saves");
        reload.Click += (_, _) => LoadConfig();
        read.Click += (_, _) => ReadValues();
        backup.Click += (_, _) => Try(() => { var (to, n) = Backup.Run(Backup.SaveFolder, Path.Combine(Root, "backups")); message.Text = $"Copied {n} save files to {to}"; });
        first.Click += async (_, _) => await Scan(isFirst: true);
        next.Click += async (_, _) => await Scan(isFirst: false);
        stop.Click += (_, _) => scan?.Cancel();
        reset.Click += (_, _) => { scanner = null; ShowMatches(); message.Text = "Enter the number you see in the game, then press First scan."; };

        change.Click += (_, _) => Try(ChangeValue);
        undo.Click += (_, _) => Try(UndoChange);
        matches.SelectedIndexChanged += (_, _) => UpdateButtons();

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var find = new TabPage("Find value");
        find.Controls.Add(matches);
        var amount = new Label { Text = "Number shown in the game:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        find.Controls.Add(Row(amount, input, type, first, next, stop, reset, change, undo));
        var saved = new TabPage("Saved values");
        saved.Controls.Add(values);
        saved.Controls.Add(Row(read));
        tabs.TabPages.AddRange([find, saved, BuildSaveTab()]);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(Row(reload, backup), 0, 1);
        layout.Controls.Add(tabs, 0, 2);
        layout.Controls.Add(message, 0, 3);
        Controls.Add(layout);

        timer.Tick += (_, _) => Poll();
        LoadConfig();
        Poll();
        timer.Start();
        FormClosing += (_, e) =>
        {
            if (!DiscardAllowed()) { e.Cancel = true; return; }
            timer.Stop();
            scan?.Cancel();
        };
    }

    static Button Button(string text) => new() { Text = text, AutoSize = true };

    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        row.Controls.AddRange(controls);
        return row;
    }

    static ListView Table(params string[] columns)
    {
        var t = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        foreach (var c in columns) t.Columns.Add(c, 185);
        return t;
    }

    void Try(Action action)
    {
        try { action(); } catch (TrainerException e) { message.Text = e.Message; }
    }

    void LoadConfig()
    {
        if (scan != null) return;
        config = null;
        Detach();
        Try(() =>
        {
            var loaded = Config.LoadAddresses(Path.Combine(Root, "config"));
            var list = Config.LoadItems(Path.Combine(Root, "config"));
            config = loaded;
            itemList = list;
            ShowValues([]);
            ShowSave();
            message.Text = "Enter the number you see in the game, then press First scan.";
        });
        if (config == null) status.Text = "Config error";
        UpdateButtons();
    }

    void Detach()
    {
        game?.Dispose();
        game = null;
        scanner = null;
        lastChange = null;
        ShowMatches();
    }

    void Poll()
    {
        if (config == null || scan != null) return;
        if (game is { Alive: false }) { Detach(); message.Text = "The game closed. Addresses found earlier are no longer valid."; }
        if (game == null)
            try { game = new Game(config.ProcessName); }
            catch (TrainerException e) { status.Text = $"Not attached: {e.Message}"; }
        if (game != null)
        {
            status.Text = $"Attached, game version {game.Version}"
                + (game.Version == config.GameVersion ? "" : $". The config is for {config.GameVersion}");
            RefreshMatches();
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        var idle = scan == null;
        first.Enabled = idle && game != null && scanner == null;
        next.Enabled = idle && game != null && scanner is { Results.Count: > 0 };
        reset.Enabled = idle && scanner != null;
        change.Enabled = idle && game != null && matches.SelectedItems.Count == 1;
        undo.Enabled = idle && game != null && lastChange != null;
        type.Enabled = idle && scanner == null;
        stop.Enabled = !idle;
    }

    async Task Scan(bool isFirst)
    {
        if (game == null || scan != null) return;
        int target;
        try { target = Scanner.Parse(input.Text, Type); }
        catch (TrainerException e) { message.Text = e.Message; return; }
        var s = isFirst ? new Scanner(game) : scanner!;
        using var cancel = scan = new CancellationTokenSource();
        message.Text = "Scanning...";
        UpdateButtons();
        try
        {
            await Task.Run(() => { if (isFirst) s.First(target, cancel.Token); else s.Next(target, cancel.Token); });
            scanner = s;
            var n = s.Results.Count;
            message.Text = n switch
            {
                0 => "No matches. Press Start over, and try Decimal if Whole number did not work.",
                <= 5 => $"{n} match(es) left. Change the amount once more in the game and check that the current value follows it.",
                _ => $"{n:N0} matches. Change the amount in the game, enter the new number, then press Next scan."
            };
        }
        catch (OperationCanceledException) { message.Text = "Scan cancelled."; }
        catch (TrainerException e) { message.Text = e.Message; }
        catch (AggregateException e) { message.Text = e.InnerExceptions[0].Message; }
        finally { scan = null; }
        if (IsDisposed) { game?.Dispose(); return; }
        ShowMatches();
        UpdateButtons();
    }

    void ShowMatches()
    {
        matches.BeginUpdate();
        matches.Items.Clear();
        foreach (var a in (scanner?.Results ?? []).Take(MaxShown))
        {
            var fixedPlace = game != null && a >= game.Base && a < game.Base + game.ModuleSize;
            var place = fixedPlace ? $"Fixed: game + 0x{a - game!.Base:X}" : "Temporary";
            matches.Items.Add(new ListViewItem([$"0x{a:X}", "", place]) { Tag = a });
        }
        matches.EndUpdate();
        RefreshMatches();
    }

    void RefreshMatches()
    {
        if (game == null) return;
        Span<byte> raw = stackalloc byte[4];
        foreach (ListViewItem row in matches.Items)
        {
            var text = game.TryRead((ulong)row.Tag!, raw) ? Scanner.Format(BitConverter.ToInt32(raw), Type) : "unreadable";
            if (row.SubItems[1].Text != text) row.SubItems[1].Text = text;
        }
    }

    void ChangeValue()
    {
        if (game == null || matches.SelectedItems.Count != 1) return;
        var address = (ulong)matches.SelectedItems[0].Tag!;
        var raw = new byte[4];
        if (!game.TryRead(address, raw)) throw new TrainerException("That address can no longer be read. Scan again.");
        var old = BitConverter.ToInt32(raw);
        var now = Scanner.Format(old, Type);
        var text = Dialogs.Ask(this, "Change value", $"New value for 0x{address:X} (now {now}):", now);
        if (text == null) return;
        var value = Scanner.Parse(text, Type);
        var steps = $"This writes to the running game:\n\n1. Check that 0x{address:X} still holds {now}.\n2. Replace it with {Scanner.Format(value, Type)}.\n3. Read it back to confirm.\n\n"
            + "A wrong address can crash the game, so save in the game first. Continue?";
        if (!Dialogs.Confirm(this, steps)) return;
        game.Write(address, old, value);
        lastChange = (address, old, value, Type);
        message.Text = $"Changed {now} to {Scanner.Format(value, Type)}. Check that the game shows it and keeps it.";
        RefreshMatches();
        UpdateButtons();
    }

    void UndoChange()
    {
        if (game == null || lastChange is not var (address, old, value, kind)) return;
        game.Write(address, value, old);
        lastChange = null;
        message.Text = $"Changed back to {Scanner.Format(old, kind)}.";
        RefreshMatches();
        UpdateButtons();
    }

    void ShowValues(Dictionary<ValueEntry, (string Value, string Address)> results)
    {
        values.Items.Clear();
        foreach (var v in config!.Values)
        {
            var (value, address) = results.GetValueOrDefault(v, ("-", v.ModuleOffset == null ? "not found yet" : "-"));
            values.Items.Add(new ListViewItem([v.Name, value, address, v.Verified ? "yes" : "no"]));
        }
    }

    void ReadValues()
    {
        if (config == null || game == null) { message.Text = "Start the game first."; return; }
        if (game.Version != config.GameVersion) { message.Text = "The game version differs from the config, so saved addresses are not used. Scan again first."; return; }
        var results = new Dictionary<ValueEntry, (string, string)>();
        var notes = new List<string>();
        foreach (var v in config.Values.Where(v => v.ModuleOffset != null))
            try
            {
                var address = game.Resolve(Config.Hex(v.ModuleOffset!), v.PointerOffsets.Select(Config.Hex));
                var raw = new byte[4];
                if (!game.TryRead(address, raw)) throw new TrainerException("could not be read.");
                results[v] = (Scanner.Format(BitConverter.ToInt32(raw), v.Type), $"0x{address:X}");
            }
            catch (TrainerException e) { notes.Add($"{v.Name}: {e.Message}"); }
        ShowValues(results);
        message.Text = notes.Count > 0 ? string.Join(" ", notes) : results.Count > 0 ? $"Read {results.Count} value(s)." : "No saved addresses yet. Use the Find value tab.";
    }
}
