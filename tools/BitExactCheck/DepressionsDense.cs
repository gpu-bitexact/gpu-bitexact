using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Basin merging on dense basin numbers and a compact list of the edges
/// between basins (bx_basins "dense basin merging", kernels bc_*): each
/// Borůvka round touches the M + 1 nodes and the live edges only, not every
/// cell. Must give the same bits as FillBasins (bn_*): W in fill mode, the same
/// spanning-tree edges and keys in raw mode, the same number of rounds and
/// pointer jumps.
/// </summary>
public sealed partial class Depressions
{
    /// <summary>Basins without O (M), edges between basins (E0) and the peak bytes of
    /// the buffers FillBasinsDense allocated (hk and W excluded) in its last call.</summary>
    public int DenseM, DenseEdges;
    public long DensePeakBytes;

    public int FillBasinsDense(GpuBuffer hk, GpuBuffer W, int log2W, out int jumps, GpuBuffer? mst = null)
    {
        int n = 1 << (2 * log2W);
        uint mode = mst is null ? 0u : 1u;
        uint g = Groups(n);
        var alive = new Dictionary<GpuBuffer, long>();
        long cur = 0, peak = 0;
        GpuBuffer A(long words, MemoryKind kind = MemoryKind.DeviceOnly)
        {
            var b = _dev.CreateBuffer((ulong)Math.Max(words, 1) * 4, kind);
            alive[b] = (long)b.Size;
            cur += (long)b.Size;
            peak = Math.Max(peak, cur);
            return b;
        }
        void F(GpuBuffer b) { cur -= alive[b]; alive.Remove(b); b.Dispose(); }
        try
        {
            var pc = new KernelParams((uint)n, mode, 0, (uint)log2W);
            var rA = A(n); var rB = A(n);
            Run([new(Bn("bn_rcv"), [hk, rA], pc, g)]);
            jumps = JumpSelf(ref rA, ref rB, n);

            // Dense numbers: marks, inclusive scan, M.
            var mark = rB; var rank = A(n); var small = A(8, MemoryKind.Upload);
            small.AsSpan<uint>().Clear();
            var steps = new List<GpuDevice.Step> { new(Bn("bc_mark"), [rA, mark], pc, g) };
            var scanTemps = new List<GpuBuffer>();
            ScanU(steps, mark, rank, n, scanTemps, A);
            steps.Add(new(Bn("bc_count"), [rank, small], pc, 1));
            Run(steps);
            uint M = small.AsSpan<uint>()[0];
            foreach (var b in scanTemps) F(b);
            var pcM = new KernelParams((uint)n, mode, M, (uint)log2W);
            var basin = mark;                                   // marks are not needed any more
            Run([new(Bn("bc_label"), [rA, rank, basin], pcM, g)]);
            F(rank); F(rA);

            // Edges between basins: count, then list.
            small.AsSpan<uint>().Clear();
            Run([new(Bn("bc_extract"), [hk, basin, small], pcM with { Iters = mode | 8u }, g)]);
            uint e0 = small.AsSpan<uint>()[0];
            DenseM = (int)M; DenseEdges = (int)e0;
            var eA = A(4L + 4L * e0); var eB = A(4L + 4L * e0);
            long N1 = M + 1L;
            var nodes = A(4 * N1); var pA = A(3 * N1); var pB = A(2 * N1);
            var args = A(8, MemoryKind.Upload);
            uint gM = Groups((int)N1);
            steps.Add(Fill(eA, 1, 0));
            steps.Add(new(Bn("bc_extract"), [hk, basin, eA], pcM, g));
            steps.Add(new(Bn("bc_init"), [null, nodes], pcM, gM));
            steps.Add(new(Bn("fd_args"), [null, eB, eA, args], pcM, 1));   // groups for eA; eB count = 0
            int rounds = 0;
            while (true)
            {
                _ctl.AsSpan<uint>()[3] = 0;
                steps.Add(new(Bn("bc_slots"), [null, null, null, nodes], pcM, gM));
                steps.Add(new(Bn("bc_edges"), [eA, null, null, nodes], pcM, 0, args));
                steps.Add(new(Bn("bc_hook"), [nodes, basin, pA, _ctl], pcM, gM));
                Run(steps);
                if (_ctl.AsSpan<uint>()[3] == 0) break;
                rounds++;
                GpuBuffer c = pB, o = pA;
                steps.Add(new(Bn("bc_mutual"), [pA, pB, mst], pcM, gM));
                while (true)
                {
                    _ctl.AsSpan<uint>()[3] = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        steps.Add(new(Bn("bc_jump"), [c, o, null, _ctl], pcM, gM));
                        (c, o) = (o, c);
                    }
                    Run(steps);
                    jumps += 4;
                    if (_ctl.AsSpan<uint>()[3] == 0) break;
                }
                // With the next round's first batch: update, drop the edges inside a node, next groups.
                steps.Add(new(Bn("bc_update"), [c, nodes], pcM, gM));
                steps.Add(new(Bn("bc_compact"), [eA, nodes, eB], pcM, 0, args));
                (eA, eB) = (eB, eA);
                steps.Add(new(Bn("fd_args"), [null, eB, eA, args], pcM, 1));
                if (rounds > 64) throw new InvalidOperationException("dense basin merging did not finish");
            }
            if (mst is null) Run([new(Bn("bc_final"), [hk, basin, nodes, W], pcM, g)]);
            DensePeakBytes = peak;
            return rounds;
        }
        finally
        {
            foreach (var b in alive.Keys.ToList()) F(b);
        }
    }

    /// <summary>Inclusive integer scan (primitives p_uscan_*), temporaries from <paramref name="alloc"/>.</summary>
    void ScanU(List<GpuDevice.Step> steps, GpuBuffer input, GpuBuffer output, int n, List<GpuBuffer> temps, Func<long, MemoryKind, GpuBuffer> alloc)
    {
        int groups = (int)Groups(n);
        var totals = alloc(groups, MemoryKind.DeviceOnly); temps.Add(totals);
        steps.Add(new(Pr("p_uscan_local"), [input, output, totals], new KernelParams((uint)n, 0, 0, 0), (uint)groups));
        if (groups > 1)
        {
            var totScan = alloc(groups, MemoryKind.DeviceOnly); temps.Add(totScan);
            ScanU(steps, totals, totScan, groups, temps, alloc);
            steps.Add(new(Pr("p_uscan_add"), [null, output, null, totScan], new KernelParams((uint)n, 0, 0, 0), (uint)groups));
        }
    }

    /// <summary>Bytes of FillBasins' own buffers (hk and W excluded).</summary>
    public static long SparseBytes(int n) { long N = n + 1L; return 4 * (3L * n + 2 * N + 2L * n + 2 * N + 3 * N + 2 * N); }

    /// <summary>bn_* against bc_* on the default test map: bits, rounds, time, memory.</summary>
    public static string DenseReport(GpuDevice dev, int[] sizes, int repeats, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| size | keys | W or spanning tree = bn_* | rounds / jumps (bn = bc) | basins M | edges between basins | bn_* GPU ms | bc_* GPU ms | bn_* buffers MiB | bc_* peak MiB |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (int lg in sizes)
        {
            int w = 1 << lg, n = w * w;
            using var d = new Depressions(dev) { UseBasins = true };
            var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)lg);
            uint g = Groups(n);
            var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n);
            d.Run([new(d.Pr("f_height"), [h], pc, g), new(d.T("t_init"), [h, hk, W], pc, g)]);
            foreach (bool raw in new[] { false, true })
            {
                log($"  dense {w}² {(raw ? "raw" : "fill")} on {dev.Info.Name}");
                var mstA = raw ? d.Temp(4 + 2L * (n + 1)) : null;
                var mstB = raw ? d.Temp(4 + 2L * (n + 1)) : null;
                var tA = new List<double>(); var tB = new List<double>();
                uint[]? a = null, b = null;
                int rA = 0, rB = 0, jA = 0, jB = 0;
                for (int r = 0; r < repeats; r++)
                {
                    if (raw) { d.Run([d.Fill(mstA!, 1, 0), d.Fill(mstB!, 1, 0)]); }
                    double t0 = d.GpuUs;
                    rA = d.FillBasins(hk, W, lg, out jA, mstA);
                    tA.Add(d.GpuUs - t0);
                    if (r == 0) a = raw ? MstSorted(d.Read(mstA!, 4 + 2 * (n + 1))) : d.Read(W, n);
                    if (!raw) d.Run([d.Fill(W, n, 0x12345678u)]);
                    t0 = d.GpuUs;
                    rB = d.FillBasinsDense(hk, W, lg, out jB, mstB);
                    tB.Add(d.GpuUs - t0);
                    if (r == 0) b = raw ? MstSorted(d.Read(mstB!, 4 + 2 * (n + 1))) : d.Read(W, n);
                }
                bool same = a!.AsSpan().SequenceEqual(b);
                Check.Expect(same, $"dense {w}² {(raw ? "raw" : "fill")} on {dev.Info.Name}: differs from bn_*");
                Check.Expect(rA == rB && jA == jB, $"dense {w}² on {dev.Info.Name}: rounds {rA}/{rB}, jumps {jA}/{jB}");
                double Med(List<double> x) { var s = x.OrderBy(v => v).ToArray(); return s[s.Length / 2]; }
                sb.AppendLine($"| {w}² | {(raw ? "raw (spill tree)" : "fill")} | {(same ? "=" : "**differs**")}{(raw ? $" ({(a.Length - 1) / 2} edges)" : "")} | {rA} / {jA}{(rA == rB && jA == jB ? "" : $" vs {rB} / {jB}")} | {d.DenseM} | {d.DenseEdges} ({100.0 * d.DenseEdges / (2.0 * n):F1}% of 2n) | {Med(tA) / 1000:F2} | {Med(tB) / 1000:F2} | {SparseBytes(n) / 1048576.0:F0} | {d.DensePeakBytes / 1048576.0:F0} |");
            }
        }
        return sb.ToString();
    }

    /// <summary>Spanning-tree list (count, 3 pad, pairs) as count + pairs sorted by edge index.</summary>
    static uint[] MstSorted(uint[] m)
    {
        int c = (int)m[0];
        var pairs = Enumerable.Range(0, c).Select(i => ((ulong)m[4 + 2 * i] << 32) | m[5 + 2 * i]).OrderBy(x => x).ToArray();
        var r = new uint[1 + 2 * c];
        r[0] = (uint)c;
        for (int i = 0; i < c; i++) { r[1 + 2 * i] = (uint)(pairs[i] >> 32); r[2 + 2 * i] = (uint)pairs[i]; }
        return r;
    }
}
