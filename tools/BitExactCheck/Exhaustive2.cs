using System.Diagnostics;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// All 2^32 input bit patterns through a generated kernel (x_fast, x_transc),
/// compared bit for bit with a CPU reference: a C# function where one exists,
/// otherwise the Slang-generated CPU library.
/// </summary>
public static class ExhaustiveRun
{
    /// <param name="count">inputs 0..count-1 (a multiple of 2^21); default all 2^32.</param>
    public static string Run(GpuDevice dev, ulong module, string kernel, string[] lanes, Func<uint, U4>? csRef, Action<string> log, ulong count = 1UL << 32)
    {
        const uint chunk = 1u << 21;
        using var outBuf = dev.CreateBuffer((ulong)chunk * 16, MemoryKind.Readback);
        ulong pipe = dev.Pipeline(module, kernel);
        var bad = new long[4];
        var paths = new long[3, 4];
        var first = new string[4];
        var want = new U4[chunk];
        var sw = Stopwatch.StartNew();
        for (ulong baseBits = 0; baseBits < count; baseBits += chunk)
        {
            uint b0 = (uint)baseBits;
            dev.Dispatch(pipe, null, outBuf, new KernelParams(chunk, 0, 0, b0), chunk / 64);
            if (csRef is null)
                SlangCpuLib.Reference.RunParallel(kernel, ReadOnlySpan<U4>.Empty, want, 0, 0, b0);
            else
                Parallel.For(0, (int)chunk / 4096, blk => { for (int j = blk * 4096; j < blk * 4096 + 4096; j++) want[j] = csRef(b0 + (uint)j); });
            var got = outBuf.AsSpan<U4>().ToArray();
            var local = new long[4];
            object gate = new();
            Parallel.For(0, (int)chunk / 4096, blk =>
            {
                var l = new long[4];
                for (int j = blk * 4096; j < blk * 4096 + 4096; j++)
                    for (int k = 0; k < lanes.Length; k++)
                    {
                        uint g = Lane(got[j], k), w = Lane(want[j], k);
                        if (g == w) continue;
                        l[k]++;
                        if (first[k] is null)
                            lock (gate) first[k] ??= $"input {b0 + (uint)j:X8}: gpu {g:X8} cpu {w:X8}";
                    }
                lock (gate) for (int k = 0; k < 4; k++) local[k] += l[k];
            });
            for (int k = 0; k < 4; k++) bad[k] += local[k];
            int pathLanes = kernel == "x_fast" || kernel == "x_ddet" || kernel == "x_fasthw" ? 3 : kernel == "x_det2" ? 2 : 0;
            foreach (var g in pathLanes > 0 ? got : [])
                for (int k = 0; k < pathLanes; k++) paths[k, (g.W >> (2 * k)) & 3]++;
            if ((baseBits & 0x3FFFFFFF) == 0 && baseBits != 0 || count < (1UL << 32) && (baseBits & 0x3FFFFFF) == 0 && baseBits != 0)
                log($"  {dev.Info.Name} {kernel}: {baseBits >> 20}/{count >> 20} Mi inputs, {sw.Elapsed.TotalSeconds:F0}s");
        }
        var parts = lanes.Select((name, k) => $"{name}: {bad[k]} mismatches" + (bad[k] > 0 ? $" (first {first[k]})" : ""));
        string pathInfo = kernel == "x_fast" || kernel == "x_ddet" || kernel == "x_fasthw" ? "; paths (fast / special-or-subnormal / estimate too far off): " +
            string.Join(", ", Enumerable.Range(0, 3).Select(k => $"{lanes[k]} {paths[k, 0]}/{paths[k, 1]}/{paths[k, 2]}"))
            : kernel == "x_det2" ? "; Dekker paths (decided in floats / outside the band / exact fallback in the band): " +
            string.Join(", ", Enumerable.Range(1, 2).Select(k => $"{lanes[k]} {paths[k - 1, 0]}/{paths[k - 1, 1]}/{paths[k - 1, 2]}")) : "";
        return $"{kernel} on {dev.Info.Name}: " + string.Join("; ", parts) + pathInfo + $"; {sw.Elapsed.TotalSeconds:F0}s; reference: " +
               (csRef is null ? Path.GetFileName(SlangCpuLib.Reference.Path) : "hand-written C#");
    }

    static uint Lane(U4 v, int k) => k switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };

    /// <summary>The contract of softDivNormal / softDivRcp: operands and quotient normal.</summary>
    public static bool InContract(uint a, uint b)
    {
        uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
        if (ea - 1u >= 254u || eb - 1u >= 254u) return false;
        int exp = (int)ea - (int)eb + ((a & 0x7FFFFFu) < (b & 0x7FFFFFu) ? 126 : 127);
        return (uint)(exp - 1) < 254u;
    }

    /// <summary>The safe band of the residual-based float divisions: exponents of a, b, a/b in [-100, 100].</summary>
    public static bool InSafeBand(uint a, uint b)
    {
        uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
        if (ea - 27u > 200u || eb - 27u > 200u) return false;
        int exp = (int)ea - (int)eb + ((a & 0x7FFFFFu) < (b & 0x7FFFFFu) ? 126 : 127);
        return (uint)(exp - 27) <= 200u;
    }

    public static U4 DivNRef(uint bits)
    {
        uint a0 = bits, b0 = Hash.Pcg(bits), a1 = Hash.Pcg(bits ^ 0x9E3779B9u), b1 = bits;
        uint n0 = InContract(a0, b0) ? SoftMath.SoftDivBits(a0, b0) : 0u;
        uint n1 = InContract(a1, b1) ? SoftMath.SoftDivBits(a1, b1) : 0u;
        return new(n0, n1, n0, n1);
    }

    public static U4 DDetRef(uint bits)
    {
        uint h = Hash.Pcg(bits);
        return new(SoftMath.SoftDivBits(bits, h), SoftMath.SoftDivBits(Hash.Pcg(bits ^ 0x9E3779B9u), bits), InContract(bits, h) ? SoftMath.SoftDivBits(bits, h) : 0u, 0);
    }

    public static U4 DetRef(uint x) => new(DetMath.RcpBits(x), DetMath.SqrtBits(x), DetMath.RsqrtBits(x), DetMath.DivBits(x, Hash.Pcg(x)));

    public static U4 Det2Ref(uint x)
    {
        uint h = Hash.Pcg(x ^ 0x9E3779B9u);
        return new(DetMath.DivBits(h, x), SoftMath.SoftDivBits(x, Hash.Pcg(x)), SoftMath.SoftDivBits(h, x), 0);
    }

    /// <summary>
    /// Maximum error of the det tier over all 2^32 inputs, against the
    /// correctly rounded value (computed in double, then rounded): in ulps,
    /// counted where the input and the exact result are normal floats.
    /// </summary>
    public static string DetUlp(Action<string> log)
    {
        var names = new[] { "detRcp(x)", "detSqrt(x)", "detRsqrt(x)", "detDiv(x, h)", "detDiv(h, x)" };
        var hist = new long[names.Length, 4];
        var max = new long[names.Length];
        var worst = new uint[names.Length];
        object gate = new();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.For(0, 1 << 16, blk =>
        {
            var h = new long[names.Length, 4];
            var m = new long[names.Length];
            var wv = new uint[names.Length];
            for (uint j = 0; j < 65536; j++)
            {
                uint x = ((uint)blk << 16) | j;
                float fx = BitConverter.UInt32BitsToSingle(x);
                if (!float.IsNormal(fx)) continue;
                uint hh = Hash.Pcg(x), h2 = Hash.Pcg(x ^ 0x9E3779B9u);
                float fh = BitConverter.UInt32BitsToSingle(hh), f2 = BitConverter.UInt32BitsToSingle(h2);
                for (int k = 0; k < names.Length; k++)
                {
                    double exact; uint got;
                    switch (k)
                    {
                        case 0: exact = 1.0 / fx; got = DetMath.RcpBits(x); break;
                        case 1: if (fx < 0) continue; exact = Math.Sqrt(fx); got = DetMath.SqrtBits(x); break;
                        case 2: if (fx < 0) continue; exact = 1.0 / Math.Sqrt(fx); got = DetMath.RsqrtBits(x); break;
                        case 3: if (!float.IsNormal(fh)) continue; exact = (double)fx / fh; got = DetMath.DivBits(x, hh); break;
                        default: if (!float.IsNormal(f2)) continue; exact = (double)f2 / fx; got = DetMath.DivBits(h2, x); break;
                    }
                    float want = (float)exact;
                    if (!float.IsNormal(want)) continue;
                    long d = Math.Abs((long)BitConverter.SingleToUInt32Bits(want) - got);
                    h[k, Math.Min(d, 3)]++;
                    if (d > m[k]) { m[k] = d; wv[k] = x; }
                }
            }
            lock (gate)
                for (int k = 0; k < names.Length; k++)
                {
                    for (int b = 0; b < 4; b++) hist[k, b] += h[k, b];
                    if (m[k] > max[k]) { max[k] = m[k]; worst[k] = wv[k]; }
                }
        });
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("| function | inputs counted | 0 ulp | 1 ulp | 2 ulp | > 2 ulp | max ulp (at input) |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        for (int k = 0; k < names.Length; k++)
        {
            long n = hist[k, 0] + hist[k, 1] + hist[k, 2] + hist[k, 3];
            sb.AppendLine($"| {names[k]} | {n} | {hist[k, 0]} | {hist[k, 1]} | {hist[k, 2]} | {hist[k, 3]} | {max[k]} (0x{worst[k]:X8}) |");
        }
        log($"  det ulp: {sw.Elapsed.TotalSeconds:F0}s");
        return sb.ToString();
    }

    public static U4 FastRef(uint bits) =>
        new(SoftMath.SoftDivBits(bits, Hash.Pcg(bits)), SoftMath.SoftDivBits(Hash.Pcg(bits ^ 0x9E3779B9u), bits), SoftMath.SoftSqrtBits(bits), 0);
}
