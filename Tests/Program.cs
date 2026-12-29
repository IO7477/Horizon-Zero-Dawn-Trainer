using System.Diagnostics; using HzdTrainer;
int bad = 0; void Ok(string n, bool c) { Console.WriteLine((c ? "ok   " : "FAIL ") + n); if (!c) bad++; }
bool Throws(Action a) { try { a(); return false; } catch (TrainerException) { return true; } }
var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()); Directory.CreateDirectory(tmp);
var a = Config.LoadAddresses(tmp); var items = Config.LoadItems(tmp);
Ok("defaults created", File.Exists(Path.Combine(tmp, "items.json")) && a.Values.All(v => v.ModuleOffset == null) && items.Items.Count > 200 && items.Items.Select(i => i.Id).Distinct().Count() == items.Items.Count);
File.WriteAllText(Path.Combine(tmp, "items.json"), "{\"items\":[{\"name\":\"mine\"}]}"); Ok("old item list kept aside", Config.LoadItems(tmp).Items.Count == items.Items.Count && Directory.GetFiles(tmp, "items.old-*").Length == 1);
Ok("hex", Config.Hex("0x1F") == 31 && Throws(() => Config.Hex("zz")));
File.WriteAllText(Path.Combine(tmp, "items.json"), "{\"version\":3,\"items\":[{\"name\":\"a\",\"id\":\"nope\"}]}"); Ok("bad id refused", Throws(() => Config.LoadItems(tmp)));
Ok("parse", Scanner.Parse("-5", "int32") == -5 && Throws(() => Scanner.Parse("1,000", "int32")) && Scanner.Format(Scanner.Parse("12.5", "float"), "float") == "12.5");
var src = Path.Combine(tmp, "s"); Directory.CreateDirectory(Path.Combine(src, "1")); File.WriteAllText(Path.Combine(src, "1", "x.dat"), "abc");
var (to, n) = Backup.Run(src, Path.Combine(tmp, "b")); Ok("backup", n == 1 && File.ReadAllText(Path.Combine(to, "1", "x.dat")) == "abc" && Throws(() => Backup.Run(Path.Combine(tmp, "none"), tmp)));
Ok("not running", Throws(() => new Game("NoSuchGame.exe")));
var p = Process.Start(new ProcessStartInfo(args[0]) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
var w = p.StandardOutput.ReadLine()!.Split(' ').Select(ulong.Parse).ToArray();
void Set(int v) { p.StandardInput.WriteLine(v); p.StandardInput.Flush(); p.StandardOutput.ReadLine(); }
var g = new Game("HzdDummy.exe"); Console.WriteLine($"version {g.Version} base {g.Base:X}");
var s = new Scanner(g); var t = Stopwatch.StartNew(); s.First(987654, default);
Console.WriteLine($"first {s.Results.Count} in {t.ElapsedMilliseconds} ms over {g.WritableRegions().Sum(r => (long)r.Size) >> 20} MB");
Ok("first scan finds it and the decoys", s.Results.Contains(w[0]) && s.Results.Count >= 3);
Set(987600); s.Next(987600, default); Ok("next scan leaves only it", s.Results.SequenceEqual([w[0]]));
Ok("pointer path", g.Resolve((long)(w[1] - g.Base), [28]) == w[0]);
s = new Scanner(g); s.First(77, default); var many = s.Results.Count; Set(77); s.Next(77, default); Console.WriteLine($"many {many} -> {s.Results.Count}"); Ok("dense results survive", s.Results.Count > many * 0.99 && many > 3000);
Ok("cancel", ((Func<bool>)(() => { try { s.First(1, new CancellationToken(true)); return false; } catch (OperationCanceledException) { return true; } }))());
SaveTests.Run(Ok, Throws, items, tmp, args.ElementAtOrDefault(1));
var bits = new byte[4]; int Now() { g.TryRead(w[0], bits); return BitConverter.ToInt32(bits); }
g.Write(w[0], 77, 4242); Ok("memory write", Now() == 4242); Ok("stale value refused", Throws(() => g.Write(w[0], 77, 1)) && Now() == 4242); Ok("bad address refused", Throws(() => g.Write(8, 0, 1)));
p.Kill(); p.WaitForExit(); Ok("notices exit", !g.Alive); g.Dispose();
Console.WriteLine(bad == 0 ? "ALL PASSED" : $"{bad} FAILED"); return bad;
