// Compute entry points used by the comparison harness, the benchmark and the
// device self-test. The per-element bodies live in shaders/lib/bx_kernels.slang
// (shared with the Slang CPU build in shaders/cpu/); each test kernel reads one
// uint4 of raw bits per element and writes one uint4 of raw bits.
//
// Build: scripts/build-shaders.ps1 (compiles this file once per variant).
import bx_hash;
import bx_kernels;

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

// Test kernels: one input element -> one output element.
KERNEL void t_hash(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kHash(v); }
KERNEL void t_value(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kValue(v); }
KERNEL void t_grad(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kGrad(v); }
KERNEL void t_fbm(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kFbm(v, pc.iters); }
KERNEL void t_muladd(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kMulAdd(v); }
KERNEL void t_hwmath(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kHwMath(v); }
KERNEL void t_softmath(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kSoftMath(v); }
KERNEL void t_int(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kInt(v); }
KERNEL void t_convert(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kConvert(v); }
KERNEL void t_denorm(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kDenorm(v); }
KERNEL void probe(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kProbe(v); }
KERNEL void t_softfast(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kSoftFast(v); }
KERNEL void t_transc(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kTransc(v); }
KERNEL void t_noiseq(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kNoiseQ(v, pc.iters, pc.seed); }
KERNEL void t_noisesafe(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kNoiseSafe(v, pc.iters); }
KERNEL void b_fbmq(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bFbmQ(i, pc.iters, pc.seed); }
KERNEL void x_noiseq(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xNoiseQ(pc.base + i); }
KERNEL void x_field_a(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xFieldA(pc.base + i); }
KERNEL void x_field_b(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xFieldB(pc.base + i); }
KERNEL void b_fld_parting(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<0>(i, pc.iters, pc.seed); }
KERNEL void b_fld_nodules(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<1>(i, pc.iters, pc.seed); }
KERNEL void b_fld_pebbles(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<2>(i, pc.iters, pc.seed); }
KERNEL void b_fld_vein(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<3>(i, pc.iters, pc.seed); }
KERNEL void b_fld_lenses(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<4>(i, pc.iters, pc.seed); }
KERNEL void b_fld_log(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<5>(i, pc.iters, pc.seed); }
KERNEL void b_fld_value(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<6>(i, pc.iters, pc.seed); }
KERNEL void b_fld_worley(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bField<7>(i, pc.iters, pc.seed); }
KERNEL void t_transc_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); uint4 v = gIn[i]; gOut[i] = kTranscHw(v); }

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

// Benchmark kernels: inputs generated from the thread index.
KERNEL void b_fbm(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bFbm(i, pc.iters, pc.seed); }
KERNEL void b_div_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivHw(i, pc.iters, pc.seed); }
KERNEL void b_div_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivSoft(i, pc.iters, pc.seed); }
KERNEL void b_sqrt_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bSqrtHw(i, pc.iters, pc.seed); }
KERNEL void b_sqrt_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bSqrtSoft(i, pc.iters, pc.seed); }
KERNEL void b_sin_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bSinHw(i, pc.iters, pc.seed); }
KERNEL void b_sin_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bSinSoft(i, pc.iters, pc.seed); }
KERNEL void b_exp2_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bExp2Hw(i, pc.iters, pc.seed); }
KERNEL void b_exp2_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bExp2Soft(i, pc.iters, pc.seed); }
KERNEL void b_div_fast(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivFast(i, pc.iters, pc.seed); }
KERNEL void b_div_normal(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivNormal(i, pc.iters, pc.seed); }
KERNEL void b_div_rcp(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivRcp(i, pc.iters, pc.seed); }
KERNEL void b_div_det(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivDet(i, pc.iters, pc.seed); }
KERNEL void b_div_normal_det(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivNormalDet(i, pc.iters, pc.seed); }
KERNEL void b_div_dekker(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivDekker(i, pc.iters, pc.seed); }
KERNEL void b_div_fast_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivFastHw(i, pc.iters, pc.seed); }
KERNEL void b_div_normal_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivNormalHw(i, pc.iters, pc.seed); }
KERNEL void b_div_normal_e2s1(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivNormalEst<2, 1>(i, pc.iters, pc.seed); }
KERNEL void b_div_normal_e3s2(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDivNormalEst<3, 2>(i, pc.iters, pc.seed); }
KERNEL void b_log_rat(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bLogRat(i, pc.iters, pc.seed); }
KERNEL void b_pow_rat(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowRat(i, pc.iters, pc.seed); }
KERNEL void b_powv_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowvHw(i, pc.iters, pc.seed); }
KERNEL void b_powv_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowvSoft(i, pc.iters, pc.seed); }
KERNEL void b_powv_rat(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowvRat(i, pc.iters, pc.seed); }
KERNEL void b_det_div(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDetDiv(i, pc.iters, pc.seed); }
KERNEL void b_det_rcp(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDetRcp(i, pc.iters, pc.seed); }
KERNEL void b_det_sqrt(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDetSqrt(i, pc.iters, pc.seed); }
KERNEL void b_rsqrt_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bRsqrtHw(i, pc.iters, pc.seed); }
KERNEL void b_det_rsqrt(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bDetRsqrt(i, pc.iters, pc.seed); }
// Diagnostics (timing only, not exact): see divAblate in bx_kernels.slang.
KERNEL void d_div0(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = dDiv<0>(i, pc.iters, pc.seed); }
KERNEL void d_div1(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = dDiv<1>(i, pc.iters, pc.seed); }
KERNEL void d_div2(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = dDiv<2>(i, pc.iters, pc.seed); }
KERNEL void d_div4(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = dDivDekker(i, pc.iters, pc.seed); }
KERNEL void d_div3(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = dDiv<3>(i, pc.iters, pc.seed); }
KERNEL void b_sqrt_fast(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bSqrtFast(i, pc.iters, pc.seed); }
KERNEL void b_exp_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bExpHw(i, pc.iters, pc.seed); }
KERNEL void b_exp_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bExpSoft(i, pc.iters, pc.seed); }
KERNEL void b_log_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bLogHw(i, pc.iters, pc.seed); }
KERNEL void b_log_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bLogSoft(i, pc.iters, pc.seed); }
KERNEL void b_atan2_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bAtan2Hw(i, pc.iters, pc.seed); }
KERNEL void b_atan2_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bAtan2Soft(i, pc.iters, pc.seed); }
KERNEL void b_pow_hw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowHw(i, pc.iters, pc.seed); }
KERNEL void b_pow_soft(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = bPowSoft(i, pc.iters, pc.seed); }

// Exhaustive: input bits = pc.base + thread index; covers all 2^32 floats in chunks.
KERNEL void x_unary(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xUnary(pc.base + i); }
KERNEL void x_fast(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xFast(pc.base + i); }
KERNEL void x_divn(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xDivN(pc.base + i); }
KERNEL void x_ddet(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xDivDet(pc.base + i); }
KERNEL void x_fasthw(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xFastHw(pc.base + i); }
KERNEL void x_divn2(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xDivN2(pc.base + i); }
KERNEL void x_det(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xDet(pc.base + i); }
KERNEL void x_det2(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xDet2(pc.base + i); }
KERNEL void x_transc(uint3 id : SV_DispatchThreadID) { uint i = id.x; GUARD(i); gOut[i] = xTransc(pc.base + i); }
