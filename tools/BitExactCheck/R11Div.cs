using System.Diagnostics;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Round 11 probe (d): softDivDetE (rcpEstEstrin5 + one correction of up to
/// 3 ulps) against softDivDet (detRcpSignificand + residual step + one 1-ulp
/// step). C# mirrors of both paths (same float operations, no contraction),
/// the draft's exhaustive sets, all 2^32 inputs of the x_ddet mapping, and GPU
/// timing.
/// </summary>
public static class R11Div
{
    const uint MANT = 0x007FFFFFu, HIDDEN = 0x00800000u, SIGN = 0x80000000u;
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);

    public static float RcpCore(float m)
    {
        float y = F(0x4007C1F0u) + m * (F(0xBFBA2E8Cu) + m * F(0x3EA57EB5u));
        y = y * (2.0f - m * y);
        y = y * (2.0f - m * y);
        return y;
    }

    public static float RcpEstrin5(float m)
    {
        float t = m - 1.5f;
        float t2 = t * t;
        float t4 = t2 * t2;
        float p01 = F(0x3F2AACE4u) + t * F(0xBEE3912Eu);
        float p23 = F(0x3E96757Au) + t * F(0xBE489CE6u);
        float p45 = F(0x3E2079A3u) + t * F(0xBDD5F5E6u);
        float y0 = (p01 + t2 * p23) + t4 * p45;
        return y0 * (2.0f - m * y0);
    }

    /// <summary>softDivDetPath (softDivFastImpl&lt;2&gt;); path 0 fast, 1 special, 2 fallback.</summary>
    public static uint DetPath(uint a, uint b, out uint path)
    {
        path = 1;
        uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
        if (ea - 1u >= 254u || eb - 1u >= 254u) return SoftMath.SoftDivBits(a, b);
        uint fa = a & MANT, fb = b & MANT;
        bool lo = fa < fb;
        int exp = (int)ea - (int)eb + (lo ? 126 : 127);
        if ((uint)(exp - 1) >= 254u) return SoftMath.SoftDivBits(a, b);
        uint num = (fa | HIDDEN) << (lo ? 1 : 0);
        uint mb = fb | HIDDEN;
        float n0 = F((lo ? 0x40000000u : 0x3F800000u) | fa), d0 = F(0x3F800000u | fb);
        float y = RcpCore(d0);
        float qf = n0 * y;
        float q0 = qf + y * (n0 - d0 * qf);
        uint q = U(q0) - 0x3F000000u;
        int m = (int)mb;
        int r = unchecked((int)((num << 23) - q * mb));
        int d = (2 * r > m ? 1 : 0) - (2 * r < -m ? 1 : 0);
        q += (uint)d;
        r -= d * m;
        path = 2;
        if (2 * r > m || 2 * r < -m) return SoftMath.SoftDivBits(a, b);
        path = 0;
        return ((a ^ b) & SIGN) | (((uint)(exp - 1) << 23) + q);
    }

    /// <summary>softDivDetEPath of bx_softmath.</summary>
    public static uint DetEPath(uint a, uint b, out uint path) => DetEPath(a, b, out path, out _);

    /// <summary>As DetEPath; <paramref name="step"/> = the ulps the correction moved (0..3).</summary>
    public static uint DetEPath(uint a, uint b, out uint path, out uint step)
    {
        path = 1; step = 0;
        uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
        if (ea - 1u >= 254u || eb - 1u >= 254u) return SoftMath.SoftDivBits(a, b);
        uint fa = a & MANT, fb = b & MANT;
        bool lo = fa < fb;
        int exp = (int)ea - (int)eb + (lo ? 126 : 127);
        if ((uint)(exp - 1) >= 254u) return SoftMath.SoftDivBits(a, b);
        uint num = (fa | HIDDEN) << (lo ? 1 : 0);
        uint mb = fb | HIDDEN;
        float n0 = F((lo ? 0x40000000u : 0x3F800000u) | fa);
        float q0 = n0 * RcpEstrin5(F(0x3F800000u | fb));
        uint q = Math.Min(U(q0) - 0x3F000000u, 0x00FFFFFFu);
        int r = unchecked((int)((num << 23) - (q & 0x00FFFFFFu) * (mb & 0x00FFFFFFu)));
        bool neg = r < 0;
        uint ar2 = (neg ? 0u - (uint)r : (uint)r) << 1;
        uint ad = (ar2 > mb ? 1u : 0u) + (ar2 > mb + (mb << 1) ? 1u : 0u) + (ar2 > mb + (mb << 2) ? 1u : 0u);
        uint dm = ((ad & 1u) != 0u ? mb : 0u) + ((ad & 2u) != 0u ? (mb << 1) : 0u);
        step = ad;
        q = neg ? q - ad : q + ad;
        r = neg ? r + (int)dm : r - (int)dm;
        path = 2;
        if (((r < 0 ? 0u - (uint)r : (uint)r) << 1) > mb) return SoftMath.SoftDivBits(a, b);
        path = 0;
        return ((a ^ b) & SIGN) | (((uint)(exp - 1) << 23) + q);
    }

    /// <summary>Reference for x_ddete: the correctly rounded quotients.</summary>
    public static U4 DDetERef(uint bits)
    {
        uint h = Hash.Pcg(bits), a1 = Hash.Pcg(bits ^ 0x9E3779B9u);
        return new(SoftMath.SoftDivBits(bits, h), SoftMath.SoftDivBits(a1, bits),
                   ExhaustiveRun.InContract(bits, h) ? SoftMath.SoftDivBits(bits, h) : 0u, 0);
    }

    static long Ulps(uint got, uint want) => Math.Abs((long)(got & 0x7FFFFFFFu) - (long)(want & 0x7FFFFFFFu));

    public static string Cpu(Action<string> log)
    {
        var sb = new System.Text.StringBuilder();
        var sw = Stopwatch.StartNew();
        // (1) every divisor significand: the reciprocal estimates against the correctly rounded 1/m
        long[] hist = new long[8], histOld = new long[8];
        object gate = new();
        Parallel.For(0, 1 << 7, blk =>
        {
            var h = new long[8]; var ho = new long[8];
            for (uint j = 0; j < 1u << 16; j++)
            {
                uint mbits = 0x3F800000u | ((uint)blk << 16) | j;
                float m = F(mbits);
                uint want = U((float)(1.0 / m));   // 1/m in double is exact enough: rounding to float is correct
                h[Math.Min(Ulps(U(RcpEstrin5(m)), want), 7)]++;
                ho[Math.Min(Ulps(U(RcpCore(m)), want), 7)]++;
            }
            lock (gate) for (int k = 0; k < 8; k++) { hist[k] += h[k]; histOld[k] += ho[k]; }
        });
        string H(long[] x) => string.Join(", ", Enumerable.Range(0, 8).Where(k => x[k] > 0).Select(k => $"{(k == 7 ? ">=7" : k.ToString())} ulp: {x[k]}"));
        sb.AppendLine($"- All 2^23 significands m in [1, 2), error against the correctly rounded 1/m: rcpEstEstrin5 {H(hist)}; detRcpSignificand (now) {H(histOld)}.");

        // (2) the draft's extreme pairs, (3) 5M random pairs, (4) all 2^32 inputs of x_ddet
        (long Fall, long Bad, long N) Count(Func<uint, uint, uint> want, IEnumerable<(uint A, uint B)> pairs, bool newPath)
        {
            long fall = 0, bad = 0, n = 0;
            foreach (var (a, b) in pairs)
            {
                uint p;
                uint got = newPath ? DetEPath(a, b, out p) : DetPath(a, b, out p);
                n++;
                if (p == 2) fall++;
                if (got != want(a, b)) bad++;
            }
            return (fall, bad, n);
        }
        IEnumerable<(uint, uint)> Extreme(uint fbBlock)
        {
            for (uint fb = fbBlock << 16; fb < (fbBlock + 1) << 16; fb++)
                foreach (long fa in new long[] { fb, fb + 1, fb - 1, 0, 0x7FFFFF })
                    if (fa >= 0 && fa <= 0x7FFFFF) yield return (0x3F800000u | (uint)fa, 0x3F800000u | fb);
        }
        foreach (bool nw in new[] { true, false })
        {
            long fall = 0, bad = 0, n = 0;
            Parallel.For(0, 1 << 7, blk =>
            {
                var (f, b, c) = Count(SoftMath.SoftDivBits, Extreme((uint)blk), nw);
                Interlocked.Add(ref fall, f); Interlocked.Add(ref bad, b); Interlocked.Add(ref n, c);
            });
            sb.AppendLine($"- Extreme pairs (fa = fb, fb + 1, fb - 1, 0, 0x7FFFFF for every fb; both in [1, 2)), {n} pairs: {(nw ? "softDivDetE" : "softDivDet (now)")} {fall} slow-path fallbacks, {bad} wrong results.");
        }
        IEnumerable<(uint, uint)> Random(int blk)
        {
            for (uint j = 0; j < 5_000_000 / 128; j++)
            {
                uint s = (uint)blk * 0x01000193u + j * 0x9E3779B9u;
                uint a = (Hash.Pcg(s) & 0x807FFFFFu) | ((64u + Hash.Pcg(s ^ 0x5bd1e995u) % 128u) << 23);
                uint b = (Hash.Pcg(s + 0x27d4eb2fu) & 0x807FFFFFu) | ((64u + Hash.Pcg(s ^ 0x68E31DA4u) % 128u) << 23);
                yield return (a, b);
            }
        }
        foreach (bool nw in new[] { true, false })
        {
            long fall = 0, bad = 0, n = 0;
            Parallel.For(0, 128, blk =>
            {
                var (f, b, c) = Count(SoftMath.SoftDivBits, Random(blk), nw);
                Interlocked.Add(ref fall, f); Interlocked.Add(ref bad, b); Interlocked.Add(ref n, c);
            });
            sb.AppendLine($"- Random normal pairs (exponents -63..64), {n}: {(nw ? "softDivDetE" : "softDivDet (now)")} {fall} fallbacks, {bad} wrong results.");
        }
        // the revised draft's worst divisor 0x7F9F66 with every dividend significand, both exponents of the quotient band
        {
            long fall = 0, bad = 0, n = 0; var steps = new long[4];
            Parallel.For(0, 1 << 7, blk =>
            {
                long f = 0, b = 0, c = 0; var st = new long[4];
                for (uint fa = (uint)blk << 16; fa < (uint)(blk + 1) << 16; fa++)
                    foreach (uint ea in new uint[] { 0x3F800000u, 0x40000000u })
                    {
                        uint a = ea | fa, bb = 0x3F800000u | 0x7F9F66u;
                        uint got = DetEPath(a, bb, out uint p, out uint s1);
                        c++; if (p == 2) f++; if (got != SoftMath.SoftDivBits(a, bb)) b++; st[s1]++;
                    }
                lock (gate) { fall += f; bad += b; n += c; for (int k = 0; k < 4; k++) steps[k] += st[k]; }
            });
            sb.AppendLine($"- Worst divisor of the revised draft, fb = 0x7F9F66, every dividend significand (two dividend exponents), {n} pairs: softDivDetE {fall} fallbacks, {bad} wrong; correction steps 0/1/2/3 ulp: {string.Join(" / ", steps)}.");
        }
        log($"  r11 div CPU: draft sets done, {sw.Elapsed.TotalSeconds:F0}s; now all 2^32 inputs");
        var stepAll = new long[4];
        var fallN = new long[2]; var fallO = new long[2]; var badN = new long[2]; var badO = new long[2];
        int done = 0;
        Parallel.For(0, 1 << 16, blk =>
        {
            long[] fN = new long[2], fO = new long[2], bN = new long[2], bO = new long[2], stN = new long[4];
            for (uint j = 0; j < 1u << 16; j++)
            {
                uint bits = ((uint)blk << 16) | j, h = Hash.Pcg(bits), a1 = Hash.Pcg(bits ^ 0x9E3779B9u);
                for (int lane = 0; lane < 2; lane++)
                {
                    uint a = lane == 0 ? bits : a1, b = lane == 0 ? h : bits;
                    uint want = SoftMath.SoftDivBits(a, b);
                    if (DetEPath(a, b, out uint p1, out uint s1) != want) bN[lane]++;
                    if (p1 == 0) stN[s1]++;
                    if (p1 == 2) fN[lane]++;
                    if (DetPath(a, b, out uint p0) != want) bO[lane]++;
                    if (p0 == 2) fO[lane]++;
                }
            }
            lock (gate) { for (int k = 0; k < 2; k++) { fallN[k] += fN[k]; fallO[k] += fO[k]; badN[k] += bN[k]; badO[k] += bO[k]; } for (int k = 0; k < 4; k++) stepAll[k] += stN[k]; }
            int d = Interlocked.Increment(ref done);
            if ((d & 0x0FFF) == 0) log($"  r11 div CPU: {d}/65536, {sw.Elapsed.TotalSeconds:F0}s");
        });
        sb.AppendLine($"- All 2^32 inputs of the x_ddet mapping (x / pcg(x) and pcg(x') / x): softDivDetE fallbacks {fallN[0]} / {fallN[1]}, wrong {badN[0]} / {badN[1]}; " +
                      $"softDivDet (now) fallbacks {fallO[0]} / {fallO[1]}, wrong {badO[0]} / {badO[1]}; softDivDetE correction steps 0/1/2/3 ulp on the fast path: {string.Join(" / ", stepAll)}. {sw.Elapsed.TotalSeconds:F0}s.");
        return sb.ToString();
    }

    /// <summary>GPU time of the division loops: now against the probes; median of the repeats.</summary>
    public static string Bench(GpuDevice dev, ulong module, int repeats)
    {
        const uint n = 1u << 20;
        using var outBuf = dev.CreateBuffer((ulong)n * 16, MemoryKind.DeviceOnly);
        var names = new[] { "b_div_det", "b_div_det_e", "b_div_normal", "b_div_normal_m" };
        var pipes = names.Select(k => dev.Pipeline(module, k)).ToArray();
        var t = names.Select(_ => new List<double>()).ToArray();
        var pc = new KernelParams(n, 64, 0xF10Au, 0);
        foreach (var p in pipes) dev.Dispatch(p, null, outBuf, pc, n / 64);
        for (int r = 0; r < repeats; r++)
            for (int k = 0; k < pipes.Length; k++)
                t[k].Add(dev.Dispatch(pipes[k], null, outBuf, pc, n / 64)[0]);
        double M(List<double> xs) { var s = xs.OrderBy(x => x).ToArray(); return s[s.Length / 2]; }
        return $"{dev.Info.Name}, 64 dependent divisions × 2^20 threads, median of {repeats}: softDivDet {M(t[0]):F0} µs, softDivDetE {M(t[1]):F0} µs ({(M(t[1]) / M(t[0]) - 1) * 100:+0;-0}%); " +
               $"softDivNormal {M(t[2]):F0} µs, softDivNormalM (masked) {M(t[3]):F0} µs ({(M(t[3]) / M(t[2]) - 1) * 100:+0;-0}%)";
    }
}
