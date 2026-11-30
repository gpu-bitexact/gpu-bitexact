using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// The no-GPU path: the depression pipeline through the Slang CPU build
/// (bx_terrain in shaders/cpu/bx_cpu.slang), multithreaded by row bands.
/// Bands run red-black (even bands, then odd bands), so no two concurrent
/// bands touch adjacent rows; each band sweeps in place.
/// </summary>
public sealed unsafe class CpuTerrain : IDisposable
{
    readonly nint _lib;
    readonly delegate* unmanaged<int, uint*, uint*, uint*, uint*, int, int, int, uint, int> _run;
    public string Path { get; }

    public CpuTerrain(string path)
    {
        Path = path;
        _lib = NativeLibrary.Load(path);
        _run = (delegate* unmanaged<int, uint*, uint*, uint*, uint*, int, int, int, uint, int>)NativeLibrary.GetExport(_lib, "bx_terrain");
    }

    public void Dispose() { }

    public sealed record Outcome(uint[] W, uint[] Dist, uint[] Label, uint[] Receiver, uint[] Area, int[] Sweeps, double Ms, double HeightsMs);

    public Outcome Run(int log2W, int threads)
    {
        int w = 1 << log2W, n = w * w;
        var sw = Stopwatch.StartNew();
        uint* Alloc() => (uint*)NativeMemory.AlignedAlloc((nuint)n * 4, 64);
        uint* h = Alloc(), hk = Alloc(), W = Alloc(), dist = Alloc(), label = Alloc(), rcv = Alloc(), exit = Alloc(), area = Alloc();
        try
        {
            int bands = Math.Max(2, Math.Min(w / 4, 2 * threads));
            bands -= bands % 2;
            int rows = w / bands;
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads };
            var fn = _run;

            void All(int op, uint* a, uint* b, uint* c, uint* d, uint mode = 0) =>
                Parallel.For(0, bands, po, k => fn(op, a, b, c, d, log2W, k * rows, (k + 1) * rows, mode));

            int Sweeps(uint mode, uint* aux, uint* vals)
            {
                for (int s = 1; ; s++)
                {
                    int op = s % 2 == 1 ? 1 : 2;                       // alternate forward / backward sweeps
                    int changed = 0;
                    for (int parity = 0; parity < 2; parity++)
                        Parallel.For(0, bands / 2, po, () => 0,
                            (k, _, loc) => loc | fn(op, aux, vals, null, null, log2W, (2 * k + parity) * rows, (2 * k + parity + 1) * rows, mode),
                            loc => Interlocked.Or(ref changed, loc));
                    if (changed == 0) return s;
                }
            }

            All(0, h, hk, W, null);
            double heightsMs = sw.Elapsed.TotalMilliseconds;
            var sweeps = new int[4];
            sweeps[0] = Sweeps(0, hk, W);
            Parallel.For(0, n, po, i => { dist[i] = Depressions.INF; label[i] = (uint)i; });
            sweeps[1] = Sweeps(1, W, dist);
            sweeps[2] = Sweeps(2, W, label);
            All(3, W, dist, rcv, exit);
            Parallel.For(0, n, po, i => area[i] = 1);
            sweeps[3] = Sweeps(3, rcv, area);
            double ms = sw.Elapsed.TotalMilliseconds;
            uint[] Copy(uint* p) => new Span<uint>(p, n).ToArray();
            return new(Copy(W), Copy(dist), Copy(label), Copy(rcv), Copy(area), sweeps, ms, heightsMs);
        }
        finally
        {
            foreach (var p in new[] { (nint)h, (nint)hk, (nint)W, (nint)dist, (nint)label, (nint)rcv, (nint)exit, (nint)area })
                NativeMemory.AlignedFree((void*)p);
        }
    }

    static int Same(uint[] a, uint[] b) { int s = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) s++; return s; }

    /// <summary>Slang CPU path at several thread counts, lavapipe running the GPU path, and the C# reference.</summary>
    public static string Report(IEnumerable<int> sizes, string? lavapipeIcdNote, Func<int, (double Ms, Depressions.Result R)?> lavapipe, Action<string> log)
    {
        var sb = new StringBuilder();
        string dll = System.IO.Path.Combine(Shaders.Dir, File.Exists(System.IO.Path.Combine(Shaders.Dir, "bx_cpu.clang.dll")) ? "bx_cpu.clang.dll" : "bx_cpu.msvc.dll");
        using var ct = new CpuTerrain(dll);
        int cores = Environment.ProcessorCount;
        sb.AppendLine($"Slang CPU build: `{System.IO.Path.GetFileName(dll)}`; machine: {cores} hardware threads.");
        sb.AppendLine();
        sb.AppendLine("| map | implementation | threads | W / dist / label / receivers / area vs C# reference | sweeps (fill / dist / label / area) | ms (of which heights) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (int lg in sizes)
        {
            int n = 1 << (2 * lg);
            log($"  cpu terrain {1 << lg}²: C# reference");
            var cs = Depressions.RunCpu(lg, 0xF10Au, 8);
            string C(uint[] a, uint[] b) => Same(a, b) == n ? "=" : $"{Same(a, b)}/{n}";
            sb.AppendLine($"| {1 << lg}² | hand C# (priority-flood, BFS) | 1–{cores} | (reference) | | {cs.Us / 1000:F0} |");
            foreach (int t in new[] { 1, cores / 2, cores }.Distinct())
            {
                log($"  cpu terrain {1 << lg}²: Slang CPU, {t} threads");
                var o = ct.Run(lg, t);
                sb.AppendLine($"| {1 << lg}² | Slang CPU (in-place sweeps) | {t} | {C(o.W, cs.W)} / {C(o.Dist, cs.Dist)} / {C(o.Label, cs.Label)} / {C(o.Receiver, cs.Receiver)} / {C(o.Area, cs.Area)} | {string.Join(" / ", o.Sweeps)} | {o.Ms:F0} ({o.HeightsMs:F0}) |");
            }
            var lv = lavapipe(lg);
            if (lv is { } l)
                sb.AppendLine($"| {1 << lg}² | lavapipe running the GPU kernels | {cores} (llvmpipe) | {C(l.R.W, cs.W)} / {C(l.R.Dist, cs.Dist)} / {C(l.R.Label, cs.Label)} / {C(l.R.Receiver, cs.Receiver)} / {C(l.R.Area, cs.Area)} | (GPU passes {l.R.FillPasses} / {l.R.DistPasses} / {l.R.LabelPasses}) | {l.Ms:F0} wall ({l.R.Us / 1000:F0} device) |");
        }
        if (lavapipeIcdNote != null) sb.AppendLine().AppendLine(lavapipeIcdNote);
        return sb.ToString();
    }
}
