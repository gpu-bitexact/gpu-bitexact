using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Round 12: integer 3D fields (slang/bx_field.slang) against the C# mirror
/// (IntField), on large samples (x_field_a, x_field_b: even inputs a dense
/// block around the origin, odd inputs hashed points anywhere in the int
/// range), and the cost of one evaluation (b_fld_*).
/// </summary>
public static class FieldCheck
{
    public static readonly string[] LanesA = ["parting (weak planes)", "nodules", "pebbles", "vein"];
    public static readonly string[] LanesB = ["lenses", "log", "value fBm (3 octaves)", "Worley (d1, d2, id, point)"];

    public static (int X, int Y, int Z) Point(uint bits, out uint seed)
    {
        uint b = bits >> 1;
        if ((bits & 1u) == 0)
        {
            seed = 0x5EED0000u;
            return ((int)(b & 511u) - 256, (int)((b >> 9) & 511u) - 256, (int)((b >> 18) & 1023u) - 512);
        }
        var h = Hash.Pcg3d(bits, 0x9E3779B9u, 0x85EBCA6Bu);
        seed = Hash.Pcg(bits ^ 0x1234567u);
        return ((int)h.X, (int)h.Y, (int)h.Z);
    }

    public static U4 RefA(uint bits)
    {
        var (x, y, z) = Point(bits, out uint s);
        return new(IntField.Parting(x, y, z, s), IntField.Nodules(x, y, z, s), IntField.Pebbles(x, y, z, s), IntField.Vein(x, y, z, s));
    }

    public static U4 RefB(uint bits)
    {
        var (x, y, z) = Point(bits, out uint s);
        var w = IntField.Worley3(x, y, z, 5, 3, 7, 2, s);
        uint ww = Hash.Pcg(w.D1 ^ Hash.Pcg(w.D2 ^ Hash.Pcg(w.Id ^ (uint)w.Fx ^ ((uint)w.Fy << 11) ^ ((uint)w.Fz << 22))));
        return new(IntField.Lenses(x, y, z, s), IntField.Log(x, y, z, s), IntField.ValueFbm3(x, y, z, 6, 3, s), ww);
    }

    /// <summary>Share of each slot per example over the dense block (a sanity view of the fields).</summary>
    public static string SlotShares()
    {
        var names = new[] { "parting", "nodules", "pebbles", "vein", "lenses", "log" };
        var counts = new long[6, 4];
        const int n = 1 << 21;
        Parallel.For(0, n / 4096, blk =>
        {
            var l = new long[6, 4];
            for (int j = blk * 4096; j < blk * 4096 + 4096; j++)
            {
                uint bits = (uint)j << 1;
                var a = RefA(bits); var b = RefB(bits);
                uint[] v = [a.X, a.Y, a.Z, a.W, b.X, b.Y];
                for (int k = 0; k < 6; k++) l[k, Math.Min(v[k] & 0xFFu, 3u)]++;
            }
            lock (counts) for (int k = 0; k < 6; k++) for (int s = 0; s < 4; s++) counts[k, s] += l[k, s];
        });
        var sb = new StringBuilder("Slot shares over 2^21 cells of the dense block (slot 0 / 1 / 2 / 3+): ");
        sb.Append(string.Join("; ", names.Select((nm, k) => $"{nm} " + string.Join(" / ", Enumerable.Range(0, 4).Select(s => $"{100.0 * counts[k, s] / n:F1}%")))));
        return sb.ToString();
    }

    public static string Check(GpuDevice dev, ulong module, ulong samples, Action<string> log) =>
        "- " + ExhaustiveRun.Run(dev, module, "x_field_a", LanesA, RefA, log, samples) + "\n" +
        "- " + ExhaustiveRun.Run(dev, module, "x_field_b", LanesB, RefB, log, samples);

    /// <summary>GPU time per evaluation: 2^20 threads x iters evaluations each, median of repeats.</summary>
    public static string Bench(GpuDevice dev, ulong module, int repeats, uint iters = 16)
    {
        const uint n = 1u << 20;
        using var outBuf = dev.CreateBuffer((ulong)n * 16, MemoryKind.DeviceOnly);
        var kernels = new[] { "b_fld_parting", "b_fld_nodules", "b_fld_pebbles", "b_fld_vein", "b_fld_lenses", "b_fld_log", "b_fld_value", "b_fld_worley" };
        var sb = new StringBuilder();
        sb.AppendLine($"| kernel | GPU µs for 2^20 × {iters} evaluations | ns per evaluation | evaluations per ms | ms for 1920 × 1080 × 1 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var k in kernels)
        {
            ulong pipe = dev.Pipeline(module, k);
            dev.Dispatch(pipe, null, outBuf, new KernelParams(n, iters, 0xF1E1Du, 0), n / 64);
            var t = new List<double>();
            for (int r = 0; r < repeats; r++) t.Add(dev.Dispatch(pipe, null, outBuf, new KernelParams(n, iters, 0xF1E1Du, 0), n / 64)[0]);
            double us = t.OrderBy(x => x).ElementAt(t.Count / 2);
            double ns = us * 1000 / ((double)n * iters);
            sb.AppendLine($"| {k} | {us:F0} | {ns:F4} | {1e6 / ns:F0} | {1920.0 * 1080 * ns / 1e6:F3} |");
        }
        return sb.ToString();
    }

    /// <summary>The C# mirror's own speed (one thread), for the CPU side that expands blocks.</summary>
    public static string CpuBench()
    {
        var sb = new StringBuilder("C# mirror, one thread, ns per evaluation: ");
        var fns = new (string, Func<int, int, int, uint, uint>)[]
        {
            ("parting", IntField.Parting), ("nodules", IntField.Nodules), ("pebbles", IntField.Pebbles),
            ("vein", IntField.Vein), ("lenses", IntField.Lenses), ("log", IntField.Log),
        };
        var parts = new List<string>();
        foreach (var (name, fn) in fns)
        {
            uint acc = 0;
            for (int i = 0; i < 1 << 20; i++) acc ^= fn(i & 15, (i >> 4) & 15, i >> 8, 7u);   // warm-up (tiered JIT)
            var sw = Stopwatch.StartNew();
            const int m = 1 << 20;
            for (int i = 0; i < m; i++) acc ^= fn(i & 15, (i >> 4) & 15, i >> 8, 7u);       // 16 x 16 x 4096: block expansion order
            parts.Add($"{name} {sw.Elapsed.TotalMilliseconds * 1e6 / m:F0} (x{acc & 1})");
        }
        return sb.Append(string.Join(", ", parts)).ToString();
    }
}
