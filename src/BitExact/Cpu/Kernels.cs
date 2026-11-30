using static BitExact.Cpu.Hash;
using static BitExact.Cpu.Noise;
using static BitExact.Cpu.SoftMath;

namespace BitExact.Cpu;

/// <summary>Four raw 32-bit words, the element type of every test buffer.</summary>
public record struct U4(uint X, uint Y, uint Z, uint W);

/// <summary>Push constants shared by all kernels (matches Params in kernels.slang).</summary>
public record struct KernelParams(uint Count, uint Iters, uint Seed, uint Base);

/// <summary>
/// CPU mirror of each entry point in shaders/kernels.slang. Hardware-math
/// kernels (t_hwmath, b_*_hw) mirror with .NET's IEEE ops / MathF; their
/// expected result is only "the CPU answer", not something a GPU must match.
/// </summary>
public static class Kernels
{
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);

    public static U4 THash(U4 v, KernelParams p)
    {
        var h3 = Pcg3d(v.X, v.Y, v.Z);
        return new U4(Pcg(v.X), h3.X ^ h3.Y, h3.Z, Pcg4d(v.X, v.Y, v.Z, v.W).W);
    }

    public static U4 TValue(U4 v, KernelParams p) =>
        new(U(ValueNoise2(F(v.X), F(v.Y), v.W)), U(ValueNoise3(F(v.X), F(v.Y), F(v.Z), v.W)), 0, 0);

    public static U4 TGrad(U4 v, KernelParams p) =>
        new(U(GradNoise2(F(v.X), F(v.Y), v.W)), U(GradNoise3(F(v.X), F(v.Y), F(v.Z), v.W)), 0, 0);

    public static U4 TFbm(U4 v, KernelParams p) =>
        new(U(Fbm3(F(v.X), F(v.Y), F(v.Z), v.W, p.Iters)), 0, 0, 0);

    public static U4 TMulAdd(U4 v, KernelParams p)
    {
        float a = F(v.X), b = F(v.Y), c = F(v.Z), d = F(v.W);
        return new(U(a * b + c), U(a * b - c), U(a * b + c * d), U(c - a * b));
    }

    public static U4 THwMath(U4 v, KernelParams p) =>
        new(U(F(v.X) / F(v.Y)), U(MathF.Sqrt(F(v.X))), U(MathF.Sin(F(v.Z))), U(float.Exp2(F(v.W))));

    public static U4 TSoftMath(U4 v, KernelParams p) =>
        new(SoftDivBits(v.X, v.Y), SoftSqrtBits(v.X), U(SoftSin(F(v.Z))), U(SoftExp2(F(v.W))));

    /// <summary>C# % and / truncate toward zero, which is what SPIR-V OpSRem/OpSDiv
    /// would give if defined; Vulkan leaves negative operands undefined.</summary>
    public static U4 TInt(U4 v, KernelParams p)
    {
        int a = (int)v.X, b = (int)v.Y, bp = (int)v.Z;
        return new((uint)(a % b), (uint)(a / b), (uint)FloorMod(a, bp), (uint)FloorDiv(a, bp));
    }

    public static U4 TConvert(U4 v, KernelParams p) =>
        new(U((float)(int)v.X), U((float)v.Y), (uint)(int)F(v.Z), U(MathF.Floor(F(v.W))));

    public static U4 TDenorm(U4 v, KernelParams p)
    {
        float x = F(v.X), y = F(v.Y);
        return new(U(x * y), U(x + y), U(x - y), U(MathF.Floor(x)));
    }

    /// <summary>t_reduce: one output per 256-element group. Tree order is fixed;
    /// the "wave" result assumes contiguous subgroups of <paramref name="lanes"/>
    /// lanes summed in lane order, which no API guarantees.</summary>
    public static U4 TReduceGroup(ReadOnlySpan<U4> group, uint lanes)
    {
        Span<float> t = stackalloc float[256];
        for (int i = 0; i < 256; i++) t[i] = F(group[i].X);
        for (int s = 128; s > 0; s >>= 1)
            for (int i = 0; i < s; i++) t[i] = t[i] + t[i + s];
        float acc = 0.0f;
        for (int w = 0; w < 256 / (int)lanes; w++)
        {
            float ws = 0.0f;
            for (int l = 0; l < lanes; l++) ws = ws + F(group[w * (int)lanes + l].X);
            acc = acc + ws;
        }
        return new(U(t[0]), U(acc), lanes, 0);
    }

    public static U4 TNoiseQ(U4 v, KernelParams p)
    {
        int cx = (int)v.X, cy = (int)v.Y, cz = (int)v.W >> 16;
        uint fx = v.Z & 0xFFFFu, fy = v.Z >> 16, fz = v.W & 0xFFFFu;
        return new(U(FixedNoise.GradNoise3Q(cx, cy, cz, fx, fy, fz, p.Seed)), U(FixedNoise.ValueNoise3Q(cx, cy, cz, fx, fy, fz, p.Seed)),
                   U(FixedNoise.Fbm3Q(cx, cy, cz, fx, fy, fz, p.Seed, p.Iters)), 0);
    }

    public static U4 TNoiseSafe(U4 v, KernelParams p)
    {
        float x = F(v.X), y = F(v.Y), z = F(v.Z);
        return new(U(FixedNoise.GradNoise3Safe(x, y, z, v.W)), U(FixedNoise.Fbm3Safe(x, y, z, v.W, p.Iters)),
                   U(GradNoise3(x, y, z, v.W)), U(Fbm3(x, y, z, v.W, p.Iters)));
    }

    public static U4 BFbmQ(uint i, KernelParams p)
    {
        uint hx = Pcg(i), hy = Pcg(i ^ 0x5bd1e995u), hz = Pcg(i + 0x27d4eb2fu);
        return new(U(FixedNoise.Fbm3Q((int)(hx >> 22), (int)(hy >> 22), (int)(hz >> 26), hx & 0xFFFFu, hy & 0xFFFFu, hz & 0xFFFFu, p.Seed, p.Iters)), 0, 0, 0);
    }

    // ---------------------------------------------------------------- bench
    static float BenchA(uint i, uint seed) => 1.0f + UnitFloat(Pcg(i ^ seed));
    static float BenchB(uint i, uint seed) => 1.5f + UnitFloat(Pcg((i + 0x68E31DA4u) ^ seed));

    public static U4 BFbm(uint i, KernelParams p)
    {
        float x = UnitFloat(Pcg(i)) * 1024.0f;
        float y = UnitFloat(Pcg(i ^ 0x5bd1e995u)) * 1024.0f;
        float z = UnitFloat(Pcg(i + 0x27d4eb2fu)) * 64.0f;
        return new(U(Fbm3(x, y, z, p.Seed, p.Iters)), 0, 0, 0);
    }

    public static U4 BDiv(uint i, KernelParams p, bool soft)
    {
        float a = BenchA(i, p.Seed), b = BenchB(i, p.Seed), q = a;
        for (uint k = 0; k < p.Iters; k++) q = soft ? SoftDiv(a, q + b) : a / (q + b);
        return new(U(q), 0, 0, 0);
    }

    public static U4 BSqrt(uint i, KernelParams p, bool soft)
    {
        float a = BenchA(i, p.Seed), q = a;
        for (uint k = 0; k < p.Iters; k++) q = soft ? SoftSqrt(q + a) : MathF.Sqrt(q + a);
        return new(U(q), 0, 0, 0);
    }

    public static U4 BSin(uint i, KernelParams p, bool soft)
    {
        float a = BenchA(i, p.Seed), q = a;
        for (uint k = 0; k < p.Iters; k++) q = soft ? SoftSin(q + a) : MathF.Sin(q + a);
        return new(U(q), 0, 0, 0);
    }

    public static U4 BExp2(uint i, KernelParams p, bool soft)
    {
        float a = BenchA(i, p.Seed), q = a;
        for (uint k = 0; k < p.Iters; k++) q = (soft ? SoftExp2(-q) : float.Exp2(-q)) + a;
        return new(U(q), 0, 0, 0);
    }

    // ------------------------------------------------------------ exhaustive
    public static U4 XUnary(uint bits) =>
        new(SoftSqrtBits(bits), U(MathF.Sqrt(F(bits))), U(SoftSin(F(bits))), U(SoftExp2(F(bits))));

    // ----------------------------------------------------------------- probe
    public static U4 Probe(U4 v, KernelParams p)
    {
        float a = F(v.X), b = F(v.Y), c = F(v.Z);
        // softDivFast/softSqrtFast are exact, so their reference is the slow integer version.
        uint mix = SoftDivBits(v.X, v.Y) ^ (SoftSqrtBits(v.Y) * 3u) ^ (U(SoftSin(c)) * 5u) ^ (U(SoftExp2(a * 0.25f)) * 7u)
                 ^ (SoftDivBits(v.Y, v.X) * 11u) ^ (SoftSqrtBits(v.Z) * 13u);
        float q = FixedNoise.GradNoise3Q((int)v.W, (int)v.X, (int)(v.Y >> 16), v.Z & 0xFFFFu, v.Z >> 16, v.W & 0xFFFFu, v.Y);
        return new(U(a * b + c),
                   U(Fbm3(a, b, c, v.W, 6u)),
                   mix,
                   (uint)FloorMod((int)v.W, 7) ^ (v.W * 2654435761u) ^ U((float)(int)v.W) ^ U(q));
    }
}
