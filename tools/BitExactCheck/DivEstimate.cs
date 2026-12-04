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

    /// <summary>
    /// <c>divest --clamp</c> (round 15): over exactly the operand pairs of the exhaustive kernels
    /// (lane 0: x / pcg(x), lane 1: pcg(x ^ 0x9E3779B9) / x, all 2^32 x), the pairs the fast path
    /// handles whose raw candidate is 2^24 or more (estimate 2.0 or above), so that the clamp to
    /// 24 bits applies; and whether the correction steps alone then give the correctly rounded
    /// significand. Per configuration: softDivFast (EST 3, 1 step, slow path behind), softDivNormal
    /// EST 2 + 1 step and EST 3 + 2 steps (no slow path).
    /// </summary>
    public static string Clamp(Action<string> log)
    {
        var cfg = new (string Name, Func<float, float, float> Fn, int Steps)[] { ("softDivFast: EST 3, 1 step", Est3, 1), ("softDivNormal: EST 2, 1 step", Est2, 1), ("softDivNormal: EST 3, 2 steps", Est3, 2) };
        long[,] hit = new long[3, 3];     // [config, 0 = clamped, 1 = clamped and corrected by the steps, 2 = any pair further off than the steps]
        long pairs = 0;
        var sw = Stopwatch.StartNew();
        Parallel.For(0, 1 << 16, blk =>
        {
            long[,] l = new long[3, 3]; long n = 0;
            for (uint x = (uint)blk << 16, end = x + (1u << 16); x != end; x++)
            {
                for (int lane = 0; lane < 2; lane++)
                {
                    uint a = lane == 0 ? x : Hash.Pcg(x ^ 0x9E3779B9u), b = lane == 0 ? Hash.Pcg(x) : x;
                    uint ea = (a >> 23) & 0xFF, eb = (b >> 23) & 0xFF, fa = a & 0x7FFFFF, fb = b & 0x7FFFFF;
                    bool lo = fa < fb;
                    int exp = (int)ea - (int)eb + (lo ? 126 : 127);
                    if (ea - 1 >= 254 || eb - 1 >= 254 || (uint)(exp - 1) >= 254) continue;   // special or outside the contract
                    n++;
                    uint num = (fa | 0x800000u) << (lo ? 1 : 0), mb = fb | 0x800000u;
                    float n0 = F((lo ? 0x40000000u : 0x3F800000u) | fa), d0 = F(0x3F800000u | fb);
                    ulong p = (ulong)num << 23;
                    long qc = (long)(p / mb) + (2 * (p % mb) > mb ? 1 : 0);
                    for (int c = 0; c < 3; c++)
                    {
                        long raw = (long)U(cfg[c].Fn(n0, d0)) - 0x3F000000L;
                        long q = Math.Min(raw, 0x00FFFFFFL);
                        bool ok = Math.Abs(q - qc) <= cfg[c].Steps;
                        if (raw >= 0x01000000L) { l[c, 0]++; if (ok) l[c, 1]++; }
                        if (!ok) l[c, 2]++;
                    }
                }
            }
            lock (hit) { pairs += n; for (int c = 0; c < 3; c++) for (int k = 0; k < 3; k++) hit[c, k] += l[c, k]; }
        });
        var sb = new StringBuilder();
        sb.AppendLine($"Operand pairs of the exhaustive kernels (2 × 2^32) that the fast path handles (normal operands and quotient): {pairs}. {sw.Elapsed.TotalSeconds:F0} s.");
        sb.AppendLine();
        sb.AppendLine("| configuration | raw candidate ≥ 2^24 (estimate ≥ 2.0), clamped | of those, corrected by the steps alone | pairs further off than the steps |");
        sb.AppendLine("|---|---|---|---|");
        for (int c = 0; c < 3; c++) sb.AppendLine($"| {cfg[c].Name} | {hit[c, 0]} | {hit[c, 1]} | {hit[c, 2]} |");

        // The boundary itself: the correctly rounded significand is at most 2^24 - 1, so an estimate of
        // 2.0 or more can only come from the quotients at the top of the binade. Every divisor
        // significand with the 16 dividend significands that give the largest quotients
        // (lo case: ma = mb-1 .. mb-16; and for mb < 2^23 + 16 the case ma >= mb up to 2^24 - 1).
        long[,] bh = new long[3, 3]; long bpairs = 0;
        Parallel.For(0, 1 << 15, blk =>
        {
            long[,] l = new long[3, 3]; long n = 0;
            for (uint fb = (uint)blk << 8; fb < ((uint)blk + 1) << 8; fb++)
            {
                uint mb = fb | 0x800000u;
                var mas = new List<uint>();
                for (uint k = 1; k <= 16; k++) if (mb - k >= 0x800000u) mas.Add(mb - k);           // ma < mb: quotient 2ma/mb just below 2
                if (mb < 0x800010u) for (uint ma = 0xFFFFF0u; ma <= 0xFFFFFFu; ma++) mas.Add(ma); // ma >= mb: ma/mb just below 2
                foreach (uint ma in mas)
                {
                    uint fa = ma & 0x7FFFFF;
                    bool lo = fa < fb;
                    uint num = ma << (lo ? 1 : 0);
                    float n0 = F((lo ? 0x40000000u : 0x3F800000u) | fa), d0 = F(0x3F800000u | fb);
                    ulong p = (ulong)num << 23;
                    long qc = (long)(p / mb) + (2 * (p % mb) > mb ? 1 : 0);
                    n++;
                    for (int c = 0; c < 3; c++)
                    {
                        long raw = (long)U(cfg[c].Fn(n0, d0)) - 0x3F000000L;
                        long q = Math.Min(raw, 0x00FFFFFFL);
                        bool ok = Math.Abs(q - qc) <= cfg[c].Steps;
                        if (raw >= 0x01000000L) { l[c, 0]++; if (ok) l[c, 1]++; }
                        if (!ok) l[c, 2]++;
                    }
                }
            }
            lock (bh) { bpairs += n; for (int c = 0; c < 3; c++) for (int k = 0; k < 3; k++) bh[c, k] += l[c, k]; }
        });
        sb.AppendLine();
        sb.AppendLine($"Boundary scan: every divisor significand with the dividend significands of the 16 largest quotients ({bpairs} pairs):");
        sb.AppendLine();
        sb.AppendLine("| configuration | raw candidate ≥ 2^24 (estimate ≥ 2.0), clamped | of those, corrected by the steps alone | pairs further off than the steps |");
        sb.AppendLine("|---|---|---|---|");
        for (int c = 0; c < 3; c++) sb.AppendLine($"| {cfg[c].Name} | {bh[c, 0]} | {bh[c, 1]} | {bh[c, 2]} |");
        return sb.ToString();
    }

    public static string Run(int dividendsLog2, Action<string> log)
    {
        var ests = new (string Name, Func<float, float, float> Fn)[] { ("EST 2 (softDivDet: seed + 2 Newton + residual)", Est2), ("EST 3 (seed + 1 Newton + residual)", Est3) };
        var sb = new StringBuilder();
        sb.AppendLine($"Every divisor significand (2^23) × 2^{dividendsLog2} hashed dividend significands; offset of the candidate (clamped to 24 bits, as in the code) from the correctly rounded significand. One correction step absorbs 1 ulp, two steps 2 ulp:");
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
                        // the candidate as the code forms it: bits of q0 minus 0x3F000000, clamped to 24 bits (round 15)
                        long q = Math.Min((long)U(fn(n0, d0)) - 0x3F000000L, 0x00FFFFFFL);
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
