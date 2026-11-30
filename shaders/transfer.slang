// Kernels for the GPU <-> CPU communication measurements
// (tools/BitExactCheck/Transfer.cs). Not part of the library.
//
//  * x_quant : quantize a square region of a height map to 16-bit integers,
//              two per word (what a game would read back after generation)
//  * x_point : point queries: heights at a list of cell indices
//  * x_spin  : a tunable ALU load (a stand-in for a frame's GPU work)
//  * x_touch : a tunable memory load (read and write a buffer once per pass)

struct Params
{
    uint count;
    uint a;
    uint b;
    uint c;
};

[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] RWByteAddressBuffer b0;
[[vk::binding(1, 0)]] RWByteAddressBuffer b1;
[[vk::binding(2, 0)]] RWByteAddressBuffer b2;
[[vk::binding(3, 0)]] RWByteAddressBuffer b3;

#define WG 256
#define KERNEL [shader("compute")][numthreads(WG, 1, 1)]

// count = output words, a = region side (cells), b = x0 | y0 << 16, c = log2 of the map side.
// q = clamp(floor((h + 2) * 2^14), 0, 65535): exact on every device (an add,
// a multiplication by a power of two, floor).
uint quant(float h)
{
    float q = floor((h + 2.0) * 16384.0);
    return uint(clamp(q, 0.0, 65535.0));
}

KERNEL void x_quant(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count) return;
    uint side = pc.a, x0 = pc.b & 0xFFFFu, y0 = pc.b >> 16;
    uint c0 = 2u * i, c1 = c0 + 1u;
    uint g0 = ((y0 + c0 / side) << pc.c) + x0 + c0 % side;
    uint g1 = ((y0 + c1 / side) << pc.c) + x0 + c1 % side;
    uint lo = quant(asfloat(b0.Load(g0 * 4u)));
    uint hi = quant(asfloat(b0.Load(g1 * 4u)));
    b1.Store(i * 4u, lo | (hi << 16));
}

// count = queries; b2 holds cell indices, b1 receives the height bits.
KERNEL void x_point(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count) return;
    b1.Store(i * 4u, b0.Load(b2.Load(i * 4u) * 4u));
}

// count = threads, a = iterations. Integer-only so the time does not depend on float controls.
KERNEL void x_spin(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count) return;
    uint x = i * 747796405u + 2891336453u;
    for (uint k = 0; k < pc.a; k++) x = x * 1664525u + 1013904223u ^ (x >> 13);
    b1.Store((i & 1023u) * 4u, x);
}

// count = words; reads b0 and writes b1, a passes.
KERNEL void x_touch(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count) return;
    uint v = b0.Load(i * 4u);
    for (uint k = 0; k < pc.a; k++) { b1.Store(i * 4u, v + k); v = b0.Load(((i + 4099u * (k + 1u)) % pc.count) * 4u); }
}
