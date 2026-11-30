// bx_kernels: the per-element body of every test, benchmark, exhaustive and
// self-test kernel. shaders/kernels.slang wraps each one in a GPU compute entry
// point; shaders/cpu/bx_cpu.slang wraps the same functions in one CPU export,
// so the GPU kernels and the Slang-generated CPU reference share one source.
// The hand-written C# mirror is src/BitExact/Cpu/Kernels.cs.
module bx_kernels;
import bx_hash;
import bx_noise;
import bx_softmath;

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

public uint4 bDivFast(uint i, uint iters, uint seed)
{
    float a = benchA(i, seed), b = benchB(i, seed), q = a;
    for (uint k = 0u; k < iters; k++) q = softDivFast(a, q + b);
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

// Every bit pattern through exp and log; atan2 and pow with the second operand
// hashed (half random bits, half a moderate value).
public uint4 xTransc(uint bits)
{
    uint h = pcg(bits ^ 0x85EBCA6Bu);
    float second = (h & 1u) != 0u ? f(h) : unitFloat(h) * 16.0f - 8.0f;
    return uint4(u(softExp(f(bits))), u(softLog(f(bits))), u(softAtan2(f(bits), second)), u(softPow(f(bits), second)));
}

// ------------------------------------------------------------- self-test

public uint4 kProbe(uint4 v)
{
    float a = f(v.x), b = f(v.y), c = f(v.z);
    uint mix = softDivBits(v.x, v.y) ^ (softSqrtBits(v.y) * 3u) ^ (u(softSin(c)) * 5u) ^ (u(softExp2(a * 0.25f)) * 7u)
             ^ (softDivFastBits(v.y, v.x) * 11u) ^ (softSqrtFastBits(v.z) * 13u);
    float q = gradNoise3Q(int(v.w), int(v.x), int(v.y >> 16u), v.z & 0xFFFFu, v.z >> 16u, v.w & 0xFFFFu, v.y);
    return uint4(u(a * b + c),                // contraction detector
                 u(fbm3(a, b, c, v.w, 6u)),   // noise, possibly far from the origin
                 mix,                         // software math
                 uint(floorMod(int(v.w), 7)) ^ (v.w * 2654435761u) ^ u(float(int(v.w))) ^ u(q));
}
