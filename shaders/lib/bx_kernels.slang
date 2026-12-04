// bx_kernels: the per-element body of every test, benchmark, exhaustive and
// self-test kernel. shaders/kernels.slang wraps each one in a GPU compute entry
// point; shaders/cpu/bx_cpu.slang wraps the same functions in one CPU export,
// so the GPU kernels and the Slang-generated CPU reference share one source.
// The hand-written C# mirror is src/BitExact/Cpu/Kernels.cs.
module bx_kernels;
import bx_hash;
import bx_noise;
import bx_softmath;
import bx_detmath;
import bx_field;
__exported import bx_probe;

float f(uint bits) { return asfloat(bits); }
uint u(float x) { return asuint(x); }

// ------------------------------------------------------------------ tests

public uint4 kHash(uint4 v)
{
    uint3 h3 = pcg3d(v.xyz);
    return uint4(pcg(v.x), h3.x ^ h3.y, h3.z, pcg4d(v).w);
}

public uint4 kValue(uint4 v)
{
    return uint4(u(valueNoise2(f(v.x), f(v.y), v.w)), u(valueNoise3(f(v.x), f(v.y), f(v.z), v.w)), 0u, 0u);
}

public uint4 kGrad(uint4 v)
{
    return uint4(u(gradNoise2(f(v.x), f(v.y), v.w)), u(gradNoise3(f(v.x), f(v.y), f(v.z), v.w)), 0u, 0u);
}

public uint4 kFbm(uint4 v, uint octaves)
{
    return uint4(u(fbm3(f(v.x), f(v.y), f(v.z), v.w, octaves)), 0u, 0u, 0u);
}

// Expressions a compiler may contract into fma when NoContraction is absent.
public uint4 kMulAdd(uint4 v)
{
    float a = f(v.x), b = f(v.y), c = f(v.z), d = f(v.w);
    return uint4(u(a * b + c), u(a * b - c), u(a * b + c * d), u(c - a * b));
}

// Hardware ops that Vulkan does not require to be correctly rounded.
public uint4 kHwMath(uint4 v)
{
    return uint4(u(f(v.x) / f(v.y)), u(sqrt(f(v.x))), u(sin(f(v.z))), u(exp2(f(v.w))));
}

public uint4 kSoftMath(uint4 v)
{
    return uint4(softDivBits(v.x, v.y), softSqrtBits(v.x), u(softSin(f(v.z))), u(softExp2(f(v.w))));
}

// Signed integer division/remainder with negative operands, vs the safe helpers.
public uint4 kInt(uint4 v)
{
    int a = int(v.x), b = int(v.y);
    int bp = int(v.z); // strictly positive divisor
    return uint4(uint(a % b), uint(a / b), uint(floorMod(a, bp)), uint(floorDiv(a, bp)));
}

public uint4 kConvert(uint4 v)
{
    return uint4(u(float(int(v.x))), u(float(v.y)), uint(int(f(v.z))), u(floor(f(v.w))));
}

// Subnormal behaviour of plain float ops.
public uint4 kDenorm(uint4 v)
{
    float x = f(v.x), y = f(v.y);
    return uint4(u(x * y), u(x + y), u(x - y), u(floor(x)));
}

// Fast exact division and sqrt (must equal softDivBits / softSqrtBits).
public uint4 kSoftFast(uint4 v)
{
    return uint4(softDivFastBits(v.x, v.y), softSqrtFastBits(v.x), softDivFastBits(v.z, v.w), softSqrtFastBits(v.z));
}

// exp, log, atan2, pow.
public uint4 kTransc(uint4 v)
{
    return uint4(u(softExp(f(v.x))), u(softLog(f(v.y))), u(softAtan2(f(v.z), f(v.w))), u(softPow(f(v.y), f(v.z))));
}

// Round 4 comparison: table log2 and the round-2 rational log, log2 and pow.
public uint4 kLogCmp(uint4 v)
{
    return uint4(u(softLog2(f(v.y))), u(softLogRational(f(v.y))), u(softLog2Rational(f(v.y))), u(softPowRational(f(v.y), f(v.z))));
}

// Fixed-point noise. Input: x = cell x, y = cell y, z = frac x | frac y << 16,
// w = frac z | (cell z as a signed 16-bit value) << 16.
public uint4 kNoiseQ(uint4 v, uint octaves, uint seed)
{
    int cx = int(v.x), cy = int(v.y), cz = int(v.w) >> 16;
    uint fx = v.z & 0xFFFFu, fy = v.z >> 16u, fz = v.w & 0xFFFFu;
    return uint4(u(gradNoise3Q(cx, cy, cz, fx, fy, fz, seed)), u(valueNoise3Q(cx, cy, cz, fx, fy, fz, seed)),
                 u(fbm3Q(cx, cy, cz, fx, fy, fz, seed, octaves)), 0u);
}

// Float wrappers over the fixed-point functions, next to the plain float ones.
public uint4 kNoiseSafe(uint4 v, uint octaves)
{
    float x = f(v.x), y = f(v.y), z = f(v.z);
    return uint4(u(gradNoise3Safe(x, y, z, v.w)), u(fbm3Safe(x, y, z, v.w, octaves)),
                 u(gradNoise3(x, y, z, v.w)), u(fbm3(x, y, z, v.w, octaves)));
}

// Same operations in hardware, for the "unreliable" comparison.
public uint4 kTranscHw(uint4 v)
{
    return uint4(u(exp(f(v.x))), u(log(f(v.y))), u(atan2(f(v.z), f(v.w))), u(pow(f(v.y), f(v.z))));
}

// ------------------------------------------------------------- benchmarks
// Inputs come from the element index so no input buffer traffic is measured.
// Each runs a dependent chain of `iters` operations.

float benchA(uint i, uint seed) { return 1.0f + unitFloat(pcg(i ^ seed)); }                 // [1, 2)
float benchB(uint i, uint seed) { return 1.5f + unitFloat(pcg((i + 0x68E31DA4u) ^ seed)); } // [1.5, 2.5)

public uint4 bFbm(uint i, uint iters, uint seed)
{
    float x = unitFloat(pcg(i)) * 1024.0f;
    float y = unitFloat(pcg(i ^ 0x5bd1e995u)) * 1024.0f;
    float z = unitFloat(pcg(i + 0x27d4eb2fu)) * 64.0f;
    return uint4(u(fbm3(x, y, z, seed, iters)), 0u, 0u, 0u);
}

public uint4 bDivHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = a / (q + b); // divisor changes every step
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDiv(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bSqrtHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = sqrt(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bSqrtSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softSqrt(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bSinHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = sin(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bSinSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softSin(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bExp2Hw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = exp2(-q) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bExp2Soft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softExp2(-q) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bFbmQ(uint i, uint iters, uint seed)
{
    uint hx = pcg(i), hy = pcg(i ^ 0x5bd1e995u), hz = pcg(i + 0x27d4eb2fu);
    // Same coordinate ranges as bFbm: cells 0..1023 / 0..63 plus a 16-bit fraction.
    return uint4(u(fbm3Q(int(hx >> 22u), int(hy >> 22u), int(hz >> 26u), hx & 0xFFFFu, hy & 0xFFFFu, hz & 0xFFFFu, seed, iters)), 0u, 0u, 0u);
}

// Inputs of the noise exhaustive run (x_noiseq). bits = fx | fy << 16 (every
// pair of x and y fractions); fz is hashed, one input in 8 from {0, 1, 2,
// 0xFFFF}; cells and seed hashed.
public void noiseInput(uint bits, out int cx, out int cy, out int cz, out uint fx, out uint fy, out uint fz, out uint seed)
{
    uint h = pcg(bits);
    fx = bits & 0xFFFFu;
    fy = bits >> 16u;
    uint s = (h >> 16u) & 3u;
    fz = (h & 0x70000000u) == 0u ? (s == 3u ? 0xFFFFu : s) : (h & 0xFFFFu);
    cx = int(pcg(h ^ 0x68E31DA4u));
    cy = int(pcg(h + 0xB5297A4Du));
    cz = int(pcg(h ^ 0x1B56C4E9u));
    seed = pcg(h * 0x9E3779B9u);
}

// gradNoise3Q and a 2-octave fbm3Q (checked against the C# version that flushes
// after every operation).
public uint4 xNoiseQ(uint bits)
{
    int cx, cy, cz;
    uint fx, fy, fz, seed;
    noiseInput(bits, cx, cy, cz, fx, fy, fz, seed);
    return uint4(u(gradNoise3Q(cx, cy, cz, fx, fy, fz, seed)), u(fbm3Q(cx, cy, cz, fx, fy, fz, seed, 2u)), 0u, 0u);
}

public uint4 bDivFast(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivFast(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivNormal(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivNormal(a, q + b); // operands and quotients stay normal
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivDet(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivDet(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivNormalDet(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivNormalDet(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

// Round 15: softDivNormal's two candidate configurations, no slow path.
public uint4 bDivNormalEst<let EST : int, let STEPS : int>(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    uint p;
    for (uint k = 0u; k < iters; k++) q = asfloat(softDivNormalEstPath<EST, STEPS>(asuint(a), asuint(q + b), p));
    return uint4(u(q), 0u, 0u, 0u);
}

// Round 14: the hardware-estimate versions (the previous defaults).
public uint4 bDivFastHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivFastHw(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivNormalHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivNormalHw(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivRcp(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivRcp(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

// Diagnostics for the cost of exact division (not exact; timing only).
// MODE 0: unpack, hardware estimate on the significands, repack (no remainder)
// MODE 1: + exact remainder and one correction, no check / fallback
// MODE 2: MODE 1 with a 32-bit candidate (no 24-bit clamp)
// MODE 3: hardware a / b, then the same unpack/repack work on the result bits
uint divAblate<let MODE : int>(uint a, uint b)
{
    if (MODE == 3)
    {
        uint qb = asuint(asfloat(a) / asfloat(b));
        uint fa = a & 0x007FFFFFu, fb = b & 0x007FFFFFu;
        bool lo = fa < fb;
        uint e = (((a >> 23) & 0xFFu) - ((b >> 23) & 0xFFu)) + (lo ? 125u : 126u);
        return ((a ^ b) & 0x80000000u) | ((e << 23) + (qb & 0x00FFFFFFu));
    }
    uint ea = (a >> 23) & 0xFFu, eb = (b >> 23) & 0xFFu;
    uint fa = a & 0x007FFFFFu, fb = b & 0x007FFFFFu;
    bool lo = fa < fb;
    float n0 = asfloat((lo ? 0x40000000u : 0x3F800000u) | fa);
    float d0 = asfloat(0x3F800000u | fb);
    uint q = asuint(n0 / d0) - 0x3F000000u;
    if (MODE != 2) q = min(q, 0x00FFFFFFu);
    if (MODE >= 1)
    {
        uint num = (fa | 0x00800000u) << (lo ? 1u : 0u);
        uint mb = fb | 0x00800000u;
        int m = int(mb);
        int r = int((num << 23u) - q * mb);
        int d = (2 * r > m ? 1 : 0) - (2 * r < -m ? 1 : 0);
        q += uint(d);
    }
    uint e = (ea - eb) + (lo ? 125u : 126u);
    return ((a ^ b) & 0x80000000u) | ((e << 23) + q);
}

// MODE 4 sketch (timing first): hardware q = a / b, exact residual a - q*b
// with Dekker's product (Veltkamp splitting, no FMA), one correction step.
float divDekker(float a, float b)
{
    float q = a / b;
    float t = 4097.0f * q, qh = t - (t - q), ql = q - qh;
    float s = 4097.0f * b, bh = s - (s - b), bl = b - bh;
    float p = q * b;
    float e = ((qh * bh - p) + qh * bl + ql * bh) + ql * bl;
    float r = (a - p) - e;                              // a - q*b
    float hb = asfloat((asuint(q) & 0x7F800000u) - (24u << 23u)) * abs(b); // ulp(q)/2 * |b|
    float rs = asuint(b) >= 0x80000000u ? -r : r;       // residual in the direction of q's growth for b > 0
    int d = (rs > hb ? 1 : 0) - (rs < -hb ? 1 : 0);
    uint qb = asuint(q);
    return asfloat(qb + uint(asuint(q) >= 0x80000000u ? -d : d));
}

public uint4 dDivDekker(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = divDekker(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 dDiv<let MODE : int>(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = asfloat(divAblate<MODE>(asuint(a), asuint(q + b)));
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDivDekker(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = crDivDekker(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

// det tier chains
public uint4 bDetDiv(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = detDiv(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDetRcp(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = a * detRcp(q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDetSqrt(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = detSqrt(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bRsqrtHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = rsqrt(q + a) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bDetRsqrt(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = detRsqrt(q + a) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bSqrtFast(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softSqrtFast(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bExpHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = exp(-q) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bExpSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softExp(-q) + a;
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bLogHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = log(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bLogSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softLog(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bAtan2Hw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = atan2(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bAtan2Soft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softAtan2(a, q + b);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bPowHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = pow(a, q * 0.25f + 0.5f);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bPowSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softPow(a, q * 0.25f + 0.5f);
    return uint4(u(q), 0u, 0u, 0u);
}

// pow with a changing base (the log is not loop-invariant)
public uint4 bPowvHw(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = pow(q * 0.5f + a, 0.75f);
    return uint4(u(q), 0u, 0u, 0u);
}
public uint4 bPowvSoft(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softPow(q * 0.5f + a, 0.75f);
    return uint4(u(q), 0u, 0u, 0u);
}
public uint4 bPowvRat(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softPowRational(q * 0.5f + a, 0.75f);
    return uint4(u(q), 0u, 0u, 0u);
}

// round-2 versions (division inside log), for comparison
public uint4 bLogRat(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softLogRational(q + a);
    return uint4(u(q), 0u, 0u, 0u);
}

public uint4 bPowRat(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softPowRational(a, q * 0.25f + 0.5f);
    return uint4(u(q), 0u, 0u, 0u);
}

// ------------------------------------------------------------- exhaustive

public uint4 xUnary(uint bits)
{
    return uint4(softSqrtBits(bits), u(sqrt(f(bits))), u(softSin(f(bits))), u(softExp2(f(bits))));
}

// Every bit pattern as dividend and, separately, as divisor (the other operand
// hashed), plus every bit pattern through sqrt.
public uint4 xFast(uint bits)
{
    uint p0, p1, p2;
    uint d0 = softDivFastPath(bits, pcg(bits), p0);
    uint d1 = softDivFastPath(pcg(bits ^ 0x9E3779B9u), bits, p1);
    uint s0 = softSqrtFastPath(bits, p2);
    return uint4(d0, d1, s0, p0 | (p1 << 2u) | (p2 << 4u)); // w: which path each took (diagnostic)
}

// The divisions without hardware division (softDivDet, softDivNormalDet) on
// every bit pattern as dividend and as divisor (other operand hashed);
// w = paths of the first three lanes (diagnostic).
public uint4 xDivDet(uint bits)
{
    uint a1 = pcg(bits ^ 0x9E3779B9u), p0, p1, p2 = 1u;
    uint d0 = softDivDetPath(bits, pcg(bits), p0);
    uint d1 = softDivDetPath(a1, bits, p1);
    uint n0 = divInContract(bits, pcg(bits)) ? softDivNormalDetPath(bits, pcg(bits), p2) : 0u;
    return uint4(d0, d1, n0, p0 | (p1 << 2u) | (p2 << 4u));
}

// Round 14: the hardware-estimate versions (softDivFastHw, softDivNormalHw),
// laid out like xDivDet.
public uint4 xFastHw(uint bits)
{
    uint a1 = pcg(bits ^ 0x9E3779B9u), p0, p1, p2 = 1u;
    uint d0 = softDivFastHwPath(bits, pcg(bits), p0);
    uint d1 = softDivFastHwPath(a1, bits, p1);
    uint n0 = divInContract(bits, pcg(bits)) ? softDivNormalHwPath(bits, pcg(bits), p2) : 0u;
    return uint4(d0, d1, n0, p0 | (p1 << 2u) | (p2 << 4u));
}

// Round 15: softDivNormal without the slow path, both configurations (EST 2
// with one correction step, EST 3 with two) on every bit pattern as dividend
// and as divisor; 0 outside the contract. An input that needed the slow path
// would show as a mismatch.
public uint4 xDivN2(uint bits)
{
    uint a0 = bits, b0 = pcg(bits), a1 = pcg(bits ^ 0x9E3779B9u), b1 = bits;
    bool c0 = divInContract(a0, b0), c1 = divInContract(a1, b1);
    uint p;
    uint e0 = c0 ? softDivNormalEstPath<2, 1>(a0, b0, p) : 0u;
    uint e1 = c1 ? softDivNormalEstPath<2, 1>(a1, b1, p) : 0u;
    uint f0 = c0 ? softDivNormalEstPath<3, 2>(a0, b0, p) : 0u;
    uint f1 = c1 ? softDivNormalEstPath<3, 2>(a1, b1, p) : 0u;
    return uint4(e0, e1, f0, f1);
}

// The contract variants on every bit pattern as dividend / divisor (other
// operand hashed); 0 where the operands are outside the contract.
public uint4 xDivN(uint bits)
{
    uint a0 = bits, b0 = pcg(bits), a1 = pcg(bits ^ 0x9E3779B9u), b1 = bits;
    bool c0 = divInContract(a0, b0), c1 = divInContract(a1, b1);
    uint p0, p1, p2, p3;
    uint n0 = c0 ? softDivNormalPath(a0, b0, p0) : 0u;
    uint n1 = c1 ? softDivNormalPath(a1, b1, p1) : 0u;
    uint r0 = c0 ? softDivRcpPath(a0, b0, p2) : 0u;
    uint r1 = c1 ? softDivRcpPath(a1, b1, p3) : 0u;
    return uint4(n0, n1, r0, r1);
}

// det tier on every bit pattern: 1/x, sqrt x, 1/sqrt x, x / h.
public uint4 xDet(uint bits)
{
    return uint4(detRcpBits(bits), detSqrtBits(bits), detRsqrtBits(bits), detDivBits(bits, pcg(bits)));
}

// h / x (det), and the Dekker division with x as dividend and as divisor;
// w = paths of the two Dekker lanes (diagnostic).
public uint4 xDet2(uint bits)
{
    uint p0, p1;
    uint h = pcg(bits ^ 0x9E3779B9u);
    uint d0 = crDivDekkerPath(bits, pcg(bits), p0);
    uint d1 = crDivDekkerPath(h, bits, p1);
    return uint4(detDivBits(h, bits), d0, d1, p0 | (p1 << 2u));
}

// Every bit pattern through exp and log; atan2 and pow with the second operand
// hashed (half random bits, half a moderate value).
public uint4 xTransc(uint bits)
{
    uint h = pcg(bits ^ 0x85EBCA6Bu);
    float second = (h & 1u) != 0u ? f(h) : unitFloat(h) * 16.0f - 8.0f;
    return uint4(u(softExp(f(bits))), u(softLog(f(bits))), u(softAtan2(f(bits), second)), u(softPow(f(bits), second)));
}

// self-test: kProbe is in bx_probe (library)

// ---- Integer fields (bx_field), round 12.
// Sample points: even inputs walk a dense 512 x 512 x 1024 block around the
// origin (bits 1..), odd inputs are hashed points anywhere in the int range,
// with hashed seeds.
public int3 fieldPoint(uint bits, out uint seed)
{
    uint b = bits >> 1u;
    if ((bits & 1u) == 0u)
    {
        seed = 0x5EED0000u;
        return int3(int(b & 511u) - 256, int((b >> 9u) & 511u) - 256, int((b >> 18u) & 1023u) - 512);
    }
    uint3 h = pcg3d(uint3(bits, 0x9E3779B9u, 0x85EBCA6Bu));
    seed = pcg(bits ^ 0x1234567u);
    return int3(h);
}

public uint fieldWorleyWord(BxWorley w) { return pcg(w.d1 ^ pcg(w.d2 ^ pcg(w.id ^ uint(w.f.x) ^ (uint(w.f.y) << 11u) ^ (uint(w.f.z) << 22u)))); }

// The four examples with cores and sheets.
public uint4 xFieldA(uint bits)
{
    uint seed;
    int3 p = fieldPoint(bits, seed);
    return uint4(bxExampleParting(p, seed), bxExampleNodules(p, seed), bxExamplePebbles(p, seed), bxExampleVein(p, seed));
}

// The two layered examples and two primitives on their own.
public uint4 xFieldB(uint bits)
{
    uint seed;
    int3 p = fieldPoint(bits, seed);
    BxWorley w = bxWorley3(p, 5u, uint3(3u, 7u, 2u), seed);
    return uint4(bxExampleLenses(p, seed), bxExampleLog(p, seed), bxValueFbm3(p, 6u, 3u, seed), fieldWorleyWord(w));
}

// Bench: iters evaluations per thread of example `kind` at the cells of a
// 1024 x 1024 face (one per thread) at depths z = 0, 1, ...; the xor of the
// results is written so nothing is dropped.
public uint4 bField<let kind : uint>(uint i, uint iters, uint seed)
{
    int x = int(i & 1023u), y = int((i >> 10u) & 1023u);
    uint acc = 0u;
    for (uint k = 0u; k < iters; k++)
    {
        int3 p = int3(x, y, int(k + (i >> 20u) * 1024u));
        uint v;
        if (kind == 0u) v = bxExampleParting(p, seed);
        else if (kind == 1u) v = bxExampleNodules(p, seed);
        else if (kind == 2u) v = bxExamplePebbles(p, seed);
        else if (kind == 3u) v = bxExampleVein(p, seed);
        else if (kind == 4u) v = bxExampleLenses(p, seed);
        else if (kind == 5u) v = bxExampleLog(p, seed);
        else if (kind == 6u) v = bxValueNoise3(p, 4u, seed);
        else v = bxWorley3(p, 3u, uint3(1u, 1u, 1u), seed).d1;
        acc ^= v + k;
    }
    return uint4(acc, 0u, 0u, 0u);
}