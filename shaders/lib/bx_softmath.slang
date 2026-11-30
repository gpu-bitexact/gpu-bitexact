// bx_softmath: replacements for GPU operations that Vulkan does not require to
// be exact.
//
// Two strategies, chosen per function (rationale in RULES.md, "Software math"):
//
//  1. div and sqrt: pure 32-bit integer implementations, correctly rounded
//     (IEEE-754 binary32, round-to-nearest-even), including subnormal inputs
//     and outputs, infinities and zeros. NaN results are the canonical quiet
//     NaN 0x7FC00000. Because only integer ops are used, the result cannot
//     depend on the device's float hardware, denormal mode, or contraction.
//     The C# mirror is checked bit-for-bit against the CPU's IEEE divss/sqrtss.
//
//  2. sin, cos, exp2: polynomial approximations built from float add, sub,
//     mul and floor only. They are not correctly rounded, but they inherit
//     bit-exactness from the four exact operations (requires -fp-mode
//     precise). Inputs that would create subnormal intermediates are handled
//     by early-outs so the result does not depend on denormal flushing.
//
// No shift amount here can reach 32.
module bx_softmath;

static const uint SIGN_BIT = 0x80000000u;
static const uint ABS_MASK = 0x7FFFFFFFu;
static const uint EXP_INF = 0x7F800000u;
static const uint QNAN = 0x7FC00000u;
static const uint MANT_MASK = 0x007FFFFFu;
static const uint HIDDEN = 0x00800000u;

// Round to nearest even and pack.
// `sig` has its leading one at bit 25 and stands for sig * 2^(exp - 152);
// `exp` is the biased exponent the result would have if it is normal.
// `sticky` is true when non-zero bits below `sig` were discarded.
uint roundPack26(uint sign, int exp, uint sig, bool sticky)
{
    if (exp >= 255)
        return sign | EXP_INF;
    uint shift = exp >= 1 ? 2u : uint(min(3 - exp, 31));
    uint kept = sig >> shift;
    uint rem = sig & ((1u << shift) - 1u);
    uint half = 1u << (shift - 1u);
    bool up = rem > half || (rem == half && (sticky || (kept & 1u) != 0u));
    kept += up ? 1u : 0u;
    if (exp >= 1)
        return sign | ((uint(exp - 1) << 23) + kept); // carry into exponent is correct
    return sign | kept;                                // subnormal (or smallest normal after carry)
}

// Correctly rounded binary32 division on raw bits.
public uint softDivBits(uint a, uint b)
{
    uint sign = (a ^ b) & SIGN_BIT;
    int ea = int((a >> 23) & 0xFFu);
    int eb = int((b >> 23) & 0xFFu);
    uint ma = a & MANT_MASK;
    uint mb = b & MANT_MASK;

    if (ea == 255)
    {
        if (ma != 0u || eb == 255)
            return QNAN;                 // NaN / x, inf / inf, inf / NaN
        return sign | EXP_INF;           // inf / finite
    }
    if (eb == 255)
        return mb != 0u ? QNAN : sign;   // x / NaN, finite / inf = 0
    if (eb == 0 && mb == 0u)
        return (ea == 0 && ma == 0u) ? QNAN : (sign | EXP_INF); // 0/0, x/0
    if (ea == 0 && ma == 0u)
        return sign;                     // 0 / x

    // Normalize so both significands are in [2^23, 2^24).
    if (ea == 0)
    {
        int s = 23 - int(firstbithigh(ma));
        ma <<= uint(s);
        ea = 1 - s;
    }
    else
        ma |= HIDDEN;
    if (eb == 0)
    {
        int s = 23 - int(firstbithigh(mb));
        mb <<= uint(s);
        eb = 1 - s;
    }
    else
        mb |= HIDDEN;

    int exp = ea - eb + 127;
    if (ma < mb)
    {
        ma <<= 1u; // quotient now in [1, 2)
        exp -= 1;
    }

    // Restoring long division: 26 quotient bits (24 + guard + round).
    // Invariant: r < 2 * mb < 2^25, so 32 bits are enough.
    uint q = 0u;
    uint r = ma;
    for (int i = 0; i < 26; i++)
    {
        q <<= 1u;
        if (r >= mb)
        {
            r -= mb;
            q |= 1u;
        }
        r <<= 1u;
    }
    return roundPack26(sign, exp, q, r != 0u);
}

// Correctly rounded binary32 square root on raw bits.
// Bit-by-bit method, same structure as the classic fdlibm e_sqrtf.
public uint softSqrtBits(uint a)
{
    if ((a & ABS_MASK) == 0u)
        return a;                        // sqrt(+-0) = +-0
    if ((a & SIGN_BIT) != 0u)
        return QNAN;                     // negative, -inf, NaN with sign bit
    int e = int(a >> 23);
    uint m = a & MANT_MASK;
    if (e == 255)
        return m != 0u ? QNAN : a;       // NaN, +inf
    if (e == 0)
    {
        int s = 23 - int(firstbithigh(m));
        m <<= uint(s);
        e = 1 - s;
    }
    else
        m |= HIDDEN;

    int ue = e - 127;                    // unbiased exponent
    if ((ue & 1) != 0)
    {
        m <<= 1u;                        // make the exponent even
        ue -= 1;
    }

    // Produce 25 root bits (24 + one rounding bit). ix stays below 2^27.
    uint ix = m << 1u;
    uint q = 0u;
    uint s = 0u;
    uint bit = 0x01000000u;
    for (int i = 0; i < 25; i++)
    {
        uint t = s + bit;
        if (t <= ix)
        {
            s = t + bit;
            ix -= t;
            q += bit;
        }
        ix <<= 1u;
        bit >>= 1u;
    }
    // A square root is never exactly halfway between two floats, so a
    // non-zero remainder plus a set rounding bit means "round up".
    if (ix != 0u)
        q += q & 1u;
    return (q >> 1u) + 0x3F000000u + uint((ue >> 1) << 23);
}

public float softDiv(float a, float b)
{
    return asfloat(softDivBits(asuint(a), asuint(b)));
}

public float softSqrt(float a)
{
    return asfloat(softSqrtBits(asuint(a)));
}

// ------------------------------------------------------------- sin and cos
// Cody-Waite reduction by pi/2 (three-part constant from Cephes sinf), then
// Cephes single-precision minimax polynomials on [-pi/4, pi/4].
// Accurate (a few ulp) for |x| up to about 2^13; for larger |x| the result is
// still deterministic but loses accuracy. Constants are given as bit patterns
// so no decimal-to-binary conversion can differ between compilers.

float sinCosQuadrant(float x, uint quadOffset)
{
    uint ax = asuint(x) & ABS_MASK;
    if (ax >= EXP_INF)
        return asfloat(QNAN);
    float twoOverPi = asfloat(0x3F22F983u);
    float p1 = asfloat(0x3FC90000u);
    float p2 = asfloat(0x39FDA000u);
    float p3 = asfloat(0x33A22169u);
    float n = floor(x * twoOverPi + 0.5f);
    float r = ((x - n * p1) - n * p2) - n * p3;
    float n4 = n - 4.0f * floor(n * 0.25f); // n mod 4, exact for any finite n
    uint quad = (uint(n4) + quadOffset) & 3u;

    float z = r * r;
    float s = r + (r * z) * (asfloat(0xBE2AAAA3u) + z * (asfloat(0x3C08839Eu) + z * asfloat(0xB94CA1F9u)));
    float c = (1.0f - 0.5f * z) + (z * z) * (asfloat(0x3D2AAAA5u) + z * (asfloat(0xBAB6061Au) + z * asfloat(0x37CCF5CEu)));
    float res = (quad & 1u) == 0u ? s : c;
    return (quad & 2u) == 0u ? res : -res;
}

public float softSin(float x)
{
    // |x| < 2^-12: sin(x) rounds to x. Also keeps subnormal x away from float ops.
    if ((asuint(x) & ABS_MASK) < 0x39800000u)
        return x;
    return sinCosQuadrant(x, 0u);
}

public float softCos(float x)
{
    if ((asuint(x) & ABS_MASK) < 0x39800000u)
        return 1.0f;
    return sinCosQuadrant(x, 1u);
}

// ---------------------------------------------------------------------- exp2
// 2^x = 2^n * 2^f, n = floor(x + 0.5), f in [-0.5, 0.5]. 2^f from the degree-7
// Taylor polynomial in Horner form; 2^n applied by integer exponent add.
// Results below 2^-126 are flushed to +0 (no subnormal results), by design.
public float softExp2(float x)
{
    uint bx = asuint(x);
    uint ax = bx & ABS_MASK;
    if (ax > EXP_INF)
        return asfloat(QNAN);
    if (ax < 0x30000000u)
        return 1.0f;                     // |x| < 2^-31: rounds to 1
    if (x >= 128.0f)
        return asfloat(EXP_INF);
    if (x < -126.0f)
        return 0.0f;
    float n = floor(x + 0.5f);
    float f = x - n;                     // exact
    float p = 1.0f + f * (asfloat(0x3F317218u) + f * (asfloat(0x3E75FDF0u) + f * (asfloat(0x3D635847u)
            + f * (asfloat(0x3C1D955Bu) + f * (asfloat(0x3AAEC3FFu) + f * (asfloat(0x39218489u)
            + f * asfloat(0x377FE5FEu)))))));
    uint pb = asuint(p);
    int ef = int((pb >> 23) & 0xFFu) + int(n);
    if (ef <= 0)
        return 0.0f;
    if (ef >= 255)
        return asfloat(EXP_INF);
    return asfloat((pb & MANT_MASK) | (uint(ef) << 23));
}
