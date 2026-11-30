// Terrain on the GPU, deterministically: depression handling, chunked
// windows of it, and an implicit stream-power erosion step.
//
// Every iterative step here computes the unique fixed point of a monotone
// operator with exact operations (min/max on order-preserving integer keys,
// integer counts), so the result does not depend on the update schedule,
// tile size or number of passes, only on the input:
//
//  * fill   : W(c) = max(h(c), min over neighbours W(n)), map edge fixed at h
//             (Planchon-Darboux without epsilon). The unique fixed point is the
//             minimal depression-free surface, the same one priority-flood
//             computes; W > h marks lake cells, W is the lake surface.
//  * dist   : on flats of equal W, distance (in cells) to the nearest cell that
//             can drain: a lower neighbour or the map edge. Flat cells drain
//             towards decreasing distance.
//  * label  : 8-connected components of equal W, labelled by their smallest
//             cell index.
//  * area   : drainage area, A(c) = 1 + sum of A over the cells draining to c.
//
// The per-cell updates are in slang/bx_terrain.slang (shared with the
// Slang CPU build); this file only schedules them in 32 x 32 tiles.
// Host side and CPU reference (priority-flood and breadth-first search, i.e.
// different algorithms): tools/BitExactCheck/Depressions.cs, Chunks.cs,
// Erosion.cs.
//
// Heights travel as order-preserving keys: key(x) = bits(x) ^ (x < 0 ? ~0 :
// 0x80000000), so uint order equals float order and -0 < +0 (no FMin/FMax,
// whose handling of signed zeros is implementation-defined).

import bx_noise;
import bx_softmath;                                      // exact sqrt and division
import bx_terrain;                                       // the per-cell operators

struct Params
{
    uint count;     // cells
    uint mode;      // relaxation: 0 fill, 1 dist, 2 label, 3 drainage area;
                    // bits 8..15: chunk width in tiles (0 = whole map)
                    // for the window kernels, seed = chunk origin in tiles (x | y << 16)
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

uint ldu(RWByteAddressBuffer b, uint i) { return b.Load(i * 4u); }
void stu(RWByteAddressBuffer b, uint i, uint v) { b.Store(i * 4u, v); }
uint key(uint bits) { return hkey(bits); }

// b0 = heights (float bits) -> b1 = keys of heights, b2 = initial W
// (key of h on the map edge, INF inside).
KERNEL void t_init(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint w = 1u << pc.base;
    uint x = i & (w - 1u), y = i >> pc.base;
    uint hk = key(ldu(b0, i));
    stu(b1, i, hk);
    bool edge = x == 0u || y == 0u || x == w - 1u || y == w - 1u;
    stu(b2, i, edge ? hk : INF);
}

// ---- tile relaxation: 32 x 32 cells per workgroup, one-cell halo, Jacobi
// iterations in shared memory until the tile is stable (at most LOCAL_MAX),
// then the interior is written out. b0 = aux (h keys for fill, W keys for
// dist/label, receivers for area), b1 = values in, b2 = values out,
// b3[3] = "something changed".

#define TS 32
#define TH (TS + 2)
static const uint LOCAL_MAX = 96u;
groupshared uint sAux[TH * TH];
groupshared uint sV0[TH * TH];
groupshared uint sV1[TH * TH];
groupshared uint sChanged;

// Tile of this workgroup: the whole map, or a chunk window of it.
int2 tileOf(uint gid, int w)
{
    uint ct = (pc.mode >> 8u) & 0xFFu;
    if (ct == 0u)
        return int2(int(gid % uint(w / TS)), int(gid / uint(w / TS)));   // unsigned: no OpSRem
    return int2(int(pc.seed & 0xFFFFu) + int(gid % ct), int(pc.seed >> 16u) + int(gid / ct));
}

uint relax(uint mode, int lx, int ly, int gx, int gy, int w, bool useV1)
{
    int si = ly * TH + lx;
    uint nv[8], na[8];
    uint valid = 0u;
    for (int k = 0; k < 8; k++)
    {
        int nx = gx + ndx(k), ny = gy + ndy(k);
        if (nx >= 0 && ny >= 0 && nx < w && ny < w)
            valid |= 1u << uint(k);
        int ni = (ly + ndy(k)) * TH + lx + ndx(k);
        nv[k] = useV1 ? sV1[ni] : sV0[ni];
        na[k] = sAux[ni];
    }
    bool edge = gx == 0 || gy == 0 || gx == w - 1 || gy == w - 1;
    return relaxCell(mode, useV1 ? sV1[si] : sV0[si], sAux[si], uint(gy * w + gx), edge, valid, nv, na);
}

[shader("compute")][numthreads(WG, 1, 1)]
void t_relax(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    uint lid = lid3.x;
    int w = int(1u << pc.base);
    int2 t = tileOf(gid3.x, w);
    int ox = t.x * TS - 1, oy = t.y * TS - 1;
    for (uint s = lid; s < uint(TH * TH); s += uint(WG))
    {
        int gx = ox + int(s % uint(TH)), gy = oy + int(s / uint(TH));
        bool inside = gx >= 0 && gy >= 0 && gx < w && gy < w;
        uint gi = uint(gy * w + gx);
        uint v = inside ? ldu(b1, gi) : INF;
        sV0[s] = v;
        sV1[s] = v;
        sAux[s] = inside ? ldu(b0, gi) : INF;
    }
    GroupMemoryBarrierWithGroupSync();
    bool useV1 = false;                                 // current values live in sV0
    for (uint it = 0u; it < LOCAL_MAX; it++)
    {
        if (lid == 0u)
            sChanged = 0u;
        GroupMemoryBarrierWithGroupSync();
        uint changed = 0u;
        for (uint c = lid; c < uint(TS * TS); c += uint(WG))
        {
            int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
            uint nv = relax(pc.mode & 0xFFu, lx, ly, ox + lx, oy + ly, w, useV1);
            int si = ly * TH + lx;
            uint old = useV1 ? sV1[si] : sV0[si];
            if (useV1) sV0[si] = nv; else sV1[si] = nv;
            if (nv != old)
                changed = 1u;
        }
        if (changed != 0u)
            InterlockedOr(sChanged, 1u);
        GroupMemoryBarrierWithGroupSync();
        useV1 = !useV1;
        uint any = sChanged;
        GroupMemoryBarrierWithGroupSync();
        if (any == 0u)
            break;
    }
    bool wrote = false;
    for (uint c = lid; c < uint(TS * TS); c += uint(WG))
    {
        int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
        int si = ly * TH + lx;
        uint v = useV1 ? sV1[si] : sV0[si];
        uint gi = uint((oy + ly) * w + ox + lx);
        if (v != ldu(b1, gi))
            wrote = true;
        stu(b2, gi, v);
    }
    if (wrote)
        b3.Store(12u, 1u);
}

// ---- flat distance by active tiles (block fast iterative method).
// Same per-cell operator and tiles as t_relax (mode 1), but each round runs
// only the tiles in a list, read by indirect dispatch. A tile that lowers a
// value on its border puts its 8 neighbour tiles in the next list; one that
// hit LOCAL_MAX before it was stable puts itself there. Values only decrease
// and stay lengths of real paths, so when the list is empty every tile is
// stable with its final halo: the same fixed point as the full sweeps.
// Global values are read and lowered with atomics (no plain load races a
// write). List buffers: word 0 = count, tiles from word 4, then one round
// stamp per tile (dedupes a tile within one round).

uint aload(RWByteAddressBuffer b, uint i) { uint v; b.InterlockedOr(i * 4u, 0u, v); return v; }

void enqueue(RWByteAddressBuffer list, uint tile, uint tiles, uint stamp)
{
    uint old;
    list.InterlockedMax((4u + tiles + tile) * 4u, stamp, old);
    if (old < stamp)
    {
        uint pos;
        list.InterlockedAdd(0u, 1u, pos);
        list.Store((4u + pos) * 4u, tile);
    }
}

// b0 = W keys -> b1 = dist (0 at sources, INF elsewhere); b3 = first tile list
// (every tile with an INF cell), stamp 1.
KERNEL void bk_seed(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    int w = int(1u << pc.base);
    int x = int(i) & (w - 1), y = int(i >> pc.base);
    uint wi = ldu(b0, i);
    bool source = x == 0 || y == 0 || x == w - 1 || y == w - 1;
    for (int k = 0; k < 8 && !source; k++)
        if (ldu(b0, uint((y + ndy(k)) * w + x + ndx(k))) < wi)
            source = true;
    stu(b1, i, source ? 0u : INF);
    if (!source)
    {
        uint tpr = uint(w / TS);
        enqueue(b3, uint(y / TS) * tpr + uint(x / TS), tpr * tpr, 1u);
    }
}

// One thread: b2 = current list -> b3 = indirect (count, 1, 1); b1 = next list, count reset.
KERNEL void bk_args(uint3 id : SV_DispatchThreadID)
{
    if (id.x != 0u)
        return;
    b3.Store3(0u, uint3(b2.Load(0u), 1u, 1u));
    b1.Store(0u, 0u);
}

groupshared uint sOld[TH * TH];
groupshared uint sBorder;

// Round pc.seed: b0 = W keys, b1 = dist (atomic), b2 = current list -> b3 = next list.
[shader("compute")][numthreads(WG, 1, 1)]
void bk_relax(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    uint lid = lid3.x;
    int w = int(1u << pc.base);
    uint tpr = uint(w / TS), tiles = tpr * tpr;
    uint tile = b2.Load((4u + gid3.x) * 4u);
    int tx = int(tile % tpr), ty = int(tile / tpr);
    int ox = tx * TS - 1, oy = ty * TS - 1;
    for (uint s = lid; s < uint(TH * TH); s += uint(WG))
    {
        int gx = ox + int(s % uint(TH)), gy = oy + int(s / uint(TH));
        bool inside = gx >= 0 && gy >= 0 && gx < w && gy < w;
        uint gi = uint(gy * w + gx);
        uint v = inside ? aload(b1, gi) : INF;
        sV0[s] = v;
        sV1[s] = v;
        sOld[s] = v;
        sAux[s] = inside ? ldu(b0, gi) : INF;
    }
    if (lid == 0u)
        sBorder = 0u;
    GroupMemoryBarrierWithGroupSync();
    bool useV1 = false;
    bool stable = false;
    for (uint it = 0u; it < LOCAL_MAX; it++)
    {
        if (lid == 0u)
            sChanged = 0u;
        GroupMemoryBarrierWithGroupSync();
        uint changed = 0u;
        for (uint c = lid; c < uint(TS * TS); c += uint(WG))
        {
            int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
            uint nv = relax(1u, lx, ly, ox + lx, oy + ly, w, useV1);
            int si = ly * TH + lx;
            uint old = useV1 ? sV1[si] : sV0[si];
            if (useV1) sV0[si] = nv; else sV1[si] = nv;
            if (nv != old)
                changed = 1u;
        }
        if (changed != 0u)
            InterlockedOr(sChanged, 1u);
        GroupMemoryBarrierWithGroupSync();
        useV1 = !useV1;
        uint any = sChanged;
        GroupMemoryBarrierWithGroupSync();
        if (any == 0u)
        {
            stable = true;
            break;
        }
    }
    for (uint c = lid; c < uint(TS * TS); c += uint(WG))
    {
        int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
        int si = ly * TH + lx;
        uint v = useV1 ? sV1[si] : sV0[si];
        if (v < sOld[si])
        {
            uint gi = uint((oy + ly) * w + ox + lx), prev;
            b1.InterlockedMin(gi * 4u, v, prev);
            if (lx == 1 || ly == 1 || lx == TS || ly == TS)
                InterlockedOr(sBorder, 1u);
        }
    }
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u)
    {
        uint stamp = pc.seed + 1u;
        if (sBorder != 0u)
            for (int k = 0; k < 8; k++)
            {
                int nx = tx + ndx(k), ny = ty + ndy(k);
                if (nx >= 0 && ny >= 0 && nx < int(tpr) && ny < int(tpr))
                    enqueue(b3, uint(ny) * tpr + uint(nx), tiles, stamp);
            }
        if (!stable)
            enqueue(b3, tile, tiles, stamp);
    }
}

// b1[i] = pc.seed for i < count (clearing and constant fills).
KERNEL void t_fill(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        stu(b1, id.x, pc.seed);
}

// b0 = W keys -> b1 = initial dist (INF everywhere), b2 = initial label (own index).
KERNEL void t_flat_init(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    stu(b1, i, INF);
    stu(b2, i, i);
}

// Receivers on the filled surface. b0 = W keys, b1 = dist, b2 -> receiver
// (count = off the map edge), b3 -> exit pointer (own index on drain cells,
// receiver on flat cells) for the exit search.
void receiverAt(uint i)
{
    int w = int(1u << pc.base);
    int x = int(i) & (w - 1), y = int(i >> pc.base);
    uint nw[8], nd[8], nidx[8];
    uint valid = 0u;
    for (int k = 0; k < 8; k++)
    {
        int nx = x + ndx(k), ny = y + ndy(k);
        bool on = nx >= 0 && ny >= 0 && nx < w && ny < w;
        uint n = on ? uint(ny * w + nx) : i;
        valid |= on ? 1u << uint(k) : 0u;
        nw[k] = ldu(b0, n);
        nd[k] = ldu(b1, n);
        nidx[k] = n;
    }
    uint2 r = receiverCell(ldu(b0, i), ldu(b1, i), i, valid, nw, nd, nidx, pc.count);
    stu(b2, i, r.x);
    stu(b3, i, r.y);
}

KERNEL void t_receiver(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        receiverAt(id.x);
}

// The same over a chunk window (reads W and dist one cell beyond it).
[shader("compute")][numthreads(WG, 1, 1)]
void t_win_receiver(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    int w = int(1u << pc.base);
    int2 t = tileOf(gid3.x, w);
    for (uint c = lid3.x; c < uint(TS * TS); c += uint(WG))
        receiverAt(uint((t.y * TS + int(c / uint(TS))) * w + t.x * TS + int(c % uint(TS))));
}

// Exit search by pointer jumping: E'(j) = E(E(j)). b0 -> b1, b3[3] = changed.
KERNEL void t_jump_self(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint e = ldu(b0, j);
    uint e2 = ldu(b0, e);
    stu(b1, j, e2);
    if (e2 != e)
        b3.Store(12u, 1u);
}

// Root of the original D8 receivers by pointer jumping: R(j) = own index for a
// pit or edge outlet, else the receiver; then R'(j) = R(R(j)). b0 = original
// receivers -> b1 = R0.
KERNEL void t_root_init(uint3 id : SV_DispatchThreadID)
{
    uint j = id.x;
    if (j >= pc.count)
        return;
    uint r = ldu(b0, j);
    stu(b1, j, r == pc.count ? j : r);
}

// Per-label statistics (integer atomics only). b0 = W keys, b1 = label,
// b2 = h keys, b3 = stats: [4 * label + 0] submerged cells, [+1] flat cells.
KERNEL void t_lake_count(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint l = ldu(b1, i);
    uint old;
    b3.InterlockedAdd((4u * l + 1u) * 4u, 1u, old);
    if (ldu(b0, i) > ldu(b2, i))
        b3.InterlockedAdd((4u * l + 0u) * 4u, 1u, old);
}

// Catchment of each lake: every cell whose original D8 path ends in a pit on
// that lake's flat. b0 = roots, b1 = label, b3 = stats [4 * label + 2].
KERNEL void t_catchment(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint l = ldu(b1, ldu(b0, i));
    if (b3.Load((4u * l + 0u) * 4u) != 0u)
    {
        uint old;
        b3.InterlockedAdd((4u * l + 2u) * 4u, 1u, old);
    }
}

// ---- chunk windows (one workgroup per 32 x 32 tile of the window)

// Pointwise start of a chunk: heights from global coordinates (margin 0),
// their keys, and the initial W into both buffers. b0 = h, b1 = h keys,
// b2 / b3 = W. Same map as f_height in primitives.slang (seed 0xF10A, 8 octaves).
[shader("compute")][numthreads(WG, 1, 1)]
void t_win_height(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    int w = int(1u << pc.base);
    int2 t = tileOf(gid3.x, w);
    for (uint c = lid3.x; c < uint(TS * TS); c += uint(WG))
    {
        int gx = t.x * TS + int(c % uint(TS)), gy = t.y * TS + int(c / uint(TS));
        uint x = uint(gx), y = uint(gy);
        float h = exampleHeight(x, y);
        uint i = uint(gy * w + gx);
        uint hk = key(asuint(h));
        stu(b0, i, asuint(h));
        stu(b1, i, hk);
        bool edge = gx == 0 || gy == 0 || gx == w - 1 || gy == w - 1;
        stu(b2, i, edge ? hk : INF);
        stu(b3, i, edge ? hk : INF);
    }
}

// b1[i] = b2[i] = pc.count over the window (initial dist, area); with
// (pc.mode >> 16) == 1 the own index instead (initial label).
[shader("compute")][numthreads(WG, 1, 1)]
void t_win_set(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    int w = int(1u << pc.base);
    int2 t = tileOf(gid3.x, w);
    for (uint c = lid3.x; c < uint(TS * TS); c += uint(WG))
    {
        uint i = uint((t.y * TS + int(c / uint(TS))) * w + t.x * TS + int(c % uint(TS)));
        uint v = (pc.mode >> 16u) == 1u ? i : pc.count;
        stu(b1, i, v);
        stu(b2, i, v);
    }
}

// Copy the window from b1 to b2.
[shader("compute")][numthreads(WG, 1, 1)]
void t_win_copy(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    int w = int(1u << pc.base);
    int2 t = tileOf(gid3.x, w);
    for (uint c = lid3.x; c < uint(TS * TS); c += uint(WG))
    {
        uint i = uint((t.y * TS + int(c / uint(TS))) * w + t.x * TS + int(c % uint(TS)));
        stu(b2, i, ldu(b1, i));
    }
}

// ---- stream-power erosion, implicit in time (Braun & Willett 2013)
//
// With receivers r(i) and drainage area A(i), one step solves
//   h'(i) = h(i) + dt U - dt K sqrt(A(i)) / L(i) * (h'(i) - h'(r(i)))
// i.e. h'(i) = a(i) + b(i) h'(r(i)) with F = dt K sqrt(A) / L,
// a = (h + dt U) / (1 + F), b = F / (1 + F). The chain of affine maps is
// composed by pointer jumping (a, b) <- (a + b a(p), b b(p)), p <- p(p) in
// synchronous rounds, so the rounding of every value is fixed by the tree,
// not by scheduling. Terminal cells: map edge (h' = h, base level) and lake
// cells (h' = h + dt U, no incision under water). sqrt and the divisions are
// the exact software versions. pc.seed = bits of dt K, pc.mode = bits of dt U.

// b0 = W keys, b1 = h keys, b2 = receivers -> b3 = p (count for terminals).
KERNEL void e_pointer(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    bool lake = ldu(b0, i) > ldu(b1, i);
    stu(b3, i, lake ? pc.count : ldu(b2, i));
}

// b0 = h, b1 = p, b2 = area -> b3 = (a, b, p) triples.
KERNEL void e_coef(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    uint w = 1u << pc.base;
    uint x = i & (w - 1u), y = i >> pc.base;
    float h = asfloat(ldu(b0, i));
    uint p = ldu(b1, i);
    float dtK = asfloat(pc.seed), dtU = asfloat(pc.mode);
    bool edge = x == 0u || y == 0u || x == w - 1u || y == w - 1u;
    float a, b;
    if (p == pc.count)
    {
        a = edge ? h : h + dtU;
        b = 0.0f;
    }
    else
    {
        uint px = p & (w - 1u), py = p >> pc.base;
        bool diag = px != x && py != y;
        float f = dtK * softSqrtFast(float(ldu(b2, i)));
        if (diag)
            f = f * asfloat(0x3F3504F3u);                // / sqrt(2) as a multiply by its rounded inverse
        float d = 1.0f + f;
        a = softDivFast(h + dtU, d);
        b = softDivFast(f, d);
    }
    b3.Store(i * 12u, asuint(a));
    b3.Store(i * 12u + 4u, asuint(b));
    b3.Store(i * 12u + 8u, p);
}

// One composition round: b0 = triples in -> b1 = triples out; b3[3] = changed.
KERNEL void e_jump(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    if (i >= pc.count)
        return;
    float a = asfloat(b0.Load(i * 12u)), b = asfloat(b0.Load(i * 12u + 4u));
    uint p = b0.Load(i * 12u + 8u);
    if (p != pc.count)
    {
        float ap = asfloat(b0.Load(p * 12u)), bp = asfloat(b0.Load(p * 12u + 4u));
        uint pp = b0.Load(p * 12u + 8u);
        a = a + b * ap;
        b = b * bp;
        p = pp;
        b3.Store(12u, 1u);
    }
    b1.Store(i * 12u, asuint(a));
    b1.Store(i * 12u + 4u, asuint(b));
    b1.Store(i * 12u + 8u, p);
}

// b0 = triples -> b1 = new heights (a).
KERNEL void e_final(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
        stu(b1, id.x, b0.Load(id.x * 12u));
}
