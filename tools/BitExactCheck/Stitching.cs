using System.Diagnostics;
using System.Text;

namespace BitExactCheck;

/// <summary>
/// Region stitching, checked against whole-map results (CPU, C#):
///  (a) depression filling per tile plus a perimeter graph (Barnes 2016):
///      each tile is flooded on its own from its edge with one label per
///      tile-edge cell's watershed; the minimum spill key between labels
///      (inside a tile and across tile borders) forms a small graph; one
///      priority-flood on that graph from the map edge gives every label its
///      level; a cell's final W is max(its tile W, its label's level).
///  (b) flow accumulation per tile plus a perimeter graph (in the spirit of
///      Barnes 2017): local areas per tile, the exit cell each tile-entry cell
///      drains to, inflows solved on the graph of exit cells, then added back
///      along each entry's path inside its tile.
///  (c) layered generation with a fixed neighbourhood: a chunk of layer 1 is
///      a pure function of the layer-0 chunks around it; chunks requested in
///      different orders, with a cache, give the same bits.
/// Heights and all comparisons use order-preserving integer keys; areas are
/// integers, so "same" means bit for bit.
/// </summary>
public static class Stitching
{
    static readonly int[] Dx = [1, -1, 0, 0, 1, -1, 1, -1], Dy = [0, 0, 1, -1, 1, 1, -1, -1];

    public static string Run(int log2W, int log2T, Action<string> log)
    {
        int w = 1 << log2W, n = w * w, T = 1 << log2T, tpr = w / T;
        var sb = new StringBuilder();
        log($"stitching: reference {w}^2");
        var sw = Stopwatch.StartNew();
        var h = Depressions.HeightsCpu(log2W, 0xF10Au, 8);
        var hk = h.Select(f => Depressions.Key(BitConverter.SingleToUInt32Bits(f))).ToArray();
        var whole = Depressions.RunCpu(log2W, 0, 0, h);              // priority-flood, BFS, area
        double refMs = sw.Elapsed.TotalMilliseconds;

        // ---------------- (a) perimeter-graph fill
        sw.Restart();
        var Wp = PerimeterFill(hk, log2W, log2T, out int labels, out _);
        double aMs = sw.Elapsed.TotalMilliseconds;
        int sameW = 0;
        for (int i = 0; i < n; i++) if (Wp[i] == whole.W[i]) sameW++;

        // ---------------- (b) perimeter-graph flow accumulation (receivers of the whole map)
        sw.Restart();
        var rcv = whole.Receiver;
        int Tile(int i) => (i / w / T) * tpr + (i % w) / T;
        var aLoc = new long[n];
        var exitOf = new int[n];            // per cell: last in-tile cell on its path (-1 if it ends in the tile)
        Parallel.For(0, tpr * tpr, t =>
        {
            int ox = (t % tpr) * T, oy = (t / tpr) * T;
            var cells = new List<int>(T * T);
            for (int ly = 0; ly < T; ly++) for (int lx = 0; lx < T; lx++) cells.Add((oy + ly) * w + ox + lx);
            var indeg = new Dictionary<int, int>();
            foreach (int c in cells) { aLoc[c] = 1; uint r = rcv[c]; if (r != n && Tile((int)r) == t) indeg[(int)r] = indeg.GetValueOrDefault((int)r) + 1; }
            var q = new Queue<int>(cells.Where(c => !indeg.ContainsKey(c)));
            var topo = new List<int>(T * T);
            while (q.Count > 0)
            {
                int c = q.Dequeue(); topo.Add(c);
                uint r = rcv[c];
                if (r != n && Tile((int)r) == t) { aLoc[r] += aLoc[c]; if (--indeg[(int)r] == 0) q.Enqueue((int)r); }
            }
            for (int k = topo.Count - 1; k >= 0; k--)    // receivers first
            {
                int c = topo[k]; uint r = rcv[c];
                exitOf[c] = r == n ? -1 : Tile((int)r) != t ? c : exitOf[r];
            }
        });
        // Exit cells: receiver in another tile. Inflow to an exit = sum of the
        // global areas of the exits whose receiver's in-tile path ends there.
        var exits = Enumerable.Range(0, n).Where(c => rcv[c] != n && Tile((int)rcv[c]) != Tile(c)).ToArray();
        var into = new Dictionary<int, List<int>>();          // exit x -> upstream exits y (rcv(y) drains to x)
        foreach (int y in exits)
        {
            int x = exitOf[rcv[y]];
            if (x >= 0) (into.TryGetValue(x, out var l) ? l : into[x] = []).Add(y);
        }
        var aGlob = new Dictionary<int, long>();
        long Glob(int x)
        {
            // iterative post-order over the exit graph (a forest)
            var stack = new Stack<(int, bool)>();
            stack.Push((x, false));
            while (stack.Count > 0)
            {
                var (c, ready) = stack.Pop();
                if (aGlob.ContainsKey(c)) continue;
                var ups = into.GetValueOrDefault(c);
                if (!ready && ups != null) { stack.Push((c, true)); foreach (int u in ups) if (!aGlob.ContainsKey(u)) stack.Push((u, false)); continue; }
                long s = aLoc[c];
                if (ups != null) foreach (int u in ups) s += aGlob[u];
                aGlob[c] = s;
            }
            return aGlob[x];
        }
        foreach (int x in exits) Glob(x);
        var area = new long[n];
        Array.Copy(aLoc, area, n);
        foreach (int y in exits)                               // add each inflow along the entry's in-tile path
        {
            long inflow = aGlob[y];
            for (int c = (int)rcv[y]; ; )
            {
                area[c] += inflow;
                uint r = rcv[c];
                if (r == n || Tile((int)r) != Tile(c)) break;
                c = (int)r;
            }
        }
        double bMs = sw.Elapsed.TotalMilliseconds;
        int sameA = 0;
        for (int i = 0; i < n; i++) if (area[i] == whole.Area[i]) sameA++;

        // ---------------- (c) layered generation, fixed neighbourhood, any order
        sw.Restart();
        const int C = 64, M = 32;                 // chunk core and margin (cells)
        int cpr = w / C;
        uint[] Layer1(int cx, int cy, Func<int, int, uint[]> layer0)
        {
            int S = C + 2 * M;
            var win = new uint[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int gx = cx * C - M + x, gy = cy * C - M + y;
                    int ccx = (int)Math.Floor(gx / (double)C), ccy = (int)Math.Floor(gy / (double)C);
                    var src = layer0(ccx, ccy);
                    win[y * S + x] = src[(gy - ccy * C) * C + (gx - ccx * C)];
                }
            var Wn = PriorityFloodWindow(win, S);
            var core = new uint[C * C];
            for (int y = 0; y < C; y++) for (int x = 0; x < C; x++) core[y * C + x] = Wn[(y + M) * S + x + M];
            return core;
        }
        uint[] Layer0(int cx, int cy)              // pointwise, any chunk coordinates (also negative)
        {
            var o = new uint[C * C];
            for (int y = 0; y < C; y++)
                for (int x = 0; x < C; x++)
                {
                    int gx = cx * C + x, gy = cy * C + y;
                    float f = BitExact.Cpu.FixedNoise.Fbm3Q(gx >> 6, gy >> 6, 0, (uint)(gx & 63) << 10, (uint)(gy & 63) << 10, 0, 0xF10Au, 8);
                    o[y * C + x] = Depressions.Key(BitConverter.SingleToUInt32Bits(f));
                }
            return o;
        }
        Dictionary<(int, int), uint[]>? first = null;
        string Digest(Func<IEnumerable<(int, int)>> orderOf)
        {
            var cache0 = new Dictionary<(int, int), uint[]>();
            uint[] L0(int x, int y) { lock (cache0) { if (cache0.TryGetValue((x, y), out var v)) return v; } var r = Layer0(x, y); lock (cache0) cache0[(x, y)] = r; return r; }
            var outp = new Dictionary<(int, int), uint[]>();
            foreach (var (x, y) in orderOf()) outp[(x, y)] = Layer1(x, y, L0);
            first ??= outp;
            ulong hsh = 0xCBF29CE484222325UL;
            for (int y = 0; y < cpr; y++) for (int x = 0; x < cpr; x++) foreach (uint v in outp[(x, y)]) { hsh ^= v; hsh *= 0x100000001B3UL; }
            return hsh.ToString("X16");
        }
        var all = Enumerable.Range(0, cpr * cpr).Select(i => (i % cpr, i / cpr)).ToList();
        var rnd = new Random(7);
        string d1 = Digest(() => all);
        string d2 = Digest(() => all.AsEnumerable().Reverse());
        string d3 = Digest(() => all.OrderBy(_ => rnd.Next()).ToList());
        string d4 = Digest(() => all.OrderBy(c => Math.Abs(c.Item1 - cpr / 2) + Math.Abs(c.Item2 - cpr / 2)).ToList());   // spiral-like, from the middle
        double cMs = sw.Elapsed.TotalMilliseconds;
        int sameLayer = 0;
        for (int i = 0; i < n; i++)
        {
            int x = i % w, y = i / w;
            if (first![(x / C, y / C)][(y % C) * C + x % C] == whole.W[i]) sameLayer++;
        }

        sb.AppendLine($"Map {w}², tiles {T}² ({tpr * tpr} tiles); whole-map reference (priority-flood, BFS, sequential accumulation) {refMs:F0} ms.");
        sb.AppendLine();
        sb.AppendLine("| check | result | ms |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine($"| (a) per-tile fill + perimeter graph ({labels} labels, tiles in a scrambled order) vs whole-map W | {sameW}/{n} identical | {aMs:F0} |");
        sb.AppendLine($"| (b) per-tile accumulation + exit graph ({exits.Length} exit cells) vs whole-map drainage area | {sameA}/{n} identical | {bMs:F0} |");
        sb.AppendLine($"| (c) layer 1 = fill of a {C}² core with a {M}-cell margin from layer-0 chunks; {cpr * cpr} chunks requested row-major / reversed / random / from the middle | digests {(d1 == d2 && d2 == d3 && d3 == d4 ? "all equal" : "DIFFER")}: {d1}; equal to the whole-map W in {sameLayer}/{n} cells (a bounded margin cannot see every spill point) | {cMs:F0} |");
        return sb.ToString();
    }

    /// <summary>Phase times of <see cref="PerimeterFill"/> in milliseconds: per-tile
    /// priority-floods, the perimeter graph (building and solving it), applying the levels.</summary>
    public record struct FillTimes(double Tiles, double Graph, double Apply);

    /// <summary>
    /// (a) of <see cref="Run"/>: the fill of the whole map (W as height keys) from
    /// per-tile fills joined through the perimeter graph (Barnes 2016).
    /// </summary>
    public static uint[] PerimeterFill(uint[] hk, int log2W, int log2T, out int labels, out FillTimes times)
    {
        int w = 1 << log2W, n = w * w, T = 1 << log2T, tpr = w / T;
        var sw = Stopwatch.StartNew();
        var tm = new FillTimes();
        var Wt = new uint[n];
        var label = new int[n];
        var tileLabels = new int[tpr * tpr];
        var labelBase = new int[tpr * tpr + 1];
        var edgesIn = new Dictionary<(int, int), uint>[tpr * tpr];
        // Labels: one per tile-edge cell; numbered per tile (tile-major), so
        // the numbering does not depend on the processing order.
        for (int t = 0; t < tpr * tpr; t++) labelBase[t + 1] = labelBase[t] + 4 * T - 4;
        labels = labelBase[^1];
        var order = Enumerable.Range(0, tpr * tpr).OrderBy(t => (uint)(t * 2654435761u)).ToArray();   // any order
        Parallel.ForEach(order, t =>
        {
            int tx = t % tpr, ty = t / tpr, ox = tx * T, oy = ty * T;
            var pq = new PriorityQueue<int, ulong>();
            var done = new bool[T * T];
            int next = 0;
            var dict = new Dictionary<(int, int), uint>();
            for (int ly = 0; ly < T; ly++)
                for (int lx = 0; lx < T; lx++)
                {
                    if (lx != 0 && ly != 0 && lx != T - 1 && ly != T - 1) continue;
                    int i = (oy + ly) * w + ox + lx;
                    done[ly * T + lx] = true;
                    Wt[i] = hk[i];
                    label[i] = labelBase[t] + next++;
                    pq.Enqueue(ly * T + lx, ((ulong)hk[i] << 32) | (uint)i);
                }
            while (pq.TryDequeue(out int c, out _))
            {
                int cx = c % T, cy = c / T, ci = (oy + cy) * w + ox + cx;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + Dx[k], ny = cy + Dy[k];
                    if (nx < 0 || ny < 0 || nx >= T || ny >= T) continue;
                    int j = (oy + ny) * w + ox + nx;
                    if (done[ny * T + nx])
                    {
                        if (label[j] != label[ci]) Spill(dict, label[ci], label[j], Math.Max(Wt[ci], Wt[j]));
                        continue;
                    }
                    done[ny * T + nx] = true;
                    Wt[j] = Math.Max(hk[j], Wt[ci]);
                    label[j] = label[ci];
                    pq.Enqueue(ny * T + nx, ((ulong)Wt[j] << 32) | (uint)j);
                }
            }
            edgesIn[t] = dict;
        });
        tm.Tiles = sw.Elapsed.TotalMilliseconds;
        // Graph: in-tile spill edges, cross-border edges between tile-edge
        // cells (key max of the two heights), and map-edge cells to the ocean.
        var adj = new Dictionary<(int, int), uint>();
        foreach (var d in edgesIn) foreach (var (k, v) in d) Spill(adj, k.Item1, k.Item2, v);
        int ocean = labels;
        var oceanEdge = new Dictionary<int, uint>();
        for (int i = 0; i < n; i++)
        {
            int x = i % w, y = i / w;
            bool tileEdge = x % T == 0 || y % T == 0 || x % T == T - 1 || y % T == T - 1;
            if (!tileEdge) continue;
            if (x == 0 || y == 0 || x == w - 1 || y == w - 1)
                oceanEdge[label[i]] = oceanEdge.TryGetValue(label[i], out var o) ? Math.Min(o, hk[i]) : hk[i];
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                if (nx / T == x / T && ny / T == y / T) continue;
                int j = ny * w + nx;
                Spill(adj, label[i], label[j], Math.Max(hk[i], hk[j]));
            }
        }
        var nb = new List<(int, uint)>[labels + 1];
        for (int l = 0; l <= labels; l++) nb[l] = [];
        foreach (var ((a, b), v) in adj) { nb[a].Add((b, v)); nb[b].Add((a, v)); }
        foreach (var (l, v) in oceanEdge) { nb[l].Add((ocean, v)); nb[ocean].Add((l, v)); }
        var level = new uint[labels + 1];
        var fixedL = new bool[labels + 1];
        var gq = new PriorityQueue<int, ulong>();
        fixedL[ocean] = true;
        foreach (var (l, v) in nb[ocean]) gq.Enqueue(l, ((ulong)v << 32) | (uint)l);
        while (gq.TryDequeue(out int l, out ulong key))
        {
            if (fixedL[l]) continue;
            fixedL[l] = true;
            level[l] = (uint)(key >> 32);
            foreach (var (o, v) in nb[l])
                if (!fixedL[o]) gq.Enqueue(o, ((ulong)Math.Max(v, level[l]) << 32) | (uint)o);
        }
        tm.Graph = sw.Elapsed.TotalMilliseconds - tm.Tiles;
        var Wp = new uint[n];
        Parallel.For(0, n, i => Wp[i] = Math.Max(Wt[i], level[label[i]]));
        tm.Apply = sw.Elapsed.TotalMilliseconds - tm.Tiles - tm.Graph;
        times = tm;
        return Wp;
    }

    static void Spill(Dictionary<(int, int), uint> d, int a, int b, uint v)
    {
        var k = a < b ? (a, b) : (b, a);
        d[k] = d.TryGetValue(k, out var o) ? Math.Min(o, v) : v;
    }

    static uint[] PriorityFloodWindow(uint[] hk, int S)
    {
        var W = new uint[S * S];
        var done = new bool[S * S];
        var pq = new PriorityQueue<int, ulong>();
        for (int i = 0; i < S * S; i++)
        {
            int x = i % S, y = i / S;
            if (x == 0 || y == 0 || x == S - 1 || y == S - 1) { W[i] = hk[i]; done[i] = true; pq.Enqueue(i, ((ulong)hk[i] << 32) | (uint)i); }
        }
        while (pq.TryDequeue(out int c, out _))
        {
            int x = c % S, y = c / S;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue;
                int j = ny * S + nx;
                if (done[j]) continue;
                done[j] = true;
                W[j] = Math.Max(hk[j], W[c]);
                pq.Enqueue(j, ((ulong)W[j] << 32) | (uint)j);
            }
        }
        return W;
    }
}
