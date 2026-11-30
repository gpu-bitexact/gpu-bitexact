// The device self-test kernel alone, for tools/SelfTest and for applications
// that want to check a device before trusting it (see DeviceProbe.cs).
// Build: scripts/build-shaders.ps1 (or: slangc selftest.slang -I ../slang -target spirv
// -fvk-use-entrypoint-name -fp-mode precise -DBX_AUDIT -o selftest.precise.spv).
import bx_probe;

struct Params
{
    uint count;
    uint iters;
    uint seed;
    uint base;
};

[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

[shader("compute")][numthreads(64, 1, 1)]
void probe(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        gOut[id.x] = kProbe(gIn[id.x]);
}
