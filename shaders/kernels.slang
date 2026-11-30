// Compute entry points used by the comparison harness, the benchmark and the
// device self-test. Each test kernel reads one uint4 of raw bits per element
// and writes one uint4 of raw bits; the C# mirror of every kernel lives in
// src/BitExact/Cpu/Kernels.cs.
//
// Build: scripts/build-shaders.ps1 (compiles this file once per variant).
import bx_hash;
import bx_noise;
import bx_softmath;

struct Params
{
    uint count;  // number of elements
    uint iters;  // octaves / loop length, kernel specific
    uint seed;
    uint base;   // first input index (exhaustive kernels)
};

[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

#define KERNEL [shader("compute")][numthreads(64, 1, 1)]
#define GUARD(i) if (i >= pc.count) return

float f(uint bits) { return asfloat(bits); }
uint u(float x) { return asuint(x); }

// ------------------------------------------------------------ test kernels

KERNEL void t_hash(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    uint3 h3 = pcg3d(v.xyz);
    gOut[i] = uint4(pcg(v.x), h3.x ^ h3.y, h3.z, pcg4d(v).w);
}

KERNEL void t_value(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(u(valueNoise2(f(v.x), f(v.y), v.w)),
                    u(valueNoise3(f(v.x), f(v.y), f(v.z), v.w)), 0u, 0u);
}

KERNEL void t_grad(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(u(gradNoise2(f(v.x), f(v.y), v.w)),
                    u(gradNoise3(f(v.x), f(v.y), f(v.z), v.w)), 0u, 0u);
}

KERNEL void t_fbm(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(u(fbm3(f(v.x), f(v.y), f(v.z), v.w, pc.iters)), 0u, 0u, 0u);
}

// Expressions a compiler may contract into fma when NoContraction is absent.
KERNEL void t_muladd(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    float a = f(v.x), b = f(v.y), c = f(v.z), d = f(v.w);
    gOut[i] = uint4(u(a * b + c), u(a * b - c), u(a * b + c * d), u(c - a * b));
}

// Hardware ops that Vulkan does not require to be correctly rounded.
KERNEL void t_hwmath(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(u(f(v.x) / f(v.y)), u(sqrt(f(v.x))), u(sin(f(v.z))), u(exp2(f(v.w))));
}

KERNEL void t_softmath(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(softDivBits(v.x, v.y), softSqrtBits(v.x), u(softSin(f(v.z))), u(softExp2(f(v.w))));
}

// Signed integer division/remainder with negative operands, vs the safe helpers.
KERNEL void t_int(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    int a = int(v.x), b = int(v.y);
    int bp = int(v.z); // strictly positive divisor
    gOut[i] = uint4(uint(a % b), uint(a / b), uint(floorMod(a, bp)), uint(floorDiv(a, bp)));
}

// Conversions and floor.
KERNEL void t_convert(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    gOut[i] = uint4(u(float(int(v.x))), u(float(v.y)), uint(int(f(v.z))), u(floor(f(v.w))));
}

// Subnormal behaviour of plain float ops.
KERNEL void t_denorm(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    float x = f(v.x), y = f(v.y);
    gOut[i] = uint4(u(x * y), u(x + y), u(x - y), u(floor(x)));
}

// Reduction of 256 floats per workgroup: fixed-order tree vs subgroup sum.
groupshared float sTree[256];
groupshared float sWave[256];

[shader("compute")][numthreads(256, 1, 1)]
void t_reduce(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    float x = f(gIn[id.x].x);
    sTree[t] = x;
    float w = WaveActiveSum(x);
    uint lanes = WaveGetLaneCount();
    if (WaveIsFirstLane())
        sWave[t / lanes] = w;
    GroupMemoryBarrierWithGroupSync();
    for (uint s = 128u; s > 0u; s >>= 1u)
    {
        if (t < s)
            sTree[t] = sTree[t] + sTree[t + s];
        GroupMemoryBarrierWithGroupSync();
    }
    if (t == 0u)
    {
        float acc = 0.0f;
        for (uint k = 0u; k < 256u / lanes; k++)
            acc = acc + sWave[k];
        gOut[gid.x] = uint4(u(sTree[0]), u(acc), lanes, 0u);
    }
}

// --------------------------------------------------------- benchmark kernels
// Inputs are generated from the thread index so no input buffer traffic is
// measured. Each kernel runs a dependent chain of `iters` operations.

float benchA(uint i) { return 1.0f + unitFloat(pcg(i ^ pc.seed)); }               // [1, 2)
float benchB(uint i) { return 1.5f + unitFloat(pcg((i + 0x68E31DA4u) ^ pc.seed)); } // [1.5, 2.5)

KERNEL void b_fbm(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float x = unitFloat(pcg(i)) * 1024.0f;
    float y = unitFloat(pcg(i ^ 0x5bd1e995u)) * 1024.0f;
    float z = unitFloat(pcg(i + 0x27d4eb2fu)) * 64.0f;
    gOut[i] = uint4(u(fbm3(x, y, z, pc.seed, pc.iters)), 0u, 0u, 0u);
}

KERNEL void b_div_hw(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), b = benchB(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = a / (q + b); // divisor changes every step
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_div_soft(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), b = benchB(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = softDiv(a, q + b);
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_sqrt_hw(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = sqrt(q + a);
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_sqrt_soft(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = softSqrt(q + a);
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_sin_hw(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = sin(q + a);
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_sin_soft(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = softSin(q + a);
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_exp2_hw(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = exp2(-q) + a;
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

KERNEL void b_exp2_soft(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    float a = benchA(i), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = softExp2(-q) + a;
    gOut[i] = uint4(u(q), 0u, 0u, 0u);
}

// -------------------------------------------------------- exhaustive kernels
// Input bits = pc.base + thread index; covers all 2^32 floats in chunks.

KERNEL void x_unary(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint bits = pc.base + i;
    gOut[i] = uint4(softSqrtBits(bits), u(sqrt(f(bits))), u(softSin(f(bits))), u(softExp2(f(bits))));
}

// ---------------------------------------------------------- device self-test
// One dispatch over a fixed input table; see src/BitExact/DeviceProbe.cs.
KERNEL void probe(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; GUARD(i);
    uint4 v = gIn[i];
    float a = f(v.x), b = f(v.y), c = f(v.z);
    uint mix = softDivBits(v.x, v.y) ^ (softSqrtBits(v.y) * 3u) ^ (u(softSin(c)) * 5u) ^ (u(softExp2(a * 0.25f)) * 7u);
    gOut[i] = uint4(u(a * b + c),                                     // contraction detector
                    u(fbm3(a, b, c, v.w, 6u)),                        // noise, possibly far from origin
                    mix,                                              // software math
                    uint(floorMod(int(v.w), 7)) ^ (v.w * 2654435761u) ^ u(float(int(v.w))));
}
