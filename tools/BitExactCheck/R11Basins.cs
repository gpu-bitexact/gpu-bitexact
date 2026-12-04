using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Round 11 probes on basin merging and flat distances:
/// (a) fd_init_f, the first breadth-first frontier with only the sources that
///     have an equal-W neighbour, aggregated per workgroup, against fd_init;
/// (b) BX_PRUNE in bn_edges: skip the 64-bit atomic minimum when the slot's
///     high word is already smaller, read with a plain load (bn_edges + mode 8)
///     or a relaxed atomic load (bn_edges_pa), against no pruning.
/// Every variant must give the CPU reference's W and flat distances, and the
/// variants of (b) the same basin state bits as the baseline. Times are GPU
/// timestamps, median of the repeats, variants interleaved.
/// </summary>
public sealed partial class Depressions
{
    public static string R11Basins(GpuDevice dev, int[] sizes, int repeats, Action<string> log)
    {
        var sb = new StringBuilder();
        foreach (int lg in sizes)
        {
            int w = 1 << lg, n = w * w, N = n + 1;
            log($"  r11 basins {w}² on {dev.Info.Name}: CPU reference");
            var cpu = RunCpu(lg, 0xF10Au, 8);
            using var d = new Depressions(dev) { UseBasins = true };
            var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)lg);
            uint g = Groups(n);
            var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n);
            d.Run([new(d.Pr("f_height"), [h], pc, g), new(d.T("t_init"), [h, hk, W], pc, g)]);

            // ---- (b) edge pruning
            var edgeVariants = new (string Name, string Kernel, uint Bits)[]
            {
                ("no pruning (bn_edges)", "bn_edges", 0u),
                ("prune, plain load of the high word (bn_edges, BX_PRUNE)", "bn_edges", 8u),
                ("prune, 32-bit atomic load of the high word (bn_edges_pa)", "bn_edges_pa", 0u),
                ("prune, 64-bit atomic load of the slot (bn_edges_pa64)", "bn_edges_pa64", 0u),
            };
            var fillUs = edgeVariants.Select(_ => new List<double>()).ToArray();
            var edgeUs = edgeVariants.Select(_ => new List<double>()).ToArray();
            var wBits = new uint[edgeVariants.Length][];
            var state = new uint[edgeVariants.Length][];
            int rounds = 0;
            for (int r = 0; r < repeats; r++)
                for (int v = 0; v < edgeVariants.Length; v++)
                {
                    d.EdgesKernel = edgeVariants[v].Kernel;
                    d.EdgeModeBits = edgeVariants[v].Bits;
                    double t0 = d.GpuUs;
                    rounds = d.FillBasins(hk, W, lg, out _);
                    fillUs[v].Add(d.GpuUs - t0);
                    if (r == 0)
                    {
                        wBits[v] = d.Read(W, n);
                        state[v] = d.Read(d.BasinState, 2 * N);
                    }
                    edgeUs[v].Add(d.EdgesOnlyUs(hk, lg, edgeVariants[v].Kernel, edgeVariants[v].Bits));
                }
            sb.AppendLine($"#### {w}², basin merging ({rounds} Borůvka rounds)");
            sb.AppendLine();
            sb.AppendLine("| variant | W = CPU (priority-flood) | basin state = no pruning | Borůvka GPU ms (median) | first-round bn_cache + edges − bn_cache, GPU ms (median) |");
            sb.AppendLine("|---|---|---|---|---|");
            for (int v = 0; v < edgeVariants.Length; v++)
            {
                int sameW = Same(wBits[v], cpu.W), sameS = Same(state[v], state[0]);
                Check.Expect(sameW == n, $"r11 {w}² {edgeVariants[v].Name} on {dev.Info.Name}: W differs from the CPU");
                Check.Expect(sameS == state[0].Length, $"r11 {w}² {edgeVariants[v].Name} on {dev.Info.Name}: basin state differs");
                sb.AppendLine($"| {edgeVariants[v].Name} | {(sameW == n ? "=" : $"{sameW}/{n}")} | {(sameS == state[0].Length ? "=" : $"{sameS}/{state[0].Length}")} | {Median(fillUs[v]) / 1000:F3} | {Median(edgeUs[v]) / 1000:F3} |");
            }
            sb.AppendLine();

            // ---- (a) first frontier
            d.EdgesKernel = "bn_edges"; d.EdgeModeBits = 0;
            d.FillBasins(hk, W, lg, out _);
            var flatVariants = new (string Name, string Kernel)[] { ("fd_init", "fd_init"), ("fd_init_f (filtered, aggregated)", "fd_init_f") };
            var distUs = flatVariants.Select(_ => new List<double>()).ToArray();
            var initUs = flatVariants.Select(_ => new List<double>()).ToArray();
            var dist = new uint[flatVariants.Length][];
            var first = new uint[flatVariants.Length];
            var dA = d.Temp(n);
            for (int r = 0; r < repeats; r++)
                for (int v = 0; v < flatVariants.Length; v++)
                {
                    d.FlatInitKernel = flatVariants[v].Kernel;
                    double t0 = d.GpuUs;
                    d.DistFrontier(W, dA, lg);
                    distUs[v].Add(d.GpuUs - t0);
                    if (r == 0) dist[v] = d.Read(dA, n);
                    initUs[v].Add(d.FlatInitOnlyUs(W, dA, lg, flatVariants[v].Kernel, out first[v]));
                }
            sb.AppendLine($"#### {w}², flat distance (breadth-first frontier)");
            sb.AppendLine();
            sb.AppendLine("| first frontier | dist = CPU (BFS) | cells in the first frontier | whole BFS GPU ms (median) | init kernel alone GPU ms (median) |");
            sb.AppendLine("|---|---|---|---|---|");
            for (int v = 0; v < flatVariants.Length; v++)
            {
                int same = Same(dist[v], cpu.Dist);
                Check.Expect(same == n, $"r11 {w}² {flatVariants[v].Name} on {dev.Info.Name}: dist differs from the CPU");
                sb.AppendLine($"| {flatVariants[v].Name} | {(same == n ? "=" : $"{same}/{n}")} | {first[v]} ({100.0 * first[v] / n:F2}%) | {Median(distUs[v]) / 1000:F3} | {Median(initUs[v]) / 1000:F3} |");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    static double Median(List<double> xs)
    {
        var s = xs.OrderBy(x => x).ToArray();
        return s.Length == 0 ? double.NaN : s.Length % 2 == 1 ? s[s.Length / 2] : 0.5 * (s[s.Length / 2 - 1] + s[s.Length / 2]);
    }

    /// <summary>GPU time of one first-round edge pass: (K x [bn_cache, edges]) - (K x [bn_cache]), per pass.</summary>
    double EdgesOnlyUs(GpuBuffer hk, int log2W, string kernel, uint bits, int k = 8)
    {
        int n = 1 << (2 * log2W), N = n + 1;
        var t = _bnTemps!;
        GpuBuffer rA = t[0], rB = t[1], cb = t[2], bs = t[3], cc = t[4], sl = t[5];
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        uint g = Groups(n), gN = Groups(N);
        Run([new(Bn("bn_rcv"), [hk, rA], pc, g)]);
        JumpSelf(ref rA, ref rB, n);
        Run([new(Bn("bn_label"), [rA, cb, bs], pc, gN)]);
        var a = new List<GpuDevice.Step>();
        var b = new List<GpuDevice.Step>();
        for (int i = 0; i < k; i++)
        {
            a.Add(new(Bn("bn_cache"), [cb, bs, cc, sl], pc, gN));
            b.Add(new(Bn("bn_cache"), [cb, bs, cc, sl], pc, gN));
            b.Add(new(Bn(kernel), [hk, cc, null, sl], new KernelParams((uint)n, bits, 0, (uint)log2W), g));
        }
        double t0 = GpuUs; Run(a); double ta = GpuUs - t0;
        t0 = GpuUs; Run(b); double tb = GpuUs - t0;
        GpuUs -= ta + tb;   // not part of the caller's totals
        return (tb - ta) / k;
    }

    /// <summary>GPU time of the first-frontier kernel alone (K runs), and the first frontier's size.</summary>
    double FlatInitOnlyUs(GpuBuffer W, GpuBuffer dist, int log2W, string kernel, out uint firstCount, int k = 8)
    {
        int n = 1 << (2 * log2W);
        var cur = _fdTemps![0];
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        var steps = new List<GpuDevice.Step>();
        double total = 0;
        for (int i = 0; i < k; i++)
        {
            Run([Fill(cur, 1, 0)]);
            double t0 = GpuUs;
            Run([new(Bn(kernel), [W, dist, cur], pc, Groups(n))]);
            total += GpuUs - t0;
        }
        firstCount = Read(cur, 1)[0];
        return total / k;
    }
}
