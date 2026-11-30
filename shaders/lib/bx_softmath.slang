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
    return (q >> 1u) + 0x3F000000u + (uint(ue >> 1) << 23u); // unsigned shift: no C++ UB
}

public float softDiv(float a, float b)
{
    return asfloat(softDivBits(asuint(a), asuint(b)));
}

public float softSqrt(float a)
{
    return asfloat(softSqrtBits(asuint(a)));
}

// ------------------------------------------- fast exact division and sqrt
// "Hardware approximation + exact integer correction". Both operands are
// normalized in integer code to significands in [1, 2) (or [1, 4) for sqrt),
// so the hardware op always works on ordinary normal numbers inside the range
// where Vulkan bounds its error (2.5 ulp for division, 2 ulp-based for sqrt).
// The candidate significand is then checked with an exact integer remainder
// and moved by whole ulps until it is the correctly rounded one. The answer
// therefore does not depend on the device's approximation, only on its being
// within CORRECTION_STEPS ulps; anything else (and every special, subnormal
// operand or subnormal result) takes the slow integer path above. Results are identical to
// softDivBits / softSqrtBits for every input.
//
// Why the remainder fits in 32 bits: the true remainder is bounded by a few
// times the divisor significand (< 2^27), so computing it with wrapping
// 32-bit arithmetic gives its exact value.

static const int CORRECTION_STEPS = 1;

// Unpacks a finite non-zero value into a significand in [2^23, 2^24) and an
// unbiased exponent; normalizes subnormals.
void unpackNormalized(uint a, out uint m, out int e)
{
    int ea = int((a >> 23) & 0xFFu);
    m = a & MANT_MASK;
    if (ea == 0)
    {
        int s = 23 - int(firstbithigh(m));
        m <<= uint(s);
        ea = 1 - s;
    }
    else
        m |= HIDDEN;
    e = ea - 127;
}

// The only places where the library uses hardware division and sqrt. Their
// results are estimates that the callers correct exactly, so the SPIR-V audit
// (src/BitExact/SpirvAudit.cs) exempts exactly these two functions. Compiled
// with -DBX_AUDIT they are kept out of line so the exemption has a function
// to point at; otherwise they are inlined, because drivers honour the SPIR-V
// DontInline control and a real call costs a lot (NVIDIA: softDivFast x3.7).
#ifdef BX_AUDIT
#define BX_ESTIMATE [noinline]
#else
#define BX_ESTIMATE
#endif
BX_ESTIMATE
public float hwDivEstimate(float a, float b) { return a / b; }
// (slangc inlines a function whose body is a single intrinsic call even with
// [noinline]; the no-op bit round trip prevents that.)
BX_ESTIMATE
public float hwSqrtEstimate(float x) { return asfloat(asuint(sqrt(x)) | 0u); }

public uint softDivFastBits(uint a, uint b)
{
    uint path;
    return softDivFastPath(a, b, path);
}

// path: 0 = fast path, 1 = special/subnormal (slow path by design),
// 2 = the hardware estimate was more than CORRECTION_STEPS ulps off.
public uint softDivFastPath(uint a, uint b, out uint path)
{
    path = 1u;
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    // One unsigned test per operand: zero/subnormal (0) and inf/NaN (255) go
    // to the slow path, which handles them exactly.
    if (ea - 1u >= 254u || eb - 1u >= 254u)
        return softDivBits(a, b);
    uint fa = a & MANT_MASK, fb = b & MANT_MASK;
    bool lo = fa < fb;                                  // quotient significand < 1: use 2 * ma
    int exp = int(ea) - int(eb) + (lo ? 126 : 127);
    if (uint(exp - 1) >= 254u)
        return softDivBits(a, b);                       // subnormal or overflowing result
    uint num = (fa | HIDDEN) << (lo ? 1u : 0u);
    uint mb = fb | HIDDEN;

    // Estimate on operands in [1, 4) / [1, 2): always normal, inside the spec range.
    float q0 = hwDivEstimate(asfloat((lo ? 0x40000000u : 0x3F800000u) | fa), asfloat(0x3F800000u | fb));
    // Candidate significand straight from the bits: for q0 in [1, 2) this is
    // exactly q0 * 2^23; just outside that range it is off by at most one.
    uint q = asuint(q0) - 0x3F000000u;

    // r = num * 2^23 - q * mb, exact in wrapping 32-bit arithmetic.
    int m = int(mb);
    int r = int((num << 23u) - q * mb);
    for (int k = 0; k < CORRECTION_STEPS; k++)          // branchless one-ulp steps
    {
        int d = (2 * r > m ? 1 : 0) - (2 * r < -m ? 1 : 0);
        q += uint(d);
        r -= d * m;
    }
    // |2r| == m (an exact tie) is impossible: a quotient of two 24-bit
    // significands is never halfway between two 24-bit values.
    path = 2u;
    if (2 * r > m || 2 * r < -m)
        return softDivBits(a, b);                       // estimate was too far off
    path = 0u;
    return ((a ^ b) & SIGN_BIT) | ((uint(exp - 1) << 23) + q); // q == 2^24 carries into the exponent
}

// ---- Round 3: cheaper variants for callers that know their operands.
//
// softDivNormalBits: the contract is that a, b and a/b are normal (exponent
// field 1..254 for all three). No range tests; the rare estimate that is still
// off after the correction takes the exact slow path, so within the contract
// the result is the correctly rounded quotient on every device. Outside the
// contract the result is unspecified (but still the same on every device).
//
// The candidate is clamped to 24 bits so that compilers can use a 24-bit
// multiplier for the remainder (q * mb with both factors < 2^24); a quotient
// significand that rounds up to 2^24 is restored by the correction step.
// RCP selects the estimate: 0 = hardware division of the significands,
// 1 = significand times the hardware reciprocal (one more correction step).

public bool divInContract(uint a, uint b)
{
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    if (ea - 1u >= 254u || eb - 1u >= 254u)
        return false;
    int exp = int(ea) - int(eb) + ((a & MANT_MASK) < (b & MANT_MASK) ? 126 : 127);
    return uint(exp - 1) < 254u;
}

// A narrower band for residual-based float methods (Dekker, Markstein): the
// exponents of a, b and a/b in [-100, 100], so that the residual a - q*b
// (about 2^-24 |a|) and the splitting products stay far from subnormals and
// overflow on every device.
public bool divInSafeBand(uint a, uint b)
{
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    if (ea - 27u > 200u || eb - 27u > 200u)
        return false;
    int exp = int(ea) - int(eb) + ((a & MANT_MASK) < (b & MANT_MASK) ? 126 : 127);
    return uint(exp - 27) <= 200u;
}

uint softDivNormalImpl<let RCP : int, let STEPS : int>(uint a, uint b, out uint path)
{
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    uint fa = a & MANT_MASK, fb = b & MANT_MASK;
    bool lo = fa < fb;
    uint num = (fa | HIDDEN) << (lo ? 1u : 0u);
    uint mb = fb | HIDDEN;
    float n0 = asfloat((lo ? 0x40000000u : 0x3F800000u) | fa);
    float d0 = asfloat(0x3F800000u | fb);
    float q0 = RCP != 0 ? n0 * hwDivEstimate(1.0f, d0) : hwDivEstimate(n0, d0);
    uint q = min(asuint(q0) - 0x3F000000u, 0x00FFFFFFu);
    int m = int(mb);
    int r = int((num << 23u) - q * mb);
    [ForceUnroll]
    for (int k = 0; k < STEPS; k++)
    {
        int d = (2 * r > m ? 1 : 0) - (2 * r < -m ? 1 : 0);
        q += uint(d);
        r -= d * m;
    }
    path = 0u;
    if (2 * r > m || 2 * r < -m)
    {
        path = 2u;
        return softDivBits(a, b);
    }
    uint e = (ea - eb) + (lo ? 125u : 126u);            // biased exponent - 1, wraps like the int version
    return ((a ^ b) & SIGN_BIT) | ((e << 23) + q);
}

public uint softDivNormalBits(uint a, uint b) { uint p; return softDivNormalImpl<0, 1>(a, b, p); }
public uint softDivNormalPath(uint a, uint b, out uint path) { return softDivNormalImpl<0, 1>(a, b, path); }
public uint softDivRcpBits(uint a, uint b) { uint p; return softDivNormalImpl<1, 2>(a, b, p); }
public uint softDivRcpPath(uint a, uint b, out uint path) { return softDivNormalImpl<1, 2>(a, b, path); }
public float softDivNormal(float a, float b) { return asfloat(softDivNormalBits(asuint(a), asuint(b))); }
public float softDivRcp(float a, float b) { return asfloat(softDivRcpBits(asuint(a), asuint(b))); }

// ---- Round 4: correctly rounded division from a float-only residual
// (Dekker's exact product, no FMA, no integer multiply). Candidate for the
// "cr" tier; see RULES.md §4 for the argument and what is proven.
//
// Band: exponents of a, b and a/b in [-60, 60]. Then every partial product
// of the Veltkamp/Dekker scheme is >= 2^-107 and <= 2^74, i.e. normal, so
// the product q*b = p + e is exact on every device. Outside the band, and
// whenever the decision below is not clear-cut, the exact integer division
// runs instead. path: 0 decided in floats, 1 outside the band, 2 fallback.
public bool divInDekkerBand(uint a, uint b)
{
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    if (ea - 67u > 120u || eb - 67u > 120u)
        return false;
    int exp = int(ea) - int(eb) + ((a & MANT_MASK) < (b & MANT_MASK) ? 126 : 127);
    return uint(exp - 67) <= 120u;
}

public uint crDivDekkerPath(uint a, uint b, out uint path)
{
    path = 1u;
    if (!divInDekkerBand(a, b))
        return softDivFastBits(a, b);
    path = 2u;
    float fa = asfloat(a), fb = asfloat(b);
    float q = hwDivEstimate(fa, fb);                    // hardware estimate, any error up to the guard below
    uint qb = asuint(q);
    if ((qb & MANT_MASK) == 0u || ((qb >> 23) & 0xFFu) - 67u > 120u)
        return softDivBits(a, b);                       // power of two (uneven spacing) or out of the band
    // q*b = p + e exactly (Veltkamp split with 4097 = 2^12 + 1, Dekker product)
    float t = 4097.0f * q, qh = t - (t - q), ql = q - qh;
    float s = 4097.0f * fb, bh = s - (s - fb), bl = fb - bh;
    float p = q * fb;
    float e = ((qh * bh - p) + qh * bl + ql * bh) + ql * bl;
    float d = fa - p;                                   // exact (Sterbenz) when p is within a factor 2 of a
    if (!(abs(d) <= 0.25f * abs(fa)))
        return softDivBits(a, b);                       // estimate far off (or NaN): exact path
    float r = d - e;                                    // a - q*b with one rounding (relative 2^-24)
    // z > 0 means |a/b| > |q|. Half an ulp of q times |b| is exact.
    float z = ((a ^ b) & SIGN_BIT) != 0u ? -r : r;
    z = (b & SIGN_BIT) != 0u ? -z : z;                  // z = r * sign(b) * sign(q)
    float ub = asfloat((((qb >> 23) & 0xFFu) - 23u) << 23) * abs(fb);   // ulp(q) * |b|
    float hb = 0.5f * ub;
    float hi = hb * asfloat(0x3F800020u), lo = hb * asfloat(0x3F7FFFC0u); // hb * (1 +- 2^-18)
    uint e0 = qb >> 23;
    for (int k = 0; k < 3; k++)                         // the hardware is within 2.5 ulp: <= 3 steps
    {
        if (z > hi) { qb += 1u; z = z - ub; }
        else if (z < -hi) { qb -= 1u; z = z + ub; }
    }
    if ((qb >> 23) != e0 || (qb & MANT_MASK) == 0u || !(abs(z) < lo))
        return softDivBits(a, b);                       // binade changed, or too close to call
    path = 0u;
    return qb;
}

public uint crDivDekkerBits(uint a, uint b) { uint p; return crDivDekkerPath(a, b, p); }
public float crDivDekker(float a, float b) { return asfloat(crDivDekkerBits(asuint(a), asuint(b))); }

public uint softSqrtFastBits(uint a)
{
    uint path;
    return softSqrtFastPath(a, path);
}

public uint softSqrtFastPath(uint a, out uint path)
{
    path = 1u;
    uint e = a >> 23;                                   // includes the sign bit
    if (e - 1u >= 254u)                                 // zero, subnormal, inf, NaN, negative
        return (a & ABS_MASK) == 0u ? a : softSqrtBits(a);
    uint f = a & MANT_MASK;
    bool odd = (e & 1u) == 0u;                          // unbiased exponent e - 127 is odd
    uint rad = (f | HIDDEN) << (odd ? 1u : 0u);         // radicand significand, [2^23, 2^25)
    int half = (int(e) - 127 - (odd ? 1 : 0)) >> 1;

    float s0 = hwSqrtEstimate(asfloat((odd ? 0x40000000u : 0x3F800000u) | f)); // sqrt of [1, 4)
    uint s = asuint(s0) - 0x3F000000u;                  // candidate significand from the bits

    // Correctly rounded s satisfies -s < r <= s with r = rad * 2^23 - s^2
    // (a square root is never exactly halfway between two floats).
    int r = int((rad << 23u) - s * s);
    for (int k = 0; k < CORRECTION_STEPS; k++)
    {
        bool up = r > int(s), dn = r <= -int(s);
        r = up ? r - int(2u * s + 1u) : (dn ? r + int(2u * s - 1u) : r);
        s = up ? s + 1u : (dn ? s - 1u : s);
    }
    path = 2u;
    if (r > int(s) || r <= -int(s))
        return softSqrtBits(a);
    path = 0u;
    return (uint(half + 126) << 23) + s;
}

public float softDivFast(float a, float b)
{
    return asfloat(softDivFastBits(asuint(a), asuint(b)));
}

public float softSqrtFast(float a)
{
    return asfloat(softSqrtFastBits(asuint(a)));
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

// ------------------------------------------------ exp, log, atan2, pow
// Same approach as sin/exp2: polynomials from float add/sub/mul/floor plus
// integer bit manipulation. The only division is the correctly rounded
// softDivFast above, so every result is bit-exact. Subnormal intermediates
// are kept out by early-outs, and sign changes are done on the bits, never
// with float negation. Accuracy is measured, not proven (see RULES.md).

uint withSign(uint bits, uint sign) { return (bits & ABS_MASK) | sign; }

// e^x: x = n*ln2 + r with a two-part ln2 (the fdlibm expf split), Taylor
// degree 7 on |r| <= ln2/2, 2^n applied to the exponent bits. Results below
// 2^-126 flush to +0 by design, like softExp2.
public float softExp(float x)
{
    uint bx = asuint(x);
    uint ax = bx & ABS_MASK;
    if (ax > EXP_INF)
        return asfloat(QNAN);
    if (ax < 0x31800000u)
        return 1.0f;                     // |x| < 2^-28
    if (x > 89.0f)
        return asfloat(EXP_INF);
    if (x < -88.0f)
        return 0.0f;
    float n = floor(x * asfloat(0x3FB8AA3Bu) + 0.5f);
    float r = (x - n * asfloat(0x3F317200u)) - n * asfloat(0x35BFBE8Eu);
    float p = 1.0f + r * (1.0f + r * (0.5f + r * (asfloat(0x3E2AAAABu) + r * (asfloat(0x3D2AAAABu)
            + r * (asfloat(0x3C088889u) + r * (asfloat(0x3AB60B61u) + r * asfloat(0x39500D01u)))))));
    uint pb = asuint(p);
    int ef = int((pb >> 23) & 0xFFu) + int(n);
    if (ef <= 0)
        return 0.0f;
    if (ef >= 255)
        return asfloat(EXP_INF);
    return asfloat((pb & MANT_MASK) | (uint(ef) << 23));
}

// ln(1+f) for f in [sqrt(1/2)-1, sqrt(2)-1], the fdlibm logf scheme:
// s = f/(2+f), ln(1+f) = f - (f^2/2 - s(f^2/2 + R(s^2))).
float log1pReduced(float f, out float hfsq, out float sR)
{
    float s = softDivFast(f, 2.0f + f);
    float z = s * s;
    float w = z * z;
    float t1 = w * (asfloat(0x3ECCCE13u) + w * asfloat(0x3E789E26u));
    float t2 = z * (asfloat(0x3F2AAAAAu) + w * asfloat(0x3E91E9EEu));
    hfsq = 0.5f * (f * f);
    sR = s * (hfsq + (t2 + t1));
    return f - (hfsq - sR);
}

// Splits a positive finite x into k (integer exponent) and f with
// x = 2^k * (1 + f), 1 + f in [sqrt(1/2), sqrt(2)). Integer code only, so a
// subnormal x never reaches a float op.
void logReduce(uint a, out float k, out float f)
{
    uint m;
    int e;
    unpackNormalized(a, m, e);
    float fm = asfloat(0x3F800000u | (m & MANT_MASK)); // [1, 2)
    if (m >= 0x00B504F3u)
    {
        fm = fm * 0.5f;                                 // [sqrt(1/2), 1)
        e += 1;
    }
    k = float(e);
    f = fm - 1.0f;                                      // exact (Sterbenz)
}

// Special cases shared by log and log2. Returns true and sets r if handled.
bool logSpecial(uint a, out float r)
{
    r = 0.0f;
    if ((a & ABS_MASK) > EXP_INF) { r = asfloat(QNAN); return true; }
    if ((a & ABS_MASK) == 0u) { r = asfloat(0xFF800000u); return true; } // -inf
    if ((a & SIGN_BIT) != 0u) { r = asfloat(QNAN); return true; }
    if (a == EXP_INF) { r = asfloat(EXP_INF); return true; }
    return false;
}

public float softLogRational(float x)
{
    float r;
    if (logSpecial(asuint(x), r))
        return r;
    float k, f, hfsq, sR;
    logReduce(asuint(x), k, f);
    log1pReduced(f, hfsq, sR);
    // fdlibm combination: k*ln2_hi is exact, small terms are added first.
    return k * asfloat(0x3F317180u) - ((hfsq - (sR + k * asfloat(0x3717F7D1u))) - f);
}

public float softLog2Rational(float x)
{
    float r;
    if (logSpecial(asuint(x), r))
        return r;
    float k, f, hfsq, sR;
    logReduce(asuint(x), k, f);
    float l = log1pReduced(f, hfsq, sR);                // ln(1 + f)
    return k + l * asfloat(0x3FB8AA3Bu);
}


// ---- Round 4: log, log2 and pow by table reduction, no division.
//
// x = 2^k * m, m in [1, 2); the top 6 bits of m pick m_i (cell midpoint, but
// exactly 1 and 2 at the two ends so that log x near 1 has no cancellation).
// d = m - m_i is exact (Sterbenz) and r = d * c_i with c_i = RN(1/m_i) has a
// relative error of about 2^-23, small because |r| <= 1/64. Cells with
// m >= 1.42 use m/2 and k + 1, so the table value log(m_i/2) is small where x
// is just below a power of two. log(m_i) and log2(m_i) are stored as float
// pairs (hi, lo). log1p(r) is the degree-5 Taylor polynomial.
static const uint LOG_M[64] = {
    0x3F800000u, 0x3F830000u, 0x3F850000u, 0x3F870000u, 0x3F890000u, 0x3F8B0000u, 0x3F8D0000u, 0x3F8F0000u,
    0x3F910000u, 0x3F930000u, 0x3F950000u, 0x3F970000u, 0x3F990000u, 0x3F9B0000u, 0x3F9D0000u, 0x3F9F0000u,
    0x3FA10000u, 0x3FA30000u, 0x3FA50000u, 0x3FA70000u, 0x3FA90000u, 0x3FAB0000u, 0x3FAD0000u, 0x3FAF0000u,
    0x3FB10000u, 0x3FB30000u, 0x3FB50000u, 0x3FB70000u, 0x3FB90000u, 0x3FBB0000u, 0x3FBD0000u, 0x3FBF0000u,
    0x3FC10000u, 0x3FC30000u, 0x3FC50000u, 0x3FC70000u, 0x3FC90000u, 0x3FCB0000u, 0x3FCD0000u, 0x3FCF0000u,
    0x3FD10000u, 0x3FD30000u, 0x3FD50000u, 0x3FD70000u, 0x3FD90000u, 0x3FDB0000u, 0x3FDD0000u, 0x3FDF0000u,
    0x3FE10000u, 0x3FE30000u, 0x3FE50000u, 0x3FE70000u, 0x3FE90000u, 0x3FEB0000u, 0x3FED0000u, 0x3FEF0000u,
    0x3FF10000u, 0x3FF30000u, 0x3FF50000u, 0x3FF70000u, 0x3FF90000u, 0x3FFB0000u, 0x3FFD0000u, 0x40000000u
};
static const uint LOG_C[64] = {
    0x3F800000u, 0x3F7A232Du, 0x3F76603Eu, 0x3F72B9D6u, 0x3F6F2EB7u, 0x3F6BBDB3u, 0x3F6865ACu, 0x3F652598u,
    0x3F61FC78u, 0x3F5EE95Cu, 0x3F5BEB62u, 0x3F5901B2u, 0x3F562B81u, 0x3F53680Du, 0x3F50B6A0u, 0x3F4E168Au,
    0x3F4B8728u, 0x3F4907DAu, 0x3F46980Cu, 0x3F443730u, 0x3F41E4BCu, 0x3F3FA030u, 0x3F3D6910u, 0x3F3B3EE7u,
    0x3F392144u, 0x3F370FBBu, 0x3F3509E7u, 0x3F330F63u, 0x3F311FD4u, 0x3F2F3ADEu, 0x3F2D602Bu, 0x3F2B8F6Au,
    0x3F29C84Au, 0x3F280A81u, 0x3F2655C4u, 0x3F24A9CFu, 0x3F23065Eu, 0x3F216B31u, 0x3F1FD80Au, 0x3F1E4CADu,
    0x3F1CC8E1u, 0x3F1B4C70u, 0x3F19D723u, 0x3F1868C8u, 0x3F17012Eu, 0x3F15A025u, 0x3F144581u, 0x3F12F114u,
    0x3F11A2B4u, 0x3F105A38u, 0x3F0F177Au, 0x3F0DDA52u, 0x3F0CA29Cu, 0x3F0B7034u, 0x3F0A42F8u, 0x3F091AC7u,
    0x3F07F781u, 0x3F06D905u, 0x3F05BF37u, 0x3F04A9FAu, 0x3F039930u, 0x3F028CC0u, 0x3F01848Eu, 0x3F000000u
};
static const uint LOG_TH[64] = {
    0x00000000u, 0x3CBDC8D8u, 0x3D1CF43Eu, 0x3D5A16ECu, 0x3D8B29B7u, 0x3DA8D83Au, 0x3DC61A2Fu, 0x3DE2F2A4u,
    0x3DFF648Au, 0x3E0DB957u, 0x3E1B8FE1u, 0x3E29372Fu, 0x3E36B07Fu, 0x3E43FD03u, 0x3E511DE1u, 0x3E5E1434u,
    0x3E6AE10Bu, 0x3E77856Eu, 0x3E82012Du, 0x3E882C60u, 0x3E8E44C6u, 0x3E944AD1u, 0x3E9A3EEDu, 0x3EA02184u,
    0x3EA5F2FDu, 0x3EABB3B9u, 0x3EB16418u, 0xBEABDFBBu, 0xBEA64F05u, 0xBEA0CDA1u, 0xBE9B5B3Cu, 0xBE95F784u,
    0xBE90A22Bu, 0xBE8B5AE6u, 0xBE86216Bu, 0xBE80F573u, 0xBE77AD6Fu, 0xBE6D89EEu, 0xBE637FDEu, 0xBE598EC3u,
    0xBE4FB620u, 0xBE45F57Fu, 0xBE3C4C6Cu, 0xBE32BA76u, 0xBE293F2Fu, 0xBE1FDA2Du, 0xBE168B08u, 0xBE0D515Cu,
    0xBE042CC6u, 0xBDF639CCu, 0xBDE442C0u, 0xBDD273B2u, 0xBDC0CBF1u, 0xBDAF4AD2u, 0xBD9DEFADu, 0xBD8CB9DFu,
    0xBD77518Eu, 0xBD557797u, 0xBD33E4A8u, 0xBD129799u, 0xBCE31E97u, 0xBCA19549u, 0xBC412245u, 0x00000000u
};
static const uint LOG_TL[64] = {
    0x00000000u, 0x2FFAB623u, 0xB0402854u, 0xB0EE68E4u, 0x316A37AEu, 0xAF79E7C1u, 0xB11CE64Eu, 0x3175BC74u,
    0xB1624154u, 0xB1AD0986u, 0x2E747BA0u, 0x30E86D0Eu, 0x31633A44u, 0x31241922u, 0xAE6A54E8u, 0xB1BD2733u,
    0x31B4FBB9u, 0x31BDC593u, 0xB234B2FCu, 0xB1CA36A5u, 0x30B4CCFEu, 0xB2421796u, 0xB1ACF055u, 0x31D0D4FCu,
    0xB2288876u, 0xB20BAA59u, 0xB2546387u, 0x324372E0u, 0x30F469E2u, 0xB1757A32u, 0x32141EEFu, 0x3148DB2Bu,
    0xB250EB8Du, 0xB23ACFB7u, 0xB1EC2C5Cu, 0x321D9397u, 0xB11B9FFDu, 0x31F2B76Cu, 0xB15E01EEu, 0x318A431Cu,
    0xB16112CCu, 0xB1B38FE9u, 0xB128898Eu, 0x3039F663u, 0xB11436B2u, 0xB133251Au, 0xB1C86814u, 0x306E046Bu,
    0x31A61C60u, 0xB0428448u, 0xAFDE2592u, 0xAF31BC38u, 0xB1740E3Fu, 0xB159791Du, 0xB0FA3DCCu, 0x316B9AAAu,
    0xAC570F80u, 0x30F04EF0u, 0x30D2B44Au, 0xB0F8D184u, 0xB0414AAFu, 0xAFB30198u, 0xAEE228AAu, 0x00000000u
};
static const uint LOG2_TH[64] = {
    0x00000000u, 0x3D08E68Fu, 0x3D626FD6u, 0x3D9D517Fu, 0x3DC8C50Bu, 0x3DF39761u, 0x3E0EE68Du, 0x3E23B550u,
    0x3E383A17u, 0x3E4C76E8u, 0x3E606DB6u, 0x3E74205Fu, 0x3E83C857u, 0x3E8D602Eu, 0x3E96D888u, 0x3EA03232u,
    0x3EA96DF0u, 0x3EB28C7Fu, 0x3EBB8E96u, 0x3EC474E4u, 0x3ECD4012u, 0x3ED5F0C4u, 0x3EDE8797u, 0x3EE70525u,
    0x3EEF69FFu, 0x3EF7B6B4u, 0x3EFFEBCDu, 0xBEF7F631u, 0xBEEFEEC5u, 0xBEE7FD73u, 0xBEE021C3u, 0xBED85B40u,
    0xBED0A979u, 0xBEC90C00u, 0xBEC1826Du, 0xBEBA0C56u, 0xBEB2A95Au, 0xBEAB5917u, 0xBEA41B2Fu, 0xBE9CEF47u,
    0xBE95D506u, 0xBE8ECC16u, 0xBE87D424u, 0xBE80ECDEu, 0xBE742BEAu, 0xBE669E39u, 0xBE593012u, 0xBE4BE0E6u,
    0xBE3EB025u, 0xBE319D46u, 0xBE24A7C3u, 0xBE17CF19u, 0xBE0B12CAu, 0xBDFCE4AFu, 0xBDE3DA94u, 0xBDCB0658u,
    0xBDB26713u, 0xBD99FBE7u, 0xBD81C3F8u, 0xBD537CE2u, 0xBD23D504u, 0xBCE91D7Eu, 0xBC8B510Fu, 0x00000000u
};
static const uint LOG2_TL[64] = {
    0x00000000u, 0xB0AECCBFu, 0xB05EAA94u, 0xB036038Fu, 0x31646336u, 0xB16805A5u, 0xB18AAD48u, 0xB14F8116u,
    0xB1B10FD8u, 0x316FCE1Cu, 0x31DD94DFu, 0x3169CD4Au, 0xB189F9FFu, 0xB256E0F9u, 0xB16C9954u, 0xB19C9F77u,
    0xB16CDA53u, 0x318CEF75u, 0xB1B02098u, 0xB251F4DEu, 0xB1DC3B9Au, 0xB1D01C17u, 0x321E7903u, 0xB25C5A78u,
    0xB23BDC9Bu, 0xB24D71DEu, 0xB1AF800Du, 0x319FDC0Fu, 0x3129E475u, 0xB08D6896u, 0x31C3A04Au, 0x3230B97Fu,
    0x323D67E5u, 0xB2124DD4u, 0x3273EE03u, 0xB26BBF19u, 0xB2198627u, 0xB1D6AF1Du, 0xB1D2BAF3u, 0xB0AACFB8u,
    0xB152F87Bu, 0xB21D5270u, 0xAF8966A2u, 0x3141678Bu, 0x30B27B26u, 0x31D2CEEFu, 0xB197D534u, 0x31EC3814u,
    0x3193044Bu, 0x2FBC831Fu, 0xB0EE37CDu, 0xB1D5BFDDu, 0x31E79259u, 0x3078BBA7u, 0xB1370F1Cu, 0x30CA8907u,
    0xB1406715u, 0x2FF59853u, 0x3086AF2Cu, 0x308822CEu, 0x30CA88FBu, 0xAF92273Fu, 0xAF028291u, 0x00000000u
};

// r and p with log1p(r) ~ r + p, the index i, and the exponent k.
void logTable(uint a, out float r, out float p, out uint i, out float k)
{
    uint m;
    int e;
    unpackNormalized(a, m, e);
    uint f = m & MANT_MASK;
    i = f >> 17u;
    float d = asfloat(0x3F800000u | f) - asfloat(LOG_M[i]);   // exact
    r = d * asfloat(LOG_C[i]);
    p = (r * r) * (-0.5f + r * (asfloat(0x3EAAAAABu) + r * (-0.25f + r * asfloat(0x3E4CCCCDu))));
    k = float(e + (i >= 27u ? 1 : 0));
}

public float softLog(float x)
{
    float res;
    if (logSpecial(asuint(x), res))
        return res;
    float r, p, k;
    uint i;
    logTable(asuint(x), r, p, i, k);
    float small = ((k * asfloat(0x3717F7D1u) + asfloat(LOG_TL[i])) + p) + r;
    // k * ln2_hi is exact; Fast2Sum with it and log(m_i)_hi (|k ln2| >= |T| or k = 0)
    // so that only the last addition rounds a large value.
    float big = k * asfloat(0x3F317180u), th = asfloat(LOG_TH[i]);
    float hi = big + th;
    return hi + (((big - hi) + th) + small);
}

public float softLog2(float x)
{
    float res;
    if (logSpecial(asuint(x), res))
        return res;
    float r, p, k;
    uint i;
    logTable(asuint(x), r, p, i, k);
    float th = asfloat(LOG2_TH[i]);
    float hi = k + th;
    return hi + (((k - hi) + th) + (asfloat(LOG2_TL[i]) + (r + p) * asfloat(0x3FB8AA3Bu)));
}

// 2^(hi + lo) for |hi| < 200, |lo| small; below 2^-126 -> +0, overflow -> inf.
uint exp2DF(float hi, float lo)
{
    float n = floor(hi + 0.5f);
    float f = (hi - n) + lo;                            // hi - n is exact
    float q = 1.0f + f * (asfloat(0x3F317218u) + f * (asfloat(0x3E75FDF0u) + f * (asfloat(0x3D635847u)
            + f * (asfloat(0x3C1D955Bu) + f * (asfloat(0x3AAEC3FFu) + f * (asfloat(0x39218489u)
            + f * asfloat(0x377FE5FEu)))))));
    uint qb = asuint(q);
    int ef = int((qb >> 23) & 0xFFu) + int(n);
    if (ef <= 0)
        return 0u;
    if (ef >= 255)
        return EXP_INF;
    return (qb & MANT_MASK) | (uint(ef) << 23);
}

// |x|^y for positive finite |x| (bits ax) and finite y, through
// log2|x| = Lhi + Llo and y * Lhi = P + E (Dekker's exact product).
uint powCore(uint ax, float y)
{
    float r, p, k;
    uint i;
    logTable(ax, r, p, i, k);
    float th = asfloat(LOG2_TH[i]);
    float lhi = k + th;
    float llo = ((k - lhi) + th) + (asfloat(LOG2_TL[i]) + (r + p) * asfloat(0x3FB8AA3Bu)); // Fast2Sum: |k| >= |th| or k = 0
    float P = y * lhi;
    if (!(abs(P) < 200.0f))
        return ((asuint(P) & SIGN_BIT) != 0u) ? 0u : EXP_INF;
    // Exact error of y * lhi, only where every partial product stays normal.
    uint ey = (asuint(y) >> 23) & 0xFFu, el = (asuint(lhi) >> 23) & 0xFFu;
    float E = 0.0f;
    if (ey - 67u <= 120u && el - 67u <= 120u)
    {
        float t = 4097.0f * y, yh = t - (t - y), yl = y - yh;
        float u = 4097.0f * lhi, lh = u - (u - lhi), ll = lhi - lh;
        E = ((yh * lh - P) + yh * ll + yl * lh) + yl * ll;
    }
    return exp2DF(P, E + y * llo);
}

public float softPow(float x, float y) { return powImpl<1>(x, y); }
public float softPowRational(float x, float y) { return powImpl<0>(x, y); }

// atan(x): Cephes atanf reduction and polynomial.
public float softAtan(float x)
{
    uint bx = asuint(x);
    uint sign = bx & SIGN_BIT;
    uint ax = bx & ABS_MASK;
    if (ax > EXP_INF)
        return asfloat(QNAN);
    if (ax < 0x39800000u)
        return x;                                       // |x| < 2^-12: atan(x) rounds to x
    if (ax >= 0x4C000000u)
        return asfloat(withSign(0x3FC90FDBu, sign));    // |x| >= 2^25: pi/2
    float t = asfloat(ax);
    float y0 = 0.0f;
    if (ax > 0x401A827Au)                               // > tan(3pi/8)
    {
        y0 = asfloat(0x3FC90FDBu);
        t = asfloat(softDivFastBits(0xBF800000u, ax));  // -1/t
    }
    else if (ax > 0x3ED413CDu)                          // > tan(pi/8)
    {
        y0 = asfloat(0x3F490FDBu);
        t = softDivFast(t - 1.0f, t + 1.0f);
    }
    float z = t * t;
    float p = ((asfloat(0x3DA4F0D1u) * z + asfloat(0xBE0E1B85u)) * z + asfloat(0x3E4C925Fu)) * z + asfloat(0xBEAAAA2Au);
    float y = y0 + ((p * z) * t + t);
    return asfloat(withSign(asuint(y), sign));
}

// atan2(y, x) with the C99 special cases for zeros and infinities.
public float softAtan2(float y, float x)
{
    uint by = asuint(y), bx = asuint(x);
    uint sy = by & SIGN_BIT;
    uint ay = by & ABS_MASK, ax = bx & ABS_MASK;
    bool xneg = (bx & SIGN_BIT) != 0u;
    const uint PI = 0x40490FDBu, PIO2 = 0x3FC90FDBu, PIO4 = 0x3F490FDBu, PI3O4 = 0x4016CBE4u;
    if (ay > EXP_INF || ax > EXP_INF)
        return asfloat(QNAN);
    if (ay == 0u)
        return asfloat(xneg ? withSign(PI, sy) : sy);
    if (ax == 0u)
        return asfloat(withSign(PIO2, sy));
    if (ax == EXP_INF && ay == EXP_INF)
        return asfloat(withSign(xneg ? PI3O4 : PIO4, sy));
    if (ax == EXP_INF)
        return asfloat(xneg ? withSign(PI, sy) : sy);
    if (ay == EXP_INF)
        return asfloat(withSign(PIO2, sy));
    float r;
    if (ay <= ax)
        r = softAtan(asfloat(softDivFastBits(ay, ax)));            // ratio in (0, 1]
    else
        r = asfloat(PIO2) - softAtan(asfloat(softDivFastBits(ax, ay)));
    if (xneg)
        r = asfloat(PI) - r;
    return asfloat(withSign(asuint(r), sy));
}

// x^y = 2^(y * log2|x|) with C99-style special cases. Deterministic; the
// relative error grows with |y * log2 x| (see RULES.md).
float powImpl<let TABLE_POW : int>(float x, float y)
{
    uint bx = asuint(x), by = asuint(y);
    uint ax = bx & ABS_MASK, ay = by & ABS_MASK;
    if (ay == 0u || bx == 0x3F800000u)
        return 1.0f;                                    // pow(x, +-0) = pow(1, y) = 1
    if (ax > EXP_INF || ay > EXP_INF)
        return asfloat(QNAN);
    bool xneg = (bx & SIGN_BIT) != 0u;
    bool yneg = (by & SIGN_BIT) != 0u;
    if (ay < 0x00800000u)                               // subnormal y: x^y rounds to 1 for x > 0
        return (xneg && ax != 0u) ? asfloat(QNAN) : 1.0f;

    // Integer-ness and parity of y, decided on the bits.
    int ey = int(ay >> 23) - 127;
    bool yInt = ey >= 23 || (ey >= 0 && (ay & (MANT_MASK >> uint(ey))) == 0u);
    bool yOdd = yInt && ey >= 0 && ey <= 23 && ((((ay & MANT_MASK) | HIDDEN) >> uint(23 - ey)) & 1u) != 0u;

    if (ay == EXP_INF)
    {
        if (ax == 0x3F800000u)
            return 1.0f;                                // pow(-1, +-inf) = 1
        return ((ax > 0x3F800000u) != yneg) ? asfloat(EXP_INF) : 0.0f;
    }
    uint rsign = (xneg && yOdd) ? SIGN_BIT : 0u;
    if (ax == 0u)
        return asfloat((yneg ? EXP_INF : 0u) | rsign);
    if (ax == EXP_INF)
        return asfloat((yneg ? 0u : EXP_INF) | rsign);
    if (xneg && !yInt)
        return asfloat(QNAN);
    if (TABLE_POW == 0)
    {
        float t = y * softLog2Rational(asfloat(ax));
        return asfloat(withSign(asuint(softExp2(t)), rsign));
    }
    return asfloat(withSign(powCore(ax, y), rsign));
}
