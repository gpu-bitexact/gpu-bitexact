using System.Diagnostics;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Round 11 probe (c): gradNoise3Q / fbm3Q without the ftz() calls that the
/// interval argument says cannot change a bit (gradNoise3QLean, fbm3QLean).
/// Inputs of the exhaustive runs: every (fx, fy) pair of 16-bit fractions, fz
/// hashed (one input in 8 from {0, 1, 2, 0xFFFF}), cells and seed hashed;
/// the same mapping as bx_kernels' noiseInput.
/// </summary>
public static class R11Noise
{
    public static void Input(uint bits, out int cx, out int cy, out int cz, out uint fx, out uint fy, out uint fz, out uint seed)
    {
        uint h = Hash.Pcg(bits);
        fx = bits & 0xFFFFu;
        fy = bits >> 16;
        uint s = (h >> 16) & 3u;
        fz = (h & 0x70000000u) == 0u ? (s == 3u ? 0xFFFFu : s) : (h & 0xFFFFu);
        cx = (int)Hash.Pcg(h ^ 0x68E31DA4u);
        cy = (int)Hash.Pcg(h + 0xB5297A4Du);
        cz = (int)Hash.Pcg(h ^ 0x1B56C4E9u);
        seed = Hash.Pcg(h * 0x9E3779B9u);
    }

    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);

    /// <summary>Reference for x_noiseq: the flushing originals in every lane (the lean lanes must equal them).</summary>
    public static U4 OldRef(uint bits)
    {
        Input(bits, out int cx, out int cy, out int cz, out uint fx, out uint fy, out uint fz, out uint seed);
        uint g = U(FixedNoise.GradNoise3Q(cx, cy, cz, fx, fy, fz, seed)), f = U(FixedNoise.Fbm3Q(cx, cy, cz, fx, fy, fz, seed, 2));
        return new(g, f, g, f);
    }

    /// <summary>On the CPU (which does not flush): lean against the original over all 2^32 inputs,
    /// and the number of subnormal results among the lean version's plain float operations.</summary>
    public static string CpuExhaustive(Action<string> log)
    {
        long badG = 0, badF = 0, sub = 0;
        string? first = null;
        object gate = new();
        var sw = Stopwatch.StartNew();
        const int blocks = 1 << 16;
        int done = 0;
        Parallel.For(0, blocks, blk =>
        {
            long bg = 0, bf = 0, s = 0;
            for (uint j = 0; j < 1u << 16; j++)
            {
                uint bits = ((uint)blk << 16) | j;
                Input(bits, out int cx, out int cy, out int cz, out uint fx, out uint fy, out uint fz, out uint seed);
                uint g0 = U(FixedNoise.GradNoise3Q(cx, cy, cz, fx, fy, fz, seed));
                uint g1 = U(FixedNoise.GradNoise3QLean(cx, cy, cz, fx, fy, fz, seed, ref s));
                uint f0 = U(FixedNoise.Fbm3Q(cx, cy, cz, fx, fy, fz, seed, 2));
                uint f1 = U(FixedNoise.Fbm3QLean(cx, cy, cz, fx, fy, fz, seed, 2, ref s));
                if (g0 != g1) { bg++; if (first is null) lock (gate) first ??= $"input {bits:X8}: gradNoise3Q {g0:X8}, lean {g1:X8}"; }
                if (f0 != f1) { bf++; if (first is null) lock (gate) first ??= $"input {bits:X8}: fbm3Q {f0:X8}, lean {f1:X8}"; }
            }
            Interlocked.Add(ref badG, bg); Interlocked.Add(ref badF, bf); Interlocked.Add(ref sub, s);
            int d = Interlocked.Increment(ref done);
            if ((d & 0x0FFF) == 0) log($"  r11 noise CPU: {d}/{blocks} blocks, {sw.Elapsed.TotalSeconds:F0}s");
        });
        return $"CPU (C#, no flushing), all 2^32 inputs: gradNoise3QLean != gradNoise3Q: {badG}; fbm3QLean != fbm3Q (2 octaves): {badF}; " +
               $"subnormal results among the lean versions' plain float operations: {sub}{(first is null ? "" : $"; first: {first}")}; {sw.Elapsed.TotalSeconds:F0}s";
    }

    /// <summary>GPU time of fbm3Q against fbm3QLean, 8 octaves, 2^20 threads; median of the repeats, kernels interleaved.</summary>
    public static string Bench(GpuDevice dev, ulong module, int repeats)
    {
        const uint n = 1u << 20;
        using var outBuf = dev.CreateBuffer((ulong)n * 16, MemoryKind.DeviceOnly);
        var names = new[] { "b_fbmq", "b_fbmq_lean" };
        var pipes = names.Select(k => dev.Pipeline(module, k)).ToArray();
        var t = names.Select(_ => new List<double>()).ToArray();
        for (int k = 0; k < pipes.Length; k++) dev.Dispatch(pipes[k], null, outBuf, new KernelParams(n, 8, 0xF10Au, 0), n / 64);   // warm-up
        for (int r = 0; r < repeats; r++)
            for (int k = 0; k < pipes.Length; k++)
                t[k].Add(dev.Dispatch(pipes[k], null, outBuf, new KernelParams(n, 8, 0xF10Au, 0), n / 64)[0]);
        double M(List<double> xs) { var s = xs.OrderBy(x => x).ToArray(); return s[s.Length / 2]; }
        double a = M(t[0]), b = M(t[1]);
        return $"{dev.Info.Name}: fbm3Q 8 octaves × 2^20: {a:F0} µs; fbm3QLean {b:F0} µs ({(b / a - 1) * 100:+0;-0}%); median of {repeats}";
    }
}
