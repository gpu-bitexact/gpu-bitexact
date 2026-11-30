using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BitExact;
using BitExact.Cpu;

namespace BitExactCheck;

/// <summary>Checks that need no GPU: does the JIT contract a*b+c, and are the
/// software div/sqrt really correctly rounded on this CPU.</summary>
public static class CpuChecks
{
    // Kept as separate, non-inlined methods so their machine code can be
    // inspected with DOTNET_JitDisasm="MulAdd MulSub MulAddMul".
    [MethodImpl(MethodImplOptions.NoInlining)] public static float MulAdd(float a, float b, float c) => a * b + c;
    [MethodImpl(MethodImplOptions.NoInlining)] public static float MulSub(float a, float b, float c) => c - a * b;
    [MethodImpl(MethodImplOptions.NoInlining)] public static float MulAddMul(float a, float b, float c, float d) => a * b + c * d;

    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);

    public static string FmaCheck()
    {
        var sb = new StringBuilder();
        // Inputs from an array so the JIT cannot constant-fold them.
        float[] v = [F(0x3F800800u), F(0x3F800800u), F(0xBF801000u), F(0x3F801000u)];
        string Probe(string when)
        {
            float r1 = MulAdd(v[0], v[1], v[2]);
            float r2 = MulSub(v[0], v[1], v[3]);
            float r3 = MulAddMul(v[0], v[1], v[2], 1.0f);
            float fused = MathF.FusedMultiplyAdd(v[0], v[1], v[2]);
            bool contracted = U(r1) != 0 || U(r2) != 0 || U(r3) != 0;
            return $"{when}: a*b+c = 0x{U(r1):X8}, c-a*b = 0x{U(r2):X8}, a*b+c*d = 0x{U(r3):X8} " +
                   $"(unfused expectation 0x00000000; explicit FusedMultiplyAdd = 0x{U(fused):X8}) -> " +
                   (contracted ? "CONTRACTED" : "not contracted");
        }
        sb.AppendLine(Probe("first call (tier 0 or full opts)"));
        float acc = 0;
        for (int i = 0; i < 2_000_000; i++) acc += MulAdd(v[0], v[1], v[i & 3]) + MulSub(v[0], v[1], v[3]) + MulAddMul(v[0], v[1], v[2], 1.0f);
        Thread.Sleep(500); // let tiered compilation install the optimized code
        for (int i = 0; i < 1000; i++) acc += MulAdd(v[0], v[1], v[i & 3]);
        sb.AppendLine(Probe("after 2M calls (tier 1)"));
        sb.AppendLine($"(checksum {acc})");
        sb.AppendLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, " +
                      $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, " +
                      $"FMA3 supported by CPU: {System.Runtime.Intrinsics.X86.Fma.IsSupported}");
        return sb.ToString();
    }

    public static string SoftDivCheck()
    {
        long bad = 0, total = 0;
        string first = "";
        object gate = new();
        void Run(uint seed, bool typical)
        {
            Parallel.For(0, 256, blk =>
            {
                var r = new Rng(seed + (uint)blk * 7919u);
                long b = 0; string f = "";
                for (int i = 0; i < 65536; i++)
                {
                    uint x, y;
                    if (typical) { x = U(r.Normal(-30, 30)); y = U(r.Normal(-30, 30)); }
                    else { x = r.Next(); y = r.Next(); }
                    uint s = SoftMath.SoftDivBits(x, y), h = U(F(x) / F(y));
                    if (s != h && !(Ulp.IsNaN(s) && Ulp.IsNaN(h))) { b++; if (f == "") f = $"{x:X8}/{y:X8}: soft {s:X8} hw {h:X8}"; }
                }
                lock (gate) { bad += b; total += 65536; if (first == "") first = f; }
            });
        }
        Run(1, false);
        Run(2, true);
        // Every pair of special/boundary values, plus subnormal-producing quotients.
        uint[] edge = [0, 0x80000000, 1, 0x80000001, 0x007FFFFF, 0x00800000, 0x00800001, 0x3F800000, 0xBF800000,
                       0x3F800001, 0x3F7FFFFF, 0x7F7FFFFF, 0xFF7FFFFF, 0x7F800000, 0xFF800000, 0x7FC00000, 0x40000000,
                       0x3F000000, 0x00400000, 0x34000000, 0x4B000000, 0x3FFFFFFF, 0x7E800000, 0x01000000];
        foreach (uint x in edge)
            foreach (uint y in edge)
            {
                total++;
                uint s = SoftMath.SoftDivBits(x, y), h = U(F(x) / F(y));
                if (s != h && !(Ulp.IsNaN(s) && Ulp.IsNaN(h))) { bad++; if (first == "") first = $"{x:X8}/{y:X8}: soft {s:X8} hw {h:X8}"; }
            }
        return $"softDiv vs CPU divss: {total - bad}/{total} identical (NaN payloads ignored)" + (first != "" ? $"; first mismatch {first}" : "");
    }

    public static string SoftSqrtExhaustive()
    {
        long bad = 0;
        object gate = new();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.For(0, 65536, hi =>
        {
            long b = 0;
            uint baseBits = (uint)hi << 16;
            for (uint lo = 0; lo < 65536; lo++)
            {
                uint x = baseBits | lo;
                uint s = SoftMath.SoftSqrtBits(x), h = U(MathF.Sqrt(F(x)));
                if (s != h && !(Ulp.IsNaN(s) && Ulp.IsNaN(h))) b++;
            }
            if (b != 0) lock (gate) bad += b;
        });
        return $"softSqrt vs CPU sqrtss, all 2^32 inputs: {4294967296L - bad}/4294967296 identical (NaN payloads ignored), {sw.Elapsed.TotalSeconds:F1}s";
    }

    /// <summary>Accuracy of softExp/softLog/softAtan2/softPow (run through the
    /// Slang CPU build) and of the fast division/sqrt vs IEEE.</summary>
    public static string AccuracySlang()
    {
        var lib = SlangCpuLib.Reference;
        var sb = new StringBuilder();
        sb.AppendLine("| function | inputs | max ulp | mean ulp | worst input |");
        sb.AppendLine("|---|---|---|---|---|");
        const int n = 1 << 20;
        void Measure(string name, string range, Func<Rng, U4> gen, int lane, Func<U4, double> refFn, string kernel = "t_transc")
        {
            var r = new Rng(0xACC2);
            var inp = new U4[n];
            for (int i = 0; i < n; i++) inp[i] = gen(r);
            var o = new U4[n];
            lib.RunParallel(kernel, inp, o, 0, 0);
            long max = 0, sum = 0; U4 worst = default;
            for (int i = 0; i < n; i++)
            {
                uint got = lane switch { 0 => o[i].X, 1 => o[i].Y, 2 => o[i].Z, _ => o[i].W };
                float want = (float)refFn(inp[i]);
                long d = Ulp.Distance(got, U(want));
                if (d == long.MaxValue) d = 1L << 40;
                sum += d;
                if (d > max) { max = d; worst = inp[i]; }
            }
            sb.AppendLine($"| {name} | {range} | {max} | {(double)sum / n:F3} | ({F(worst.X):G9}, {F(worst.Y):G9}, {F(worst.Z):G9}, {F(worst.W):G9}) |");
        }
        static U4 X(float a, float b, float c, float d) => new(U(a), U(b), U(c), U(d));
        Measure("softExp", "x in [-87, 88]", r => X(r.Range(-87f, 88f), 1, 1, 1), 0, v => Math.Exp(F(v.X)));
        Measure("softLog", "x = random normal, exponent [-126, 127]", r => X(0, r.Normal(-126, 127, false), 1, 1), 1, v => Math.Log(F(v.Y)));
        Measure("softAtan2", "y, x random normals, exponent [-20, 20]", r => X(0, 1, r.Normal(-20, 20), r.Normal(-20, 20)), 2, v => Math.Atan2(F(v.Z), F(v.W)));
        Measure("softPow", "x in [0.5, 2], y in [-8, 8]", r => X(0, r.Range(0.5f, 2f), r.Range(-8f, 8f), 1), 3, v => Math.Pow(F(v.Y), F(v.Z)));
        Measure("softPow", "x in [1e-3, 1e3], y in [-4, 4]", r => X(0, MathF.Exp(r.Range(-6.9f, 6.9f)), r.Range(-4f, 4f), 1), 3, v => Math.Pow(F(v.Y), F(v.Z)));
        // Round 4: table reduction (softLog, softLog2, softPow) vs the round-2 rational versions.
        Func<Rng, U4> any = r => X(0, r.Normal(-126, 127, false), 1, 1);
        Func<Rng, U4> near1 = r => X(0, r.Range(0.9f, 1.1f), 1, 1);
        Measure("softLogRational", "x = random normal, exponent [-126, 127]", any, 1, v => Math.Log(F(v.Y)), "t_logcmp");
        Measure("softLog", "x in [0.9, 1.1]", near1, 1, v => Math.Log(F(v.Y)));
        Measure("softLogRational", "x in [0.9, 1.1]", near1, 1, v => Math.Log(F(v.Y)), "t_logcmp");
        Measure("softLog2", "x = random normal, exponent [-126, 127]", any, 0, v => Math.Log2(F(v.Y)), "t_logcmp");
        Measure("softLog2Rational", "x = random normal, exponent [-126, 127]", any, 2, v => Math.Log2(F(v.Y)), "t_logcmp");
        Measure("softLog2", "x in [0.9, 1.1]", near1, 0, v => Math.Log2(F(v.Y)), "t_logcmp");
        Measure("softLog2Rational", "x in [0.9, 1.1]", near1, 2, v => Math.Log2(F(v.Y)), "t_logcmp");
        Measure("softPowRational", "x in [0.5, 2], y in [-8, 8]", r => X(0, r.Range(0.5f, 2f), r.Range(-8f, 8f), 1), 3, v => Math.Pow(F(v.Y), F(v.Z)), "t_logcmp");
        Measure("softPowRational", "x in [1e-3, 1e3], y in [-4, 4]", r => X(0, MathF.Exp(r.Range(-6.9f, 6.9f)), r.Range(-4f, 4f), 1), 3, v => Math.Pow(F(v.Y), F(v.Z)), "t_logcmp");
        Func<Rng, U4> wide = r => X(0, MathF.Exp(r.Range(-80f, 80f)), r.Range(-1f, 1f), 1);
        Measure("softPow", "x in [e^-80, e^80], y in [-1, 1]", wide, 3, v => Math.Pow(F(v.Y), F(v.Z)));
        Measure("softPowRational", "x in [e^-80, e^80], y in [-1, 1]", wide, 3, v => Math.Pow(F(v.Y), F(v.Z)), "t_logcmp");
        return sb.ToString();
    }

    /// <summary>Max ulp of softLog and softLog2 (table) and of their round-2
    /// rational versions over every positive normal float, against
    /// Math.Log / Math.Log2 in double rounded to float.</summary>
    public static string LogUlpExhaustive(Action<string>? progress = null)
    {
        var lib = SlangCpuLib.Reference;
        const uint lo = 0x00800000u, hi = 0x7F800000u;
        const int chunk = 1 << 20;
        int chunks = (int)((hi - lo) / chunk);
        var names = new[] { "softLog", "softLogRational", "softLog2", "softLog2Rational" };
        var max = new long[4]; var worst = new uint[4]; var sums = new double[4];
        var hist = new long[4, 3];
        var gate = new object();
        var sw = Stopwatch.StartNew();
        int done = 0;
        Parallel.For(0, chunks, c =>
        {
            var inp = new U4[chunk];
            uint b0 = lo + (uint)c * chunk;
            for (int i = 0; i < chunk; i++) inp[i] = new(0, b0 + (uint)i, 0x3F800000u, 0);
            var t = new U4[chunk]; var q = new U4[chunk];
            lib.Run("t_transc", inp, t, 0, 0);
            lib.Run("t_logcmp", inp, q, 0, 0);
            var lmax = new long[4]; var lw = new uint[4]; var ls = new double[4]; var lh = new long[4, 3];
            for (int i = 0; i < chunk; i++)
            {
                float x = F(inp[i].Y);
                uint wl = U((float)Math.Log(x)), w2 = U((float)Math.Log2(x));
                uint[] got = [t[i].Y, q[i].Y, q[i].X, q[i].Z];
                for (int k = 0; k < 4; k++)
                {
                    long d = Ulp.Distance(got[k], k < 2 ? wl : w2);
                    if (d == long.MaxValue) d = 1L << 40;
                    ls[k] += d;
                    lh[k, Math.Min(d, 2)]++;
                    if (d > lmax[k]) { lmax[k] = d; lw[k] = inp[i].Y; }
                }
            }
            lock (gate)
            {
                for (int k = 0; k < 4; k++)
                {
                    sums[k] += ls[k];
                    for (int j = 0; j < 3; j++) hist[k, j] += lh[k, j];
                    if (lmax[k] > max[k]) { max[k] = lmax[k]; worst[k] = lw[k]; }
                }
                if (++done % 256 == 0) progress?.Invoke($"  log ulp: {done}/{chunks} chunks, {sw.Elapsed.TotalSeconds:F0}s");
            }
        });
        long n = (long)chunks * chunk;
        var sb = new StringBuilder();
        sb.AppendLine($"All {n} positive normal floats, {sw.Elapsed.TotalSeconds:F0}s (Slang CPU build, reference: double log rounded to float).");
        sb.AppendLine();
        sb.AppendLine("| function | max ulp | mean ulp | exact | 1 ulp | >1 ulp | worst x |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        for (int k = 0; k < 4; k++)
            sb.AppendLine($"| {names[k]} | {max[k]} | {sums[k] / n:F4} | {hist[k, 0]} | {hist[k, 1]} | {hist[k, 2]} | {F(worst[k]):G9} (0x{worst[k]:X8}) |");
        return sb.ToString();
    }

    /// <summary>Fixed-point noise vs the plain float noise at the same points: with
    /// a small cell, cell + frac/65536 is exact in a float, so both compute the
    /// same expression; differences can only come from the software flush.</summary>
    public static string FixedVsFloat()
    {
        var r = new Rng(0xF1F);
        int n = 1 << 20, same = 0;
        for (int i = 0; i < n; i++)
        {
            int cx = r.Int(-100, 100), cy = r.Int(-100, 100), cz = r.Int(-100, 100);
            uint fx = r.Next() & 0xFFFF, fy = r.Next() & 0xFFFF, fz = r.Next() & 0xFFFF;
            float x = cx + fx / 65536f, y = cy + fy / 65536f, z = cz + fz / 65536f;
            uint seed = r.Next();
            if (U(FixedNoise.GradNoise3Q(cx, cy, cz, fx, fy, fz, seed)) == U(Noise.GradNoise3(x, y, z, seed))) same++;
        }
        return $"Fixed-point gradNoise3Q vs plain gradNoise3 at |cell| < 100 (same expression, independent implementations): {same}/{n} bit-identical.\n";
    }

    /// <summary>Accuracy (not determinism) of the software sin/exp2 and of .NET's
    /// MathF, against a double-precision reference rounded to float.</summary>
    public static string Accuracy()
    {
        var sb = new StringBuilder();
        void Measure(string name, float lo, float hi, Func<float, float> f, Func<double, double> refFn)
        {
            var r = new Rng(0xACC);
            long max = 0, sum = 0; int n = 1 << 20; float worst = 0;
            for (int i = 0; i < n; i++)
            {
                float x = r.Range(lo, hi);
                float want = (float)refFn(x);
                long d = Ulp.Distance(U(f(x)), U(want));
                sum += d;
                if (d > max) { max = d; worst = x; }
            }
            sb.AppendLine($"| {name} | [{lo:G6}, {hi:G6}] | {max} | {(double)sum / n:F3} | {worst:G9} |");
        }
        sb.AppendLine("| function | range | max ulp | mean ulp | worst x |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var (lo, hi) in new[] { (-3.1415927f, 3.1415927f), (-100f, 100f), (-8192f, 8192f), (-1e6f, 1e6f) })
        {
            Measure("softSin", lo, hi, SoftMath.SoftSin, Math.Sin);
            Measure("MathF.Sin", lo, hi, MathF.Sin, Math.Sin);
        }
        foreach (var (lo, hi) in new[] { (-1f, 1f), (-126f, 127.99f) })
        {
            Measure("softExp2", lo, hi, SoftMath.SoftExp2, x => Math.Pow(2.0, x));
            Measure("float.Exp2", lo, hi, float.Exp2, x => Math.Pow(2.0, x));
        }
        return sb.ToString();
    }
}
