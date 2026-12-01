using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Three-way check of the library module slang/bx_basins.slang:
/// (1) the GPU kernels (slang/bx_basins_kernels.slang, through the harness),
/// (2) the same Slang compiled for the CPU (serial drivers, shaders/bin/bx_basins_cpu.*),
/// (3) the C# references: priority-flood + BFS + labels (Depressions.RunCpu)
///     and a Kruskal over all cross-basin cell pairs (SpillTree.RunCpu), which
///     are different algorithms.
/// Compared: W, flat distance, equal-W labels; the spill-tree edge set and,
/// per basin, downstream basin, spill saddle, level, depth and nested-tree
/// parent, plus the whole nested tree.
/// </summary>
public static unsafe class BasinLib
{
    internal sealed class Lib : IDisposable
    {
        readonly nint _h;
        public readonly delegate* unmanaged<uint, uint> FillScratch, BasinOffset, CompScratch, FlatScratch;
        public readonly delegate* unmanaged<uint, uint, uint> SpillScratch, SpillOut;
        public readonly delegate* unmanaged<uint*, uint*, uint, uint*, uint> Fill;
        public readonly delegate* unmanaged<uint*, uint, uint*, uint*, uint> Mst;
        public readonly delegate* unmanaged<uint*, uint*, uint, uint*, void> Components;
        public readonly delegate* unmanaged<uint*, uint*, uint, uint*, uint> Flat;
        public readonly delegate* unmanaged<uint*, uint, uint*, uint, uint*, uint*, uint> Spill;
        public readonly delegate* unmanaged<uint, uint*, uint*, uint*, uint*, uint, uint*, uint*, uint> FillEx;
        public Lib(string path)
        {
            _h = NativeLibrary.Load(path);
            nint E(string n) => NativeLibrary.GetExport(_h, n);
            if (((delegate* unmanaged<int>)E("bxb_abi_version"))() != 2) throw new InvalidOperationException("bx_basins_cpu ABI mismatch");
            FillScratch = (delegate* unmanaged<uint, uint>)E("bxb_fill_scratch_words");
            BasinOffset = (delegate* unmanaged<uint, uint>)E("bxb_basin_offset");
            CompScratch = (delegate* unmanaged<uint, uint>)E("bxb_components_scratch_words");
            FlatScratch = (delegate* unmanaged<uint, uint>)E("bxb_flat_scratch_words");
            SpillScratch = (delegate* unmanaged<uint, uint, uint>)E("bxb_spill_scratch_words");
            SpillOut = (delegate* unmanaged<uint, uint, uint>)E("bxb_spill_out_words");
            Fill = (delegate* unmanaged<uint*, uint*, uint, uint*, uint>)E("bxb_fill");
            Mst = (delegate* unmanaged<uint*, uint, uint*, uint*, uint>)E("bxb_mst");
            Components = (delegate* unmanaged<uint*, uint*, uint, uint*, void>)E("bxb_components");
            Flat = (delegate* unmanaged<uint*, uint*, uint, uint*, uint>)E("bxb_flat");
            Spill = (delegate* unmanaged<uint*, uint, uint*, uint, uint*, uint*, uint>)E("bxb_spill");
            FillEx = (delegate* unmanaged<uint, uint*, uint*, uint*, uint*, uint, uint*, uint*, uint>)E("bxb_fill_ex");
        }
        public void Dispose() => NativeLibrary.Free(_h);
    }

    /// <summary>Spill-tree result in the library's layout (see bxSpillTreeSerial).</summary>
    internal sealed record Spill(ulong[] Edges, uint[] Out, uint Leaves, double Ms);

    internal static Spill DeriveLib(Lib lib, uint[] basin, ulong[] edgesIn, int lg)
    {
        uint m = (uint)edgesIn.Length;
        var edges = (ulong[])edgesIn.Clone();
        var outp = new uint[lib.SpillOut((uint)lg, m)];
        var scratch = new uint[lib.SpillScratch((uint)lg, m)];
        var sw = Stopwatch.StartNew();
        uint L;
        fixed (uint* b = basin) fixed (ulong* e = edges) fixed (uint* o = outp) fixed (uint* s = scratch)
            L = lib.Spill(b, (uint)lg, (uint*)e, m, o, s);
        return new(edges, outp, L, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>Differences between a library-layout spill tree and the C# reference tree.</summary>
    internal static string CompareSpill(Spill s, SpillTree.Tree c, int lg)
    {
        int n = 1 << (2 * lg), N = n + 1;
        if (!s.Edges.SequenceEqual(c.Edges)) return "edge set DIFFERENT";
        int bad = 0;
        uint INF = uint.MaxValue;
        foreach (var b in c.Depth.Keys)
        {
            if (b == n) continue;
            uint down = s.Out[b], spillIdx = s.Out[N + b], level = s.Out[2 * N + b], depth = s.Out[3 * N + b], kp = s.Out[4 * N + b];
            if (down != c.Downstream[b] || spillIdx == INF || s.Edges[spillIdx] != c.SpillEdge[b] || level != c.Level[b]
                || depth != (uint)c.Depth[b] || (int)(kp == INF ? -1 : (int)kp) != c.KruskalParent[b]) bad++;
        }
        int total = (int)s.Leaves + s.Edges.Length;
        if (total != c.KParent.Length) return $"nested tree size {total} vs {c.KParent.Length}";
        int nestBad = 0;
        for (int k = 0; k < total; k++)
        {
            uint p = s.Out[5 * N + k];
            if ((p == INF ? -1 : (int)p) != c.KParent[k] || (k >= s.Leaves && s.Out[5 * N + total + k] != c.KLevel[k])) nestBad++;
        }
        return bad == 0 && nestBad == 0 ? "=" : $"{bad} basins, {nestBad} nested-tree nodes differ";
    }

    static int Same(uint[] a, uint[] b) { int k = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) k++; return k; }

    public static string Run(string dllPath, int[] sizes, Func<IEnumerable<GpuDevice>> devices, Action<string> log)
    {
        var sb = new StringBuilder();
        using var lib = new Lib(dllPath);
        sb.AppendLine($"CPU library: `{Path.GetFileName(dllPath)}` (slangc -target cpp of shaders/cpu/bxb_exports.slang, clang++ -O2, one thread).");
        sb.AppendLine();
        sb.AppendLine("| map | implementation | W | flat distance | labels | spill-tree edges | per-basin downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / flats / labels / MST / derive) |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        var gpus = devices().ToList();
        foreach (int lg in sizes)
        {
            int n = 1 << (2 * lg);
            string M = $"{1 << lg}²";
            log($"basinlib: C# references {M}");
            var sw = Stopwatch.StartNew();
            var cs = Depressions.RunCpu(lg, 0xF10Au, 8);
            double csDep = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var ct = SpillTree.RunCpu(lg);
            double csSpill = sw.Elapsed.TotalMilliseconds;
            sb.AppendLine($"| {M} | C# reference (priority-flood, BFS, labels; Kruskal over all cross-basin cell pairs) | reference | reference | reference | {ct.Edges.Length} edges | {ct.Basins} basins | {csDep:F0} (depressions) / {csSpill:F0} (spill tree) |");

            // CPU library.
            log($"basinlib: CPU library {M}");
            var hk = cs.HeightBits.Select(Depressions.Key).ToArray();
            var W = new uint[n]; var dist = new uint[n]; var label = new uint[n];
            var scratch = new uint[Math.Max(lib.FillScratch((uint)lg), Math.Max(lib.CompScratch((uint)lg), lib.FlatScratch((uint)lg)))];
            var mst = new uint[4 + 2 * (n + 1)];
            double tf, td, tl, tm;
            uint[] basin;
            fixed (uint* h = hk) fixed (uint* w = W) fixed (uint* s = scratch) fixed (uint* d = dist) fixed (uint* l = label) fixed (uint* e = mst)
            {
                sw.Restart(); lib.Fill(h, w, (uint)lg, s); tf = sw.Elapsed.TotalMilliseconds;
                basin = scratch.AsSpan((int)lib.BasinOffset((uint)lg), n).ToArray();
                sw.Restart(); lib.Flat(w, d, (uint)lg, s); td = sw.Elapsed.TotalMilliseconds;
                sw.Restart(); lib.Components(w, l, (uint)lg, s); tl = sw.Elapsed.TotalMilliseconds;
                sw.Restart(); lib.Mst(h, (uint)lg, s, e); tm = sw.Elapsed.TotalMilliseconds;
            }
            int count = (int)mst[0];
            var keys = new ulong[count];
            for (int i = 0; i < count; i++) keys[i] = ((ulong)mst[5 + 2 * i] << 32) | mst[4 + 2 * i];
            var ls = DeriveLib(lib, basin, keys, lg);
            string E(uint[] a, uint[] b) { int k = Same(a, b); return k == n ? "=" : $"{k}/{n}"; }
            sb.AppendLine($"| {M} | CPU library (Slang serial drivers) | {E(W, cs.W)} | {E(dist, cs.Dist)} | {E(label, cs.Label)} | {count} edges | {CompareSpill(ls, ct, lg)} | {tf:F0} / {td:F0} / {tl:F0} / {tm:F0} / {ls.Ms:F0} |");

            foreach (var dev in gpus)
            {
                log($"basinlib: GPU {dev.Info.Name} {M}");
                using var dd = new Depressions(dev) { UseBasins = true, UseFrontier = true };
                var g = dd.RunGpu(lg, 0xF10Au, 8);
                var gt = SpillTree.RunGpu(dev, lg, out _, out double gms);
                var lib2 = DeriveLib(lib, gt.Basin, gt.Edges, lg);
                string onGpu = CompareSpill(lib2, ct, lg);
                bool csDerive = gt.Edges.SequenceEqual(ct.Edges) && ct.Depth.Keys.All(b => b == n || (gt.Downstream[b] == ct.Downstream[b] && gt.SpillEdge[b] == ct.SpillEdge[b] && gt.Level[b] == ct.Level[b] && gt.Depth[b] == ct.Depth[b] && gt.KruskalParent[b] == ct.KruskalParent[b]));
                sb.AppendLine($"| {M} | GPU kernels, {dev.Info.Name}; derive by the CPU library (C# derive: {(csDerive ? "=" : "DIFFERENT")}) | {E(g.W, cs.W)} | {E(g.Dist, cs.Dist)} | {E(g.Label, cs.Label)} | {gt.Edges.Length} edges | {onGpu} | {g.FillUs / 1000:F1} / {g.DistUs / 1000:F1} / {g.LabelUs / 1000:F1} / {gms:F1} / {lib2.Ms:F0} (GPU timestamps; derive on the CPU) |");
            }
        }
        return sb.ToString();
    }
}
