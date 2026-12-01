using System.Diagnostics;
using System.Text;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// slang/bx_basins.slang with caller-supplied edge keys (BX_EDGE_KEYS) and
/// outlets (BX_OUTLETS), three ways:
/// (1) the GPU kernels (Depressions.FillBasins with edge keys / outlets),
/// (2) the Slang CPU library (bxb_fill_ex), optional,
/// (3) a C# reference by other algorithms: W by a minimax Dijkstra from the
///     sea over the cell graph (no basins), the spanning tree by Kruskal over
///     all node pairs, and its derivation by SpillTree.Derive.
/// Compared: W, the node of every cell, the spanning-tree edge set and, per
/// node, downstream / spill saddle / level / depth / nested parent and the
/// whole nested tree.
/// </summary>
public static unsafe class BasinExt
{
    public const uint Raw = 1, EdgeKeys = 2, Outlets = 4, INF = uint.MaxValue;
    static readonly int[] Fdx = [1, 0, 1, -1], Fdy = [0, 1, 1, 1];

    public sealed record Case(string Name, uint Flags, uint[]? Ek, uint[]? Ol);

    static uint Hash(uint x)
    {
        x ^= x >> 16; x *= 0x7FEB352Du; x ^= x >> 15; x *= 0x846CA68Bu; x ^= x >> 16;
        return x;
    }

    static int Fwd(int u, int d, int lg)
    {
        int w = 1 << lg, x = u & (w - 1), y = u >> lg, vx = x + Fdx[d], vy = y + Fdy[d];
        return vx < 0 || vx >= w || vy >= w ? -1 : vy * w + vx;
    }

    static bool OnEdge(int i, int lg)
    {
        int w = 1 << lg, x = i & (w - 1), y = i >> lg;
        return x == 0 || y == 0 || x == w - 1 || y == w - 1;
    }

    static uint SatAdd(uint a, uint b) => a > INF - b ? INF : a + b;

    /// <summary>The test cases on one map (h keys of the harness height field).</summary>
    public static List<Case> Cases(int lg, uint[] hk)
    {
        int n = 1 << (2 * lg), w = 1 << lg;
        uint[] MaxKeys()
        {
            var ek = new uint[4 * n];
            for (int u = 0; u < n; u++)
                for (int d = 0; d < 4; d++)
                {
                    int v = Fwd(u, d, lg);
                    ek[4 * u + d] = v < 0 ? 0xDEADBEEFu : Math.Max(hk[u], hk[v]);   // off the map: never read
                }
            return ek;
        }
        uint[] NoOutlet() { var ol = new uint[n]; Array.Fill(ol, INF); return ol; }
        var cases = new List<Case> { new("no flags (the library's default)", 0, null, null) };

        var olEdge = NoOutlet();
        for (int i = 0; i < n; i++) if (OnEdge(i, lg)) olEdge[i] = 0;
        cases.Add(new("outlets: every map-edge cell, level 0 (W = the default's)", Outlets, null, olEdge));
        cases.Add(new("edge keys: max(h(u), h(v)) (W = the default's)", EdgeKeys, MaxKeys(), null));

        // Raised, quantised keys (many ties), 1/64 near-walls; the sea on a
        // stretch of the west edge at height 0, and 1/4096 interior outlets.
        var ekC = MaxKeys();
        for (int e = 0; e < 4 * n; e++)
        {
            if (Fwd(e >> 2, e & 3, lg) < 0) continue;
            uint r = Hash((uint)e ^ 0x9E3779B9u);
            ekC[e] = (r & 63) == 0 ? 0xFFFFFFF0u : SatAdd(ekC[e], r >> 12) & 0xFFFFF000u;
        }
        var olC = NoOutlet();
        uint zero = Depressions.Key(BitConverter.SingleToUInt32Bits(0f));
        for (int y = w / 4; y < 3 * w / 4; y++) olC[y * w] = zero;
        for (int i = 0; i < n; i++)
        {
            uint r = Hash((uint)i ^ 0xABCDEFu);
            if (!OnEdge(i, lg) && (r & 4095) == 0) olC[i] = SatAdd(hk[i], r >> 16);
        }
        cases.Add(new("edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells", EdgeKeys | Outlets, ekC, olC));

        // Height keys, interior outlets at or below their cell's height (D8 basins kept).
        var olD = NoOutlet();
        for (int i = 0; i < n; i++)
        {
            uint r = Hash((uint)i * 3u + 1u);
            if (!OnEdge(i, lg) && (r & 1023) == 0) olD[i] = (r & 1024) != 0 ? hk[i] : hk[i] - Math.Min(hk[i], r >> 12);
        }
        cases.Add(new("height keys; outlets: 1/1024 interior cells, at or below their height", Outlets, null, olD));

        var ekF = new uint[4 * n];
        for (int e = 0; e < 4 * n; e++) ekF[e] = Hash((uint)e * 0x2545F491u) & 0xFFFFFF00u;
        cases.Add(new("hashed edge keys (ties), the map edge as the sea", EdgeKeys, ekF, null));

        cases.Add(new("height keys; no outlet (W = INF everywhere)", Outlets, null, NoOutlet()));
        return cases;
    }

    // ---------------------------------------------------------------- C# reference

    static uint EdgeKey(Case c, uint[] hk, int u, int d, int v) =>
        (c.Flags & EdgeKeys) != 0 ? c.Ek![4 * u + d] : Math.Max(hk[u], hk[v]);

    /// <summary>W = max(h, L), L by a minimax Dijkstra from the sea over the cell graph.</summary>
    public static uint[] RefW(int lg, uint[] hk, Case c)
    {
        int n = 1 << (2 * lg);
        var L = new uint[n];
        Array.Fill(L, INF);
        var pq = new PriorityQueue<int, uint>();
        for (int i = 0; i < n; i++)
        {
            uint s = (c.Flags & Outlets) == 0 ? (OnEdge(i, lg) ? 0 : INF) : c.Ol![i];
            if (s != INF) { L[i] = s; pq.Enqueue(i, s); }
        }
        var done = new bool[n];
        void Relax(int a, int b, uint key)
        {
            uint k = Math.Max(L[a], key);
            if (k < L[b]) { L[b] = k; pq.Enqueue(b, k); }
        }
        while (pq.TryDequeue(out int u, out uint pr))
        {
            if (done[u] || pr != L[u]) continue;
            done[u] = true;
            for (int d = 0; d < 4; d++)
            {
                int v = Fwd(u, d, lg);                      // forward edges of u
                if (v >= 0) Relax(u, v, EdgeKey(c, hk, u, d, v));
            }
            int w = 1 << lg, x = u & (w - 1), y = u >> lg;
            for (int d = 0; d < 4; d++)                     // edges whose forward end is u
            {
                int px = x - Fdx[d], py = y - Fdy[d];
                if (px < 0 || px >= w || py < 0) continue;
                int p = py * w + px;
                Relax(u, p, EdgeKey(c, hk, p, d, u));
            }
        }
        var W = new uint[n];
        for (int i = 0; i < n; i++) W[i] = Math.Max(hk[i], L[i]);
        return W;
    }

    /// <summary>The node of every cell: itself (edge keys) or its D8 root; O = count for the map edge without outlets.</summary>
    public static uint[] RefBasin(int lg, uint[] hk, Case c)
    {
        int n = 1 << (2 * lg);
        var root = (c.Flags & EdgeKeys) != 0 ? Enumerable.Range(0, n).ToArray() : SpillTree.D8Roots(hk, lg);
        var basin = new uint[n];
        for (int i = 0; i < n; i++) basin[i] = (c.Flags & Outlets) == 0 && OnEdge(root[i], lg) ? (uint)n : (uint)root[i];
        return basin;
    }

    /// <summary>Spanning tree by Kruskal over every cross-node edge and every outlet edge
    /// (key: the level with edge keys, else max(h(u), level), as in the library).</summary>
    public static ulong[] RefTree(int lg, uint[] hk, uint[] basin, Case c)
    {
        int n = 1 << (2 * lg), w = 1 << lg;
        var cand = new List<ulong>();
        for (int u = 0; u < n; u++)
            for (int d = 0; d < 4; d++)
            {
                int v = Fwd(u, d, lg);
                if (v < 0 || basin[u] == basin[v]) continue;
                cand.Add(((ulong)EdgeKey(c, hk, u, d, v) << 32) | (uint)(4 * u + d));
            }
        if ((c.Flags & Outlets) != 0)
            for (int u = 0; u < n; u++)
                if (c.Ol![u] != INF && basin[u] != (uint)n)
                    cand.Add(((ulong)((c.Flags & EdgeKeys) != 0 ? c.Ol[u] : Math.Max(hk[u], c.Ol[u])) << 32) | (4u * (uint)n + (uint)u));
        cand.Sort();
        var uf = new uint[n + 1];
        for (int i = 0; i <= n; i++) uf[i] = (uint)i;
        uint Find(uint a) { while (uf[a] != a) { uf[a] = uf[uf[a]]; a = uf[a]; } return a; }
        var keys = new List<ulong>();
        foreach (var key in cand)
        {
            var (bu, bv) = SpillTree.Ends(key, basin, w);
            uint ru = Find(bu), rv = Find(bv);
            if (ru == rv) continue;
            uf[ru] = rv;
            keys.Add(key);
        }
        return keys.ToArray();
    }

    // ---------------------------------------------------------------- run

    static int Same(uint[] a, uint[] b) { int k = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) k++; return k; }

    public static string Run(string? dllPath, int[] sizes, IReadOnlyList<GpuDevice> gpus, Action<string> log)
    {
        var sb = new StringBuilder();
        using var lib = dllPath is null ? null : new BasinLib.Lib(dllPath);
        sb.AppendLine(lib is null ? "CPU library: not used." : $"CPU library: `{Path.GetFileName(dllPath)}` (bxb_fill_ex, one thread).");
        sb.AppendLine();
        sb.AppendLine("Reference (C#): W by a minimax Dijkstra from the sea over the cell graph; spanning tree by Kruskal over all cross-node edges and outlet edges; derivation by SpillTree.Derive. Library: Borůvka over D8 basins (height keys) or single cells (edge keys).");
        sb.AppendLine();
        sb.AppendLine("| map | case | implementation | W | cells reaching the sea | node of cell | spanning-tree edges | per-node downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / tree) |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (int lg in sizes)
        {
            int n = 1 << (2 * lg), N = n + 1;
            string M = $"{1 << lg}²";
            var hk = Depressions.HeightsCpu(lg, 0xF10Au, 8).Select(f => Depressions.Key(BitConverter.SingleToUInt32Bits(f))).ToArray();
            foreach (var c in Cases(lg, hk))
            {
                log($"basinext {M}: {c.Name}: reference");
                var sw = Stopwatch.StartNew();
                var rw = RefW(lg, hk, c);
                double tw = sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                var rb = RefBasin(lg, hk, c);
                var rt = SpillTree.Derive(RefTree(lg, hk, rb, c), rb, lg);
                double tt = sw.Elapsed.TotalMilliseconds;
                int drained = rw.Count(x => x != INF);
                if (c.Name.StartsWith("height keys; no outlet")) Check.Expect(drained == 0, $"basinext {M}: reference W not INF without outlets");
                sb.AppendLine($"| {M} | {c.Name} | C# reference | reference | {drained} | {rt.Basins} nodes | {rt.Edges.Length} | reference | {tw:F0} / {tt:F0} |");
                string E(uint[] a, uint[] b) { int k = Same(a, b); return k == a.Length ? "=" : $"{k}/{a.Length}"; }

                void Row(string impl, uint[] W, uint[] basin, ulong[] edges, double tf, double tm)
                {
                    BasinLib.Spill? ls = null;
                    string derive;
                    if (lib is not null) { ls = BasinLib.DeriveLib(lib, basin, edges, lg); derive = BasinLib.CompareSpill(ls, rt, lg); }
                    else
                    {
                        var t = SpillTree.Derive(edges, basin, lg);
                        bool ok = t.Edges.SequenceEqual(rt.Edges) && rt.Depth.Keys.All(b => t.Depth.TryGetValue(b, out var dd) && dd == rt.Depth[b]
                            && (b == n || (t.Downstream[b] == rt.Downstream[b] && t.SpillEdge[b] == rt.SpillEdge[b] && t.Level[b] == rt.Level[b] && t.KruskalParent[b] == rt.KruskalParent[b])))
                            && t.KParent.SequenceEqual(rt.KParent) && t.KLevel.SequenceEqual(rt.KLevel);
                        derive = ok ? "= (C# derive)" : "DIFFERENT (C# derive)";
                    }
                    var sorted = edges.OrderBy(k => k).ToArray();
                    bool edgesOk = sorted.SequenceEqual(rt.Edges);
                    string ew = E(W, rw), eb = E(basin, rb);
                    Check.Expect(ew == "=" && eb == "=" && edgesOk && derive.StartsWith('='), $"basinext {M} {impl}: {c.Name}: differs from the reference");
                    sb.AppendLine($"| {M} | {c.Name} | {impl} | {ew} | {W.Count(x => x != INF)} | {eb} | {(edgesOk ? "=" : $"DIFFERENT ({edges.Length})")} | {derive} | {tf:F1} / {tm:F1} |");
                }

                fixed (uint* h = hk) fixed (uint* ek = c.Ek ?? hk) fixed (uint* ol = c.Ol ?? hk)
                {
                    if (lib is not null)
                    {
                        log($"basinext {M}: {c.Name}: CPU library");
                        var W = new uint[n];
                        var scratch = new uint[lib.FillScratch((uint)lg)];
                        var mst = new uint[4 + 2 * N];
                        double tf, tm;
                        uint[] basin;
                        fixed (uint* w = W) fixed (uint* s = scratch) fixed (uint* m = mst)
                        {
                            sw.Restart(); lib.FillEx(c.Flags, h, ek, ol, w, (uint)lg, s, m); tf = sw.Elapsed.TotalMilliseconds;
                            basin = scratch.AsSpan((int)lib.BasinOffset((uint)lg), n).ToArray();
                            sw.Restart(); lib.FillEx(c.Flags | Raw, h, ek, ol, w, (uint)lg, s, m); tm = sw.Elapsed.TotalMilliseconds;
                        }
                        var keys = new ulong[mst[0]];
                        for (int i = 0; i < keys.Length; i++) keys[i] = ((ulong)mst[5 + 2 * i] << 32) | mst[4 + 2 * i];
                        Row("CPU library (Slang serial drivers)", W, basin, keys, tf, tm);
                    }
                }

                foreach (var dev in gpus)
                {
                    log($"basinext {M}: {c.Name}: {dev.Info.Name}");
                    using var d = new Depressions(dev);
                    var hkB = d.Upload(hk);
                    var ekB = c.Ek is null ? null : d.Upload(c.Ek);
                    var olB = c.Ol is null ? null : d.Upload(c.Ol);
                    var Wb = d.Temp(n);
                    d.GpuUs = 0;
                    d.FillBasins(hkB, Wb, lg, out _, null, ekB, olB);
                    double tf = d.GpuUs / 1000;
                    var W = d.Read(Wb, n);
                    var basin = d.Read(d.BasinOfCell, n);
                    var mst = d.Temp(4L + 2L * N);
                    d.Run([d.Fill(mst, 4, 0)]);
                    double t0 = d.GpuUs;
                    d.FillBasins(hkB, Wb, lg, out _, mst, ekB, olB);
                    double tm = (d.GpuUs - t0) / 1000;
                    int count = (int)d.Read(mst, 1)[0];
                    var raw = d.Read(mst, 4 + 2 * count);
                    var keys = new ulong[count];
                    for (int i = 0; i < count; i++) keys[i] = ((ulong)raw[5 + 2 * i] << 32) | raw[4 + 2 * i];
                    Row($"GPU kernels, {dev.Info.Name}", W, basin, keys, tf, tm);
                }
            }
        }
        return sb.ToString();
    }
}
