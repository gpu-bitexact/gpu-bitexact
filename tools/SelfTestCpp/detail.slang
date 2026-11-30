// The self-test probe split into its parts, so a failing device report names
// the function and the input. Entry points: `probe` (the kernel of
// shaders/selftest.slang) and `detail` (DETAIL_WORDS words per probe entry,
// the values that kProbe combines, plus every octave of the fBm).
// Compiled into several variants by build.ps1 (float-controls execution
// modes, another SPIR-V emitter, no optimisation); reference.slang exports
// the same function for the CPU.
import bx_probe;
#include "detail_body.slang"

struct Params { uint count; uint iters; uint seed; uint base; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;
[[vk::binding(2, 0)]] RWStructuredBuffer<uint> gDetail;

[shader("compute")][numthreads(64, 1, 1)]
void probe(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        gOut[id.x] = kProbe(gIn[id.x]);
}

struct GpuSink : IDetailSink
{
    uint base;
    [mutating] void put(uint k, uint v) { gDetail[base + k] = v; }
};

[shader("compute")][numthreads(64, 1, 1)]
void detail(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= pc.count)
        return;
    GpuSink o;
    o.base = id.x * DETAIL_WORDS;
    probeDetail(gIn[id.x], o);
}
