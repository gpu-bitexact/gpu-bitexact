// Multiply-add ties in large kernels (round 10).
//
// Every term is (float(n) - a*b) + c or (a*b - float(n)) + c, with
// NoContraction on every operation. The inputs are built so that the exact
// result of the multiply-subtract is often exactly halfway between two
// floats: IEEE (two roundings, to nearest even) and a single "mad" with a
// different tie rule then give different bits.
//
//   type 0: n in [2^23, 2^24), a*b = q + 0.5 exactly    -> n - a*b is a tie
//   type 1: a, b = 1 + 12-bit fractions, a*b has a tie at 2^-24 (product tie)
//   type 2: generic operands (no constructed tie)
//   type 3: as type 0, but a*b - n
//   type 4: n - a * 0.5 (literal), a an odd integer      -> tie
//   type 5: n - a * k with k = 0.5 from the push constants -> tie
//   type 6: a * 0.5 - n (literal)                          -> tie
//   type 7: n - a * 1.5 (literal), a odd                   -> tie
//
// pc.count = threads, pc.seed = seed, pc.base = mask of term types (bit t
// allows type t; a disallowed type becomes the lowest allowed one).
// Output per thread: (multiplicative hash, sum, xor-rotate hash, last term).
// The C# side (tools/BitExactCheck/MadTie.cs) recomputes it on the CPU,
// under IEEE and under several "mad" rounding hypotheses.
import bx_hash;

struct Params { uint count; uint iters; uint seed; uint base; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

uint lowestType(uint mask)
{
    for (uint t = 0u; t < 8u; t++)
        if (((mask >> t) & 1u) != 0u) return t;
    return 0u;
}

float tieTerm(uint h, uint h2, uint mask)
{
    uint type = h & 7u;
    if (((mask >> type) & 1u) == 0u)
        type = lowestType(mask);
    if (type >= 4u)
    {
        int n = int(0x800000u | (h2 & 0x7FFFFFu));
        float a = float(int(((h >> 3) & 0xFFFFu) | 1u));
        float c = float(int((h >> 19) & 7u));
        if (type == 4u) return (float(n) - a * 0.5f) + c;
        if (type == 5u) return (float(n) - a * asfloat(0x3F000000u + ((pc.iters >> 16) << 23))) + c;
        if (type == 6u) return (a * 0.5f - float(n)) + c;
        return (float(n) - a * 1.5f) + c;
    }
    if (type == 1u)
    {
        uint u = ((h >> 2) & 0xFFFu) | 1u, v = (h2 & 0xFFFu) | 1u;
        float a = asfloat(0x3F800000u | (u << 11));
        float b = asfloat(0x3F800000u | (v << 11));
        int n = int((h >> 14) & 0x3FFu);
        float c = asfloat(0x3E800000u);
        return (float(n) - a * b) + c;
    }
    if (type == 2u)
    {
        float a = asfloat(0x3F000000u | (h2 & 0x7FFFFFu));
        float b = asfloat(0x40000000u | ((h >> 2) & 0x7FFFFFu));
        int n = int((h >> 25) & 0xFu);
        float c = asfloat(0x3D000000u | (h2 >> 9));
        return (float(n) - a * b) + c;
    }
    int n0 = int(0x800000u | (h2 & 0x7FFFFFu));
    uint q = (h >> 2) & 0xFFu, s = 1u + ((h >> 10) & 7u);
    float a0 = asfloat(asuint(float(int(2u * q + 1u))) - (s << 23));
    float b0 = asfloat(0x3F800000u + ((s - 1u) << 23));
    float c0 = float(int((h >> 13) & 7u));
    if (type == 0u)
        return (float(n0) - a0 * b0) + c0;
    return (a0 * b0 - float(n0)) + c0;
}

void mix(inout uint4 acc, float u)
{
    uint b = asuint(u);
    acc.x = acc.x * 0x01000193u ^ b;
    acc.y = acc.y + b;
    acc.z = ((acc.z << 5) | (acc.z >> 27)) ^ b;
    acc.w = b;
}

// K terms in a straight line (unrolled).
uint4 runLine<let K : int>(uint i, uint seed, uint mask)
{
    uint4 acc = uint4(0x811C9DC5u, 0u, 0u, 0u);
    [ForceUnroll]
    for (int k = 0; k < K; k++)
    {
        uint h = pcg(i * 0x9E3779B9u + uint(k) * 0x85EBCA6Bu + seed);
        uint h2 = pcg(h ^ 0xC2B2AE35u);
        mix(acc, tieTerm(h, h2, mask));
    }
    return acc;
}

// K terms computed first into an array, then combined (more live values).
uint4 runArray<let K : int>(uint i, uint seed, uint mask)
{
    float t[K];
    [ForceUnroll]
    for (int k = 0; k < K; k++)
    {
        uint h = pcg(i * 0x9E3779B9u + uint(k) * 0x85EBCA6Bu + seed);
        uint h2 = pcg(h ^ 0xC2B2AE35u);
        t[k] = tieTerm(h, h2, mask);
    }
    uint4 acc = uint4(0x811C9DC5u, 0u, 0u, 0u);
    [ForceUnroll]
    for (int k = 0; k < K; k++)
        mix(acc, t[k]);
    return acc;
}

// K terms in a loop the compiler may keep (no unroll).
uint4 runLoop(uint i, uint seed, uint mask, uint K)
{
    uint4 acc = uint4(0x811C9DC5u, 0u, 0u, 0u);
    [loop]
    for (uint k = 0u; k < K; k++)
    {
        uint h = pcg(i * 0x9E3779B9u + k * 0x85EBCA6Bu + seed);
        uint h2 = pcg(h ^ 0xC2B2AE35u);
        mix(acc, tieTerm(h, h2, mask));
    }
    return acc;
}

[shader("compute")][numthreads(64, 1, 1)]
void m_line1(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runLine<1>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_line16(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runLine<16>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_line64(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runLine<64>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_line256(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runLine<256>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_array16(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runArray<16>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_array64(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runArray<64>(id.x, pc.seed, pc.base); }
[shader("compute")][numthreads(64, 1, 1)]
void m_loop64(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) gOut[id.x] = runLoop(id.x, pc.seed, pc.base, pc.iters); }
