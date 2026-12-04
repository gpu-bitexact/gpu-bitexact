// CPU view for bx_basins: IWords over a raw pointer, for builds with
// slangc -target cpp / sharedlib only (pointers are not for SPIR-V). With it
// the serial drivers of bx_basins run as plain C++:
//
//   import bx_basins;
//   import bx_basins_cpu;
//   export __extern_cpp uint fill(uint* hk, uint* W, uint log2W, uint* scratch)
//   {
//       BxGrid g = BxGrid(log2W);
//       return bxFillBasinsSerial(g, false, CpuWords(hk), CpuWords(W), CpuWords(scratch), CpuWords(scratch));
//   }
//
// Single-threaded: the "atomics" are plain read-modify-writes.
module bx_basins_cpu;

import bx_basins;

public struct CpuWords : IWords
{
    public uint* p;
    public __init(uint* ptr) { p = ptr; }
    public uint get(uint i) { return p[i]; }
    public void set(uint i, uint v) { p[i] = v; }
    public uint atomicAdd(uint i, uint v) { uint o = p[i]; p[i] = o + v; return o; }
    public uint atomicMin(uint i, uint v) { uint o = p[i]; p[i] = min(o, v); return o; }
    public uint atomicCas(uint i, uint c, uint v) { uint o = p[i]; if (o == c) p[i] = v; return o; }
    public void atomicMin64(uint i, uint64_t v)
    {
        uint64_t o = (uint64_t(p[i + 1u]) << 32) | uint64_t(p[i]);
        if (v < o) { p[i] = uint(v); p[i + 1u] = uint(v >> 32); }
    }
    public uint64_t atomicLoad64(uint i) { return (uint64_t(p[i + 1u]) << 32) | uint64_t(p[i]); }   // one thread
    public This at(uint offset) { return CpuWords(p + offset); }
}
