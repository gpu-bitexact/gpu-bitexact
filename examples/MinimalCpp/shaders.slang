// The two GPU kernels of the C++ example: the self-test entry `probe` and a
// 256 x 256 fixed-point fBm height map. build.ps1 compiles this to SPIR-V and
// reference.slang (the same library code) to C++.
import bx_noise;
import bx_probe;                                      // kProbe, for the self-test

struct Params { uint count; uint octaves; uint seed; uint originX; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

[shader("compute")][numthreads(64, 1, 1)]
void probe(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        gOut[id.x] = kProbe(gIn[id.x]);
}

// Cell (x, y) of the map is world position (originX + x, y) / 64 noise units:
// integer cell x >> 6, 16-bit fraction (x & 63) << 10. Four heights per thread.
[shader("compute")][numthreads(64, 1, 1)]
void heights(uint3 id : SV_DispatchThreadID)
{
    if (id.x * 4u >= pc.count)
        return;
    uint4 r;
    for (uint k = 0u; k < 4u; k++)
    {
        uint i = id.x * 4u + k;
        uint x = pc.originX + (i & 255u), y = i >> 8u;
        r[k] = asuint(fbm3Q(int(x >> 6u), int(y >> 6u), 0, (x & 63u) << 10u, (y & 63u) << 10u, 0u, pc.seed, pc.octaves));
    }
    gOut[id.x] = r;
}
