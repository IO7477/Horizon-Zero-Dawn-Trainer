using System.Globalization;
using System.Runtime.InteropServices;

namespace HzdTrainer;

/// <summary>Finds addresses holding a known 4-byte value, then narrows them down as the value changes.</summary>
public sealed class Scanner(Game game)
{
    public const int MaxResults = 20_000_000;
    const int Chunk = 4 * 1024 * 1024, Window = 64 * 1024;

    public List<ulong> Results { get; private set; } = [];

    /// <summary>Turns typed text into the 4 bytes to look for. Types: int32 or float.</summary>
    public static int Parse(string text, string type)
    {
        text = text.Trim();
        if (type == "int32" && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)) return i;
        if (type == "float" && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return BitConverter.SingleToInt32Bits(f);
        throw new TrainerException(type == "int32" ? "Enter a whole number without commas." : "Enter a number, for example 12.5.");
    }

    public static string Format(int bits, string type) => type == "float"
        ? BitConverter.Int32BitsToSingle(bits).ToString(CultureInfo.InvariantCulture)
        : bits.ToString(CultureInfo.InvariantCulture);

    public void First(int target, CancellationToken cancel)
    {
        var chunks = new List<(ulong Start, int Size)>();
        foreach (var (start, size) in game.WritableRegions())
            for (ulong o = 0; o < size; o += Chunk)
                chunks.Add((start + o, (int)Math.Min(Chunk, size - o)));

        var found = new List<ulong>[chunks.Count];
        long total = 0;
        Parallel.For(0, chunks.Count, Options(cancel), () => new byte[Chunk], (n, _, buffer) =>
        {
            var hits = found[n] = [];
            Search(chunks[n].Start, buffer.AsSpan(0, chunks[n].Size), target, hits);
            if (Interlocked.Add(ref total, hits.Count) > MaxResults)
                throw new TrainerException("Too many matches. Change the amount in-game to a less common number and start again.");
            return buffer;
        }, _ => { });
        Results = found.SelectMany(f => f).ToList();
    }

    void Search(ulong start, Span<byte> buffer, int target, List<ulong> hits)
    {
        if (!game.TryRead(start, buffer))
        {
            // Part of the block may have been freed since it was listed: retry page by page.
            if (buffer.Length <= 4096) return;
            for (var o = 0; o < buffer.Length; o += 4096)
                Search(start + (ulong)o, buffer.Slice(o, Math.Min(4096, buffer.Length - o)), target, hits);
            return;
        }
        var ints = MemoryMarshal.Cast<byte, int>(buffer);
        for (var at = 0; ;)
        {
            var i = ints[at..].IndexOf(target);
            if (i < 0) return;
            hits.Add(start + (ulong)(at + i) * 4);
            at += i + 1;
        }
    }

    /// <summary>Keeps only the earlier matches that now hold the new value.</summary>
    public void Next(int target, CancellationToken cancel)
    {
        var groups = new List<(int From, int To)>();
        for (int from = 0, i = 1; i <= Results.Count; i++)
            if (i == Results.Count || Results[i] - Results[from] > Window - 4) { groups.Add((from, i)); from = i; }

        var kept = new List<ulong>[groups.Count];
        Parallel.For(0, groups.Count, Options(cancel), () => new byte[Window], (n, _, buffer) =>
        {
            var hits = kept[n] = [];
            var (from, to) = groups[n];
            var start = Results[from];
            var span = buffer.AsSpan(0, (int)(Results[to - 1] - start) + 4);
            var whole = game.TryRead(start, span);
            for (var i = from; i < to; i++)
            {
                var cell = span.Slice((int)(Results[i] - start), 4);
                if ((whole || game.TryRead(Results[i], cell)) && BitConverter.ToInt32(cell) == target) hits.Add(Results[i]);
            }
            return buffer;
        }, _ => { });
        Results = kept.SelectMany(k => k).ToList();
    }

    // Leave cores free so the game keeps running smoothly.
    static ParallelOptions Options(CancellationToken cancel) =>
        new() { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
}
