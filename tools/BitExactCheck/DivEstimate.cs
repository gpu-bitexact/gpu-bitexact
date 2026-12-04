using System.Diagnostics;
using System.Text;
using BitExact.Cpu;

namespace BitExactCheck;

/// <summary>
/// <c>divest</c>: how far the quotient estimates of the fast divisions land from the correctly
/// rounded quotient, over significand pairs (every divisor significand, hashed dividends). The
/// exact integer correction after the estimate moves one ulp; an estimate further off takes the
/// slow path. Float arithmetic in C# is IEEE single without contraction, the same as the GPU
/// with NoContraction, so these counts are the GPU's for the estimates without hardware division.
/// </summary>
public static class DivEstimate
{
    static float F(uint u) => BitConverter.UInt32BitsToSingle(u);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);

    // bx_detmath rcpCore: degree-2 seed (relative error 2^-6.6), then Newton steps.
    static float Seed(float m) => F(0x4007C1F0u) + m * (F(0xBFBA2E8Cu) + m * F(0x3EA57EB5u));

    /// <summary>EST 2 (softDivDet): seed, two Newton steps, n * y, one residual step.</summary>
    public static float Est2(float n, float d)
    {
        float y = Seed(d);
        y = y * (2.0f - d * y);
        y = y * (2.0f - d * y);
        float q = n * y;
        return q + y * (n - d * q);
    }

    /// <summary>EST 3: seed, one Newton step, n * y, one residual step.</summary>
    public static float Est3(float n, float d)
    {
        float y = Seed(d);
        y = y * (2.0f - d * y);
        float q = n * y;
        return q + y * (n - d * q);
    }

    public static string Run(int dividendsLog2, Action<string> log)
    {
        var ests = new (string Name, Func<float, float, float> Fn)[] { ("EST 2 (softDivDet: seed + 2 Newton + residual)", Est2), ("EST 3 (seed + 1 Newton + residual)", Est3) };
        var sb = new StringBuilder();
        sb.AppendLine($"Every divisor significand (2^23) × 2^{dividendsLog2} hashed dividend significands; offset of the candidate from the correctly rounded significand:");
        sb.AppendLine();
        sb.AppendLine("| estimate | pairs | 0 ulp | 1 ulp | 2 ulp | > 2 ulp (or out of range) | CPU s |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (name, fn) in ests)
        {
            var sw = Stopwatch.StartNew();
            long[] h = new long[4];
            int nd = 1 << dividendsLog2;
            Parallel.For(0, 1 << 15, blk =>
            {
                long[] l = new long[4];
                for (uint fb = (uint)blk << 8; fb < ((uint)blk + 1) << 8; fb++)
                {
                    uint mb = fb | 0x00800000u;
                    float d0 = F(0x3F800000u | fb);
                    for (int j = 0; j < nd; j++)
                    {
                        uint fa = Hash.Pcg(fb * 0x9E3779B9u + (uint)j) & 0x007FFFFFu;
                        bool lo = fa < fb;
                        uint num = (fa | 0x00800000u) << (lo ? 1 : 0);
                        float n0 = F((lo ? 0x40000000u : 0x3F800000u) | fa);
                        long q = (long)U(fn(n0, d0)) - 0x3F000000L;
                        // correctly rounded significand of num * 2^23 / mb (never a tie)
                        ulong p = (ulong)num << 23;
                        ulong qt = p / mb, rem = p % mb;
                        long qc = (long)qt + (2 * rem > mb ? 1 : 0);
                        long off = Math.Abs(q - qc);
                        l[off > 2 ? 3 : off]++;
                    }
                }
                lock (h) for (int k = 0; k < 4; k++) h[k] += l[k];
            });
            long total = h.Sum();
            sb.AppendLine($"| {name} | {total} | {h[0]} | {h[1]} | {h[2]} | {h[3]} | {sw.Elapsed.TotalSeconds:F0} |");
            log($"divest: {name} done");
        }
        return sb.ToString();
    }
}
