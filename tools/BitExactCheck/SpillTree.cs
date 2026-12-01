using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Lake-to-lake spill relations. Basins are the D8 basins of the basin-merging
/// fill (every cell descends to its lowest strictly lower neighbour; basins
/// rooted on the map edge are one node O, the ocean). The spill tree is the
/// minimum spanning tree of the basin graph under the unique keys
/// max(h(u), h(v)) · 2^32 + (4u + direction) over neighbouring cells u, v in
/// different basins: every edge is a real saddle, and among saddles of equal
/// height the smallest edge index wins.
///
/// GPU: Borůvka with these raw keys (shaders/basins.slang, raw mode) appends
/// each tree edge once. Host, single thread, from the sorted edge list:
/// the tree rooted at O (downstream basin and spill saddle of every basin) and
/// the Kruskal tree of nested depressions (edges in increasing key order, one
/// parent node per edge). Both are unique functions of the edge set, so they
/// do not depend on how the edges were found. CPU reference: its own D8
/// basins, all cross-basin cell pairs, sort, Kruskal with union-find.
/// </summary>
public static class SpillTree
{
    const int WG = 256;
    static readonly int[] Fdx = [1, 0, 1, -1], Fdy = [0, 1, 1, 1];
    static readonly int[] Dx = [1, -1, 0, 0, 1, -1, 1, -1], Dy = [0, 0, 1, -1, 1, 1, -1, -1];

    public sealed class Tree
    {
        public uint[] Basin = [];              // per cell: basin id (root cell) or n for O
        public ulong[] Edges = [];             // spanning-tree keys, sorted
        public int Basins;                     // interior basins (O not counted)
        // Per basin id (indexed by root cell; only basin ids are meaningful):
        public Dictionary<uint, uint> Downstream = new();   // next basin towards O (n = ocean)
        public Dictionary<uint, ulong> SpillEdge = new();   // key of the saddle it spills over
        public Dictionary<uint, uint> Level = new();        // bottleneck level L (h key) to O
        public Dictionary<uint, int> Depth = new();         // tree edges to O
        public Dictionary<uint, int> KruskalParent = new(); // node id in the nested tree
        public int[] KParent = [];                          // nested tree: parent of node k (-1 at root)
        public uint[] KLevel = [];                          // nested tree: saddle level of internal node k
        public double Ms;
    }

    static uint Groups(int n) => (uint)((n + WG - 1) / WG);

    // ---------------------------------------------------------------- GPU

    /// <summary>With <paramref name="gpuDriven"/>, both Borůvka runs are recorded
    /// GPU-driven (DepressionsGpuDriven.cs): two submissions, the fill with a copy
    /// of its basin state, then the raw-key run, no host wait between rounds.
    /// <paramref name="fellBack"/>: a loop overflowed and the host-driven run was used.</summary>
    public static Tree RunGpu(GpuDevice dev, int log2W, out uint[] aOfBasin, out double gpuMs, bool gpuDriven, out bool fellBack)
    {
        fellBack = false;
        if (!gpuDriven) return RunGpu(dev, log2W, out aOfBasin, out gpuMs);
        int w = 1 << log2W, n = w * w, N = n + 1;
        using var d = new Depressions(dev) { UseBasins = true };
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W);
        var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n);
        var bsCopy = d.Temp(2L * N); var mst = d.Temp(4L + 2L * N);
        var st = new List<GpuDevice.Step> { d.ClearStatus(), new(dev.Pipeline(prim, "f_height"), [h], pc, Groups(n)), new(dev.Pipeline(terr, "t_init"), [h, hk, W], pc, Groups(n)) };
        d.RecordFillBasins(st, hk, W, log2W);
        st.Add(new(dev.Pipeline(prim, "f_copy"), [d.BasinState, bsCopy], new KernelParams(2u * (uint)N, 0, 0, 0), Groups(2 * N)));
        st.Add(d.Fill(mst, 4, 0));
        d.RunAll(st);
        double t1 = d.GpuUs;
        d.RecordFillBasins(st, hk, W, log2W, mst);
        d.RunAll(st);
        gpuMs = (d.GpuUs - t1) / 1000;
        if (!d.StatusOk())
        {
            fellBack = true;
            return RunGpu(dev, log2W, out aOfBasin, out gpuMs);
        }
        aOfBasin = d.Read(bsCopy, 2 * N).AsSpan(N, N).ToArray();
        return Finish(d, mst, log2W, n);
    }

    static Tree Finish(Depressions d, GpuBuffer mst, int log2W, int n)
    {
        var basin = d.Read(d.BasinOfCell, n);
        int count = (int)d.Read(mst, 1)[0];
        var raw = d.Read(mst, 4 + 2 * count);
        var keys = new ulong[count];
        for (int i = 0; i < count; i++) keys[i] = ((ulong)raw[5 + 2 * i] << 32) | raw[4 + 2 * i];
        var sw = Stopwatch.StartNew();
        var tree = Derive(keys, basin, log2W);
        tree.Ms = sw.Elapsed.TotalMilliseconds;
        return tree;
    }

    public static Tree RunGpu(GpuDevice dev, int log2W, out uint[] aOfBasin, out double gpuMs)
    {
        int w = 1 << log2W, n = w * w, N = n + 1;
        using var d = new Depressions(dev) { UseBasins = true };
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W);
        var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n);
        d.Run([new(dev.Pipeline(prim, "f_height"), [h], pc, Groups(n)), new(dev.Pipeline(terr, "t_init"), [h, hk, W], pc, Groups(n))]);
        double t0 = d.GpuUs;
        d.FillBasins(hk, W, log2W, out _);
        var bs = d.Read(d.BasinState, 2 * N);
        aOfBasin = bs.AsSpan(N, N).ToArray();
        var mst = d.Temp(4L + 2L * N);
        d.Run([d.Fill(mst, 4, 0)]);
        double t1 = d.GpuUs;
        d.FillBasins(hk, W, log2W, out _, mst);
        gpuMs = (d.GpuUs - t1) / 1000;
        return Finish(d, mst, log2W, n);
    }

    // ---------------------------------------------------------------- CPU reference

    public static Tree RunCpu(int log2W)
    {
        int w = 1 << log2W, n = w * w;
        var sw = Stopwatch.StartNew();
        var h = Depressions.HeightsCpu(log2W, 0xF10Au, 8);
        var hk = h.Select(f => Depressions.Key(BitConverter.SingleToUInt32Bits(f))).ToArray();
        bool Edge(int i) { int x = i & (w - 1), y = i >> log2W; return x == 0 || y == 0 || x == w - 1 || y == w - 1; }
        var root = D8Roots(hk, log2W);
        var basin = new uint[n];
        for (int i = 0; i < n; i++) basin[i] = Edge(root[i]) ? (uint)n : (uint)root[i];
        return Kruskal(hk, basin, log2W, sw);
    }

    /// <summary>The D8 root of every cell: descend to the lowest strictly lower
    /// neighbour (smallest index on ties) until a pit or a map-edge cell.</summary>
    public static int[] D8Roots(uint[] hk, int log2W)
    {
        int w = 1 << log2W, n = w * w;
        bool Edge(int i) { int x = i & (w - 1), y = i >> log2W; return x == 0 || y == 0 || x == w - 1 || y == w - 1; }
        var rcv = new int[n];
        Parallel.For(0, n, i =>
        {
            int r = i;
            uint best = hk[i];
            if (!Edge(i))
            {
                int x = i & (w - 1), y = i >> log2W;
                for (int k = 0; k < 8; k++)
                {
                    int j = (y + Dy[k]) * w + x + Dx[k];
                    if (hk[j] < best || (hk[j] == best && r != i && j < r)) { best = hk[j]; r = j; }
                }
            }
            rcv[i] = r;
        });
        var root = new int[n];
        Array.Fill(root, -1);
        var path = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int c = i;
            path.Clear();
            while (root[c] < 0 && rcv[c] != c) { path.Add(c); c = rcv[c]; }
            int r = root[c] >= 0 ? root[c] : c;
            root[c] = r;
            foreach (int p in path) root[p] = r;
        }
        return root;
    }

    static Tree Kruskal(uint[] hk, uint[] basin, int log2W, Stopwatch sw)
    {
        int w = 1 << log2W, n = w * w;
        // All cross-basin pairs, Kruskal.
        var cand = new List<ulong>();
        for (int u = 0; u < n; u++)
        {
            int x = u & (w - 1), y = u >> log2W;
            for (int d = 0; d < 4; d++)
            {
                int vx = x + Fdx[d], vy = y + Fdy[d];
                if (vx < 0 || vx >= w || vy >= w) continue;
                int v = vy * w + vx;
                if (basin[u] == basin[v]) continue;
                cand.Add(((ulong)Math.Max(hk[u], hk[v]) << 32) | (uint)(u * 4 + d));
            }
        }
        cand.Sort();
        var uf = new uint[n + 1];
        for (int i = 0; i <= n; i++) uf[i] = (uint)i;
        uint Find(uint a) { while (uf[a] != a) { uf[a] = uf[uf[a]]; a = uf[a]; } return a; }
        var keys = new List<ulong>();
        foreach (var key in cand)
        {
            var (bu, bv) = Ends(key, basin, w);
            uint ru = Find(bu), rv = Find(bv);
            if (ru == rv) continue;
            uf[ru] = rv;
            keys.Add(key);
        }
        var tree = Derive(keys.ToArray(), basin, log2W);
        tree.Ms = sw.Elapsed.TotalMilliseconds;
        return tree;
    }

    internal static (uint, uint) Ends(ulong key, uint[] basin, int w)
    {
        uint e = (uint)key;
        if ((e >> 2) >= (uint)basin.Length) return (basin[e - 4u * (uint)basin.Length], (uint)basin.Length);   // outlet edge to O
        int u = (int)(e >> 2), d = (int)(e & 3);
        int v = u + Fdy[d] * w + Fdx[d];
        return (basin[u], basin[v]);
    }

    // ---------------------------------------------------------------- host derivation (single thread)

    public static Tree Derive(ulong[] keysIn, uint[] basin, int log2W)
    {
        int w = 1 << log2W, n = w * w;
        var keys = keysIn.OrderBy(k => k).ToArray();
        var t = new Tree { Basin = basin, Edges = keys };
        var ids = new HashSet<uint>(basin) { (uint)n };   // O is a leaf even when no cell is in it (outlets)
        t.Basins = ids.Count - (ids.Contains((uint)n) ? 1 : 0);
        // Rooted at O: breadth-first over the tree (the orientation of a tree from a root is unique).
        var adj = new Dictionary<uint, List<(uint, ulong)>>();
        foreach (var k in keys)
        {
            var (a, b) = Ends(k, basin, w);
            (adj.TryGetValue(a, out var la) ? la : adj[a] = []).Add((b, k));
            (adj.TryGetValue(b, out var lb) ? lb : adj[b] = []).Add((a, k));
        }
        uint O = (uint)n;
        t.Depth[O] = 0;
        t.Level[O] = 0;
        var q = new Queue<uint>();
        q.Enqueue(O);
        while (q.Count > 0)
        {
            uint c = q.Dequeue();
            if (!adj.TryGetValue(c, out var nb)) continue;
            foreach (var (o, k) in nb)
            {
                if (t.Depth.ContainsKey(o)) continue;
                t.Depth[o] = t.Depth[c] + 1;
                t.Downstream[o] = c;
                t.SpillEdge[o] = k;
                t.Level[o] = Math.Max(t.Level[c], (uint)(k >> 32));
                q.Enqueue(o);
            }
        }
        // Nested depressions: Kruskal tree, edges in increasing key order.
        var leaf = new Dictionary<uint, int>();
        foreach (var b in ids.OrderBy(b => b)) leaf[b] = leaf.Count;
        int leaves = leaf.Count, total = leaves + keys.Length;
        t.KParent = Enumerable.Repeat(-1, total).ToArray();
        t.KLevel = new uint[total];
        var set = Enumerable.Range(0, total).ToArray();
        int Root(int a) { while (set[a] != a) { set[a] = set[set[a]]; a = set[a]; } return a; }
        for (int e = 0; e < keys.Length; e++)
        {
            var (a, b) = Ends(keys[e], basin, w);
            int ra = Root(leaf[a]), rb = Root(leaf[b]), node = leaves + e;
            t.KParent[ra] = node; t.KParent[rb] = node;
            set[ra] = node; set[rb] = node;
            t.KLevel[node] = (uint)(keys[e] >> 32);
        }
        foreach (var (b, l) in leaf) t.KruskalParent[b] = t.KParent[l];
        return t;
    }

    // ---------------------------------------------------------------- report

    public static string Report(GpuDevice dev, IReadOnlyDictionary<int, Tree> cpu, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| map | loops | basins | tree edges | edge set vs CPU | downstream / spill saddle / level / depth / nested parent vs CPU | level = basin-merging level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (lg, c) in cpu)
        foreach (bool gd in new[] { false, true })
        {
            log($"  spill tree {1 << lg}² on {dev.Info.Name}{(gd ? ", GPU-driven" : "")}");
            var g = RunGpu(dev, lg, out var a, out double gms, gd, out bool fell);
            int n = 1 << (2 * lg);
            bool edges = g.Edges.SequenceEqual(c.Edges);
            int bad = 0, levelBad = 0;
            foreach (var b in c.Depth.Keys)
            {
                if (b == n) continue;
                if (!g.Depth.TryGetValue(b, out var dg) || dg != c.Depth[b] || g.Downstream[b] != c.Downstream[b]
                    || g.SpillEdge[b] != c.SpillEdge[b] || g.Level[b] != c.Level[b] || g.KruskalParent[b] != c.KruskalParent[b]) bad++;
                if (g.Level[b] != a[b]) levelBad++;
            }
            Check.Expect(edges && bad == 0 && levelBad == 0, $"spilltree {1 << lg}² on {dev.Info.Name}{(gd ? " (GPU-driven)" : "")}: differs from the CPU");
            int height = 0;
            for (int i = 0; i < g.KParent.Length; i++)
            {
                int hgt = 0;
                for (int k = i; g.KParent[k] >= 0; k = g.KParent[k]) hgt++;
                height = Math.Max(height, hgt);
            }
            sb.AppendLine($"| {1 << lg}² | {(gd ? (fell ? "GPU-driven, FELL BACK" : "GPU-driven") : "host-driven")} | {g.Basins} | {g.Edges.Length} | {(edges ? "=" : "DIFFERENT")} | {(bad == 0 ? "=" : $"{bad} differ")} | {(levelBad == 0 ? "= for every basin" : $"{levelBad} differ")} | {gms:F1} | {g.Ms:F0} | {g.Depth.Values.Max()} | {height} |");
        }
        return sb.ToString();
    }
}
