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

// ---- flat distance by active tiles in four colours, swept (bk_sweep).
// The same fixed point as bk_relax, scheduled differently:
//  * Tiles have colour (tx & 1) | (ty & 1) << 1 and round r runs only colour
//    r & 3. Two tiles of one colour are a tile apart, so no tile's interior is
//    in the halo of another tile of the same round: halos are read and
//    interiors written with plain loads and stores, without races.
//  * Inside a tile, four sweeps run at once on four copies (down, up, right,
//    left; 32 threads each, one row or column per step), each taking
//    d = min(d, d(neighbour) + 1) over the equal-W neighbours behind it, then
//    the copies are combined by min. Repeated until nothing changes (at most
//    SWEEP_MAX times; a tile that is still changing runs again 4 rounds
//    later).
//  * A lowered cell wakes only the neighbour tiles whose halo holds it, for
//    the next round of their colour.
// Every step lowers a value to the length of a real path, so the result is
// the unique fixed point whatever the order (same bits as bk_relax and the
// breadth-first search).
//
// Lists: 5 lists of (4 + tiles) words (word 0 = count, tiles from word 4),
// round r appends to list (r + k) % 5 for round r + k (k = 1..4), then one
// stamp word per tile (the round it is queued for, + 1).

#define SWG 128
static const uint SWEEP_MAX = 8u;
groupshared uint sD[TH * TH];
groupshared uint sS[4 * TH * TH];
groupshared uint sMask[TS * TS];
groupshared uint sWake, sMore;

uint sweepInc(uint d) { return d == INF ? INF : d + 1u; }

uint listBase(uint list, uint tiles) { return list * (4u + tiles); }

void enqueueRound(RWByteAddressBuffer lists, uint tile, uint tiles, uint round)
{
    uint old;
    lists.InterlockedMax((5u * (4u + tiles) + tile) * 4u, round + 1u, old);
    if (old < round + 1u)
    {
        uint b = listBase(round % 5u, tiles), pos;
        lists.InterlockedAdd(b * 4u, 1u, pos);
        lists.Store((b + 4u + pos) * 4u, tile);
    }
}

uint tileColour(uint tx, uint ty) { return (tx & 1u) | ((ty & 1u) << 1u); }

// b0 = W keys -> b1 = dist (0 at sources, INF elsewhere); b3 = lists: every
// tile with an INF cell, queued for round = its colour.
KERNEL void bk_sseed(uint3 id : SV_DispatchThreadID)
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
        uint tpr = uint(w / TS), tx = uint(x / TS), ty = uint(y / TS);
        enqueueRound(b3, ty * tpr + tx, tpr * tpr, tileColour(tx, ty));
    }
}

// One thread, before round pc.seed: b2 = lists -> b3 = indirect (count of
// list round % 5, 1, 1), word 4 = tiles still queued in any list; the list of
// the previous round is emptied.
KERNEL void bk_sargs(uint3 id : SV_DispatchThreadID)
{
    if (id.x != 0u)
        return;
    uint w = 1u << pc.base, tpr = w / uint(TS), tiles = tpr * tpr, r = pc.seed;
    if (r > 0u)
        b2.Store(listBase((r - 1u) % 5u, tiles) * 4u, 0u);
    uint total = 0u;
    for (uint k = 0u; k < 5u; k++)
        total += b2.Load(listBase(k, tiles) * 4u);
    b3.Store3(0u, uint3(b2.Load(listBase(r % 5u, tiles) * 4u), 1u, 1u));
    b3.Store(16u, total);
}

// Round pc.seed (colour pc.seed & 3): b0 = W keys, b1 = dist, b2 = lists.
[shader("compute")][numthreads(SWG, 1, 1)]
void bk_sweep(uint3 lid3 : SV_GroupThreadID, uint3 gid3 : SV_GroupID)
{
    uint lid = lid3.x;
    int w = int(1u << pc.base);
    uint tpr = uint(w / TS), tiles = tpr * tpr, round = pc.seed;
    uint tile = b2.Load((listBase(round % 5u, tiles) + 4u + gid3.x) * 4u);
    int tx = int(tile % tpr), ty = int(tile / tpr);
    int ox = tx * TS - 1, oy = ty * TS - 1;
    // Load dist and W (W in the first copy for now).
    for (uint s = lid; s < uint(TH * TH); s += uint(SWG))
    {
        int gx = ox + int(s % uint(TH)), gy = oy + int(s / uint(TH));
        bool inside = gx >= 0 && gy >= 0 && gx < w && gy < w;
        uint gi = uint(gy * w + gx);
        sD[s] = inside ? ldu(b1, gi) : INF;
        sS[s] = inside ? ldu(b0, gi) : INF;
    }
    if (lid == 0u)
        sWake = 0u;
    GroupMemoryBarrierWithGroupSync();
    // Mask of the equal-W neighbours inside the map, bit k = neighbour k.
    for (uint c = lid; c < uint(TS * TS); c += uint(SWG))
    {
        int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
        int gx = ox + lx, gy = oy + ly;
        uint wc = sS[ly * TH + lx], m = 0u;
        for (int k = 0; k < 8; k++)
        {
            int nx = gx + ndx(k), ny = gy + ndy(k);
            if (nx >= 0 && ny >= 0 && nx < w && ny < w && sS[(ly + ndy(k)) * TH + lx + ndx(k)] == wc)
                m |= 1u << uint(k);
        }
        sMask[c] = m;
    }
    GroupMemoryBarrierWithGroupSync();
    uint q = lid >> 5u, lane = lid & 31u;
    bool stable = false;
    for (uint it = 0u; it < SWEEP_MAX; it++)
    {
        for (uint s = lid; s < uint(TH * TH); s += uint(SWG))
        {
            uint v = sD[s];
            sS[s] = v;
            sS[TH * TH + s] = v;
            sS[2 * TH * TH + s] = v;
            sS[3 * TH * TH + s] = v;
        }
        if (lid == 0u)
            sMore = 0u;
        GroupMemoryBarrierWithGroupSync();
        uint cb = q * uint(TH * TH);
        for (uint step = 0u; step < uint(TS); step++)
        {
            // q 0: rows downwards (reads row y - 1: k = 3, 6, 7); q 1: rows upwards
            // (row y + 1: k = 2, 4, 5); q 2: columns rightwards (column x - 1:
            // k = 1, 5, 7); q 3: columns leftwards (column x + 1: k = 0, 4, 6).
            int lx, ly;
            if (q < 2u) { lx = int(lane) + 1; ly = q == 0u ? int(step) + 1 : TS - int(step); }
            else { ly = int(lane) + 1; lx = q == 2u ? int(step) + 1 : TS - int(step); }
            uint m = sMask[uint(ly - 1) * uint(TS) + uint(lx - 1)];
            uint si = uint(ly * TH + lx);
            uint d = sS[cb + si];
            uint ka = q == 0u ? 3u : q == 1u ? 2u : q == 2u ? 1u : 0u;
            uint kb = q == 0u ? 6u : q == 1u ? 4u : q == 2u ? 5u : 4u;
            uint kc = q == 0u ? 7u : q == 1u ? 5u : q == 2u ? 7u : 6u;
            if ((m & (1u << ka)) != 0u) d = min(d, sweepInc(sS[cb + uint((ly + ndy(int(ka))) * TH + lx + ndx(int(ka)))]));
            if ((m & (1u << kb)) != 0u) d = min(d, sweepInc(sS[cb + uint((ly + ndy(int(kb))) * TH + lx + ndx(int(kb)))]));
            if ((m & (1u << kc)) != 0u) d = min(d, sweepInc(sS[cb + uint((ly + ndy(int(kc))) * TH + lx + ndx(int(kc)))]));
            sS[cb + si] = d;
            GroupMemoryBarrierWithGroupSync();
        }
        uint more = 0u;
        for (uint c = lid; c < uint(TS * TS); c += uint(SWG))
        {
            int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
            uint si = uint(ly * TH + lx);
            uint v = min(min(sS[si], sS[TH * TH + si]), min(sS[2 * TH * TH + si], sS[3 * TH * TH + si]));
            if (v < sD[si])
            {
                sD[si] = v;
                more = 1u;
            }
        }
        if (more != 0u)
            InterlockedOr(sMore, 1u);
        GroupMemoryBarrierWithGroupSync();
        uint any = sMore;
        GroupMemoryBarrierWithGroupSync();
        if (any == 0u)
        {
            stable = true;
            break;
        }
    }
    // Write the lowered interior cells; note the neighbour tiles whose halo holds one.
    uint wake = 0u;
    for (uint c = lid; c < uint(TS * TS); c += uint(SWG))
    {
        int lx = int(c % uint(TS)) + 1, ly = int(c / uint(TS)) + 1;
        uint gi = uint((oy + ly) * w + ox + lx);
        uint v = sD[ly * TH + lx];
        if (v < ldu(b1, gi))
        {
            stu(b1, gi, v);
            int sx = lx == 1 ? -1 : lx == TS ? 1 : 0, sy = ly == 1 ? -1 : ly == TS ? 1 : 0;
            if (sx != 0) wake |= 1u << uint(4 + sx);
            if (sy != 0) wake |= 1u << uint(4 + 3 * sy);
            if (sx != 0 && sy != 0) wake |= 1u << uint(4 + 3 * sy + sx);
        }
    }
    if (wake != 0u)
        InterlockedOr(sWake, wake);
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u)
    {
        uint col = uint(round & 3u);
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((sWake & (1u << uint(4 + 3 * dy + dx))) == 0u || (dx == 0 && dy == 0))
                    continue;
                int nx = tx + dx, ny = ty + dy;
                if (nx < 0 || ny < 0 || nx >= int(tpr) || ny >= int(tpr))
                    continue;
                uint nc = tileColour(uint(nx), uint(ny));
                enqueueRound(b2, uint(ny) * tpr + uint(nx), tiles, round + ((nc - col) & 3u));
            }
        if (!stable)
            enqueueRound(b2, tile, tiles, round + 4u);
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
