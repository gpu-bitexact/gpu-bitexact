using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// The depression pipeline computed chunk by chunk: every dispatch touches one
/// chunk window and reads at most one cell beyond it. Chunks are visited in a
/// given order; the non-local steps are repeated over all chunks until no
/// chunk changes. The result must equal the whole-map computation bit for bit,
/// for every chunk size and order.
/// </summary>
public static class Chunks
{
    const int TS = 32;
    const uint INF = 0xFFFFFFFFu;

    public sealed record Outcome(uint[] W, uint[] Dist, uint[] Label, uint[] Receiver, uint[] Area,
        int[] Sweeps, int Dispatches, int Submits, double GpuMs, double WallMs);

    public static List<(int X, int Y)> Order(int chunksPerSide, string kind, uint seed = 1)
    {
        var all = new List<(int, int)>();
        for (int y = 0; y < chunksPerSide; y++)
            for (int x = 0; x < chunksPerSide; x++)
                all.Add((x, y));
        switch (kind)
        {
            case "rows": break;
            case "reverse": all.Reverse(); break;
            case "columns": all = all.OrderBy(c => c.Item1).ThenBy(c => c.Item2).ToList(); break;
            case "random":
                var rng = new Rng(seed);
                for (int i = all.Count - 1; i > 0; i--) { int j = (int)(rng.Next() % (uint)(i + 1)); (all[i], all[j]) = (all[j], all[i]); }
                break;
            default: throw new ArgumentException(kind);
        }
        return all;
    }

    public static Outcome Run(GpuDevice dev, int log2W, int chunkSide, string orderKind)
    {
        int w = 1 << log2W, n = w * w;
        int ct = chunkSide / TS, cps = w / chunkSide;
        var order = Order(cps, orderKind);
        using var d = new Depressions(dev);
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        ulong T(string e) => dev.Pipeline(terr, e);
        var ctl = d.Temp(8, MemoryKind.Upload);
        int dispatches = 0, submits = 0;
        double gpuUs = 0;
        var sw = Stopwatch.StartNew();

        KernelParams Pc((int X, int Y) c, uint mode, uint count = 0) =>
            new(count == 0 ? (uint)n : count, mode | ((uint)ct << 8), (uint)(c.X * ct) | ((uint)(c.Y * ct) << 16), (uint)log2W);
        uint groups = (uint)(ct * ct);

        void Submit(List<GpuDevice.Step> steps)
        {
            gpuUs += dev.RunSequence(steps);
            dispatches += steps.Count; submits++;
            steps.Clear();
        }

        // Pointwise steps: each chunk once, any order (margin 0).
        void Pointwise(string kernel, GpuBuffer?[] bufs, uint mode, uint count = 0)
        {
            var steps = new List<GpuDevice.Step>();
            foreach (var c in order)
            {
                steps.Add(new(T(kernel), bufs, Pc(c, mode, count), groups));
                if (steps.Count == 512) Submit(steps);
            }
            if (steps.Count > 0) Submit(steps);
        }

        // Non-local step: per chunk, relax until the chunk is stable with its
        // current halo; sweep over all chunks until a sweep changes nothing.
        int Sweeps(uint mode, GpuBuffer aux, GpuBuffer a, GpuBuffer b)
        {
            for (int sweep = 1; ; sweep++)
            {
                bool changed = false;
                foreach (var c in order)
                {
                    for (int batch = 0; ; batch++)
                    {
                        ctl.AsSpan<uint>()[3] = 0;
                        var steps = new List<GpuDevice.Step>();
                        for (int k = 0; k < 4; k++)                                   // a->b, b->a, a->b, b->a
                            steps.Add(new(T("t_relax"), [aux, k % 2 == 0 ? a : b, k % 2 == 0 ? b : a, ctl], Pc(c, mode), groups));
                        Submit(steps);
                        if (ctl.AsSpan<uint>()[3] == 0) break;                         // stable: a == b on this chunk
                        changed = true;
                    }
                }
                if (!changed) return sweep;
                if (sweep > 100000) throw new InvalidOperationException("no convergence");
            }
        }

        var h = d.Temp(n); var hk = d.Temp(n); var wA = d.Temp(n); var wB = d.Temp(n);
        Pointwise("t_win_height", [h, hk, wA, wB], 0);
        var sweeps = new int[4];
        sweeps[0] = Sweeps(0, hk, wA, wB);

        var dA = d.Temp(n); var dB = d.Temp(n); var lA = d.Temp(n); var lB = d.Temp(n);
        Pointwise("t_win_set", [null, dA, dB], 0, INF);
        Pointwise("t_win_set", [null, lA, lB], 1u << 16);
        sweeps[1] = Sweeps(1, wA, dA, dB);
        sweeps[2] = Sweeps(2, wA, lA, lB);

        var rcv = d.Temp(n); var exit = d.Temp(n);
        Pointwise("t_win_receiver", [wA, dA, rcv, exit], 0);              // margin 1
        var aA = d.Temp(n); var aB = d.Temp(n);
        Pointwise("t_win_set", [null, aA, aB], 0, 1);
        sweeps[3] = Sweeps(3, rcv, aA, aB);
        double wall = sw.Elapsed.TotalMilliseconds;
        return new(d.Read(wA, n), d.Read(dA, n), d.Read(lA, n), d.Read(rcv, n), d.Read(aA, n), sweeps, dispatches, submits, gpuUs / 1000, wall);
    }

    static int Same(uint[] a, uint[] b) { int s = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) s++; return s; }

    public static string Report(GpuDevice dev, int log2W, Depressions.Result cpu, Action<string> log)
    {
        var sb = new StringBuilder();
        int n = 1 << (2 * log2W);
        sb.AppendLine("| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (side, ord) in new[] { (128, "rows"), (128, "random"), (256, "reverse"), (256, "columns"), (512, "random"), (1 << log2W, "rows") })
        {
            if (side > 1 << log2W) continue;
            log($"  chunks {side} {ord} on {dev.Info.Name}");
            var o = Run(dev, log2W, side, ord);
            string C(uint[] a, uint[] b) => Same(a, b) == n ? "=" : $"{Same(a, b)}/{n}";
            sb.AppendLine($"| {side}² | {ord} | {C(o.W, cpu.W)} / {C(o.Dist, cpu.Dist)} / {C(o.Label, cpu.Label)} / {C(o.Receiver, cpu.Receiver)} / {C(o.Area, cpu.Area)} | " +
                $"{string.Join(" / ", o.Sweeps)} | {o.Dispatches} / {o.Submits} | {o.GpuMs:F0} | {o.WallMs:F0} |");
        }
        return sb.ToString();
    }
}
