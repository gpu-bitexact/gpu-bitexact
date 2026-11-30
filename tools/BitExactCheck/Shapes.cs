using System.Text;
using System.Text.RegularExpressions;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Kernel shapes that change AMD's code generation (shaders/shapes.slang):
/// remaps that invite the output modifier div:2, and a cell search that
/// appends to local arrays at a variable index. Each entry runs in the
/// variants precise (RTE), precise-dp (+ DenormPreserve, where reported) and
/// precise-nofc, against the CPU mirror here. With VK_AMD_shader_info the ISA
/// is scanned for the shapes in question.
/// </summary>
public static class Shapes
{
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);
    static bool Sub(uint b) { uint m = b & 0x7FFFFFFFu; return m != 0 && m < 0x00800000u; }
    static bool Nan(uint b) => (b & 0x7FFFFFFFu) > 0x7F800000u;

    public static U4 Remap(uint bits)
    {
        float x = F(bits);
        float a = x * 0.5f + 0.5f;
        float b = a * 0.5f + 0.5f;
        float c = x * 2.0f - 1.0f;
        float d = (x + 1.0f) * 0.25f;
        return new U4(U(a), U(b), U(c), U(d));
    }

    const int NCells = 25, Max = 28;
    const float Reach = 300000.0f;

    public static U4 CellSearch(int ix, int iz, uint fx, uint fz, int cs, uint seed)
    {
        float wx = (Hash.UnitFloat(Hash.Pcg((uint)ix ^ seed)) - 0.5f) * 512.0f;
        float wz = (Hash.UnitFloat(Hash.Pcg((uint)iz ^ seed ^ 0x9E3779B9u)) - 0.5f) * 512.0f;
        int a = Hash.FloorDiv(ix, cs), b = Hash.FloorDiv(iz, cs);
        Span<float> near = stackalloc float[Max];
        Span<uint> edge = stackalloc uint[Max];
        int count = 0;
        for (int k = 0; k < NCells; k++)
        {
            int cx = a + (k % 5) - 2, cz = b + (k / 5) - 2;
            uint h = Hash.HashCell2(cx, cz, seed);
            float jx = Hash.UnitFloat(h), jz = Hash.UnitFloat(Hash.Pcg(h));
            float weight = Hash.UnitFloat(Hash.Pcg(h ^ 0x85EBCA6Bu)) * 2048.0f;
            float dx = ((float)(ix - cx * cs) - jx * (float)cs) + ((float)fx * (1.0f / 65536.0f) + wx);
            float dz = ((float)(iz - cz * cs) - jz * (float)cs) + ((float)fz * (1.0f / 65536.0f) + wz);
            float d = SoftMath.SoftSqrt(dx * dx + dz * dz) - weight;
            if (d < Reach && count < Max) { near[count] = d; edge[count] = h; count++; }
        }
        float d1 = 3.0e38f, d2 = 3.0e38f;
        uint e1 = 0;
        for (int k = 0; k < count; k++)
        {
            float d = near[k];
            if (d < d1) { d2 = d1; d1 = d; e1 = edge[k]; }
            else if (d < d2) d2 = d;
        }
        float m = 3.0e38f;
        for (int k = 0; k < count; k++)
            for (int l = 0; l < k; l++)
            {
                float hh = (near[k] - near[l]) * 0.5f;
                if (hh <= Reach && hh > 0.0f && hh < m) m = hh;
            }
        return new U4(U(d1), U(d2), e1, U(m));
    }

    public static U4 CellSearchHeavy(int ix, int iz, uint fx, uint fz, int cs, uint seed)
    {
        Span<float> live = stackalloc float[32];
        for (int q = 0; q < 32; q++) live[q] = Hash.UnitFloat(Hash.Pcg((uint)ix * 0x27D4EB2Fu + (uint)q + seed)) * 1000.0f;
        float wx = (Hash.UnitFloat(Hash.Pcg((uint)ix ^ seed)) - 0.5f) * 512.0f;
        float wz = (Hash.UnitFloat(Hash.Pcg((uint)iz ^ seed ^ 0x9E3779B9u)) - 0.5f) * 512.0f;
        int a = Hash.FloorDiv(ix, cs), b = Hash.FloorDiv(iz, cs);
        Span<float> near = stackalloc float[Max], wgt = stackalloc float[Max], ddx = stackalloc float[Max], ddz = stackalloc float[Max];
        Span<uint> edge = stackalloc uint[Max];
        int count = 0;
        for (int k = 0; k < NCells; k++)
        {
            int cx = a + (k % 5) - 2, cz = b + (k / 5) - 2;
            uint h = Hash.HashCell2(cx, cz, seed);
            float jx = Hash.UnitFloat(h), jz = Hash.UnitFloat(Hash.Pcg(h));
            float weight = Hash.UnitFloat(Hash.Pcg(h ^ 0x85EBCA6Bu)) * 2048.0f;
            float dx = ((float)(ix - cx * cs) - jx * (float)cs) + ((float)fx * (1.0f / 65536.0f) + wx);
            float dz = ((float)(iz - cz * cs) - jz * (float)cs) + ((float)fz * (1.0f / 65536.0f) + wz);
            float d = SoftMath.SoftSqrt(dx * dx + dz * dz) - weight;
            if (d < Reach && count < Max) { near[count] = d; wgt[count] = weight; ddx[count] = dx; ddz[count] = dz; edge[count] = h; count++; }
        }
        float d1 = 3.0e38f, d2 = 3.0e38f, s = 0.0f;
        uint e1 = 0;
        for (int k = 0; k < count; k++)
        {
            float d = near[k];
            if (d < d1) { d2 = d1; d1 = d; e1 = edge[k]; }
            else if (d < d2) d2 = d;
        }
        float m = 3.0e38f;
        for (int k = 0; k < count; k++)
            for (int l = 0; l < k; l++)
            {
                float hh = (near[k] - near[l]) * 0.5f;
                float g = (ddx[k] - ddx[l]) * (ddz[k] - ddz[l]) + (wgt[k] - wgt[l]);
                if (hh <= Reach && hh > 0.0f && hh < m) { m = hh; s = g; }
            }
        float acc = 0.0f;
        for (int q = 0; q < 32; q++) acc = acc + live[q] * (float)(q + 1);
        return new U4(U(d1), U(d2), e1 ^ U(s), U(m) ^ U(acc));
    }

    public static U4 Cells(uint i, uint seed, int cs, uint set) => CellsOf(i, seed, cs, set, false);

    public static U4 CellsOf(uint i, uint seed, int cs, uint set, bool heavy)
    {
        uint h = Hash.Pcg(i * 0x9E3779B9u + seed);
        int ix, iz; uint fx, fz;
        if (set == 0)
        {
            ix = (int)(h & 0x7FFFFFu) - 0x400000;
            iz = (int)(Hash.Pcg(h) & 0x7FFFFFu) - 0x400000;
            fx = Hash.Pcg(h ^ 1u) & 0xFFFFu;
            fz = Hash.Pcg(h ^ 2u) & 0xFFFFu;
        }
        else
        {
            ix = 1234567 + (int)(i >> 16); iz = -765432; fx = i & 0xFFFFu; fz = 0x8000u;
        }
        return heavy ? CellSearchHeavy(ix, iz, fx, fz, cs, seed) : CellSearch(ix, iz, fx, fz, cs, seed);
    }

    public static readonly string[] Variants = ["precise", "precise-dp", "precise-nofc"];
    static readonly (string Name, Regex R)[] Marks =
    [
        ("omod div:2", new(@" div:2\b")), ("omod mul:2/4", new(@" mul:[24]\b")),
        ("|x|+0", new(@"v_add_f32_e64 v\d+, \|v\d+\|, 0\b")), ("v_movreld", new(@"\bv_movreld_b32")),
        ("v_readfirstlane", new(@"\bv_readfirstlane_b32")), ("v_movrels", new(@"\bv_movrels_b32")), ("v_swap", new(@"\bv_swap_b32")),
        ("scratch", new(@"\bscratch_(load|store)_dword")), ("multiply-add", new(@"\bv_(mad|mac|fma|fmac|fmaak|fmamk)[a-z0-9_]*f32")),
    ];

    public static string Report(GpuDevice dev, Action<string> log, bool remapAll, uint cellThreads, string? dumpDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| module | entry | result against the CPU | ISA shapes (where VK_AMD_shader_info is available) |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var v in Variants)
        {
            if (v == "precise-dp" && !dev.Info.DenormPreserveF32) { sb.AppendLine($"| {v} | | n/a: shaderDenormPreserveFloat32 not reported | |"); continue; }
            string path = Path.Combine(Shaders.Dir, $"shapes.{v}.spv");
            if (!File.Exists(path)) { sb.AppendLine($"| {v} | | module not built | |"); continue; }
            ulong module = dev.LoadModule(File.ReadAllBytes(path));
            foreach (var entry in new[] { "s_remap", "s_cells", "s_cells_heavy" })
            {
                ulong pipe = dev.Pipeline(module, entry);
                string isaCell = "";
                var isa = dev.Disassembly(pipe);
                if (isa is not null)
                {
                    isaCell = string.Join(", ", Marks.Select(m => $"{m.Name} ×{m.R.Matches(isa).Count}"));
                    if (dumpDir is not null) { Directory.CreateDirectory(dumpDir); File.WriteAllText(Path.Combine(dumpDir, $"shapes.{entry}.{v}.isa.txt"), isa); }
                }
                log($"  shapes {v} {entry} on {dev.Info.Name}");
                string result = entry == "s_remap" ? RunRemap(dev, pipe, remapAll) : RunCells(dev, pipe, cellThreads, entry == "s_cells_heavy");
                sb.AppendLine($"| {v} | {entry} | {result} | {isaCell} |");
            }
        }
        return sb.ToString();
    }

    static string RunRemap(GpuDevice dev, ulong pipe, bool all)
    {
        const uint chunk = 1u << 22;
        using var outBuf = dev.CreateBuffer((ulong)chunk * 16, MemoryKind.Readback);
        long normalBad = 0, otherBad = 0, normalCount = 0;
        string first = "";
        ulong end = all ? 1UL << 32 : 1UL << 30;     // without --all: [0, 2^30) and its negatives
        var starts = new List<ulong>();
        for (ulong s = 0; s < end; s += chunk) { starts.Add(s); if (!all) starts.Add(s | 0x80000000UL); }
        foreach (ulong s0 in starts)
        {
            uint b0 = (uint)s0;
            dev.Dispatch(pipe, null, outBuf, new KernelParams(chunk, 0, 0, b0), chunk / 64);
            var got = outBuf.AsSpan<U4>().ToArray();
            object gate = new();
            Parallel.For(0, (int)(chunk / 65536), blk =>
            {
                long nb = 0, ob = 0, nc = 0; string f = "";
                for (int j = blk * 65536; j < blk * 65536 + 65536; j++)
                {
                    uint x = b0 + (uint)j;
                    var want = Remap(x);
                    var g = got[j];
                    bool normal = !Sub(x) && !Nan(x) && !Sub(want.X) && !Sub(want.Y) && !Sub(want.Z) && !Sub(want.W);
                    bool eq(uint a, uint b) => a == b || (Nan(a) && Nan(b));
                    bool same = eq(g.X, want.X) && eq(g.Y, want.Y) && eq(g.Z, want.Z) && eq(g.W, want.W);
                    if (normal) nc++;
                    if (!same) { if (normal) { nb++; if (f.Length == 0) f = $"x={x:X8}: gpu {g.X:X8} {g.Y:X8} {g.Z:X8} {g.W:X8}, cpu {want.X:X8} {want.Y:X8} {want.Z:X8} {want.W:X8}"; } else ob++; }
                }
                lock (gate) { normalBad += nb; otherBad += ob; normalCount += nc; if (first.Length == 0) first = f; }
            });
        }
        Check.Expect(normalBad == 0, $"shapes s_remap on {dev.Info.Name}: {normalBad} normal inputs differ");
        return $"{(normalBad == 0 ? "=" : $"**{normalBad} differ**")} on {normalCount} inputs with normal operands and results{(first.Length > 0 ? $" (first {first})" : "")}; {otherBad} differ where a subnormal is involved";
    }

    static string RunCells(GpuDevice dev, ulong pipe, uint threads, bool heavy)
    {
        using var outBuf = dev.CreateBuffer((ulong)threads * 16, MemoryKind.Readback);
        var parts = new List<string>();
        foreach (var (set, name) in new[] { (0u, "scattered"), (1u, "line, 2^-16 apart") })
            foreach (int cs in new[] { 4096, 65536 })
            {
                const uint seed = 0xC311u;
                dev.Dispatch(pipe, null, outBuf, new KernelParams(threads, (uint)cs, seed, set), (threads + 63) / 64);
                var got = outBuf.AsSpan<U4>().ToArray();
                long bad = 0, ulps = 0; string first = "";
                object gate = new();
                Parallel.For(0, (int)threads, i =>
                {
                    var want = CellsOf((uint)i, seed, cs, set, heavy);
                    if (want != got[i])
                    {
                        Interlocked.Increment(ref bad);
                        long u = Math.Abs((long)(int)got[i].X - (int)want.X);
                        lock (gate) { ulps = Math.Max(ulps, u); if (first.Length == 0) first = $"#{i}: gpu d1 {got[i].X:X8} cpu {want.X:X8}"; }
                    }
                });
                Check.Expect(bad == 0, $"shapes s_cells {name} cs={cs} on {dev.Info.Name}: {bad} points differ");
                parts.Add($"{name}, cell {cs}: {(bad == 0 ? "=" : $"**{bad}/{threads} differ**, d1 up to {ulps} ulp, {first}")}");
            }
        return string.Join("; ", parts);
    }
}
