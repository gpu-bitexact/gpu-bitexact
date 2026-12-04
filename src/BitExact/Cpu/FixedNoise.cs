using static BitExact.Cpu.Hash;

namespace BitExact.Cpu;

/// <summary>
/// C# mirror of the fixed-point interface in slang/bx_noise.slang:
/// integer cell + 16-bit fraction, every float result passed through a
/// bit-level flush-to-zero so subnormals never reach a float operation.
/// </summary>
public static class FixedNoise
{
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);

    /// <summary>|x| &lt; 2^-126 (including -0) becomes +0.</summary>
    public static float Ftz(float x) => (U(x) & 0x7FFFFFFFu) < 0x00800000u ? 0.0f : x;

    static float AddZ(float a, float b) => Ftz(a + b);
    static float SubZ(float a, float b) => Ftz(a - b);
    static float MulZ(float a, float b) => Ftz(a * b);
    static float LerpZ(float a, float b, float t) => AddZ(a, MulZ(SubZ(b, a), t));
    static float Fade5Z(float t) => MulZ(MulZ(MulZ(t, t), t), AddZ(MulZ(t, SubZ(MulZ(t, 6.0f), 15.0f)), 10.0f));
    static float Fade3Z(float t) => MulZ(MulZ(t, t), SubZ(3.0f, MulZ(2.0f, t)));
    static float NegB(float x) => F(U(x) ^ 0x80000000u);
    static int Inc(int c) => (int)((uint)c + 1u);

    static float Grad3Z(uint h, float x, float y, float z)
    {
        uint k = h & 15u;
        float u = k < 8u ? x : y;
        float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
        return AddZ((k & 1u) == 0u ? u : NegB(u), (k & 2u) == 0u ? v : NegB(v));
    }

    static float FracToFloat(uint f16) => (float)(f16 & 0xFFFFu) * 1.52587890625e-5f;

    public static float GradNoise3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed)
    {
        float dx = FracToFloat(fx), dy = FracToFloat(fy), dz = FracToFloat(fz);
        float ex = dx - 1.0f, ey = dy - 1.0f, ez = dz - 1.0f;
        float u = Fade5Z(dx), v = Fade5Z(dy), w = Fade5Z(dz);
        float n000 = Grad3Z(HashCell3(cx, cy, cz, seed), dx, dy, dz);
        float n100 = Grad3Z(HashCell3(Inc(cx), cy, cz, seed), ex, dy, dz);
        float n010 = Grad3Z(HashCell3(cx, Inc(cy), cz, seed), dx, ey, dz);
        float n110 = Grad3Z(HashCell3(Inc(cx), Inc(cy), cz, seed), ex, ey, dz);
        float n001 = Grad3Z(HashCell3(cx, cy, Inc(cz), seed), dx, dy, ez);
        float n101 = Grad3Z(HashCell3(Inc(cx), cy, Inc(cz), seed), ex, dy, ez);
        float n011 = Grad3Z(HashCell3(cx, Inc(cy), Inc(cz), seed), dx, ey, ez);
        float n111 = Grad3Z(HashCell3(Inc(cx), Inc(cy), Inc(cz), seed), ex, ey, ez);
        float a = LerpZ(LerpZ(n000, n100, u), LerpZ(n010, n110, u), v);
        float b = LerpZ(LerpZ(n001, n101, u), LerpZ(n011, n111, u), v);
        return LerpZ(a, b, w);
    }

    // GradNoise3Q / Fbm3Q above flush after every operation and stay the
    // reference. GradNoise3QLean / Fbm3QLean mirror bx_noise's gradNoise3Q /
    // fbm3Q since round 11 (ftz() only at the last lerp level). Every plain
    // float result goes through S(), which counts subnormal results in `sub`
    // (the claim is that there are none).
    static float S(float x, ref long sub)
    {
        uint m = U(x) & 0x7FFFFFFFu;
        if (m != 0u && m < 0x00800000u) sub++;
        return x;
    }
    static float Fade5N(float t, ref long sub) =>
        S(S(S(t * t, ref sub) * t, ref sub) * S(S(t * S(S(t * 6.0f, ref sub) - 15.0f, ref sub), ref sub) + 10.0f, ref sub), ref sub);
    static float LerpN(float a, float b, float t, ref long sub) => S(a + S(S(b - a, ref sub) * t, ref sub), ref sub);
    static float Grad3N(uint h, float x, float y, float z, ref long sub)
    {
        uint k = h & 15u;
        float u = k < 8u ? x : y;
        float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
        return S(((k & 1u) == 0u ? u : NegB(u)) + ((k & 2u) == 0u ? v : NegB(v)), ref sub);
    }

    public static float GradNoise3QLean(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed, ref long subnormals)
    {
        float dx = FracToFloat(fx), dy = FracToFloat(fy), dz = FracToFloat(fz);
        float ex = dx - 1.0f, ey = dy - 1.0f, ez = dz - 1.0f;
        ref long s = ref subnormals;
        float u = Fade5N(dx, ref s), v = Fade5N(dy, ref s), w = Fade5N(dz, ref s);
        float n000 = Grad3N(HashCell3(cx, cy, cz, seed), dx, dy, dz, ref s);
        float n100 = Grad3N(HashCell3(Inc(cx), cy, cz, seed), ex, dy, dz, ref s);
        float n010 = Grad3N(HashCell3(cx, Inc(cy), cz, seed), dx, ey, dz, ref s);
        float n110 = Grad3N(HashCell3(Inc(cx), Inc(cy), cz, seed), ex, ey, dz, ref s);
        float n001 = Grad3N(HashCell3(cx, cy, Inc(cz), seed), dx, dy, ez, ref s);
        float n101 = Grad3N(HashCell3(Inc(cx), cy, Inc(cz), seed), ex, dy, ez, ref s);
        float n011 = Grad3N(HashCell3(cx, Inc(cy), Inc(cz), seed), dx, ey, ez, ref s);
        float n111 = Grad3N(HashCell3(Inc(cx), Inc(cy), Inc(cz), seed), ex, ey, ez, ref s);
        float a = LerpN(LerpN(n000, n100, u, ref s), LerpN(n010, n110, u, ref s), v, ref s);
        float b = LerpN(LerpN(n001, n101, u, ref s), LerpN(n011, n111, u, ref s), v, ref s);
        return LerpZ(a, b, w);
    }

    public static float Fbm3QLean(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed, uint octaves, ref long subnormals)
    {
        float sum = 0.0f;
        float amp = 0.5f;
        for (uint o = 0u; o < octaves; o++)
        {
            sum = AddZ(sum, MulZ(amp, GradNoise3QLean(cx, cy, cz, fx, fy, fz, seed + o * 0x9E3779B9u, ref subnormals)));
            DoubleFixed(ref cx, ref fx);
            DoubleFixed(ref cy, ref fy);
            DoubleFixed(ref cz, ref fz);
            amp = amp * 0.5f;
        }
        return sum;
    }

    public static float ValueNoise3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed)
    {
        float tx = Fade3Z(FracToFloat(fx)), ty = Fade3Z(FracToFloat(fy)), tz = Fade3Z(FracToFloat(fz));
        float v000 = UnitFloat(HashCell3(cx, cy, cz, seed));
        float v100 = UnitFloat(HashCell3(Inc(cx), cy, cz, seed));
        float v010 = UnitFloat(HashCell3(cx, Inc(cy), cz, seed));
        float v110 = UnitFloat(HashCell3(Inc(cx), Inc(cy), cz, seed));
        float v001 = UnitFloat(HashCell3(cx, cy, Inc(cz), seed));
        float v101 = UnitFloat(HashCell3(Inc(cx), cy, Inc(cz), seed));
        float v011 = UnitFloat(HashCell3(cx, Inc(cy), Inc(cz), seed));
        float v111 = UnitFloat(HashCell3(Inc(cx), Inc(cy), Inc(cz), seed));
        float a = LerpZ(LerpZ(v000, v100, tx), LerpZ(v010, v110, tx), ty);
        float b = LerpZ(LerpZ(v001, v101, tx), LerpZ(v011, v111, tx), ty);
        return LerpZ(a, b, tz);
    }

    static void DoubleFixed(ref int c, ref uint f)
    {
        uint f2 = (f & 0xFFFFu) << 1;
        c = (int)((uint)c * 2u + (f2 >> 16));
        f = f2 & 0xFFFFu;
    }

    public static float Fbm3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed, uint octaves)
    {
        float sum = 0.0f;
        float amp = 0.5f;
        for (uint o = 0u; o < octaves; o++)
        {
            sum = AddZ(sum, MulZ(amp, GradNoise3Q(cx, cy, cz, fx, fy, fz, seed + o * 0x9E3779B9u)));
            DoubleFixed(ref cx, ref fx);
            DoubleFixed(ref cy, ref fy);
            DoubleFixed(ref cz, ref fz);
            amp = amp * 0.5f;
        }
        return sum;
    }

    static void SplitFloat(float x, out int c, out uint f)
    {
        x = Ftz(x);
        float fl = MathF.Floor(x);
        c = (int)fl;
        f = (uint)((x - fl) * 65536.0f);
    }

    public static float GradNoise3Safe(float x, float y, float z, uint seed)
    {
        SplitFloat(x, out int cx, out uint fx);
        SplitFloat(y, out int cy, out uint fy);
        SplitFloat(z, out int cz, out uint fz);
        return GradNoise3Q(cx, cy, cz, fx, fy, fz, seed);
    }

    public static float Fbm3Safe(float x, float y, float z, uint seed, uint octaves)
    {
        SplitFloat(x, out int cx, out uint fx);
        SplitFloat(y, out int cy, out uint fy);
        SplitFloat(z, out int cz, out uint fz);
        return Fbm3Q(cx, cy, cz, fx, fy, fz, seed, octaves);
    }
}
