using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Host side of shaders/primitives.slang: chains the passes on the GPU and
/// mirrors every algorithm on the CPU with exactly the same tree shapes.
/// </summary>
public sealed class Primitives : IDisposable
{
    const int WG = 256;
    readonly GpuDevice _dev;
    readonly ulong _module;
    readonly List<GpuBuffer> _temps = new();

    public Primitives(GpuDevice dev, string variant = "precise")
    {
        _dev = dev;
        _module = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{variant}.spv")));
    }

    ulong P(string entry) => _dev.Pipeline(_module, entry);
    static uint Groups(int n) => (uint)((n + WG - 1) / WG);
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);

    GpuBuffer Temp(long words, MemoryKind kind = MemoryKind.DeviceOnly)
    {
        var b = _dev.CreateBuffer((ulong)Math.Max(words, 1) * 4, kind);
        _temps.Add(b);
        return b;
    }

    GpuBuffer Upload(uint[] data)
    {
        var b = Temp(data.Length, MemoryKind.Upload);
        data.CopyTo(b.AsSpan<uint>());
        return b;
    }

    GpuBuffer ReadbackCopy(List<GpuDevice.Step> steps, GpuBuffer src, int words)
    {
        var r = Temp(words, MemoryKind.Readback);
        steps.Add(new(P("f_copy"), [src, r], new KernelParams((uint)words, 0, 0, 0), Groups(words)));
        return r;
    }

    public void Dispose()
    {
        foreach (var b in _temps) b.Dispose();
        _temps.Clear();
    }

    // ---------------------------------------------------------------- reduce

    public static float ReduceCpu(float[] x)
    {
        var cur = x;
        do
        {
            int groups = (cur.Length + WG - 1) / WG;
            var next = new float[groups];
            var t = new float[WG];
            for (int g = 0; g < groups; g++)
            {
                for (int i = 0; i < WG; i++) { int k = g * WG + i; t[i] = k < cur.Length ? cur[k] : 0.0f; }
                for (int s = WG / 2; s > 0; s >>= 1)
                    for (int i = 0; i < s; i++) t[i] = t[i] + t[i + s];
                next[g] = t[0];
            }
            cur = next;
        } while (cur.Length > 1);
        return cur[0];
    }

    public (float Value, double Us) ReduceGpu(float[] x)
    {
        var steps = new List<GpuDevice.Step>();
        var cur = Upload(x.Select(U).ToArray());
        int n = x.Length;
        do
        {
            int groups = (int)Groups(n);
            var next = Temp(groups);
            steps.Add(new(P("p_reduce"), [cur, next], new KernelParams((uint)n, 0, 0, 0), (uint)groups));
            cur = next;
            n = groups;
        } while (n > 1);
        double us = _dev.RunSequence(steps);
        var rb = new List<GpuDevice.Step>();
        var r = ReadbackCopy(rb, cur, 1);
        _dev.RunSequence(rb);
        return (F(r.AsSpan<uint>()[0]), us);
    }

    // ------------------------------------------------------------------ scan

    static void ScanLocalCpu(ReadOnlySpan<float> x, float[] outp, List<float> totals)
    {
        int groups = (x.Length + WG - 1) / WG;
        var a = new float[WG];
        var b = new float[WG];
        for (int g = 0; g < groups; g++)
        {
            for (int i = 0; i < WG; i++) { int k = g * WG + i; a[i] = k < x.Length ? x[k] : 0.0f; }
            bool inA = true;
            for (int d = 1; d < WG; d <<= 1)
            {
                var src = inA ? a : b;
                var dst = inA ? b : a;
                for (int t = 0; t < WG; t++) dst[t] = t >= d ? src[t - d] + src[t] : src[t];
                inA = !inA;
            }
            var v = inA ? a : b;
            for (int i = 0; i < WG; i++) { int k = g * WG + i; if (k < x.Length) outp[k] = v[i]; }
            totals.Add(v[WG - 1]);
        }
    }

    /// <summary>Inclusive scan with the GPU's tree shapes.</summary>
    public static float[] ScanCpu(float[] x)
    {
        var outp = new float[x.Length];
        var totals = new List<float>();
        ScanLocalCpu(x, outp, totals);
        if (totals.Count > 1)
        {
            var ts = ScanCpu(totals.ToArray());
            for (int k = WG; k < x.Length; k++) outp[k] = ts[k / WG - 1] + outp[k];
        }
        return outp;
    }

    void ScanSteps(List<GpuDevice.Step> steps, GpuBuffer input, GpuBuffer output, int n, bool integer)
    {
        int groups = (int)Groups(n);
        var totals = Temp(groups);
        steps.Add(new(P(integer ? "p_uscan_local" : "p_scan_local"), [input, output, totals], new KernelParams((uint)n, 0, 0, 0), (uint)groups));
        if (groups > 1)
        {
            var totScan = Temp(groups);
            ScanSteps(steps, totals, totScan, groups, integer);
            steps.Add(new(P(integer ? "p_uscan_add" : "p_scan_add"), [null, output, null, totScan], new KernelParams((uint)n, 0, 0, 0), (uint)groups));
        }
    }

    public (float[] Result, double Us) ScanGpu(float[] x)
    {
        var steps = new List<GpuDevice.Step>();
        var input = Upload(x.Select(U).ToArray());
        var output = Temp(x.Length);
        ScanSteps(steps, input, output, x.Length, false);
        double us = _dev.RunSequence(steps);
        var rb = new List<GpuDevice.Step>();
        var r = ReadbackCopy(rb, output, x.Length);
        _dev.RunSequence(rb);
        return (r.AsSpan<uint>().ToArray().Select(F).ToArray(), us);
    }

    // ------------------------------------------------------------ radix sort

    /// <summary>Stable sort by key; ties keep input order.</summary>
    public static (uint[] Keys, uint[] Vals) SortCpu(uint[] keys, uint[] vals)
    {
        var idx = Enumerable.Range(0, keys.Length).ToArray();
        Array.Sort(idx, (a, b) => keys[a] != keys[b] ? keys[a].CompareTo(keys[b]) : a.CompareTo(b));
        return (idx.Select(i => keys[i]).ToArray(), idx.Select(i => vals[i]).ToArray());
    }

    public (uint[] Keys, uint[] Vals, double Us) SortGpu(uint[] keys, uint[] vals)
    {
        int n = keys.Length;
        int tiles = (int)Groups(n);
        var pairs = new uint[2 * n];
        for (int i = 0; i < n; i++) { pairs[2 * i] = keys[i]; pairs[2 * i + 1] = vals[i]; }
        var a = Upload(pairs);
        var b = Temp(2L * n);
        var hist = Temp(256L * tiles);
        var histScan = Temp(256L * tiles);
        var steps = new List<GpuDevice.Step>();
        for (int shift = 0; shift < 32; shift += 8)
        {
            var pc = new KernelParams((uint)n, (uint)shift, (uint)tiles, 0);
            steps.Add(new(P("p_hist"), [a, null, hist], pc, (uint)tiles));
            ScanSteps(steps, hist, histScan, 256 * tiles, true);
            steps.Add(new(P("p_scatter"), [a, b, hist, histScan], pc, (uint)tiles));
            (a, b) = (b, a);
        }
        double us = _dev.RunSequence(steps);
        var rb = new List<GpuDevice.Step>();
        var r = ReadbackCopy(rb, a, 2 * n);
        _dev.RunSequence(rb);
        var o = r.AsSpan<uint>();
        var k2 = new uint[n];
        var v2 = new uint[n];
        for (int i = 0; i < n; i++) { k2[i] = o[2 * i]; v2[i] = o[2 * i + 1]; }
        return (k2, v2, us);
    }

    // ------------------------------------------------------ flow accumulation

    public sealed record FlowResult(float[] Heights, uint[] Receivers, uint[] Area, double Us, int Steps);

    public static FlowResult FlowCpu(int log2W, uint seed, uint octaves)
    {
        int w = 1 << log2W, n = w * w;
        var sw = Stopwatch.StartNew();
        var h = new float[n];
        Parallel.For(0, w, y =>
        {
            for (int x = 0; x < w; x++)
                h[y * w + x] = FixedNoise.Fbm3Q(x >> 6, y >> 6, 0, (uint)(x & 63) << 10, (uint)(y & 63) << 10, 0, seed, octaves);
        });
        var rcv = new uint[n];
        float diag = BitConverter.UInt32BitsToSingle(0x3F3504F3u);
        int[] dxs = [1, -1, 0, 0, 1, -1, 1, -1];
        int[] dys = [0, 0, 1, -1, 1, 1, -1, -1];
        Parallel.For(0, w, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float hc = h[i], best = 0.0f;
                uint r = (uint)n;
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + dxs[k], ny = y + dys[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                    int j = ny * w + nx;
                    float drop = hc - h[j];
                    if (k >= 4) drop = drop * diag;
                    if (drop > best) { best = drop; r = (uint)j; }
                }
                rcv[i] = r;
            }
        });
        // Drainage area: process cells in topological order (donors first).
        var area = new uint[n];
        var indeg = new int[n];
        for (int i = 0; i < n; i++) { area[i] = 1; if (rcv[i] != n) indeg[rcv[i]]++; }
        var queue = new int[n];
        int head = 0, tail = 0;
        for (int i = 0; i < n; i++) if (indeg[i] == 0) queue[tail++] = i;
        while (head < tail)
        {
            int i = queue[head++];
            uint r = rcv[i];
            if (r == n) continue;
            area[r] += area[i];
            if (--indeg[r] == 0) queue[tail++] = (int)r;
        }
        return new(h, rcv, area, sw.Elapsed.TotalMilliseconds * 1000.0, 0);
    }

    /// <summary>
    /// Flow accumulation on the GPU in one submit. With <paramref name="earlyExit"/>
    /// the rounds after the last pointer reached the outlet are dispatched with
    /// zero groups (decided on the GPU through indirect dispatch); the result is
    /// the same bits, because those rounds would add nothing.
    /// </summary>
    public FlowResult FlowGpu(int log2W, uint seed, uint octaves, bool earlyExit = true)
    {
        int w = 1 << log2W, n = w * w;
        var hBuf = Temp(n);
        var pA = Temp(n); var pB = Temp(n);
        var sA = Temp(n); var sB = Temp(n);
        var pc = new KernelParams((uint)n, octaves, seed, (uint)log2W);
        uint g = Groups(n);
        var ctl = Upload([g, 1, 1, 0, 0, 0, 0, 0]);
        var s0 = sA; var s1 = sB;
        var steps = new List<GpuDevice.Step>
        {
            new(P("f_height"), [hBuf], pc, g),
            new(P("f_receiver"), [hBuf, pA, sA], pc, g),
        };
        int k = 0;
        // Enough doublings to cover the longest possible path (n cells).
        for (long reach = 1; reach < n; reach <<= 1, k++)
        {
            var ind = earlyExit ? ctl : null;
            steps.Add(new(P("f_copy"), [sA, sB], pc, g, ind));
            steps.Add(new(P("f_accum"), [pA, sA, sB], pc, g, ind));
            steps.Add(new(P(earlyExit ? "f_jump_flag" : "f_jump"), [pA, pB, null, ctl], pc, g, ind));
            if (earlyExit) steps.Add(new(P("f_ctl"), [null, null, null, ctl], pc, 1));
            (sA, sB) = (sB, sA);
            (pA, pB) = (pB, pA);
        }
        var result = sA;
        if (earlyExit)
        {
            result = Temp(n);
            steps.Add(new(P("f_pick"), [s0, s1, result, ctl], pc, g));
        }
        double us = _dev.RunSequence(steps);
        int executed = earlyExit ? (int)ctl.AsSpan<uint>()[4] : k;
        // Receivers are needed for the check; re-derive them in a separate untimed pass.
        var rb = new List<GpuDevice.Step>();
        var hR = ReadbackCopy(rb, hBuf, n);
        var aR = ReadbackCopy(rb, result, n);
        var rcvBuf = Temp(n);
        var dummyS = Temp(n);
        rb.Insert(0, new(P("f_receiver"), [hBuf, rcvBuf, dummyS], pc, g));
        var rR = ReadbackCopy(rb, rcvBuf, n);
        _dev.RunSequence(rb);
        return new(hR.AsSpan<uint>().ToArray().Select(F).ToArray(), rR.AsSpan<uint>().ToArray(), aR.AsSpan<uint>().ToArray(), us, executed);
    }

    // ------------------------------------------------------------------ report

    public static string Report(GpuDevice dev, Action<string> log)
    {
        var sb = new StringBuilder();
        using var pr = new Primitives(dev);
        var rng = new Rng(0x9817u);
        int n = (1 << 20) + 12345;
        var x = new float[n];
        for (int i = 0; i < n; i++) x[i] = rng.Normal(-12, 12);

        float cpuSum = ReduceCpu(x);
        var (gpuSum, rUs) = pr.ReduceGpu(x);
        float seqSum = 0; foreach (var v in x) seqSum += v;
        sb.AppendLine($"| tree reduction of {n} floats | {(U(cpuSum) == U(gpuSum) ? "identical" : $"DIFFERENT gpu {U(gpuSum):X8} cpu {U(cpuSum):X8}")} | {rUs:F0} µs | (a sequential CPU sum gives 0x{U(seqSum):X8} vs tree 0x{U(cpuSum):X8}: the order is part of the definition) |");

        var cs = ScanCpu(x);
        var (gs, sUs) = pr.ScanGpu(x);
        int same = 0; for (int i = 0; i < n; i++) if (U(cs[i]) == U(gs[i])) same++;
        sb.AppendLine($"| inclusive scan of {n} floats | {same}/{n} identical | {sUs:F0} µs | |");

        foreach (var (name, mask) in new[] { ("random keys", 0xFFFFFFFFu), ("keys & 0x00FF00F0 (many ties)", 0x00FF00F0u) })
        {
            var keys = new uint[n]; var vals = new uint[n];
            for (int i = 0; i < n; i++) { keys[i] = rng.Next() & mask; vals[i] = (uint)i; }
            var (ck, cv) = SortCpu(keys, vals);
            var (gk, gv, oUs) = pr.SortGpu(keys, vals);
            int sk = 0; for (int i = 0; i < n; i++) if (ck[i] == gk[i] && cv[i] == gv[i]) sk++;
            sb.AppendLine($"| stable radix sort of {n} (key, index) pairs, {name} | {sk}/{n} identical | {oUs:F0} µs | |");
        }
        pr.Dispose();

        foreach (int lg in new[] { 10, 12 })
        {
            using var pf = new Primitives(dev);
            int side = 1 << lg, cells = side * side;
            log($"  flow {side}^2 on {dev.Info.Name}");
            var full = pf.FlowGpu(lg, 0xF10Au, 8, earlyExit: false);
            var gpu = pf.FlowGpu(lg, 0xF10Au, 8);
            var cpu = FlowCpu(lg, 0xF10Au, 8);
            bool fullSame = full.Area.AsSpan().SequenceEqual(gpu.Area);
            int hs = 0, rs = 0, asame = 0; uint maxArea = 0;
            for (int i = 0; i < cells; i++)
            {
                if (U(gpu.Heights[i]) == U(cpu.Heights[i])) hs++;
                if (gpu.Receivers[i] == cpu.Receivers[i]) rs++;
                if (gpu.Area[i] == cpu.Area[i]) asame++;
                maxArea = Math.Max(maxArea, cpu.Area[i]);
            }
            sb.AppendLine($"| flow accumulation {side}² (heights / receivers / drainage area) | {hs}/{cells} / {rs}/{cells} / {asame}/{cells} identical | {gpu.Us / 1000.0:F2} ms GPU ({gpu.Steps} doubling rounds ran, GPU-side early exit; all {full.Steps} rounds: {full.Us / 1000.0:F2} ms, {(fullSame ? "same bits" : "DIFFERENT")}) | CPU C# {cpu.Us / 1000.0:F0} ms; largest basin {maxArea} cells |");
        }
        return sb.ToString();
    }
}
