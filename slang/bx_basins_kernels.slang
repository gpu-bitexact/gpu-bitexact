// Compute kernels for bx_basins: compile this file directly (or #include it
// into a module of your own). Unlike the other files of this directory it
// declares resources: set 0, bindings 0..3 = RWByteAddressBuffer b0..b3, and
// 16 bytes of push constants (count, mode, seed, log2W). Workgroups of 256.
//
//   slangc bx_basins_kernels.slang -I <this directory> -target spirv -fvk-use-entrypoint-name -fp-mode precise -o bx_basins.spv
//
// Needs shaderInt64 and shaderBufferInt64Atomics (bn_edges). A host loop that
// drives these kernels is described in README.md (and implemented by the
// serial drivers of bx_basins.slang, which run the same operators in the
// same phase order).
//
// Threads: [n] = count, [N] = count + 1. "ctl" is a small host-visible
// buffer whose word 3 a kernel sets to 1 when something changed.
import bx_basins;

struct BxParams
{
    uint count;     // cells (4^log2W)
    uint mode;      // bit 0: raw spill-tree keys (bn_edges, bn_mutual); bit 1 BX_EDGE_KEYS,
                    // bit 2 BX_OUTLETS (bn_label, bn_edges)
    uint seed;      // level (fd_expand), value (bn_fill)
    uint log2W;     // log2 of the side length
};

[[vk::push_constant]] ConstantBuffer<BxParams> pc;
[[vk::binding(0, 0)]] RWByteAddressBuffer b0;
[[vk::binding(1, 0)]] RWByteAddressBuffer b1;
[[vk::binding(2, 0)]] RWByteAddressBuffer b2;
[[vk::binding(3, 0)]] RWByteAddressBuffer b3;

#define BX_WG 256
#define BX_KERNEL [shader("compute")][numthreads(BX_WG, 1, 1)]

BxGrid bxG() { return BxGrid(pc.log2W); }
bool bxRaw() { return (pc.mode & 1u) != 0u; }

// [count words] b1[i] = seed.
BX_KERNEL void bn_fill(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) b1.Store(id.x * 4u, pc.seed); }

// [n] b0 = h keys -> b1 = D8 receivers.
BX_KERNEL void bn_rcv(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxBasinReceiver(id.x, bxG(), GpuWords(b0), GpuWords(b1)); }
// [n] b0 -> b1 = b0(b0); b3 = ctl. Repeat (swapping) until ctl stays 0: the roots.
BX_KERNEL void bn_jump_self(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxJumpSelf(id.x, GpuWords(b0), GpuWords(b1), GpuWords(b3)); }
// [N] b0 = roots (not read with BX_EDGE_KEYS) -> b1 = basin of cell, b2 = basin state (2N).
BX_KERNEL void bn_label(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinLabelEx(id.x, bxG(), pc.mode, GpuWords(b0), GpuWords(b1), GpuWords(b2)); }
// [N] b0 = basin of cell, b1 = state -> b2 = cell cache (2n), b3 = slots (2N).
BX_KERNEL void bn_cache(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinCache(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [n] b0 = h keys (edge keys, 4 per cell, with BX_EDGE_KEYS), b1 = cell cache,
// b2 = outlet levels (read with BX_OUTLETS only) -> b3 = slots.
BX_KERNEL void bn_edges(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxBasinEdgesEx(id.x, bxG(), pc.mode, GpuWords(b0), GpuWords(b0), GpuWords(b2), GpuWords(b1), GpuWords(b3)); }
// [N] b0 = slots, b1 = cell cache -> b2 = hook (3N); b3 = ctl.
BX_KERNEL void bn_hook(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinHook(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [N] b0 = hook -> b1 = parent (2N); raw mode: b2 = spill-tree edge list.
BX_KERNEL void bn_mutual(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinMutual(id.x, bxG(), bxRaw(), GpuWords(b0), GpuWords(b1), GpuWords(b2)); }
// [N] b0 -> b1 pointer jumping with path maximum; b3 = ctl.
BX_KERNEL void bn_jump(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinJump(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b3)); }
// [N] b0 = (root, path maximum) -> b1 = basin state, in place.
BX_KERNEL void bn_update(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxBasinUpdate(id.x, bxG(), GpuWords(b0), GpuWords(b1)); }
// [n] b0 = h keys, b1 = basin of cell, b2 = state -> b3 = W keys (INF where O was not reached).
BX_KERNEL void bn_final(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxBasinFinal(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }

// GPU-driven loops (bxLoop): [1 thread] b1 = status, b2 = parent control
// words, b3 = this loop's control words; pc.count = groups, pc.mode = mode,
// pc.seed bit 0 = last batch (mode 0) or has a parent (mode 1).
[shader("compute")][numthreads(1, 1, 1)]
void bn_loop(uint3 id : SV_DispatchThreadID)
{
    bxLoop(pc.mode, pc.count, (pc.seed & 1u) != 0u, (pc.seed & 1u) != 0u, GpuWords(b3), GpuWords(b2), GpuWords(b1));
}

// Components of equal W: per round copy P -> Q (bn_copy), cc_hook, cc_jump.
// [n] b0 -> b1 copy of count words.
BX_KERNEL void bn_copy(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) b1.Store(id.x * 4u, b0.Load(id.x * 4u)); }
BX_KERNEL void cc_init(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxCompInit(id.x, GpuWords(b1)); }
// [n] b0 = W keys, b1 = P, b2 = Q (atomic min), b3 = ctl.
BX_KERNEL void cc_hook(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxCompHook(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [n] b0 = Q -> b1 = P; b3 = ctl.
BX_KERNEL void cc_jump(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxCompJump(id.x, GpuWords(b0), GpuWords(b1), GpuWords(b3)); }

// Flat distance by breadth-first search. Frontiers: word 0 = count, cells from word 4.
// [n] fd_init (below, after the groupshared arrays): b0 = W keys -> b1 = dist,
// b2 = frontier (count must be 0 before).
// [1] b2 = current frontier -> b3 = indirect group count; b1 = next frontier, count reset.
BX_KERNEL void fd_args(uint3 id : SV_DispatchThreadID) { if (id.x == 0u) bxFlatArgs(uint(BX_WG), GpuWords(b2), GpuWords(b1), GpuWords(b3)); }

// [indirect, from fd_args] level pc.seed: b0 = W keys, b1 = dist, b2 = current
// frontier -> b3 = next frontier. New cells are collected in shared memory and
// appended with one global atomic per workgroup (order inside a frontier does
// not matter).
groupshared uint bxNew[BX_WG * 8];
groupshared uint bxNewCount, bxNewBase;

[shader("compute")][numthreads(BX_WG, 1, 1)]
void fd_expand(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint t = id.x, lid = lid3.x;
    if (lid == 0u)
        bxNewCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (t < b2.Load(0u))
    {
        uint found[8];
        uint nf = bxFlatVisit(b2.Load((4u + t) * 4u), pc.seed, bxG(), GpuWords(b0), GpuWords(b1), found);
        for (uint k = 0u; k < nf; k++)
        {
            uint pos;
            InterlockedAdd(bxNewCount, 1u, pos);
            bxNew[pos] = found[k];
        }
    }
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u && bxNewCount != 0u)
        b3.InterlockedAdd(0u, bxNewCount, bxNewBase);
    GroupMemoryBarrierWithGroupSync();
    for (uint k = lid; k < bxNewCount; k += uint(BX_WG))
        b3.Store((4u + bxNewBase + k) * 4u, bxNew[k]);
}

// [n] b0 = W keys -> b1 = dist, b2 = first frontier (count must be 0 before):
// bxFlatInitCell, the pushes appended with one global atomic per workgroup.
[shader("compute")][numthreads(BX_WG, 1, 1)]
void fd_init(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint lid = lid3.x;
    if (lid == 0u)
        bxNewCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (id.x < pc.count && bxFlatInitCell(id.x, bxG(), GpuWords(b0), GpuWords(b1)))
    {
        uint pos;
        InterlockedAdd(bxNewCount, 1u, pos);
        bxNew[pos] = id.x;
    }
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u && bxNewCount != 0u)
        b2.InterlockedAdd(0u, bxNewCount, bxNewBase);
    GroupMemoryBarrierWithGroupSync();
    if (lid < bxNewCount)
        b2.Store((4u + bxNewBase + lid) * 4u, bxNew[lid]);
}

// ---------------------------------------------------------- dense basin merging
// bx_basins "dense basin merging" (bc_*). After bn_rcv / bn_jump_self:
// bc_mark, an inclusive integer scan of the marks (primitives p_uscan_*),
// bc_count, bc_label, bc_init; bc_extract lists the edges between basins once.
// Each round then runs on the M + 1 nodes ([M + 1]: dispatch at least
// ceil((M + 1) / 256) groups, extra threads return; bc_count writes that
// count as indirect arguments) and on the live edges ([live]: indirect from
// bc_eargs): bc_slots, bc_edges, bc_hook; bc_mutual, bc_jump..., bc_update,
// bc_compact, bc_eargs. M is read from word 0 of the nodes buffer.
// pc.mode: flags as bn_* (bit 0 raw, 1 BX_EDGE_KEYS, 2 BX_OUTLETS).

// [n] b0 = roots (not read with BX_EDGE_KEYS) -> b1 = marks.
BX_KERNEL void bc_mark(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxDenseMark(id.x, bxG(), pc.mode, GpuWords(b0), GpuWords(b1)); }
// [1] b0 = rank (inclusive scan of the marks) -> b1 = nodes (word 0 = M),
// b2 = node group count (indirect arguments), b3 = status; pc.seed = nodes
// the buffers hold (M + 1 must fit).
BX_KERNEL void bc_count(uint3 id : SV_DispatchThreadID) { if (id.x == 0u) bxDenseCount(pc.count, pc.seed, uint(BX_WG), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [n] b0 = roots, b1 = rank, b3 = nodes -> b2 = dense basin of cell.
BX_KERNEL void bc_label(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxDenseLabel(id.x, bxG(), pc.mode, GpuWords(b0), GpuWords(b1), GpuWords(b3), GpuWords(b2)); }
// [M + 1] -> b1 = nodes: state.
BX_KERNEL void bc_init(uint3 id : SV_DispatchThreadID) { bxDenseInit(id.x, GpuWords(b1)); }
// [M + 1] -> b3 = nodes: slots to all ones.
BX_KERNEL void bc_slots(uint3 id : SV_DispatchThreadID) { bxDenseSlotsReset(id.x, GpuWords(b3)); }
// [live] b0 = edge list, b1 = dense basin of cell, b3 = nodes (state read, slots atomic).
BX_KERNEL void bc_edges(uint3 id : SV_DispatchThreadID)
{
    if (id.x < b0.Load(0u))
        bxDenseEdges(b0.Load2((4u + 2u * id.x) * 4u), bxG(), bxRaw(), GpuWords(b1), GpuWords(b3));
}
// [M + 1] b0 = nodes, b1 = dense basin of cell -> b2 = hook (3 (M + 1)); b3 = ctl.
BX_KERNEL void bc_hook(uint3 id : SV_DispatchThreadID) { bxDenseHook(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [M + 1] b0 = hook -> b1 = parent (2 (M + 1)); raw: b2 = spill-tree edge list; b3 = nodes.
BX_KERNEL void bc_mutual(uint3 id : SV_DispatchThreadID) { bxDenseMutual(id.x, bxRaw(), GpuWords(b3), GpuWords(b0), GpuWords(b1), GpuWords(b2)); }
// [M + 1] b0 -> b1 pointer jumping with path maximum; b2 = nodes, b3 = ctl.
BX_KERNEL void bc_jump(uint3 id : SV_DispatchThreadID) { bxDenseJump(id.x, GpuWords(b2), GpuWords(b0), GpuWords(b1), GpuWords(b3)); }
// [M + 1] b0 = (root, path maximum) -> b1 = nodes: state, in place.
BX_KERNEL void bc_update(uint3 id : SV_DispatchThreadID) { bxDenseUpdate(id.x, GpuWords(b0), GpuWords(b1)); }
// [n] b0 = h keys, b1 = dense basin of cell, b2 = nodes -> b3 = W keys.
BX_KERNEL void bc_final(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxDenseFinal(id.x, GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [1] b0 = edge list -> b3 = its group count (indirect arguments); b1 = the
// other list, count reset; b2 = status (word 0 = 1 and 0 groups if the list
// overflowed its capacity pc.seed).
BX_KERNEL void bc_eargs(uint3 id : SV_DispatchThreadID)
{
    if (id.x != 0u)
        return;
    uint c = b0.Load(0u);
    bool fits = c <= pc.seed;
    if (!fits)
        b2.Store(0u, 1u);
    b3.Store3(0u, uint3(fits ? (c + uint(BX_WG) - 1u) / uint(BX_WG) : 0u, 1u, 1u));
    b1.Store(0u, 0u);
}

// [1] b0 = indirect arguments -> b3 = loop control words: a running loop (groups
// not 0) takes their group count (GPU-driven loops over M + 1 nodes).
BX_KERNEL void bc_groups(uint3 id : SV_DispatchThreadID) { if (id.x == 0u && b3.Load(0u) != 0u) b3.Store(0u, b0.Load(0u)); }

// Sparse outputs (bn_* layout), on request:
// [n] b0 = marks, b1 = rank, b2 = nodes -> b3 = rootOf (M + 1).
BX_KERNEL void bc_rootof(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxDenseRootOf(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
// [n] b0 = dense basin of cell, b2 = rootOf -> b3 = sparse basin of cell.
BX_KERNEL void bc_sparse_basin(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxDenseSparseBasin(id.x, GpuWords(b0), GpuWords(b2), GpuWords(b3)); }
// [N] -> b3 = sparse state (2N), every node its own; then [M + 1] bc_sparse_node:
// b1 = nodes, b2 = rootOf -> b3 = the state of the real nodes.
BX_KERNEL void bc_sparse_state(uint3 id : SV_DispatchThreadID) { if (id.x <= pc.count) bxDenseSparseState(id.x, bxG(), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }
BX_KERNEL void bc_sparse_node(uint3 id : SV_DispatchThreadID) { bxDenseSparseNode(id.x, bxG(), GpuWords(b1), GpuWords(b2), GpuWords(b3)); }

// Edges appended per workgroup (one global atomic per workgroup); at most
// `cap` edges are stored, the count goes on (bc_eargs reports the overflow).
groupshared uint2 bcEdge[BX_WG * 5];
groupshared uint bcCount, bcBase;

void bcAppend(RWByteAddressBuffer dst, uint lid, bool countOnly, uint cap)
{
    GroupMemoryBarrierWithGroupSync();
    if (lid == 0u && bcCount != 0u)
        dst.InterlockedAdd(0u, bcCount, bcBase);
    GroupMemoryBarrierWithGroupSync();
    if (countOnly)
        return;
    for (uint k = lid; k < bcCount; k += uint(BX_WG))
        if (bcBase + k < cap)
            dst.Store2((4u + 2u * (bcBase + k)) * 4u, bcEdge[k]);
}

// [n] b0 = h keys (edge keys, 4 per cell, with BX_EDGE_KEYS), b1 = dense basin
// of cell, b3 = outlet levels (BX_OUTLETS) -> b2 = edge list (count must be 0
// before; capacity pc.seed edges). pc.mode bit 3: only count (b2 word 0).
[shader("compute")][numthreads(BX_WG, 1, 1)]
void bc_extract(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint lid = lid3.x;
    if (lid == 0u)
        bcCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (id.x < pc.count)
    {
        uint2 e;
        for (uint d = 0u; d < 4u; d++)
            if (bxDenseEdge(id.x, d, bxG(), pc.mode, GpuWords(b0), GpuWords(b1), e))
            {
                uint pos;
                InterlockedAdd(bcCount, 1u, pos);
                bcEdge[pos] = e;
            }
        if (bxDenseOutlet(id.x, bxG(), pc.mode, GpuWords(b0), GpuWords(b3), e))
        {
            uint pos;
            InterlockedAdd(bcCount, 1u, pos);
            bcEdge[pos] = e;
        }
    }
    bcAppend(b2, lid, (pc.mode & 8u) != 0u, pc.seed);
}

// [live] b0 = edge list, b1 = nodes, b3 = dense basin of cell -> b2 = the
// edges that still join two nodes (count must be 0 before).
[shader("compute")][numthreads(BX_WG, 1, 1)]
void bc_compact(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint lid = lid3.x;
    if (lid == 0u)
        bcCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (id.x < b0.Load(0u))
    {
        uint2 e = b0.Load2((4u + 2u * id.x) * 4u);
        if (bxDenseLive(e, bxG(), GpuWords(b3), GpuWords(b1)))
        {
            uint pos;
            InterlockedAdd(bcCount, 1u, pos);
            bcEdge[pos] = e;
        }
    }
    bcAppend(b2, lid, false, 0xFFFFFFFFu);
}