// Depression filling by basin merging (Borůvka), and equal-W components by
// min-hooking. Integer operations only; needs 64-bit integer atomics on
// storage buffers (shaderInt64 + shaderBufferInt64Atomics).
//
// Filled surface. W(c) = min over paths from c to the map edge of the largest
// height on the path (the minimal depression-free surface; Planchon-Darboux
// and priority-flood compute the same). Every cell descends (D8, to its lowest
// strictly lower neighbour) to a root: a pit, or a cell on the map edge. A
// basin is the set of cells with the same root; all basins rooted on the map
// edge form one node O ("ocean", id = count). With L(B) the minimax level from
// basin B to O, W(c) = max(h(c), L(B(c))), because c reaches its own root
// without climbing.
//
// L is computed on the basin graph with Borůvka rounds:
//  * every cell pair (u, v) on different nodes is an edge with the key
//    max(a(u), h(u), h(v), a(v)) << 32 | (u * 4 + direction), unique and
//    symmetric; a(u) = largest hook weight on the way from u's basin to the
//    root of its current node (0 at the start).
//  * every node except O takes its smallest edge (64-bit atomic min) and hooks
//    onto the node on the other side. With unique keys the only cycles are
//    mutual pairs; the smaller id becomes the root.
//  * pointer jumping gives every node its root and the largest hook weight on
//    the way (pathmax); basins add it to a and move to the root.
// A node's smallest edge leaves it at the level at which Kruskal would merge
// it, so L(node) = max(w, L(target)); per round this is the same minimax
// problem on the contracted graph, with the weights above. After the last
// round every basin is in O and a(B) = L(B). See RULES.md for the argument.
//
// Components (lake labels). Cells u, v (8-neighbours) with equal W are joined
// by min-hooking (atomic min of the parents' parents) and pointer jumping until
// nothing changes; the fixed point labels each component by its smallest
// index, whatever the order of the atomics.

import bx_terrain;
import bx_softmath;                                     // softDivFast (sediment)

struct Params
{
    uint count;     // cells
    uint mode;
    uint seed;
    uint base;      // log2 of the side length
};

[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] RWByteAddressBuffer b0;
[[vk::binding(1, 0)]] RWByteAddressBuffer b1;
[[vk::binding(2, 0)]] RWByteAddressBuffer b2;
[[vk::binding(3, 0)]] RWByteAddressBuffer b3;

#define WG 256
#define KERNEL [shader("compute")][numthreads(WG, 1, 1)]

uint ld(RWByteAddressBuffer b, uint i) { return b.Load(i * 4u); }
void st(RWByteAddressBuffer b, uint i, uint v) { b.Store(i * 4u, v); }

static const int FDX[4] = { 1, 0, 1, -1 };   // forward directions: E, S, SE, SW
static const int FDY[4] = { 0, 1, 1, 1 };

bool onEdge(uint i)
{
    uint w = 1u << pc.base;
    uint x = i & (w - 1u), y = i >> pc.base;
    return x == 0u || y == 0u || x == w - 1u || y == w - 1u;
}

// b0 = h keys -> b1 = D8 receiver: the lowest strictly lower neighbour
// (smallest index on ties), own index for pits and map-edge cells.
KERNEL void bn_rcv(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint best = ld(b0, i), r = i;
    if (!onEdge(i))
    {
        int w = int(1u << pc.base);
        for (int k = 0; k < 8; k++)
        {
            uint j = uint(int(i) + ndy(k) * w + ndx(k));
            uint hj = ld(b0, j);
            if (hj < best || (hj == best && r != i && j < r))
            {
                best = hj;
                r = j;
            }
        }
    }
    st(b1, i, r);
}

// b0 = roots -> b1 = basin of each cell (O = count for map-edge roots);
// b2 = basin state: node[B] at B, a[B] at count + 1 + B (count + 1 threads).
KERNEL void bn_label(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    if (i < n)
    {
        uint r = ld(b0, i);
        st(b1, i, onEdge(r) ? n : r);
    }
    st(b2, i, i);
    st(b2, n + 1u + i, 0u);
}

// Per round, b0 = basin of cell, b1 = basin state -> b2 = cell cache: current
// node at i, a at count + i; b3 = 64-bit slots, reset to all ones.
KERNEL void bn_cache(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    if (i < n)
    {
        uint b = ld(b0, i);
        st(b2, i, ld(b1, b));
        st(b2, n + i, ld(b1, n + 1u + b));
    }
    b3.Store2(i * 8u, uint2(0xFFFFFFFFu, 0xFFFFFFFFu));
}

// b0 = h keys, b1 = cell cache -> b3 = smallest edge key of every node except O.
KERNEL void bn_edges(uint3 id : SV_DispatchThreadID)
{
    uint u = id.x;
    uint n = pc.count;
    if (u >= n)
        return;
    int w = int(1u << pc.base);
    int x = int(u) & (w - 1), y = int(u >> pc.base);
    bool raw = (pc.mode & 1u) != 0u;                    // raw saddle keys (spill tree)
    uint nu = ld(b1, u), au = raw ? ld(b0, u) : max(ld(b1, n + u), ld(b0, u));
    for (int d = 0; d < 4; d++)
    {
        int vx = x + FDX[d], vy = y + FDY[d];
        if (vx < 0 || vx >= w || vy >= w)
            continue;
        uint v = uint(vy * w + vx);
        uint nv = ld(b1, v);
        if (nv == nu)
            continue;
        uint k = max(au, raw ? ld(b0, v) : max(ld(b1, n + v), ld(b0, v)));
        uint64_t key = (uint64_t(k) << 32) | uint64_t(u * 4u + uint(d));
        if (nu != n)
            b3.InterlockedMinU64(nu * 8u, key);
        if (nv != n)
            b3.InterlockedMinU64(nv * 8u, key);
    }
}

// b0 = slots, b1 = cell cache -> b2 = hook: parent at i, weight at count + 1 + i;
// b3[3] = 1 if some node hooked.
KERNEL void bn_hook(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    uint2 s = b0.Load2(i * 8u);
    uint p = i, m = 0u;
    if (!(s.x == 0xFFFFFFFFu && s.y == 0xFFFFFFFFu))
    {
        uint e = s.x;                                   // low word: u * 4 + direction
        uint u = e >> 2u, d = e & 3u;
        int w = int(1u << pc.base);
        uint v = uint(int(u) + FDY[d] * w + FDX[d]);
        uint nu = ld(b1, u), nv = ld(b1, v);
        p = nu == i ? nv : nu;
        m = s.y;
        b3.Store(12u, 1u);
    }
    st(b2, i, p);
    st(b2, n + 1u + i, m);
    st(b2, 2u * (n + 1u) + i, s.x);                     // edge index of the hook (raw mode)
}

// Mutual pairs: the smaller id becomes a root. b0 -> b1 (parent, weight).
// In raw mode every node that still hooks appends its edge to the spill-tree
// edge list b2 (count at word 0, (edge index, key) pairs from word 4): each
// minimum spanning tree edge exactly once, a mutual pair's edge by the larger id.
KERNEL void bn_mutual(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    uint p = ld(b0, i), m = ld(b0, n + 1u + i);
    if (p != i && ld(b0, p) == i && i < p)
    {
        p = i;
        m = 0u;
    }
    st(b1, i, p);
    st(b1, n + 1u + i, m);
    if ((pc.mode & 1u) != 0u && p != i)
    {
        uint pos;
        b2.InterlockedAdd(0u, 1u, pos);
        b2.Store2((4u + 2u * pos) * 4u, uint2(ld(b0, 2u * (n + 1u) + i), m));
    }
}

// Pointer jumping with pathmax: P' = P(P), M' = max(M, M(P)). b0 -> b1, b3[3] = changed.
KERNEL void bn_jump(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    uint p = ld(b0, i), m = ld(b0, n + 1u + i);
    uint pp = ld(b0, p), mp = ld(b0, n + 1u + p);
    st(b1, i, pp);
    st(b1, n + 1u + i, max(m, mp));
    if (pp != p)
        b3.Store(12u, 1u);
}

// b0 = (root, pathmax) per node -> b1 = basin state, in place.
KERNEL void bn_update(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i > n)
        return;
    uint nd = ld(b1, i);
    st(b1, i, ld(b0, nd));
    st(b1, n + 1u + i, max(ld(b1, n + 1u + i), ld(b0, n + 1u + nd)));
}

// b0 = h keys, b1 = basin of cell, b2 = basin state -> b3 = W keys.
KERNEL void bn_final(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint n = pc.count;
    if (i >= n)
        return;
    st(b3, i, max(ld(b0, i), ld(b2, n + 1u + ld(b1, i))));
}

// ---- components of equal W. Reads and atomics go to different buffers, so
// no plain load races with an atomic: a round is copy P -> Q, cc_hook (reads
// P, atomic min into Q), cc_jump (Q -> P).

KERNEL void cc_init(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        st(b1, id.x, id.x);
}

// b0 = W keys, b1 = P, b2 = Q (atomic min), b3[3] = changed. For every
// equal-W edge the larger of the two roots P(P(.)) is hooked onto the smaller.
KERNEL void cc_hook(uint3 id : SV_DispatchThreadID)
{
    uint u = id.x;
    if (u >= pc.count)
        return;
    int w = int(1u << pc.base);
    int x = int(u) & (w - 1), y = int(u >> pc.base);
    uint wu = ld(b0, u);
    uint pu = ld(b1, ld(b1, u));
    for (int d = 0; d < 4; d++)
    {
        int vx = x + FDX[d], vy = y + FDY[d];
        if (vx < 0 || vx >= w || vy >= w)
            continue;
        uint v = uint(vy * w + vx);
        if (ld(b0, v) != wu)
            continue;
        uint pv = ld(b1, ld(b1, v));
        if (pu == pv)
            continue;
        uint old;
        if (pu < pv)
            b2.InterlockedMin(pv * 4u, pu, old);
        else
            b2.InterlockedMin(pu * 4u, pv, old);
        b3.Store(12u, 1u);
    }
}

// b0 = Q -> b1 = P(i) = Q(Q(i)), b3[3] = changed.
KERNEL void cc_jump(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint q = ld(b0, i), qq = ld(b0, q);
    st(b1, i, qq);
    if (qq != q)
        b3.Store(12u, 1u);
}

// ---- flat distance by breadth-first search (level-synchronous frontier).
// dist(c) = 0 on the map edge and where a neighbour has a lower W, else
// 1 + min over equal-W neighbours: the length of the shortest equal-W path to
// such a cell. Level L marks every unvisited equal-W neighbour of the level-L
// frontier with L + 1 (atomic compare-exchange INF -> L + 1) and appends it to
// the next frontier. The first level that reaches a cell is its distance, so
// the values do not depend on the order inside a level. Frontier buffers:
// word 0 = count, cells from word 4.

uint validMask(uint i, out int x, out int y)
{
    int w = int(1u << pc.base);
    x = int(i) & (w - 1);
    y = int(i >> pc.base);
    uint valid = 0u;
    for (int k = 0; k < 8; k++)
    {
        int nx = x + ndx(k), ny = y + ndy(k);
        if (nx >= 0 && ny >= 0 && nx < w && ny < w)
            valid |= 1u << uint(k);
    }
    return valid;
}

void push(RWByteAddressBuffer f, uint cell)
{
    uint pos;
    f.InterlockedAdd(0u, 1u, pos);
    f.Store((4u + pos) * 4u, cell);
}

// b0 = W keys -> b1 = dist (0 on sources, INF elsewhere), b2 = frontier (sources).
KERNEL void fd_init(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    int x, y;
    uint valid = validMask(i, x, y);
    int w = int(1u << pc.base);
    uint wi = ld(b0, i);
    bool source = valid != 0xFFu;                       // map edge
    for (int k = 0; k < 8 && !source; k++)
        if ((valid & (1u << uint(k))) != 0u && ld(b0, uint((y + ndy(k)) * w + x + ndx(k))) < wi)
            source = true;
    st(b1, i, source ? 0u : INF);
    if (source)
        push(b2, i);
}

// One thread: b2 = current frontier -> b3 = indirect group count (x, 1, 1);
// b1 = next frontier, count reset to 0.
KERNEL void fd_args(uint3 id : SV_DispatchThreadID)
{
    if (id.x != 0u)
        return;
    uint c = b2.Load(0u);
    b3.Store3(0u, uint3((c + WG - 1u) / WG, 1u, 1u));
    b1.Store(0u, 0u);
}

// Level pc.seed: b0 = W keys, b1 = dist, b2 = current frontier -> b3 = next frontier.
// New cells are collected in shared memory and appended with one global
// atomic per workgroup (the order inside the frontier does not matter).
groupshared uint sNew[WG * 8];
groupshared uint sNewCount, sNewBase;

[shader("compute")][numthreads(WG, 1, 1)]
void fd_expand(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint t = id.x, lid = lid3.x;
    if (lid == 0u)
        sNewCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (t < b2.Load(0u))
    {
        uint c = b2.Load((4u + t) * 4u);
        int x, y;
        uint valid = validMask(c, x, y);
        int w = int(1u << pc.base);
        uint wc = ld(b0, c);
        for (int k = 0; k < 8; k++)
        {
            if ((valid & (1u << uint(k))) == 0u)
                continue;
            uint j = uint((y + ndy(k)) * w + x + ndx(k));
            if (ld(b0, j) != wc)
                continue;
            uint old;
            b1.InterlockedCompareExchange(j * 4u, INF, pc.seed + 1u, old);
            if (old == INF)
            {
                uint pos;
                InterlockedAdd(sNewCount, 1u, pos);
                sNew[pos] = j;
            }
        }
    }
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u && sNewCount != 0u)
        b3.InterlockedAdd(0u, sNewCount, sNewBase);
    GroupMemoryBarrierWithGroupSync();
    for (uint k = lid; k < sNewCount; k += uint(WG))
        b3.Store((4u + sNewBase + k) * 4u, sNew[k]);
}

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
KERNEL void s_q(uint3 id : SV_DispatchThreadID)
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
KERNEL void s_accum(uint3 id : SV_DispatchThreadID)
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
KERNEL void s_strict(uint3 id : SV_DispatchThreadID)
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
KERNEL void s_hh(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    float dep = softDivFast(asfloat(pc.seed) * asfloat(ld(b1, i)), float(ld(b2, i)));
    st(b3, i, asuint(asfloat(ld(b0, i)) + dep));
}
