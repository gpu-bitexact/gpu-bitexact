using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Multiply-add ties in large kernels (shaders/madtie.slang). Each entry point
/// computes many terms (float(n) - a*b) + c whose multiply-subtract is often an
/// exact tie, with NoContraction everywhere, and hashes them per thread. The
/// CPU recomputes the hash under IEEE (round the product, round the
/// difference, ties to even) and under alternative rules a driver might use
/// for an unfused multiply-add, so a mismatch also says which rule the device
/// followed. Variants of the module: precise + RTE (as shipped up to library
/// 0.8.0), precise-dp (+ DenormPreserve 32 + RTE), and precise without any
/// float controls.
/// </summary>
public static class MadTie
{
    public enum Rule { Ieee, Fused, MadHalfAway, MadHalfUp, MadTrunc }

    static float Next(float f) => MathF.BitIncrement(f);
    static float Prev(float f) => MathF.BitDecrement(f);

    /// <summary>The exact value d rounded to float under a tie rule (d must be exact in double).</summary>
    static float Round(double d, Rule tieRule)
    {
        float f = (float)d;                     // to nearest, ties to even
        if ((double)f == d || tieRule == Rule.Ieee || tieRule == Rule.Fused) return f;
        float lo, hi;
        if ((double)f > d) { hi = f; lo = Prev(f); } else { lo = f; hi = Next(f); }
        double mid = ((double)lo + hi) / 2;
        return tieRule switch
        {
            Rule.MadTrunc => d >= 0 ? lo : hi,
            Rule.MadHalfAway => d == mid ? (d >= 0 ? hi : lo) : f,
            Rule.MadHalfUp => d == mid ? hi : f,
            _ => f,
        };
    }

    /// <summary>x - y*z (sign = +1) or y*z - x (sign = -1) under a rule.</summary>
    static float MulSub(float x, float y, float z, int sign, Rule rule)
    {
        if (rule == Rule.Fused) return (float)(sign * ((double)x - (double)y * z));
        float p = y * z;                         // the product, rounded to nearest even
        double exact = sign * ((double)x - p);   // exact in double for the operands used here
        return rule == Rule.Ieee ? (float)exact : Round(exact, rule);
    }

    static float Term(uint h, uint h2, uint mask, Rule rule)
    {
        uint type = h & 7u;
        if (((mask >> (int)type) & 1u) == 0u)
        {
            type = 0;
            for (uint t = 0; t < 8; t++) if (((mask >> (int)t) & 1u) != 0) { type = t; break; }
        }
        static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
        static uint U(float f) => BitConverter.SingleToUInt32Bits(f);
        if (type >= 4)
        {
            int n = (int)(0x800000u | (h2 & 0x7FFFFFu));
            float a = (int)(((h >> 3) & 0xFFFFu) | 1u);
            float c = (int)((h >> 19) & 7u);
            return type switch
            {
                4 or 5 => MulSub(n, a, 0.5f, 1, rule),
                6 => MulSub(n, a, 0.5f, -1, rule),
                _ => MulSub(n, a, 1.5f, 1, rule),
            } + c;
        }
        if (type == 1)
        {
            uint u = ((h >> 2) & 0xFFFu) | 1u, v = (h2 & 0xFFFu) | 1u;
            float a = F(0x3F800000u | (u << 11)), b = F(0x3F800000u | (v << 11));
            int n = (int)((h >> 14) & 0x3FFu);
            return MulSub(n, a, b, 1, rule) + F(0x3E800000u);
        }
        if (type == 2)
        {
            float a = F(0x3F000000u | (h2 & 0x7FFFFFu)), b = F(0x40000000u | ((h >> 2) & 0x7FFFFFu));
            int n = (int)((h >> 25) & 0xFu);
            return MulSub(n, a, b, 1, rule) + F(0x3D000000u | (h2 >> 9));
        }
        int n0 = (int)(0x800000u | (h2 & 0x7FFFFFu));
        uint q = (h >> 2) & 0xFFu, s = 1u + ((h >> 10) & 7u);
        float a0 = F(U((float)(int)(2u * q + 1u)) - (s << 23));
        float b0 = F(0x3F800000u + ((s - 1u) << 23));
        float c0 = (int)((h >> 13) & 7u);
        return MulSub(n0, a0, b0, type == 0 ? 1 : -1, rule) + c0;
    }

    static void Mix(ref U4 acc, float u)
    {
        uint b = BitConverter.SingleToUInt32Bits(u);
        acc = new U4(acc.X * 0x01000193u ^ b, acc.Y + b, ((acc.Z << 5) | (acc.Z >> 27)) ^ b, b);
    }

    public static U4 Thread(uint i, uint seed, uint mask, int k, Rule rule)
    {
        var acc = new U4(0x811C9DC5u, 0, 0, 0);
        for (int j = 0; j < k; j++)
        {
            uint h = Hash.Pcg(i * 0x9E3779B9u + (uint)j * 0x85EBCA6Bu + seed);
            uint h2 = Hash.Pcg(h ^ 0xC2B2AE35u);
            Mix(ref acc, Term(h, h2, mask, rule));
        }
        return acc;
    }

    public static readonly (string Entry, int Terms)[] Entries =
        [("m_line1", 1), ("m_line16", 16), ("m_line64", 64), ("m_line256", 256), ("m_array16", 16), ("m_array64", 64), ("m_loop64", 64)];
    public static readonly string[] Variants = ["precise", "precise-dp", "precise-nofc"];
    static readonly (string Name, uint Mask)[] Masks = [("all", 255u), ("n - a·b tie", 1u), ("product tie", 2u), ("generic", 4u), ("a·b - n tie", 8u),
        ("n - a·0.5", 16u), ("n - a·k (push constant)", 32u), ("a·0.5 - n", 64u), ("n - a·1.5", 128u)];

    /// <summary>Threads whose hash differs from IEEE, and which rule (if any) explains every thread.</summary>
    public static string Report(GpuDevice dev, Action<string> log, uint threads = 1u << 16, bool disasm = false, string? disasmDir = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{threads} threads per run. Cells: threads whose 4-word hash differs from IEEE / rule that reproduces every thread (if one does).");
        sb.AppendLine();
        sb.AppendLine("| module | entry (terms) | " + string.Join(" | ", Masks.Select(m => m.Name)) + " |");
        sb.AppendLine("|---|---|" + string.Concat(Masks.Select(_ => "---|")));
        using var outBuf = dev.CreateBuffer((ulong)threads * 16, MemoryKind.Readback);
        foreach (var v in Variants)
        {
            string path = Path.Combine(Shaders.Dir, $"madtie.{v}.spv");
            if (!File.Exists(path)) { sb.AppendLine($"| {v} | (module not built) | |"); continue; }
            ulong module = dev.LoadModule(File.ReadAllBytes(path));
            foreach (var (entry, k) in Entries)
            {
                log($"  madtie {v} {entry} on {dev.Info.Name}");
                ulong pipe = dev.Pipeline(module, entry);
                if (disasm && disasmDir is not null)
                {
                    var text = dev.Disassembly(pipe);
                    if (text is not null)
                    {
                        Directory.CreateDirectory(disasmDir);
                        File.WriteAllText(Path.Combine(disasmDir, $"{entry}.{v}.isa.txt"), text);
                    }
                }
                var cells = new List<string>();
                foreach (var (mname, mask) in Masks)
                {
                    const uint seed = 0x5EEDu;
                    dev.Dispatch(pipe, null, outBuf, new KernelParams(threads, (uint)k, seed, mask), threads / 64);
                    var got = outBuf.AsSpan<U4>().ToArray();
                    var rules = Enum.GetValues<Rule>();
                    var bad = new long[rules.Length];
                    Parallel.For(0, (int)threads, i =>
                    {
                        for (int r = 0; r < rules.Length; r++)
                            if (Thread((uint)i, seed, mask, k, rules[r]) != got[i]) Interlocked.Increment(ref bad[r]);
                    });
                    string expl = bad[0] == 0 ? "=" : $"{bad[0]}";
                    if (bad[0] != 0)
                    {
                        var fits = rules.Where((r, idx) => idx > 0 && bad[idx] == 0).ToList();
                        expl += fits.Count > 0 ? $" / {string.Join(", ", fits)}" : " / no rule";
                    }
                    Check.Expect(bad[0] == 0 || v != "precise-dp", $"madtie {v} {entry} {mname} on {dev.Info.Name}: {bad[0]} threads differ");
                    cells.Add(expl);
                }
                sb.AppendLine($"| {v} | {entry} ({k}) | " + string.Join(" | ", cells) + " |");
            }
        }
        return sb.ToString();
    }
}
