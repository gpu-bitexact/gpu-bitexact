// Deterministic parallel building blocks and the flow-accumulation example.
//
// All buffers are raw 32-bit words (floats travel as their bits). The host
// side that chains these passes, and the CPU mirror of every algorithm, is in
// tools/BitExactCheck/Primitives.cs.
//
//  * reduction  : fixed binary tree of 256 per workgroup, applied level by level
//  * scan       : inclusive prefix sum, fixed Hillis-Steele tree per workgroup,
//                 block totals scanned recursively with the same kernels
//  * radix sort : stable LSD sort of (key, value) pairs, 8-bit digits; ranks
//                 are computed by counting, never by atomics' arrival order
//  * flow       : D8 receivers on a height map, then drainage area by
//                 pointer jumping with integer atomic adds
//
// Float reductions and scans are reproducible because their tree shape is fixed
// by the algorithm, not by scheduling; integer atomics are used only where the
// result is an order-independent integer sum.
import bx_hash;
import bx_noise;

struct Params
{
    uint count;
    uint iters;
    uint seed;
    uint base;
};

[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] RWByteAddressBuffer b0;
[[vk::binding(1, 0)]] RWByteAddressBuffer b1;
[[vk::binding(2, 0)]] RWByteAddressBuffer b2;
[[vk::binding(3, 0)]] RWByteAddressBuffer b3;

#define WG 256
#define KERNEL [shader("compute")][numthreads(WG, 1, 1)]

float ld(RWByteAddressBuffer b, uint i) { return asfloat(b.Load(i * 4u)); }
void st(RWByteAddressBuffer b, uint i, float v) { b.Store(i * 4u, asuint(v)); }

groupshared float sA[WG];
groupshared float sB[WG];
groupshared uint uA[WG];
groupshared uint uB[WG];

// --------------------------------------------------------------- reduction
// b1[group] = tree sum of b0[group*256 .. +255]; missing elements are +0.
KERNEL void p_reduce(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    sA[t] = id.x < pc.count ? ld(b0, id.x) : 0.0f;
    GroupMemoryBarrierWithGroupSync();
    for (uint s = WG / 2; s > 0u; s >>= 1u)
    {
        if (t < s)
            sA[t] = sA[t] + sA[t + s];
        GroupMemoryBarrierWithGroupSync();
    }
    if (t == 0u)
        st(b1, gid.x, sA[0]);
}

// -------------------------------------------------------------------- scan
// Local inclusive scan: b1[i] = scan within the group, b2[group] = group total.
// Hillis-Steele with ping-pong buffers: step d adds the element d to the left.
KERNEL void p_scan_local(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    sA[t] = id.x < pc.count ? ld(b0, id.x) : 0.0f;
    GroupMemoryBarrierWithGroupSync();
    bool inA = true;
    for (uint d = 1u; d < WG; d <<= 1u)
    {
        if (inA)
            sB[t] = t >= d ? sA[t - d] + sA[t] : sA[t];
        else
            sA[t] = t >= d ? sB[t - d] + sB[t] : sB[t];
        inA = !inA;
        GroupMemoryBarrierWithGroupSync();
    }
    float v = inA ? sA[t] : sB[t];
    if (id.x < pc.count)
        st(b1, id.x, v);
    if (t == WG - 1u)
        st(b2, gid.x, v);
}

// b1[i] += scanned total of all previous groups (b3 = inclusive scan of totals).
// Group 0 is left untouched (adding +0 could turn -0 into +0).
KERNEL void p_scan_add(uint3 id : SV_DispatchThreadID, uint3 gid : SV_GroupID)
{
    if (id.x >= pc.count || gid.x == 0u)
        return;
    st(b1, id.x, ld(b3, gid.x - 1u) + ld(b1, id.x));
}

// Integer versions (exact whatever the order; used by the radix sort).
KERNEL void p_uscan_local(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    uA[t] = id.x < pc.count ? b0.Load(id.x * 4u) : 0u;
    GroupMemoryBarrierWithGroupSync();
    bool inA = true;
    for (uint d = 1u; d < WG; d <<= 1u)
    {
        if (inA)
            uB[t] = t >= d ? uA[t - d] + uA[t] : uA[t];
        else
            uA[t] = t >= d ? uB[t - d] + uB[t] : uB[t];
        inA = !inA;
        GroupMemoryBarrierWithGroupSync();
    }
    uint v = inA ? uA[t] : uB[t];
    if (id.x < pc.count)
        b1.Store(id.x * 4u, v);
    if (t == WG - 1u)
        b2.Store(gid.x * 4u, v);
}

KERNEL void p_uscan_add(uint3 id : SV_DispatchThreadID, uint3 gid : SV_GroupID)
{
    if (id.x >= pc.count || gid.x == 0u)
        return;
    b1.Store(id.x * 4u, b3.Load((gid.x - 1u) * 4u) + b1.Load(id.x * 4u));
}

// -------------------------------------------------------------- radix sort
// Pairs are (key, value) at byte offset 8*i. Digit = (key >> pc.iters) & 255.
// pc.seed = number of 256-element tiles.

// b2[digit * tiles + tile] = how many keys of the tile have that digit.
KERNEL void p_hist(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    uA[t] = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (id.x < pc.count)
    {
        uint d = (b0.Load(id.x * 8u) >> pc.iters) & 255u;
        InterlockedAdd(uA[d], 1u); // integer count: arrival order does not matter
    }
    GroupMemoryBarrierWithGroupSync();
    b2.Store((t * pc.seed + gid.x) * 4u, uA[t]);
}

// b3 = inclusive scan of b2 (from the uscan kernels). Exclusive offset of
// (digit, tile) = b3[k] - b2[k]. Rank inside the tile = number of earlier
// keys of the tile with the same digit, counted explicitly (stable).
KERNEL void p_scatter(uint3 id : SV_DispatchThreadID, uint3 lid : SV_GroupThreadID, uint3 gid : SV_GroupID)
{
    uint t = lid.x;
    uint key = 0u, val = 0u, d = 0xFFFFFFFFu;
    if (id.x < pc.count)
    {
        key = b0.Load(id.x * 8u);
        val = b0.Load(id.x * 8u + 4u);
        d = (key >> pc.iters) & 255u;
    }
    uA[t] = d;
    GroupMemoryBarrierWithGroupSync();
    if (id.x >= pc.count)
        return;
    uint rank = 0u;
    for (uint j = 0u; j < t; j++)
        rank += uA[j] == d ? 1u : 0u;
    uint k = d * pc.seed + gid.x;
    uint dest = b3.Load(k * 4u) - b2.Load(k * 4u) + rank;
    b1.Store(dest * 8u, key);
    b1.Store(dest * 8u + 4u, val);
}

// -------------------------------------------------------- flow accumulation
// Grid of side W = 1 << pc.base, N = W*W cells, cell i at (i & (W-1), i >> base).
// Virtual outlet V = N: receiver of every cell without a lower neighbour; V's
// own receiver is V, so a path reaches a real cell at distance exactly 2^k or
// not at all, which is what makes the pointer-jumping sum exact.

// b0[i] = height: 8-octave fixed-point fBm, 64 cells per noise unit.
KERNEL void f_height(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint w1 = (1u << pc.base) - 1u;
    uint x = i & w1, y = i >> pc.base;
    float h = fbm3Q(int(x >> 6u), int(y >> 6u), 0, (x & 63u) << 10u, (y & 63u) << 10u, 0u, pc.seed, pc.iters);
    st(b0, i, h);
}

// b1[i] = D8 steepest-descent receiver (or V); b2[i] = 1 (unit rainfall).
// Diagonal drops are scaled by 1/sqrt(2) (one float multiply); ties keep the
// first neighbour in the fixed order below.
KERNEL void f_receiver(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    int w = int(1u << pc.base);
    int x = int(i) & (w - 1), y = int(i >> pc.base);
    float hc = ld(b0, i);
    float best = 0.0f;
    uint rcv = pc.count;
    for (int k = 0; k < 8; k++)
    {
        int dx = k == 0 ? 1 : k == 1 ? -1 : k == 4 || k == 6 ? 1 : k == 5 || k == 7 ? -1 : 0;
        int dy = k == 2 ? 1 : k == 3 ? -1 : k == 4 || k == 5 ? 1 : k == 6 || k == 7 ? -1 : 0;
        int nx = x + dx, ny = y + dy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= w)
            continue;
        uint n = uint(ny * w + nx);
        float drop = hc - ld(b0, n);
        if (k >= 4)
            drop = drop * asfloat(0x3F3504F3u);
        if (drop > best)
        {
            best = drop;
            rcv = n;
        }
    }
    b1.Store(i * 4u, rcv);
    b2.Store(i * 4u, 1u);
}

// b1[i] = b0[i] for i < count.
KERNEL void f_copy(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        b1.Store(id.x * 4u, b0.Load(id.x * 4u));
}

// One accumulation step: for every cell j with P(j) != V, S'[P(j)] += S[j].
// b0 = P, b1 = S, b2 = S' (pre-filled with S).
KERNEL void f_accum(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint p = b0.Load(j * 4u);
    if (p != pc.count)
    {
        uint old;
        b2.InterlockedAdd(p * 4u, b1.Load(j * 4u), old);
    }
}

// Pointer jump: P'(j) = P(P(j)), with V absorbing. b0 = P, b1 = P'.
KERNEL void f_jump(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint p = b0.Load(j * 4u);
    b1.Store(j * 4u, p == pc.count ? p : b0.Load(p * 4u));
}

// Diagnosis only (not deterministic when two cells share a receiver):
// f_accum with a plain store instead of the atomic add, to time the atomics.
KERNEL void f_accum_plain(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint p = b0.Load(j * 4u);
    if (p != pc.count)
        b2.Store(p * 4u, b1.Load(j * 4u));
}

// ---- early exit for the accumulation rounds (GPU-side, one submit)
// Control words in b3: [0..2] indirect group counts for the next round,
// [3] "some pointer is not yet the outlet", [4] rounds executed.

// Pointer jump that also raises the flag. Every writer stores the same value,
// so the flag is deterministic.
KERNEL void f_jump_flag(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint p = b0.Load(j * 4u);
    uint q = p == pc.count ? p : b0.Load(p * 4u);
    b1.Store(j * 4u, q);
    if (q != pc.count)
        b3.Store(12u, 1u);
}

// One thread after each round: count the round if it ran, arm the next one
// only if some pointer still has a step to go.
[shader("compute")][numthreads(1, 1, 1)]
void f_ctl(uint3 id : SV_DispatchThreadID)
{
    uint ran = b3.Load(0u) != 0u ? 1u : 0u;
    b3.Store(16u, b3.Load(16u) + ran);
    b3.Store(0u, b3.Load(12u) != 0u ? (pc.count + WG - 1u) / WG : 0u);
    b3.Store(12u, 0u);
}

// The result is in b0 after an even number of rounds, b1 after an odd one.
KERNEL void f_pick(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    bool odd = (b3.Load(16u) & 1u) != 0u;
    b2.Store(i * 4u, odd ? b1.Load(i * 4u) : b0.Load(i * 4u));
}
