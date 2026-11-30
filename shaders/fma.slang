// Second-generation baseline (not part of the exact subset): single-rounding
// FMA through SPV_KHR_fma / OpFmaKHR (VK_KHR_shader_fma, shaderFmaFloat32).
// Needs a device created with that extension and feature enabled.
// Build: scripts/build-shaders.ps1 (precise only).
import bx_hash;
import bx_softmath;

struct Params { uint count; uint iters; uint seed; uint base; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

float fmaKHR(float a, float b, float c)
{
    return spirv_asm
    {
        OpExtension "SPV_KHR_fma";
        OpCapability FMAKHR;
        result:$$float = OpFmaKHR $a $b $c;
    };
}

uint canon(float v) { return isnan(v) ? 0x7FC00000u : asuint(v); }

// Lanes are compared only where operands and result are normal (or zero
// operands): NVIDIA flushes subnormals, the CPU does not. Marker otherwise.
bool tiny(float v) { uint m = asuint(v) & 0x7FFFFFFFu; return m != 0u && m < 0x00800000u; }
uint fmaLane(float a, float b, float c)
{
    float r = fmaKHR(a, b, c);
    if (tiny(a) || tiny(b) || tiny(c) || (asuint(r) & 0x7FFFFFFFu) < 0x00800000u)
        return 0xFFFFFFFFu;
    return canon(r);
}

// Markstein-style division with a refined reciprocal (no proof here; checked
// exhaustively against the correctly rounded integer division).
float markDiv(float a, float b)
{
    float y = 1.0f / b;                     // hardware estimate
    float e = fmaKHR(-b, y, 1.0f);
    y = fmaKHR(e, y, y);
    float q = a * y;
    float r = fmaKHR(-q, b, a);
    q = fmaKHR(r, y, q);
    // Exact final choice: the FMA residual a - q*b is exact for q within a few
    // ulps of a/b, so take the neighbour with the smallest |residual|.
    float qm = asfloat(asuint(q) - 1u), qp = asfloat(asuint(q) + 1u);
    float r0 = abs(fmaKHR(-q, b, a)), rm = abs(fmaKHR(-qm, b, a)), rp = abs(fmaKHR(-qp, b, a));
    float best = q;
    if (rm < r0) best = qm;
    if (rp < min(r0, rm)) best = qp;
    return best;
}

// fma with every bit pattern as one operand (others hashed), and the division
// with every bit pattern as dividend and as divisor.
[shader("compute")][numthreads(64, 1, 1)]
void x_fma(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= pc.count)
        return;
    uint x = pc.base + id.x;
    float a = asfloat(x), b = asfloat(pcg(x)), c = asfloat(pcg(x ^ 0x9E3779B9u));
    // Division lanes only inside the contract of softDivNormal (else 0);
    // NaN results are canonicalized (payloads are not specified anywhere).
    uint p0 = pcg(x), p1 = pcg(x ^ 0x85EBCA6Bu);
    uint d0 = divInSafeBand(x, p0) ? asuint(markDiv(asfloat(x), asfloat(p0))) : 0u;
    uint d1 = divInSafeBand(p1, x) ? asuint(markDiv(asfloat(p1), asfloat(x))) : 0u;
    gOut[id.x] = uint4(fmaLane(a, b, c), fmaLane(b, c, a), d0, d1);
}

float benchA(uint i, uint seed) { return 1.0f + unitFloat(pcg(i ^ seed)); }
float benchB(uint i, uint seed) { return 1.5f + unitFloat(pcg((i + 0x68E31DA4u) ^ seed)); } // as in bx_kernels

[shader("compute")][numthreads(64, 1, 1)]
void b_div_hw(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; if (i >= pc.count) return;
    float a = benchA(i, pc.seed), b = benchB(i, pc.seed), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = a / (q + b);
    gOut[i] = uint4(asuint(q), 0u, 0u, 0u);
}

[shader("compute")][numthreads(64, 1, 1)]
void b_div_mark(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; if (i >= pc.count) return;
    float a = benchA(i, pc.seed), b = benchB(i, pc.seed), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = markDiv(a, q + b);
    gOut[i] = uint4(asuint(q), 0u, 0u, 0u);
}

[shader("compute")][numthreads(64, 1, 1)]
void b_div_normal(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; if (i >= pc.count) return;
    float a = benchA(i, pc.seed), b = benchB(i, pc.seed), q = a;
    for (uint k = 0u; k < pc.iters; k++) q = softDivNormal(a, q + b);
    gOut[i] = uint4(asuint(q), 0u, 0u, 0u);
}

// Warm-up kernel name the benchmark runner expects.
[shader("compute")][numthreads(64, 1, 1)]
void b_fbm(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x; if (i >= pc.count) return;
    float q = benchA(i, pc.seed);
    for (uint k = 0u; k < pc.iters * 8u; k++) q = q * 0.999f + 0.001f;
    gOut[i] = uint4(asuint(q), 0u, 0u, 0u);
}
