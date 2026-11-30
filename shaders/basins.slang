// Harness kernels of the depression pipeline. Basin merging, the spill-tree
// edges, equal-W components and flat distances come from the library
// (slang/bx_basins.slang, kernels in slang/bx_basins_kernels.slang, included
// here with the same bindings and push constants); this file adds the
// sediment kernels of the erosion step. Needs 64-bit integer atomics on
// storage buffers (shaderInt64 + shaderBufferInt64Atomics).

#include "bx_basins_kernels.slang"
import bx_softmath;                                     // softDivFast (sediment)

uint ld(RWByteAddressBuffer b, uint i) { return b.Load(i * 4u); }
void st(RWByteAddressBuffer b, uint i, uint v) { b.Store(i * 4u, v); }

// ---- sediment (deposition) for the implicit erosion step, by synchronous
// Jacobi rounds. With h~ = h + dt U and alpha = dt K sqrt(A) / L (n = 1):
//   (1 + alpha_i) h'_i = h~_i + dep_i + alpha_i h'_r(i),
//   dep_i = G / A_i * sum over the strict upstream of i of (h~_k - h'_k).
// Round k takes the eroded amounts from h^(k), sums them exactly (64-bit
// fixed point, 2^-32 units, integer atomics), and solves the same affine
// system as the plain step (e_coef / e_jump in terrain.slang) with
// h + dep in place of h. A fixed number of rounds is a fixed sequence of
// exact or deterministic operations. Lakes and the map edge are terminal:
// their own q is 0 and they get no dep.

// b0 = h, b1 = h^(k), b2 = p (count = terminal) -> b3 = q (int64, 2 words per cell).
BX_KERNEL void s_q(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    int64_t q = 0;
    if (ld(b2, i) != pc.count)
    {
        float hs = asfloat(ld(b0, i)) + asfloat(pc.mode);   // h + dt U
        float diff = hs - asfloat(ld(b1, i));
        q = int64_t(diff * 4294967296.0f);                  // exact scaling, truncation toward zero
    }
    b3.Store2(i * 8u, uint2(uint(uint64_t(q)), uint(uint64_t(q) >> 32)));
}

// S'(p(j)) += S(j) for one doubling round. b0 = P, b1 = S (in), b2 = S' (copy of S).
BX_KERNEL void s_accum(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint p = ld(b0, j);
    if (p != pc.count)
    {
        uint2 v = b1.Load2(j * 8u);
        b2.InterlockedAddU64(p * 8u, (uint64_t(v.y) << 32) | uint64_t(v.x));
    }
}

// b0 = S (subtree sums), b1 = q, b2 = p -> b3 = D = (S - q) * 2^-32 as float (0 on terminal cells).
BX_KERNEL void s_strict(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    float d = 0.0f;
    if (ld(b2, i) != pc.count)
    {
        uint2 s = b0.Load2(i * 8u), q = b1.Load2(i * 8u);
        int64_t up = int64_t((uint64_t(s.y) << 32) | uint64_t(s.x)) - int64_t((uint64_t(q.y) << 32) | uint64_t(q.x));
        d = float(up) * asfloat(0x2F800000u);             // * 2^-32, exact
    }
    st(b3, i, asuint(d));
}

// b0 = h, b1 = D, b2 = area -> b3 = h + G * D / A (G = pc.seed as float bits).
BX_KERNEL void s_hh(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    float dep = softDivFast(asfloat(pc.seed) * asfloat(ld(b1, i)), float(ld(b2, i)));
    st(b3, i, asuint(asfloat(ld(b0, i)) + dep));
}
