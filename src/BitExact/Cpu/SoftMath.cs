using System.Numerics;

namespace BitExact.Cpu;

/// <summary>
/// C# mirror of shaders/lib/bx_softmath.slang.
/// SoftDivBits / SoftSqrtBits are integer-only and correctly rounded; the
/// test suite checks them against the CPU's IEEE divss / sqrtss.
/// SoftSin / SoftCos / SoftExp2 use only float add, sub, mul and floor.
/// </summary>
public static class SoftMath
{
    const uint SignBit = 0x80000000u;
    const uint AbsMask = 0x7FFFFFFFu;
    const uint ExpInf = 0x7F800000u;
    public const uint QNaN = 0x7FC00000u;
    const uint MantMask = 0x007FFFFFu;
    const uint Hidden = 0x00800000u;

    static float F(uint bits) => BitConverter.UInt32BitsToSingle(bits);
    static uint U(float x) => BitConverter.SingleToUInt32Bits(x);
    static int FirstBitHigh(uint v) => 31 - BitOperations.LeadingZeroCount(v);

    static uint RoundPack26(uint sign, int exp, uint sig, bool sticky)
    {
        if (exp >= 255)
            return sign | ExpInf;
        uint shift = exp >= 1 ? 2u : (uint)Math.Min(3 - exp, 31);
        uint kept = sig >> (int)shift;
        uint rem = sig & ((1u << (int)shift) - 1u);
        uint half = 1u << (int)(shift - 1u);
        bool up = rem > half || (rem == half && (sticky || (kept & 1u) != 0u));
        kept += up ? 1u : 0u;
        if (exp >= 1)
            return sign | (((uint)(exp - 1) << 23) + kept);
        return sign | kept;
    }

    public static uint SoftDivBits(uint a, uint b)
    {
        uint sign = (a ^ b) & SignBit;
        int ea = (int)((a >> 23) & 0xFFu);
        int eb = (int)((b >> 23) & 0xFFu);
        uint ma = a & MantMask;
        uint mb = b & MantMask;

        if (ea == 255)
        {
            if (ma != 0u || eb == 255)
                return QNaN;
            return sign | ExpInf;
        }
        if (eb == 255)
            return mb != 0u ? QNaN : sign;
        if (eb == 0 && mb == 0u)
            return (ea == 0 && ma == 0u) ? QNaN : (sign | ExpInf);
        if (ea == 0 && ma == 0u)
            return sign;

        if (ea == 0)
        {
            int s = 23 - FirstBitHigh(ma);
            ma <<= s;
            ea = 1 - s;
        }
        else
            ma |= Hidden;
        if (eb == 0)
        {
            int s = 23 - FirstBitHigh(mb);
            mb <<= s;
            eb = 1 - s;
        }
        else
            mb |= Hidden;

        int exp = ea - eb + 127;
        if (ma < mb)
        {
            ma <<= 1;
            exp -= 1;
        }

        uint q = 0u;
        uint r = ma;
        for (int i = 0; i < 26; i++)
        {
            q <<= 1;
            if (r >= mb)
            {
                r -= mb;
                q |= 1u;
            }
            r <<= 1;
        }
        return RoundPack26(sign, exp, q, r != 0u);
    }

    public static uint SoftSqrtBits(uint a)
    {
        if ((a & AbsMask) == 0u)
            return a;
        if ((a & SignBit) != 0u)
            return QNaN;
        int e = (int)(a >> 23);
        uint m = a & MantMask;
        if (e == 255)
            return m != 0u ? QNaN : a;
        if (e == 0)
        {
            int s = 23 - FirstBitHigh(m);
            m <<= s;
            e = 1 - s;
        }
        else
            m |= Hidden;

        int ue = e - 127;
        if ((ue & 1) != 0)
        {
            m <<= 1;
            ue -= 1;
        }

        uint ix = m << 1;
        uint q = 0u;
        uint s2 = 0u;
        uint bit = 0x01000000u;
        for (int i = 0; i < 25; i++)
        {
            uint t = s2 + bit;
            if (t <= ix)
            {
                s2 = t + bit;
                ix -= t;
                q += bit;
            }
            ix <<= 1;
            bit >>= 1;
        }
        if (ix != 0u)
            q += q & 1u;
        return (q >> 1) + 0x3F000000u + (uint)((ue >> 1) << 23);
    }

    public static float SoftDiv(float a, float b) => F(SoftDivBits(U(a), U(b)));

    public static float SoftSqrt(float a) => F(SoftSqrtBits(U(a)));

    static float SinCosQuadrant(float x, uint quadOffset)
    {
        uint ax = U(x) & AbsMask;
        if (ax >= ExpInf)
            return F(QNaN);
        float twoOverPi = F(0x3F22F983u);
        float p1 = F(0x3FC90000u);
        float p2 = F(0x39FDA000u);
        float p3 = F(0x33A22169u);
        float n = MathF.Floor(x * twoOverPi + 0.5f);
        float r = ((x - n * p1) - n * p2) - n * p3;
        float n4 = n - 4.0f * MathF.Floor(n * 0.25f);
        uint quad = ((uint)n4 + quadOffset) & 3u;

        float z = r * r;
        float s = r + (r * z) * (F(0xBE2AAAA3u) + z * (F(0x3C08839Eu) + z * F(0xB94CA1F9u)));
        float c = (1.0f - 0.5f * z) + (z * z) * (F(0x3D2AAAA5u) + z * (F(0xBAB6061Au) + z * F(0x37CCF5CEu)));
        float res = (quad & 1u) == 0u ? s : c;
        return (quad & 2u) == 0u ? res : -res;
    }

    public static float SoftSin(float x)
    {
        if ((U(x) & AbsMask) < 0x39800000u)
            return x;
        return SinCosQuadrant(x, 0u);
    }

    public static float SoftCos(float x)
    {
        if ((U(x) & AbsMask) < 0x39800000u)
            return 1.0f;
        return SinCosQuadrant(x, 1u);
    }

    public static float SoftExp2(float x)
    {
        uint bx = U(x);
        uint ax = bx & AbsMask;
        if (ax > ExpInf)
            return F(QNaN);
        if (ax < 0x30000000u)
            return 1.0f;
        if (x >= 128.0f)
            return F(ExpInf);
        if (x < -126.0f)
            return 0.0f;
        float n = MathF.Floor(x + 0.5f);
        float f = x - n;
        float p = 1.0f + f * (F(0x3F317218u) + f * (F(0x3E75FDF0u) + f * (F(0x3D635847u)
                + f * (F(0x3C1D955Bu) + f * (F(0x3AAEC3FFu) + f * (F(0x39218489u)
                + f * F(0x377FE5FEu)))))));
        uint pb = U(p);
        int ef = (int)((pb >> 23) & 0xFFu) + (int)n;
        if (ef <= 0)
            return 0.0f;
        if (ef >= 255)
            return F(ExpInf);
        return F((pb & MantMask) | ((uint)ef << 23));
    }
}
