// Basin merging (Borůvka), the lake spill tree, equal-W components and flat
// distances by breadth-first search, on a 2^log2W square height map.
// Integer operations only, so every result is exact; the per-element
// operators below compute unique fixed points (or a unique tree), so any
// schedule gives the same bits: one GPU thread per element, or a serial loop
// on the CPU (the `...Serial` drivers at the end of this file).
//
// Storage goes through IWords: 32-bit words by index. GPU code passes
// `GpuWords(buffer)` (a RWByteAddressBuffer view); CPU code passes a pointer
// view (bx_basins_cpu.slang). Atomics: the GPU operators rely on them where
// threads meet; in a serial loop they are plain read-modify-writes.
//
// Inputs are order-preserving height keys (bx_terrain hkey). Results:
//
//  * Filled surface W(c) = min over paths from c to the map edge of the
//    largest key on the path (what priority-flood and Planchon-Darboux give).
//    Every cell descends (D8, lowest strictly lower neighbour, smallest index
//    on ties) to a root: a pit or a map-edge cell. Basins with a map-edge
//    root form one node O (id = count). W(c) = max(h(c), L(basin(c))), L the
//    minimax level from the basin to O, found by Borůvka rounds on the basin
//    graph with the unique keys max(a(u), h(u), h(v), a(v)) << 32 | (4u + dir).
//  * Spill tree (raw mode): the same rounds on the raw saddle keys
//    max(h(u), h(v)) << 32 | (4u + dir) give the minimum spanning tree of
//    the basin graph; every tree edge is a real saddle, and among saddles of
//    equal height the smallest edge index wins. bxSpillTreeSerial orients it
//    from O (downstream basin, spill saddle, level, depth) and builds the
//    Kruskal tree of nested depressions.
//  * Components: 8-connected cells with equal W, labelled by the smallest
//    cell index (min-hooking and pointer jumping).
//  * Flat distance: 0 on the map edge and where a neighbour has a lower W,
//    else 1 + min over equal-W neighbours (level-synchronous BFS).
//
// Buffer layouts (words) are given at each operator; N = count + 1.
module bx_basins;

import bx_terrain;                                      // INF, ndx, ndy

// ------------------------------------------------------------------ storage

public interface IWords
{
    uint get(uint i);
    void set(uint i, uint v);
    // Atomics return the old value.
    uint atomicAdd(uint i, uint v);
    uint atomicMin(uint i, uint v);
    uint atomicCas(uint i, uint compare, uint v);
    // 64-bit minimum of the little-endian word pair (i, i + 1).
    void atomicMin64(uint i, uint64_t v);
    // A view starting `offset` words further.
    This at(uint offset);
}

public struct GpuWords : IWords
{
    public RWByteAddressBuffer b;
    public uint base;
    public __init(RWByteAddressBuffer buf) { b = buf; base = 0u; }
    public uint get(uint i) { return b.Load((base + i) * 4u); }
    public void set(uint i, uint v) { b.Store((base + i) * 4u, v); }
    public uint atomicAdd(uint i, uint v) { uint o; b.InterlockedAdd((base + i) * 4u, v, o); return o; }
    public uint atomicMin(uint i, uint v) { uint o; b.InterlockedMin((base + i) * 4u, v, o); return o; }
    public uint atomicCas(uint i, uint c, uint v) { uint o; b.InterlockedCompareExchange((base + i) * 4u, c, v, o); return o; }
    public void atomicMin64(uint i, uint64_t v) { b.InterlockedMinU64((base + i) * 4u, v); }
    public This at(uint offset) { GpuWords r = this; r.base = base + offset; return r; }
}

// ------------------------------------------------------------------ grid

public struct BxGrid
{
    public uint log2W;
    public uint count;                                  // cells = 4^log2W
    public __init(uint l) { log2W = l; count = 1u << (2u * l); }
    public uint side() { return 1u << log2W; }
    public bool onEdge(uint i)
    {
        uint w = side(), x = i & (w - 1u), y = i >> log2W;
        return x == 0u || y == 0u || x == w - 1u || y == w - 1u;
    }
    // Neighbours on the map (bit k for neighbour k of bx_terrain's order).
    public uint valid(uint i)
    {
        int w = int(side()), x = int(i) & (w - 1), y = int(i >> log2W);
        uint m = 0u;
        for (int k = 0; k < 8; k++)
        {
            int nx = x + ndx(k), ny = y + ndy(k);
            if (nx >= 0 && ny >= 0 && nx < w && ny < w)
                m |= 1u << uint(k);
        }
        return m;
    }
    public uint neighbour(uint i, int k) { return uint(int(i) + ndy(k) * int(side()) + ndx(k)); }
    // Forward edge d = 0..3 (E, S, SE, SW) of cell u: the other cell, or INF off the map.
    public uint forward(uint u, uint d)
    {
        int w = int(side()), x = int(u) & (w - 1), y = int(u >> log2W);
        int vx = x + (d == 0u || d == 2u ? 1 : d == 3u ? -1 : 0), vy = y + (d == 0u ? 0 : 1);
        if (vx < 0 || vx >= w || vy >= w)
            return INF;
        return uint(vy * w + vx);
    }
}

// Spill-tree / fill edge key of the forward edge d of cell u at height key k.
public uint64_t bxEdgeKey(uint k, uint u, uint d) { return (uint64_t(k) << 32) | uint64_t(u * 4u + d); }

// ------------------------------------------------------------------ basin merging (one thread per element)

// [count] hk -> rcv: the D8 receiver (lowest strictly lower neighbour,
// smallest index on ties), own index for pits and map-edge cells.
public void bxBasinReceiver<W : IWords>(uint i, BxGrid g, W hk, W rcv)
{
    uint best = hk.get(i), r = i;
    if (!g.onEdge(i))
        for (int k = 0; k < 8; k++)
        {
            uint j = g.neighbour(i, k);
            uint hj = hk.get(j);
            if (hj < best || (hj == best && r != i && j < r))
            {
                best = hj;
                r = j;
            }
        }
    rcv.set(i, r);
}

// [count] next(i) = cur(cur(i)); ctl[3] = 1 if anything changed.
public void bxJumpSelf<W : IWords>(uint i, W cur, W next, W ctl)
{
    uint e = cur.get(i), e2 = cur.get(e);
    next.set(i, e2);
    if (e2 != e)
        ctl.set(3u, 1u);
}

// [N] roots -> basin of each cell (O = count for map-edge roots);
// state: node[B] at B, a[B] at N + B.
public void bxBasinLabel<W : IWords>(uint i, BxGrid g, W roots, W basin, W state)
{
    uint n = g.count;
    if (i < n)
    {
        uint r = roots.get(i);
        basin.set(i, g.onEdge(r) ? n : r);
    }
    state.set(i, i);
    state.set(n + 1u + i, 0u);
}

// [N] per round: cache = current node at i, a at count + i; slots (2 words per node) reset to all ones.
public void bxBasinCache<W : IWords>(uint i, BxGrid g, W basin, W state, W cache, W slots)
{
    uint n = g.count;
    if (i < n)
    {
        uint b = basin.get(i);
        cache.set(i, state.get(b));
        cache.set(n + i, state.get(n + 1u + b));
    }
    slots.set(2u * i, 0xFFFFFFFFu);
    slots.set(2u * i + 1u, 0xFFFFFFFFu);
}

// [count] smallest edge key of every node except O into its slot.
// raw = true: spill-tree keys max(h(u), h(v)); else fill keys max(a(u), h(u), h(v), a(v)).
public void bxBasinEdges<W : IWords>(uint u, BxGrid g, bool raw, W hk, W cache, W slots)
{
    uint n = g.count;
    uint nu = cache.get(u), au = raw ? hk.get(u) : max(cache.get(n + u), hk.get(u));
    for (uint d = 0u; d < 4u; d++)
    {
        uint v = g.forward(u, d);
        if (v == INF)
            continue;
        uint nv = cache.get(v);
        if (nv == nu)
            continue;
        uint k = max(au, raw ? hk.get(v) : max(cache.get(n + v), hk.get(v)));
        uint64_t key = bxEdgeKey(k, u, d);
        if (nu != n)
            slots.atomicMin64(2u * nu, key);
        if (nv != n)
            slots.atomicMin64(2u * nv, key);
    }
}

// [N] hook: parent at i, weight at N + i, edge index at 2N + i; ctl[3] = 1 if some node hooked.
public void bxBasinHook<W : IWords>(uint i, BxGrid g, W slots, W cache, W hook, W ctl)
{
    uint n = g.count;
    uint lo = slots.get(2u * i), hi = slots.get(2u * i + 1u);
    uint p = i, m = 0u;
    if (!(lo == 0xFFFFFFFFu && hi == 0xFFFFFFFFu))
    {
        uint u = lo >> 2u;
        uint v = g.forward(u, lo & 3u);
        uint nu = cache.get(u), nv = cache.get(v);
        p = nu == i ? nv : nu;
        m = hi;
        ctl.set(3u, 1u);
    }
    hook.set(i, p);
    hook.set(n + 1u + i, m);
    hook.set(2u * (n + 1u) + i, lo);
}

// [N] mutual pairs: the smaller id becomes a root; hook -> parent (parent at i, weight at N + i).
// raw: every node that still hooks appends (edge index, key) to mst
// (count at word 0, pairs from word 4): each tree edge exactly once.
public void bxBasinMutual<W : IWords>(uint i, BxGrid g, bool raw, W hook, W parent, W mst)
{
    uint n = g.count;
    uint p = hook.get(i), m = hook.get(n + 1u + i);
    if (p != i && hook.get(p) == i && i < p)
    {
        p = i;
        m = 0u;
    }
    parent.set(i, p);
    parent.set(n + 1u + i, m);
    if (raw && p != i)
    {
        uint pos = mst.atomicAdd(0u, 1u);
        mst.set(4u + 2u * pos, hook.get(2u * (n + 1u) + i));
        mst.set(5u + 2u * pos, m);
    }
}

// [N] pointer jumping with path maximum: P' = P(P), M' = max(M, M(P)); ctl[3] = 1 if changed.
public void bxBasinJump<W : IWords>(uint i, BxGrid g, W cur, W next, W ctl)
{
    uint n = g.count;
    uint p = cur.get(i), m = cur.get(n + 1u + i);
    uint pp = cur.get(p), mp = cur.get(n + 1u + p);
    next.set(i, pp);
    next.set(n + 1u + i, max(m, mp));
    if (pp != p)
        ctl.set(3u, 1u);
}

// [N] (root, path maximum) per node -> basin state, in place.
public void bxBasinUpdate<W : IWords>(uint i, BxGrid g, W root, W state)
{
    uint n = g.count;
    uint nd = state.get(i);
    state.set(i, root.get(nd));
    state.set(n + 1u + i, max(state.get(n + 1u + i), root.get(n + 1u + nd)));
}

// [count] W = max(h, a(basin)).
public void bxBasinFinal<W : IWords>(uint i, BxGrid g, W hk, W basin, W state, W filled)
{
    filled.set(i, max(hk.get(i), state.get(g.count + 1u + basin.get(i))));
}

// ------------------------------------------------------------------ components of equal W

// [count] P(i) = i.
public void bxCompInit<W : IWords>(uint i, W P) { P.set(i, i); }

// [count] for every equal-W forward edge the larger root P(P(.)) is hooked
// onto the smaller (atomic min into Q, a copy of P); ctl[3] = 1 if any.
public void bxCompHook<W : IWords>(uint u, BxGrid g, W wk, W P, W Q, W ctl)
{
    uint wu = wk.get(u), pu = P.get(P.get(u));
    for (uint d = 0u; d < 4u; d++)
    {
        uint v = g.forward(u, d);
        if (v == INF || wk.get(v) != wu)
            continue;
        uint pv = P.get(P.get(v));
        if (pu == pv)
            continue;
        if (pu < pv)
            Q.atomicMin(pv, pu);
        else
            Q.atomicMin(pu, pv);
        ctl.set(3u, 1u);
    }
}

// [count] P(i) = Q(Q(i)); ctl[3] = 1 if changed.
public void bxCompJump<W : IWords>(uint i, W Q, W P, W ctl)
{
    uint q = Q.get(i), qq = Q.get(q);
    P.set(i, qq);
    if (qq != q)
        ctl.set(3u, 1u);
}

// ------------------------------------------------------------------ flat distance (BFS)
// Frontier buffers: word 0 = count, cells from word 4.

public void bxFlatPush<W : IWords>(W frontier, uint cell)
{
    uint pos = frontier.atomicAdd(0u, 1u);
    frontier.set(4u + pos, cell);
}

// [count] dist = 0 on sources (map edge, or a neighbour with lower W), INF elsewhere; sources pushed.
public void bxFlatInit<W : IWords>(uint i, BxGrid g, W wk, W dist, W frontier)
{
    uint valid = g.valid(i);
    uint wi = wk.get(i);
    bool source = valid != 0xFFu;
    for (int k = 0; k < 8 && !source; k++)
        if ((valid & (1u << uint(k))) != 0u && wk.get(g.neighbour(i, k)) < wi)
            source = true;
    dist.set(i, source ? 0u : INF);
    if (source)
        bxFlatPush(frontier, i);
}

// ---------------------------------------------------------- GPU-driven loops
// Loop control for pipelines recorded without the host between rounds: a loop
// is recorded as a fixed number of batches, every dispatch of it indirect from
// its control words ctl, and this runs (one thread) around the batches.
//   ctl: 0..2 indirect arguments (groups, 1, 1); 3 change flag, set by the
//        loop's kernels (bxJumpSelf, bxBasinHook, bxBasinJump, bxCompHook,
//        bxCompJump do); 4 batches that ran since the loop was armed.
//   status: word 0 sticky, 1 when a loop still changed in its last recorded
//        batch or had not stopped at a done check (the bound was too small:
//        redo the work host-driven, from a snapshot).
// mode 0 after a batch: keep the groups only if something changed (`last`:
//        the last recorded batch, a change there is an overflow);
// mode 1 arm: groups and a clear flag; with `hasParent`, groups only if the
//        enclosing loop's control words still have groups (else 0);
// mode 2 done check: the loop must have stopped.
public void bxLoop<W : IWords>(uint mode, uint groups, bool last, bool hasParent, W ctl, W parent, W status)
{
    if (mode == 1u)
    {
        bool on = !hasParent || parent.get(0u) != 0u;
        ctl.set(0u, on ? groups : 0u);
        ctl.set(1u, 1u);
        ctl.set(2u, 1u);
        ctl.set(3u, 0u);
        ctl.set(4u, 0u);
        return;
    }
    if (mode == 2u)
    {
        if (ctl.get(0u) != 0u)
            status.set(0u, 1u);
        return;
    }
    bool changed = ctl.get(3u) != 0u;
    ctl.set(4u, ctl.get(4u) + (ctl.get(0u) != 0u ? 1u : 0u));
    if (changed && last)
        status.set(0u, 1u);
    ctl.set(0u, changed ? groups : 0u);
    ctl.set(3u, 0u);
}

// [1] indirect group count (x, 1, 1) for the current frontier into args;
// resets the next frontier's count.
public void bxFlatArgs<W : IWords>(uint groupSize, W cur, W next, W args)
{
    uint c = cur.get(0u);
    args.set(0u, (c + groupSize - 1u) / groupSize);
    args.set(1u, 1u);
    args.set(2u, 1u);
    next.set(0u, 0u);
}

// Visits frontier cell c at `level`: every unvisited equal-W neighbour gets
// level + 1 (compare-exchange INF -> level + 1); returns how many were won,
// their indices in found[0..]. The caller appends them to the next frontier
// (bxFlatPush, or aggregated per workgroup).
public uint bxFlatVisit<W : IWords>(uint c, uint level, BxGrid g, W wk, W dist, out uint found[8])
{
    uint valid = g.valid(c), wc = wk.get(c), nf = 0u;
    for (int k = 0; k < 8; k++)
    {
        found[k] = 0u;
        if ((valid & (1u << uint(k))) == 0u)
            continue;
        uint j = g.neighbour(c, k);
        if (wk.get(j) != wc)
            continue;
        if (dist.atomicCas(j, INF, level + 1u) == INF)
            found[nf++] = j;
    }
    return nf;
}

// ------------------------------------------------------------------ serial drivers (any target; the CPU path)

// Scratch words of bxFillBasinsSerial.
public uint bxFillScratchWords(BxGrid g) { return 5u * g.count + 9u * (g.count + 1u) + 4u; }

// Scratch offsets of bxFillBasinsSerial: the basin of every cell ends at
// scratch[2 * count .. 3 * count).
public uint bxFillBasinOffset(BxGrid g) { return 2u * g.count; }

// Basin merging on one thread: W keys into `filled` (raw = false), or the
// spill-tree edges into `mst` (raw = true; `filled` is not written). Returns
// the Borůvka rounds. Same operators and order of phases as the GPU kernels.
public uint bxFillBasinsSerial<W : IWords>(BxGrid g, bool raw, W hk, W filled, W scratch, W mst)
{
    uint n = g.count, N = n + 1u;
    W rA = scratch, rB = scratch.at(n), cb = scratch.at(2u * n), bs = scratch.at(3u * n);
    W cc = scratch.at(3u * n + 2u * N), sl = scratch.at(5u * n + 2u * N);
    W pA = scratch.at(5u * n + 4u * N), pB = scratch.at(5u * n + 7u * N), ctl = scratch.at(5u * n + 9u * N);
    for (uint i = 0u; i < n; i++) bxBasinReceiver(i, g, hk, rA);
    for (;;)
    {
        ctl.set(3u, 0u);
        for (uint i = 0u; i < n; i++) bxJumpSelf(i, rA, rB, ctl);
        W t = rA; rA = rB; rB = t;
        if (ctl.get(3u) == 0u) break;
    }
    for (uint i = 0u; i < N; i++) bxBasinLabel(i, g, rA, cb, bs);
    if (raw) mst.set(0u, 0u);
    uint rounds = 0u;
    for (;;)
    {
        ctl.set(3u, 0u);
        for (uint i = 0u; i < N; i++) bxBasinCache(i, g, cb, bs, cc, sl);
        for (uint i = 0u; i < n; i++) bxBasinEdges(i, g, raw, hk, cc, sl);
        for (uint i = 0u; i < N; i++) bxBasinHook(i, g, sl, cc, pA, ctl);
        if (ctl.get(3u) == 0u) break;
        rounds++;
        for (uint i = 0u; i < N; i++) bxBasinMutual(i, g, raw, pA, pB, mst);
        W cur = pB, other = pA;
        for (;;)
        {
            ctl.set(3u, 0u);
            for (uint i = 0u; i < N; i++) bxBasinJump(i, g, cur, other, ctl);
            W t = cur; cur = other; other = t;
            if (ctl.get(3u) == 0u) break;
        }
        for (uint i = 0u; i < N; i++) bxBasinUpdate(i, g, cur, bs);
    }
    if (!raw)
        for (uint i = 0u; i < n; i++) bxBasinFinal(i, g, hk, cb, bs, filled);
    return rounds;
}

// Scratch words of bxComponentsSerial.
public uint bxComponentsScratchWords(BxGrid g) { return g.count + 4u; }

// Equal-W components labelled by their smallest cell index, into `label`.
public void bxComponentsSerial<W : IWords>(BxGrid g, W wk, W label, W scratch)
{
    uint n = g.count;
    W Q = scratch, ctl = scratch.at(n);
    for (uint i = 0u; i < n; i++) bxCompInit(i, label);
    for (;;)
    {
        ctl.set(3u, 0u);
        for (uint i = 0u; i < n; i++) Q.set(i, label.get(i));
        for (uint i = 0u; i < n; i++) bxCompHook(i, g, wk, label, Q, ctl);
        for (uint i = 0u; i < n; i++) bxCompJump(i, Q, label, ctl);
        if (ctl.get(3u) == 0u) break;
    }
}

// Scratch words of bxFlatDistSerial.
public uint bxFlatScratchWords(BxGrid g) { return 2u * (g.count + 4u); }

// Flat distances into `dist`; returns the number of levels.
public uint bxFlatDistSerial<W : IWords>(BxGrid g, W wk, W dist, W scratch)
{
    W cur = scratch, nxt = scratch.at(g.count + 4u);
    cur.set(0u, 0u);
    for (uint i = 0u; i < g.count; i++) bxFlatInit(i, g, wk, dist, cur);
    uint level = 0u;
    while (cur.get(0u) != 0u)
    {
        nxt.set(0u, 0u);
        uint c = cur.get(0u);
        for (uint t = 0u; t < c; t++)
        {
            uint found[8];
            uint nf = bxFlatVisit(cur.get(4u + t), level, g, wk, dist, found);
            for (uint k = 0u; k < nf; k++) bxFlatPush(nxt, found[k]);
        }
        W s = cur; cur = nxt; nxt = s;
        level++;
    }
    return level;
}

// ------------------------------------------------------------------ spill tree (serial; any target)

uint64_t ld64<W : IWords>(W a, uint i) { return (uint64_t(a.get(2u * i + 1u)) << 32) | uint64_t(a.get(2u * i)); }
void st64<W : IWords>(W a, uint i, uint64_t v) { a.set(2u * i, uint(v)); a.set(2u * i + 1u, uint(v >> 32)); }

// In-place heap sort of m 64-bit values (word pairs, low word first).
public void bxSort64<W : IWords>(W a, uint m)
{
    if (m < 2u) return;
    for (uint s = m / 2u; s > 0u; s--)
    {
        uint r = s - 1u;
        for (;;)
        {
            uint c = 2u * r + 1u;
            if (c >= m) break;
            if (c + 1u < m && ld64(a, c + 1u) > ld64(a, c)) c++;
            if (ld64(a, r) >= ld64(a, c)) break;
            uint64_t t = ld64(a, r); st64(a, r, ld64(a, c)); st64(a, c, t);
            r = c;
        }
    }
    for (uint e = m - 1u; e > 0u; e--)
    {
        uint64_t t = ld64(a, 0u); st64(a, 0u, ld64(a, e)); st64(a, e, t);
        uint r = 0u;
        for (;;)
        {
            uint c = 2u * r + 1u;
            if (c >= e) break;
            if (c + 1u < e && ld64(a, c + 1u) > ld64(a, c)) c++;
            if (ld64(a, r) >= ld64(a, c)) break;
            uint64_t t2 = ld64(a, r); st64(a, r, ld64(a, c)); st64(a, c, t2);
            r = c;
        }
    }
}

// The two basins (node ids, O = count) an edge key joins.
public uint2 bxEdgeEnds<W : IWords>(uint64_t key, BxGrid g, W basin)
{
    uint lo = uint(key);
    uint u = lo >> 2u, v = g.forward(u, lo & 3u);
    return uint2(basin.get(u), basin.get(v));
}

// Output layout of bxSpillTreeSerial (words), with N = count + 1 node ids
// and m tree edges; entries of ids that are not basins are INF:
//   [0, N)      downstream node towards O
//   [N, 2N)     spill saddle: index of its edge in the sorted edge list
//   [2N, 3N)    level L: highest saddle key on the way to O (0 for O)
//   [3N, 4N)    depth: tree edges to O
//   [4N, 5N)    nested-tree parent of the basin's leaf (INF at the root)
//   [5N, 5N + L + m)            nested-tree parent of node k (INF at the root)
//   [5N + L + m, 5N + 2(L + m)) saddle level of internal node k
// where L = number of distinct basins (O included); leaves are the basins
// in increasing id order, internal node L + e belongs to sorted edge e.
public uint bxSpillOutWords(BxGrid g, uint m) { return 5u * (g.count + 1u) + 2u * (g.count + 1u + m); }
public uint bxSpillScratchWords(BxGrid g, uint m) { return 4u * (g.count + 1u) + 4u * m + 4u + (g.count + 1u + m); }

// Orientation from O and the Kruskal tree of nested depressions from the
// m edges of the minimum spanning tree (64-bit keys, sorted here in place):
// both are unique functions of the edge set. Returns L (distinct basins).
public uint bxSpillTreeSerial<W : IWords>(BxGrid g, W basin, W edges, uint m, W out, W scratch)
{
    uint n = g.count, N = n + 1u;
    bxSort64(edges, m);
    W down = out, spill = out.at(N), level = out.at(2u * N), depth = out.at(3u * N), kpb = out.at(4u * N);
    for (uint i = 0u; i < N; i++) { down.set(i, INF); spill.set(i, INF); level.set(i, INF); depth.set(i, INF); kpb.set(i, INF); }
    // Adjacency (CSR) over node ids.
    W off = scratch, adj = scratch.at(N + 1u), queue = scratch.at(N + 1u + 4u * m), leaf = scratch.at(2u * N + 1u + 4u * m);
    W set = scratch.at(3u * N + 1u + 4u * m);
    for (uint i = 0u; i <= N; i++) off.set(i, 0u);
    for (uint e = 0u; e < m; e++)
    {
        uint2 ab = bxEdgeEnds(ld64(edges, e), g, basin);
        off.set(ab.x + 1u, off.get(ab.x + 1u) + 1u);
        off.set(ab.y + 1u, off.get(ab.y + 1u) + 1u);
    }
    for (uint i = 0u; i < N; i++) off.set(i + 1u, off.get(i + 1u) + off.get(i));
    for (uint i = 0u; i < N; i++) leaf.set(i, off.get(i));          // fill cursor
    for (uint e = 0u; e < m; e++)
    {
        uint2 ab = bxEdgeEnds(ld64(edges, e), g, basin);
        uint pa = leaf.get(ab.x); leaf.set(ab.x, pa + 1u); adj.set(2u * pa, ab.y); adj.set(2u * pa + 1u, e);
        uint pb = leaf.get(ab.y); leaf.set(ab.y, pb + 1u); adj.set(2u * pb, ab.x); adj.set(2u * pb + 1u, e);
    }
    // Breadth-first from O (the orientation of a tree from a root is unique).
    depth.set(n, 0u);
    level.set(n, 0u);
    uint qh = 0u, qt = 0u;
    queue.set(qt++, n);
    while (qh < qt)
    {
        uint c = queue.get(qh++);
        for (uint a = off.get(c); a < off.get(c + 1u); a++)
        {
            uint o = adj.get(2u * a), e = adj.get(2u * a + 1u);
            if (depth.get(o) != INF) continue;
            depth.set(o, depth.get(c) + 1u);
            down.set(o, c);
            spill.set(o, e);
            level.set(o, max(level.get(c), uint(ld64(edges, e) >> 32)));
            queue.set(qt++, o);
        }
    }
    // Leaves: distinct basin ids in increasing order.
    for (uint i = 0u; i < N; i++) leaf.set(i, INF);
    for (uint i = 0u; i < n; i++) leaf.set(basin.get(i), 0u);
    uint L = 0u;
    for (uint i = 0u; i < N; i++) if (leaf.get(i) == 0u) leaf.set(i, L++);
    uint total = L + m;
    W kparent = out.at(5u * N), klevel = out.at(5u * N + total);
    for (uint k = 0u; k < total; k++) { kparent.set(k, INF); klevel.set(k, 0u); set.set(k, k); }
    // Kruskal tree: edges in increasing key order, one parent node per edge.
    for (uint e = 0u; e < m; e++)
    {
        uint64_t key = ld64(edges, e);
        uint2 ab = bxEdgeEnds(key, g, basin);
        uint ra = leaf.get(ab.x), rb = leaf.get(ab.y), node = L + e;
        while (set.get(ra) != ra) { set.set(ra, set.get(set.get(ra))); ra = set.get(ra); }
        while (set.get(rb) != rb) { set.set(rb, set.get(set.get(rb))); rb = set.get(rb); }
        kparent.set(ra, node); kparent.set(rb, node);
        set.set(ra, node); set.set(rb, node);
        klevel.set(node, uint(key >> 32));
    }
    for (uint i = 0u; i < N; i++) if (leaf.get(i) != INF) kpb.set(i, kparent.get(leaf.get(i)));
    return L;
}
