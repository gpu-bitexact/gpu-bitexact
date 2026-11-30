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
