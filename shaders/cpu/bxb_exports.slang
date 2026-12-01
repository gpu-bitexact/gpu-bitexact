// CPU build of slang/bx_basins.slang: the serial drivers over raw arrays,
// exported with C linkage. Built by scripts/build-cpu.ps1 into
// shaders/bin/bx_basins_cpu.*; tools/BitExactCheck `basinlib` compares it with
// the GPU kernels and the C# reference. All arrays are 32-bit words.
import bx_basins;
import bx_basins_cpu;

export __extern_cpp int bxb_abi_version() { return 2; }

export __extern_cpp uint bxb_fill_scratch_words(uint log2W) { return bxFillScratchWords(BxGrid(log2W)); }
export __extern_cpp uint bxb_basin_offset(uint log2W) { return bxFillBasinOffset(BxGrid(log2W)); }
export __extern_cpp uint bxb_components_scratch_words(uint log2W) { return bxComponentsScratchWords(BxGrid(log2W)); }
export __extern_cpp uint bxb_flat_scratch_words(uint log2W) { return bxFlatScratchWords(BxGrid(log2W)); }
export __extern_cpp uint bxb_spill_scratch_words(uint log2W, uint m) { return bxSpillScratchWords(BxGrid(log2W), m); }
export __extern_cpp uint bxb_spill_out_words(uint log2W, uint m) { return bxSpillOutWords(BxGrid(log2W), m); }

// W keys from h keys; the basin of every cell is left in scratch at bxb_basin_offset.
export __extern_cpp uint bxb_fill(uint* hk, uint* filled, uint log2W, uint* scratch)
{
    return bxFillBasinsSerial(BxGrid(log2W), false, CpuWords(hk), CpuWords(filled), CpuWords(scratch), CpuWords(scratch));
}

// Spill-tree edges (raw saddle keys): mst gets the count at word 0 and
// (edge index, key) pairs from word 4 (4 + 2 * (count + 1) words suffice).
export __extern_cpp uint bxb_mst(uint* hk, uint log2W, uint* scratch, uint* mst)
{
    bxFillBasinsSerial(BxGrid(log2W), true, CpuWords(hk), CpuWords(hk), CpuWords(scratch), CpuWords(mst));
    return mst[0];
}

// With flags (BX_RAW 1, BX_EDGE_KEYS 2, BX_OUTLETS 4): ek = 4 edge keys per
// cell, ol = outlet level per cell (INF: not an outlet). Unused arrays may be
// any pointer. Fill mode writes W; raw mode the edge list into mst.
export __extern_cpp uint bxb_fill_ex(uint flags, uint* hk, uint* ek, uint* ol, uint* filled, uint log2W, uint* scratch, uint* mst)
{
    return bxFillBasinsSerialEx(BxGrid(log2W), flags, CpuWords(hk), CpuWords(ek), CpuWords(ol), CpuWords(filled), CpuWords(scratch), CpuWords(mst));
}

export __extern_cpp void bxb_components(uint* wk, uint* label, uint log2W, uint* scratch)
{
    bxComponentsSerial(BxGrid(log2W), CpuWords(wk), CpuWords(label), CpuWords(scratch));
}

export __extern_cpp uint bxb_flat(uint* wk, uint* dist, uint log2W, uint* scratch)
{
    return bxFlatDistSerial(BxGrid(log2W), CpuWords(wk), CpuWords(dist), CpuWords(scratch));
}

// edges: m keys (2 words each), sorted in place; out: bxb_spill_out_words.
export __extern_cpp uint bxb_spill(uint* basin, uint log2W, uint* edges, uint m, uint* outp, uint* scratch)
{
    return bxSpillTreeSerial(BxGrid(log2W), CpuWords(basin), CpuWords(edges), m, CpuWords(outp), CpuWords(scratch));
}
