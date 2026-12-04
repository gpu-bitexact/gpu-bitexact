using System.Diagnostics;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

public sealed record LaneResult(string Api, string Device, string Variant, string Test, string Expectation,
    string Lane, int Same, int Total, long MaxUlp, string Example, ulong Digest);

public sealed record BenchResult(string Api, string Device, string Variant, string Kernel, uint Elements, uint Iters,
    double MedianUs, double MinUs);

public static class Shaders
{
    public static readonly string[] Variants = ["default", "precise", "precise-dp"];

    public static string Dir { get; set; } = Locate();
    /// <summary>Variant of primitives/terrain/basins the terrain pipelines load
    /// (`--pipeline-variant`, default precise).</summary>
    public static string Pipeline { get; set; } = "precise";

    static string Locate()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "shaders", "bin");
            if (Directory.Exists(p)) return p;
        }
        return Path.Combine(Directory.GetCurrentDirectory(), "shaders", "bin");
    }

    public static byte[] Load(string variant)
    {
        var path = Path.Combine(Dir, $"kernels.{variant}.spv");
        if (!File.Exists(path)) throw new FileNotFoundException($"{path} not found; run scripts/build-shaders.ps1 first");
        return File.ReadAllBytes(path);
    }

    public static bool Supported(DeviceInfo d, string variant) => variant != "precise-dp" || d.DenormPreserveF32;
}

public static class Runner
{
    static readonly Dictionary<string, U4[]> InputCache = new();
    static readonly Dictionary<string, U4[]> ExpectedCache = new();

    static U4[] Inputs(TestCase tc)
    {
        if (tc.MakeInputs is null) return Array.Empty<U4>();
        if (!InputCache.TryGetValue(tc.Id, out var v)) InputCache[tc.Id] = v = tc.MakeInputs();
        return v;
    }

    static U4[] Expected(TestCase tc, uint lanes)
    {
        string key = tc.Kernel == "t_reduce" ? $"{tc.Id}#{lanes}" : tc.Id;
        if (ExpectedCache.TryGetValue(key, out var e)) return e;
        var inp = Inputs(tc);
        e = new U4[tc.Count];
        if (tc.Kernel == "t_reduce")
            for (int g = 0; g < tc.Count; g++) e[g] = Kernels.TReduceGroup(inp.AsSpan(g * 256, 256), lanes);
        else if (tc.Cpu is null)
            SlangCpuLib.Reference.RunParallel(tc.Kernel, inp, e, Suite.ParamsFor(tc).Iters, Suite.ParamsFor(tc).Seed);
        else
            Parallel.For(0, tc.Count, i => e[i] = tc.Cpu(i, inp));
        ExpectedCache[key] = e;
        return e;
    }

    static uint Lane(U4 v, int k) => k switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };

    public static List<LaneResult> Compare(string api, GpuDevice dev, string variant, ulong module, IEnumerable<TestCase> tests)
    {
        var rows = new List<LaneResult>();
        foreach (var tc in tests)
        {
            var inp = Inputs(tc);
            using var inBuf = inp.Length > 0 ? dev.CreateBuffer((ulong)inp.Length * 16, MemoryKind.Upload) : null;
            if (inBuf != null) inp.CopyTo(inBuf.AsSpan<U4>());
            using var outBuf = dev.CreateBuffer((ulong)tc.Count * 16, MemoryKind.Readback);
            outBuf.AsSpan<U4>().Fill(new U4(0xDEADBEEF, 0xDEADBEEF, 0xDEADBEEF, 0xDEADBEEF));
            ulong pipe = dev.Pipeline(module, tc.Kernel);
            var pc = Suite.ParamsFor(tc);
            uint groups = tc.Kernel == "t_reduce" ? (uint)tc.Count : (uint)((tc.Count + 63) / 64);
            dev.Dispatch(pipe, inBuf, outBuf, pc, groups);
            var got = outBuf.AsSpan<U4>().ToArray();
            uint lanes = tc.Kernel == "t_reduce" ? got[0].Z : 0;
            var want = Expected(tc, lanes == 0 ? 32 : lanes);
            for (int k = 0; k < tc.Lanes.Length; k++)
            {
                int same = 0;
                long maxUlp = 0;
                ulong digest = 0xCBF29CE484222325UL;
                string example = "";
                for (int i = 0; i < tc.Count; i++)
                {
                    uint g = Lane(got[i], k), w = Lane(want[i], k);
                    digest = (digest ^ g) * 0x100000001B3UL;
                    // Hardware-math lanes: any NaN equals any NaN (payloads are unspecified).
                    bool eq = g == w || (tc.Expectation != "exact" && tc.FloatLanes[k] && Ulp.IsNaN(g) && Ulp.IsNaN(w));
                    if (eq) { same++; continue; }
                    long d = tc.FloatLanes[k] ? Ulp.Distance(g, w) : long.MaxValue;
                    if (d > maxUlp) maxUlp = d;
                    if (example.Length == 0)
                    {
                        var x = inp.Length > i ? inp[i] : new U4((uint)i, 0, 0, 0);
                        example = $"in=({x.X:X8},{x.Y:X8},{x.Z:X8},{x.W:X8}) gpu={g:X8} cpu={w:X8}";
                    }
                }
                rows.Add(new(api, dev.Info.Name, variant, tc.Id, tc.Expectation, tc.Lanes[k], same, tc.Count, maxUlp, example, digest));
            }
        }
        return rows;
    }

    public static readonly (string Kernel, uint Iters)[] BenchKernels =
    [
        ("b_fbm", 8), ("b_fbmq", 8), ("b_div_hw", 64), ("b_div_soft", 64), ("b_sqrt_hw", 64), ("b_sqrt_soft", 64),
        ("b_sin_hw", 64), ("b_sin_soft", 64), ("b_exp2_hw", 64), ("b_exp2_soft", 64),
        ("b_div_fast", 64), ("b_div_normal", 64), ("b_div_rcp", 64), ("b_div_det", 64), ("b_div_normal_det", 64), ("b_div_fast_hw", 64), ("b_div_normal_hw", 64),("b_div_dekker", 64), ("b_det_div", 64), ("b_det_rcp", 64),
        ("b_det_sqrt", 64), ("b_rsqrt_hw", 64), ("b_det_rsqrt", 64), ("b_log_rat", 64), ("b_pow_rat", 64), ("b_sqrt_fast", 64), ("b_exp_hw", 64), ("b_exp_soft", 64), ("b_log_hw", 64), ("b_log_soft", 64),
        ("b_atan2_hw", 64), ("b_atan2_soft", 64), ("b_pow_hw", 64), ("b_pow_soft", 64), ("b_powv_hw", 64), ("b_powv_soft", 64), ("b_powv_rat", 64),
    ];

    /// <summary>
    /// Times every bench kernel for every variant. Variants are interleaved in
    /// rounds (default, precise, ... default, precise, ...) so clock ramps and
    /// thermal drift affect them equally; the result is the median over all
    /// rounds of the per-round median.
    /// </summary>
    public static string[]? BenchFilter;

    public static List<BenchResult> Bench(string api, GpuDevice dev, IReadOnlyList<(string Variant, ulong Module)> modules,
        uint elements, int repeats, int rounds)
    {
        var res = new List<BenchResult>();
        if (!dev.HasTimestamps) return res;
        using var outBuf = dev.CreateBuffer((ulong)elements * 16, MemoryKind.DeviceOnly);
        uint groups = (elements + 63) / 64;
        // Warm-up: bring clocks up before the first measurement.
        var warm = dev.Pipeline(modules[0].Module, "b_fbm");
        for (int w = 0; w < 10; w++) dev.Dispatch(warm, null, outBuf, new KernelParams(elements, 8, 7, 0), groups, 20);
        // With a filter, kernels outside the list (diagnostics) run with 64 iterations.
        var list = BenchFilter is null ? BenchKernels
            : BenchFilter.Select(f => BenchKernels.FirstOrDefault(b => b.Kernel == f) is { Kernel: not null } e ? e : (f, 64u)).ToArray();
        foreach (var (k, iters) in list)
        {
            var pc = new KernelParams(elements, iters, 7, 0);
            var perVariant = modules.ToDictionary(m => m.Variant, _ => new List<double>());
            var mins = modules.ToDictionary(m => m.Variant, _ => double.MaxValue);
            for (int r = 0; r < rounds; r++)
                foreach (var (v, module) in modules)
                {
                    ulong pipe = dev.Pipeline(module, k);
                    dev.Dispatch(pipe, null, outBuf, pc, groups, 2);
                    var us = dev.Dispatch(pipe, null, outBuf, pc, groups, repeats);
                    Array.Sort(us);
                    perVariant[v].Add(us[us.Length / 2]);
                    mins[v] = Math.Min(mins[v], us[0]);
                }
            foreach (var (v, _) in modules)
            {
                var m = perVariant[v].OrderBy(x => x).ToList();
                res.Add(new(api, dev.Info.Name, v, k, elements, iters, m[m.Count / 2], mins[v]));
            }
        }
        return res;
    }

    /// <summary>All 2^32 inputs through x_unary on one device, compared with the CPU.</summary>
    public static string Exhaustive(GpuDevice dev, ulong module, Action<string> log)
    {
        const uint chunk = 1u << 21;
        using var outBuf = dev.CreateBuffer((ulong)chunk * 16, MemoryKind.Readback);
        ulong pipe = dev.Pipeline(module, "x_unary");
        long softSqrtBad = 0, softSinBad = 0, softExp2Bad = 0, cpuSoftVsHwSqrt = 0;
        long[] hwSqrtHist = new long[4]; // 0 ulp, 1 ulp, 2 ulp, >2 ulp or NaN mismatch
        string firstBad = "";
        var sw = Stopwatch.StartNew();
        for (ulong baseBits = 0; baseBits < (1UL << 32); baseBits += chunk)
        {
            dev.Dispatch(pipe, null, outBuf, new KernelParams(chunk, 0, 0, (uint)baseBits), chunk / 64);
            var got = outBuf.AsSpan<U4>().ToArray();
            uint b0 = (uint)baseBits;
            long l1 = 0, l3 = 0, l4 = 0, lc = 0, h0 = 0, h1 = 0, h2 = 0, h3 = 0;
            string fb = "";
            object gate = new();
            Parallel.For(0, (int)chunk / 4096, () => (a: 0L, b: 0L, c: 0L, d: 0L, e: 0L, f: 0L, g: 0L, h: 0L, s: ""), (blk, _, acc) =>
            {
                for (int j = blk * 4096; j < blk * 4096 + 4096; j++)
                {
                    uint bits = b0 + (uint)j;
                    var w = Kernels.XUnary(bits);
                    var g = got[j];
                    if (g.X != w.X) { acc.a++; if (acc.s == "") acc.s = $"softSqrt {bits:X8}: gpu {g.X:X8} cpu {w.X:X8}"; }
                    if (g.Z != w.Z) { acc.b++; if (acc.s == "") acc.s = $"softSin {bits:X8}: gpu {g.Z:X8} cpu {w.Z:X8}"; }
                    if (g.W != w.W) { acc.c++; if (acc.s == "") acc.s = $"softExp2 {bits:X8}: gpu {g.W:X8} cpu {w.W:X8}"; }
                    bool cpuEq = w.X == w.Y || (Ulp.IsNaN(w.X) && Ulp.IsNaN(w.Y));
                    if (!cpuEq) acc.d++;
                    long d = Ulp.Distance(g.Y, w.Y);
                    if (d == 0) acc.e++; else if (d == 1) acc.f++; else if (d == 2) acc.g++; else acc.h++;
                }
                return acc;
            }, acc =>
            {
                lock (gate)
                {
                    l1 += acc.a; l3 += acc.b; l4 += acc.c; lc += acc.d; h0 += acc.e; h1 += acc.f; h2 += acc.g; h3 += acc.h;
                    if (fb == "" && acc.s != "") fb = acc.s;
                }
            });
            softSqrtBad += l1; softSinBad += l3; softExp2Bad += l4; cpuSoftVsHwSqrt += lc;
            hwSqrtHist[0] += h0; hwSqrtHist[1] += h1; hwSqrtHist[2] += h2; hwSqrtHist[3] += h3;
            if (firstBad == "" && fb != "") firstBad = fb;
            if ((baseBits & 0x0FFFFFFF) == 0 && baseBits != 0)
                log($"  {dev.Info.Name}: {baseBits >> 28}/16 done, {sw.Elapsed.TotalSeconds:F0}s");
        }
        return $"softSqrt mismatches: {softSqrtBad}; softSin mismatches: {softSinBad}; softExp2 mismatches: {softExp2Bad}; " +
               $"CPU softSqrt vs CPU sqrtss mismatches: {cpuSoftVsHwSqrt}; " +
               $"GPU hardware sqrt vs CPU sqrtss: 0 ulp {hwSqrtHist[0]}, 1 ulp {hwSqrtHist[1]}, 2 ulp {hwSqrtHist[2]}, >2 ulp/NaN-vs-number {hwSqrtHist[3]}; " +
               $"time {sw.Elapsed.TotalSeconds:F0}s" + (firstBad != "" ? $"; first mismatch: {firstBad}" : "");
    }
}
