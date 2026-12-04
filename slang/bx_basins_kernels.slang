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
// bn_edges with BX_PRUNE whose high-word reads are relaxed atomic loads
// (OpAtomicLoad), so no plain load races with the atomics. b3 is read through
// an aliased view of the same binding.
[[vk::binding(3, 0)]] RWStructuredBuffer<Atomic<uint>> b3a;
struct GpuAtomicLoadWords : IWords
{
    GpuWords w;
    uint get(uint i) { return b3a[w.base + i].load(MemoryOrder.Relaxed); }
    void set(uint i, uint v) { w.set(i, v); }
    uint atomicAdd(uint i, uint v) { return w.atomicAdd(i, v); }
    uint atomicMin(uint i, uint v) { return w.atomicMin(i, v); }
    uint atomicCas(uint i, uint c, uint v) { return w.atomicCas(i, c, v); }
    void atomicMin64(uint i, uint64_t v) { w.atomicMin64(i, v); }
    uint64_t atomicLoad64(uint i) { return w.atomicLoad64(i); }
    This at(uint offset) { GpuAtomicLoadWords r = this; r.w = w.at(offset); return r; }
}

// bn_edges with BX_PRUNE64: the whole slot read with one relaxed 64-bit
// atomic load (OpAtomicLoad, Device scope) through an aliased view of b3.
[[vk::binding(3, 0)]] RWStructuredBuffer<Atomic<uint64_t>> b3q;
struct GpuAtomicLoad64Words : IWords
{
    GpuWords w;
    uint get(uint i) { return w.get(i); }
    void set(uint i, uint v) { w.set(i, v); }
    uint atomicAdd(uint i, uint v) { return w.atomicAdd(i, v); }
    uint atomicMin(uint i, uint v) { return w.atomicMin(i, v); }
    uint atomicCas(uint i, uint c, uint v) { return w.atomicCas(i, c, v); }
    void atomicMin64(uint i, uint64_t v) { w.atomicMin64(i, v); }
    uint64_t atomicLoad64(uint i) { return b3q[(w.base + i) >> 1u].load(MemoryOrder.Relaxed); }
    This at(uint offset) { GpuAtomicLoad64Words r = this; r.w = w.at(offset); return r; }
}
BX_KERNEL void bn_edges_pa64(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
    {
        GpuAtomicLoad64Words s;
        s.w = GpuWords(b3);
        bxBasinEdgesEx(id.x, bxG(), pc.mode | BX_PRUNE64, GpuWords(b0), GpuWords(b0), GpuWords(b2), GpuWords(b1), s);
    }
}
BX_KERNEL void bn_edges_pa(uint3 id : SV_DispatchThreadID)
{
    if (id.x < pc.count)
    {
        GpuAtomicLoadWords s;
        s.w = GpuWords(b3);
        bxBasinEdgesEx(id.x, bxG(), pc.mode | BX_PRUNE, GpuWords(b0), GpuWords(b0), GpuWords(b2), GpuWords(b1), s);
    }
}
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
// [n] b0 = W keys -> b1 = dist, b2 = frontier (count must be 0 before).
BX_KERNEL void fd_init(uint3 id : SV_DispatchThreadID) { if (id.x < pc.count) bxFlatInit(id.x, bxG(), GpuWords(b0), GpuWords(b1), GpuWords(b2)); }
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

// [n] fd_init with bxFlatInitFiltered: same b1 = dist; b2 = frontier holds only
// the sources with an equal-W neighbour, appended with one global atomic per
// workgroup (count must be 0 before).
[shader("compute")][numthreads(BX_WG, 1, 1)]
void fd_init_f(uint3 id : SV_DispatchThreadID, uint3 lid3 : SV_GroupThreadID)
{
    uint lid = lid3.x;
    if (lid == 0u)
        bxNewCount = 0u;
    GroupMemoryBarrierWithGroupSync();
    if (id.x < pc.count && bxFlatInitFiltered(id.x, bxG(), GpuWords(b0), GpuWords(b1)))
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
