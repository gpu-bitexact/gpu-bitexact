using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Basin merging, the default path: dense basin numbers and a compact list of
/// the edges between basins (bx_basins "dense basin merging", kernels bc_*).
/// Each Borůvka round touches the M + 1 nodes and the live edges only, not
/// every cell. Same bits as the sparse path (FillBasinsSparse, bn_*), which
/// stays as the reference: W in fill mode, the same spanning-tree edges and
/// keys in raw mode, the same numbers of rounds and pointer jumps.
/// </summary>
public sealed partial class Depressions
{
    /// <summary>Basins without O (M), edges between basins (E0) and the peak bytes of
    /// the buffers FillBasins allocated (hk and W excluded) in its last call.</summary>
    public int DenseM, DenseEdges;
    public long DensePeakBytes;

    // The last fill's dense results: basin of cell, nodes (word 0 = M), rootOf (dense -> root cell).
    GpuBuffer? _dBasin, _dNodes, _dRootOf;
    readonly List<GpuBuffer> _dOwned = new();
    int _dN;
    bool _sparseDone;
    GpuBuffer? _spBasin, _spState;

    /// <summary>Basin of every cell in the sparse numbering (root cell, O = count) and
    /// the sparse basin state (node at B, a at count + 1 + B) of the last fill,
    /// converted from the dense results on first use.</summary>
    public GpuBuffer BasinOfCell { get { EnsureSparse(); return _spBasin!; } }
    public GpuBuffer BasinState { get { EnsureSparse(); return _spState!; } }
    GpuBuffer? SparseBasinOfCell { set { _spBasin = value; _sparseDone = true; } }
    GpuBuffer? SparseBasinState { set { _spState = value; _sparseDone = true; } }

    void EnsureSparse()
    {
        if (_sparseDone) return;
        int n = _dN, N = n + 1;
        int log2W = 0; while ((1 << (2 * log2W)) < n) log2W++;
        uint M = Read(_dNodes!, 1)[0];
        _spBasin = Temp(n); _spState = Temp(2L * N);
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        Run([new(Bn("bc_sparse_basin"), [_dBasin, null, _dRootOf, _spBasin], pc, Groups(n)),
             new(Bn("bc_sparse_state"), [null, _dNodes, _dRootOf, _spState], pc, Groups(N)),
             new(Bn("bc_sparse_node"), [null, _dNodes, _dRootOf, _spState], pc, Groups((int)M + 1))]);
        _sparseDone = true;
    }

    /// <summary>Records the sparse basin state of the fill recorded last into <paramref name="dst"/> (2N words).</summary>
    public void RecordSparseState(List<GpuDevice.Step> steps, GpuBuffer dst, int log2W)
    {
        int n = 1 << (2 * log2W), N = n + 1;
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        steps.Add(new(Bn("bc_sparse_state"), [null, _dNodes, _dRootOf, dst], pc, Groups(N)));
        steps.Add(new(Bn("bc_sparse_node"), [null, _dNodes, _dRootOf, dst], pc, 0, _gdNargs));
    }

    void ReleaseDense()
    {
        foreach (var b in _dOwned) b.Dispose();
        _dOwned.Clear();
        _dBasin = _dNodes = _dRootOf = null;
        _sparseDone = false;
    }

    /// <summary>W keys into <paramref name="W"/> by basin merging (dense path); returns the
    /// Borůvka rounds, <paramref name="jumps"/> = pointer-jumping rounds. With
    /// <paramref name="mst"/>: raw saddle keys, the spanning-tree edges appended to it (W not
    /// written). <paramref name="edgeKeys"/> (4 per cell) and <paramref name="outlets"/>
    /// (outlet level per cell, INF = none) select BX_EDGE_KEYS and BX_OUTLETS.</summary>
    public int FillBasins(GpuBuffer hk, GpuBuffer W, int log2W, out int jumps, GpuBuffer? mst = null,
                          GpuBuffer? edgeKeys = null, GpuBuffer? outlets = null)
    {
        int n = 1 << (2 * log2W);
        uint mode = (mst is null ? 0u : 1u) | (edgeKeys is null ? 0u : 2u) | (outlets is null ? 0u : 4u);
        uint g = Groups(n);
        ReleaseDense();
        _dN = n;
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
            jumps = 0;
            if (edgeKeys is null)
            {
                Run([new(Bn("bn_rcv"), [hk, rA], pc, g)]);
                jumps = JumpSelf(ref rA, ref rB, n);
            }

            // Dense numbers: marks, inclusive scan, M.
            var mark = rB; var rank = A(n); var small = A(8, MemoryKind.Upload); var nargs = A(8, MemoryKind.Upload);
            var steps = new List<GpuDevice.Step> { new(Bn("bc_mark"), [rA, mark], pc, g) };
            var scanTemps = new List<GpuBuffer>();
            ScanU(steps, mark, rank, n, scanTemps, A);
            steps.Add(new(Bn("bc_count"), [rank, small, nargs, Status], pc with { Seed = (uint)n + 1 }, 1));
            Run(steps);
            uint M = small.AsSpan<uint>()[0];
            foreach (var b in scanTemps) F(b);
            long N1 = M + 1L;
            var nodes = A(4 + 4 * N1); var rootOf = A(N1);
            uint gM = Groups((int)N1);
            var basin = mark;                                   // the marks are read by bc_rootof first
            Run([new(Bn("bc_count"), [rank, nodes, nargs, Status], pc with { Seed = (uint)N1 }, 1),
                 new(Bn("bc_rootof"), [mark, rank, nodes, rootOf], pc, g),
                 new(Bn("bc_label"), [rA, rank, basin, nodes], pc, g)]);
            F(rank); F(rA);

            // Edges between basins: count, then list.
            var keys = edgeKeys ?? hk;
            small.AsSpan<uint>().Clear();
            Run([new(Bn("bc_extract"), [keys, basin, small, outlets], pc with { Iters = mode | 8u }, g)]);
            uint e0 = small.AsSpan<uint>()[0];
            DenseM = (int)M; DenseEdges = (int)e0;
            var eA = A(4L + 2L * e0); var eB = A(4L + 2L * e0);
            var pA = A(3 * N1); var pB = A(2 * N1);
            var eargs = A(8, MemoryKind.Upload);
            var pe = pc with { Seed = e0 };
            steps.Add(Fill(eA, 1, 0));
            steps.Add(new(Bn("bc_extract"), [keys, basin, eA, outlets], pe, g));
            steps.Add(new(Bn("bc_init"), [null, nodes], pc, gM));
            steps.Add(new(Bn("bc_eargs"), [eA, eB, Status, eargs], pe, 1));
            int rounds = 0;
            while (true)
            {
                _ctl.AsSpan<uint>()[3] = 0;
                steps.Add(new(Bn("bc_slots"), [null, null, null, nodes], pc, gM));
                steps.Add(new(Bn("bc_edges"), [eA, basin, null, nodes], pc, 0, eargs));
                steps.Add(new(Bn("bc_hook"), [nodes, basin, pA, _ctl], pc, gM));
                Run(steps);
                if (_ctl.AsSpan<uint>()[3] == 0) break;
                rounds++;
                GpuBuffer c = pB, o = pA;
                steps.Add(new(Bn("bc_mutual"), [pA, pB, mst, nodes], pc, gM));
                while (true)
                {
                    _ctl.AsSpan<uint>()[3] = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        steps.Add(new(Bn("bc_jump"), [c, o, nodes, _ctl], pc, gM));
                        (c, o) = (o, c);
                    }
                    Run(steps);
                    jumps += 4;
                    if (_ctl.AsSpan<uint>()[3] == 0) break;
                }
                // With the next round's first batch: update, drop the edges inside a node, next groups.
                steps.Add(new(Bn("bc_update"), [c, nodes], pc, gM));
                steps.Add(new(Bn("bc_compact"), [eA, nodes, eB, basin], pc, 0, eargs));
                (eA, eB) = (eB, eA);
                steps.Add(new(Bn("bc_eargs"), [eA, eB, Status, eargs], pe, 1));
                if (rounds > 64) throw new InvalidOperationException("basin merging did not finish");
            }
            if (mst is null) Run([new(Bn("bc_final"), [hk, basin, nodes, W], pc, g)]);
            DensePeakBytes = peak;
            // Keep the dense results for the sparse outputs; release the rest.
            foreach (var b in new[] { basin, nodes, rootOf }) { alive.Remove(b); _dOwned.Add(b); }
            _dBasin = basin; _dNodes = nodes; _dRootOf = rootOf;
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

    // ------------------------------------------------------------ GPU-driven

    GpuBuffer? _gdNargs, _gdEargs;
    GpuBuffer[]? _gdDense;
    List<GpuBuffer>? _gdScan;
    int _gdDenseN;

    /// <summary>Nodes and edges a recorded fill can hold for n cells: the nodes buffer
    /// (2n words) and each edge list (2N words) of the shared scratch.</summary>
    public static (int Nodes, int Edges) RecordedCapacity(int n) => ((2 * n - 4) / 4, (2 * (n + 1) - 4) / 2);

    /// <summary>FillBasins, recorded: Borůvka rounds and their pointer jumping without
    /// the host, on dense nodes and the edge list (bc_*), in the buffers of the
    /// shared scratch plan (<see cref="SharedScratch"/>, 13 N words) or buffers of
    /// the same sizes. More basins or edges than they hold (<see cref="RecordedCapacity"/>)
    /// set the status word: the caller redoes the work host-driven.</summary>
    public void RecordFillBasins(List<GpuDevice.Step> steps, GpuBuffer hk, GpuBuffer W, int log2W, GpuBuffer? mst = null)
    {
        int n = 1 << (2 * log2W), N = n + 1;
        if (_gdDense is null || _gdDenseN != n)
        {
            _gdDenseN = n;
            var s = Scratch;
            // Cb: marks, then basins; Sl: rank, then edge list A; Bs: edge list B;
            // Cc: nodes; PA: roots, then hooks; PB: jumps, then parents.
            _gdDense = s is not null ? [s.Cb, s.Sl, s.Bs, s.Cc, s.PA, s.PB]
                                     : [Temp(n), Temp(2L * N), Temp(2L * N), Temp(2L * n), Temp(3L * N), Temp(3L * N)];
            _gdScan = new List<GpuBuffer>();
        }
        var (cap, ecap) = RecordedCapacity(n);
        _gdCtl ??= [Ctl(), Ctl(), Ctl()];
        _gdNargs ??= Temp(8); _gdEargs ??= Temp(8);
        GpuBuffer cJ = _gdCtl[0], cO = _gdCtl[1], cI = _gdCtl[2], nargs = _gdNargs, eargs = _gdEargs;
        GpuBuffer basin = _gdDense[0], rank = _gdDense[1], eB = _gdDense[2], nodes = _gdDense[3], rA = _gdDense[4], rB = _gdDense[5];
        GpuBuffer eA = rank, pA = rA, pB = rB;
        _dRootOf = Scratch is null ? (_dRootOf ?? Temp(cap)) : null;
        _dBasin = basin; _dNodes = nodes; _dN = n; _sparseDone = false;
        uint mode = mst is null ? 0u : 1u;
        var pc = new KernelParams((uint)n, mode, 0, (uint)log2W);
        uint g = Groups(n);
        steps.Add(new(Bn("bn_rcv"), [hk, rA], pc, g));
        RecordJumps(steps, T("t_jump_self"), rA, rB, new KernelParams((uint)n, 0, 0, 0), g, JumpBatches(n), cJ);
        steps.Add(new(Bn("bc_mark"), [rA, basin], pc, g));
        if (_gdScan!.Count == 0) ScanU(steps, basin, rank, n, _gdScan, (w, k) => Temp(w, k));
        else
        {
            var tmp = new List<GpuBuffer>();
            int i = 0;
            ScanU(steps, basin, rank, n, tmp, (w, k) => _gdScan[i++]);
        }
        steps.Add(new(Bn("bc_count"), [rank, nodes, nargs, Status], pc with { Seed = (uint)cap }, 1));
        if (_dRootOf is not null) steps.Add(new(Bn("bc_rootof"), [basin, rank, nodes, _dRootOf], pc, g));
        steps.Add(new(Bn("bc_label"), [rA, rank, basin, nodes], pc, g));
        var pe = pc with { Seed = (uint)ecap };
        steps.Add(Fill(eA, 1, 0));
        steps.Add(new(Bn("bc_extract"), [hk, basin, eA, null], pe, g));
        steps.Add(new(Bn("bc_init"), [null, nodes], pc, 0, nargs));
        steps.Add(new(Bn("bc_eargs"), [eA, eB, Status, eargs], pe, 1));
        int rounds = Log2Ceil(N) + 2, inner = JumpBatches(N);
        steps.Add(Loop(cO, 1, 1));
        steps.Add(GroupsFrom(nargs, cO));
        for (int r = 0; r < rounds; r++)
        {
            steps.Add(new(Bn("bc_slots"), [null, null, null, nodes], pc, 0, cO));
            steps.Add(new(Bn("bc_edges"), [eA, basin, null, nodes], pc, 0, eargs));
            steps.Add(new(Bn("bc_hook"), [nodes, basin, pA, cO], pc, 0, cO));
            steps.Add(Loop(cO, 1, 0, last: r == rounds - 1));      // no hook: done
            steps.Add(GroupsFrom(nargs, cO));
            steps.Add(new(Bn("bc_mutual"), [pA, pB, mst, nodes], pc, 0, cO));
            RecordJumps(steps, Bn("bc_jump"), pB, pA, pc, 1, inner, cI, parent: cO, b2: nodes, groupsFrom: nargs);
            steps.Add(new(Bn("bc_update"), [pB, nodes], pc, 0, cO));
            steps.Add(new(Bn("bc_compact"), [eA, nodes, eB, basin], pc, 0, eargs));
            (eA, eB) = (eB, eA);
            steps.Add(new(Bn("bc_eargs"), [eA, eB, Status, eargs], pe, 1));
        }
        if (mst is null) steps.Add(new(Bn("bc_final"), [hk, basin, nodes, W], pc, g));
    }

    // ------------------------------------------------------------ comparison

    /// <summary>Bytes of FillBasinsSparse's own buffers (hk and W excluded).</summary>
    public static long SparseBytes(int n) { long N = n + 1L; return 4 * (3L * n + 2 * N + 2L * n + 2 * N + 3 * N + 2 * N); }

    /// <summary>bc_* (FillBasins, host-driven and recorded) against bn_* (FillBasinsSparse)
    /// on the default test map: bits, rounds, time, memory.</summary>
    public static string DenseReport(GpuDevice dev, int[] sizes, int repeats, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| size | keys | bc_* = bn_* (host / GPU-driven) | rounds / jumps | basins M | edges between basins | bn_* GPU ms | bc_* GPU ms | bc_* GPU-driven ms | bn_* buffers MiB | bc_* peak MiB |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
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
                var mst = raw ? d.Temp(4 + 2L * (n + 1)) : null;
                int mstWords = 4 + 2 * (n + 1);
                var tA = new List<double>(); var tB = new List<double>(); var tC = new List<double>();
                uint[]? a = null, b = null, c = null;
                int rA = 0, rB = 0, jA = 0, jB = 0;
                uint[] Result() => raw ? MstSorted(d.Read(mst!, mstWords)) : d.Read(W, n);
                void Reset() { d.Run(raw ? [d.Fill(mst!, 1, 0)] : [d.Fill(W, n, 0x12345678u)]); }
                for (int r = 0; r < repeats; r++)
                {
                    Reset();
                    double t0 = d.GpuUs;
                    rA = d.FillBasinsSparse(hk, W, lg, out jA, mst);
                    tA.Add(d.GpuUs - t0);
                    if (r == 0) a = Result();
                    Reset();
                    t0 = d.GpuUs;
                    rB = d.FillBasins(hk, W, lg, out jB, mst);
                    tB.Add(d.GpuUs - t0);
                    if (r == 0) b = Result();
                    Reset();
                    var st = new List<GpuDevice.Step> { d.ClearStatus() };
                    d.RecordFillBasins(st, hk, W, lg, mst);
                    t0 = d.GpuUs;
                    d.RunAll(st);
                    tC.Add(d.GpuUs - t0);
                    Check.Expect(d.StatusOk(), $"dense {w}² on {dev.Info.Name}: recorded fill overflowed");
                    if (r == 0) c = Result();
                }
                bool same = a!.AsSpan().SequenceEqual(b), sameC = a.AsSpan().SequenceEqual(c);
                int rC = d.RecordedFillRounds();
                Check.Expect(same && sameC, $"dense {w}² {(raw ? "raw" : "fill")} on {dev.Info.Name}: differs from bn_*");
                Check.Expect(rA == rB && jA == jB && rA == rC, $"dense {w}² on {dev.Info.Name}: rounds {rA}/{rB}/{rC}, jumps {jA}/{jB}");
                double Med(List<double> x) { var s = x.OrderBy(v => v).ToArray(); return s[s.Length / 2]; }
                sb.AppendLine($"| {w}² | {(raw ? "raw (spill tree)" : "fill")} | {(same ? "=" : "**differs**")} / {(sameC ? "=" : "**differs**")}{(raw ? $" ({(a.Length - 1) / 2} edges)" : "")} | {rA} / {jA}{(rA == rB && jA == jB && rA == rC ? "" : $" vs {rB} / {jB}, {rC}")} | {d.DenseM} | {d.DenseEdges} ({100.0 * d.DenseEdges / (2.0 * n):F1}% of 2n) | {Med(tA) / 1000:F2} | {Med(tB) / 1000:F2} | {Med(tC) / 1000:F2} | {SparseBytes(n) / 1048576.0:F0} | {d.DensePeakBytes / 1048576.0:F0} |");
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
