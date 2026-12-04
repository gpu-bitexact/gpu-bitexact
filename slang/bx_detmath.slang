// The "det" tier: reciprocal, division, sqrt and reciprocal sqrt from
// + - * and bit operations only, no hardware / or sqrt.
//
// Contract of this tier (the "cr" tier in bx_softmath gives correctly
// rounded results instead):
//  * every input bit pattern gives the same output bits on every device that
//    follows the rules (NoContraction, -fp-mode precise): all float
//    operations act on significands in [1, 4) and seeds in (0.5, 1], so no
//    operand or result is ever subnormal, and exponents are assembled with
//    integer arithmetic;
//  * results are NOT correctly rounded; the maximum error over all 2^32
//    inputs is in REPORT.md (round 4) and in the table in RULES.md §4;
//  * subnormal inputs count as zero; results below 2^-126 are +-0 and above
//    the float range +-inf; NaN in -> 0x7FC00000.
//
// Seeds are degree-2 minimax polynomials (relative error 2^-6.6 for 1/m on
// [1, 2), 2^-8.3 for 1/sqrt(m) on [1, 2) and [2, 4)), followed by two Newton
// steps in a fixed order. Mirror: src/BitExact/Cpu/DetMath.cs.
module bx_detmath;

static const uint SIGN = 0x80000000u;
static const uint MANT = 0x007FFFFFu;
static const uint QNAN = 0x7FC00000u;
static const uint INFB = 0x7F800000u;

// 1/m for m in [1, 2); result in (0.5, 1]. Also the reciprocal estimate of
// bx_softmath's softDivDet (detRcpSignificand).
// The degree-2 seed alone (relative error 2^-6.6); softDivFast's estimate
// adds one Newton step to it (round 14).
public float detRcpSeed(float m) { return asfloat(0x4007C1F0u) + m * (asfloat(0xBFBA2E8Cu) + m * asfloat(0x3EA57EB5u)); }

float rcpCore(float m)
{
    float y = detRcpSeed(m);
    y = y * (2.0f - m * y);
    y = y * (2.0f - m * y);
    return y;
}

public float detRcpSignificand(float m) { return rcpCore(m); }

// 1/sqrt(m) for m in [1, 4) (odd: m in [2, 4)).
float rsqrtCore(float m, bool odd)
{
    float c0 = odd ? asfloat(0x3F8EF8FDu) : asfloat(0x3FCA319Du);
    float c1 = odd ? asfloat(0xBE843CBAu) : asfloat(0xBF3B02FDu);
    float c2 = odd ? asfloat(0x3CD5DFDDu) : asfloat(0x3E173B6Au);
    float y = c0 + m * (c1 + m * c2);
    float hm = 0.5f * m;
    y = y * (1.5f - hm * (y * y));
    y = y * (1.5f - hm * (y * y));
    return y;
}

// sign | value with biased exponent re and the significand bits of v (v in [0.5, 4)).
uint assemble(uint s, float v, int scale)
{
    uint vb = asuint(v);
    int re = int(vb >> 23u) + scale;
    if (re <= 0)
        return s;                                       // below 2^-126: +-0 by design
    if (re >= 255)
        return s | INFB;
    return s | (uint(re) << 23u) | (vb & MANT);
}

public uint detRcpBits(uint b)
{
    uint s = b & SIGN, eb = (b >> 23u) & 0xFFu;
    if (eb == 255u)
        return (b & MANT) != 0u ? QNAN : s;             // 1/inf = 0
    if (eb == 0u)
        return s | INFB;                                // 1/0 (and subnormal) = inf
    float y = rcpCore(asfloat(0x3F800000u | (b & MANT)));
    return assemble(s, y, 127 - int(eb));
}

public uint detDivBits(uint a, uint b)
{
    uint s = (a ^ b) & SIGN;
    uint ea = (a >> 23u) & 0xFFu, eb = (b >> 23u) & 0xFFu;
    bool na = ea == 255u && (a & MANT) != 0u, nb = eb == 255u && (b & MANT) != 0u;
    if (na || nb || (ea == 255u && eb == 255u) || (ea == 0u && eb == 0u))
        return QNAN;                                    // NaN, inf/inf, 0/0
    if (ea == 255u || eb == 0u)
        return s | INFB;
    if (ea == 0u || eb == 255u)
        return s;
    float q = asfloat(0x3F800000u | (a & MANT)) * rcpCore(asfloat(0x3F800000u | (b & MANT)));
    return assemble(s, q, int(ea) - int(eb));
}

uint sqrtImpl(uint x, bool reciprocal)
{
    uint s = x & SIGN, e = (x >> 23u) & 0xFFu;
    if (e == 255u)
        return (x & MANT) != 0u || s != 0u ? QNAN : (reciprocal ? 0u : INFB);
    if (e == 0u)
        return reciprocal ? s | INFB : s;               // +-0 and subnormals count as zero
    if (s != 0u)
        return QNAN;
    bool odd = (e & 1u) == 0u;                          // unbiased exponent e - 127 odd
    float m = asfloat((odd ? 0x40000000u : 0x3F800000u) | (x & MANT));
    int half = (int(e) - 127 - (odd ? 1 : 0)) / 2;     // exact: the numerator is even
    float y = rsqrtCore(m, odd);
    return reciprocal ? assemble(0u, y, -half) : assemble(0u, m * y, half);
}

public uint detSqrtBits(uint x) { return sqrtImpl(x, false); }
public uint detRsqrtBits(uint x) { return sqrtImpl(x, true); }

public float detRcp(float b) { return asfloat(detRcpBits(asuint(b))); }
public float detDiv(float a, float b) { return asfloat(detDivBits(asuint(a), asuint(b))); }
public float detSqrt(float x) { return asfloat(detSqrtBits(asuint(x))); }
public float detRsqrt(float x) { return asfloat(detRsqrtBits(asuint(x))); }
