// CPU build of the same kernel bodies the GPU runs (shaders/lib/bx_kernels.slang).
// slangc turns this into C++ / a shared library; .NET calls bx_run through
// P/Invoke. Kernel ids must match BitExact.SlangCpu.KernelId.
//
// Build: scripts/build-cpu.ps1
import bx_kernels;
import bx_terrain;

export __extern_cpp int bx_abi_version() { return 3; }

// Runs kernel `kernel` over n elements. For element kernels out[i] = f(in[i]);
// for generated (benchmark/exhaustive) kernels the input pointer is ignored.
// Returns 0, or -1 for an unknown kernel id.
export __extern_cpp int bx_run(int kernel, uint4* inp, uint4* outp, int n, uint iters, uint seed, uint base)
{
    return bx_run_at(kernel, inp, outp, n, iters, seed, base, 0u);
}

// Same, but generated kernels see element indices offset..offset+n-1 (so a
// caller can split one logical dispatch into chunks); `base` is used as is.
export __extern_cpp int bx_run_at(int kernel, uint4* inp, uint4* outp, int n, uint iters, uint seed, uint base, uint offset)
{
    for (int j = 0; j < n; j++)
    {
        uint i = uint(j) + offset;
        uint4 r;
        switch (kernel)
        {
        case 0: r = kHash(inp[j]); break;
        case 1: r = kValue(inp[j]); break;
        case 2: r = kGrad(inp[j]); break;
        case 3: r = kFbm(inp[j], iters); break;
        case 4: r = kMulAdd(inp[j]); break;
        case 5: r = kHwMath(inp[j]); break;
        case 6: r = kSoftMath(inp[j]); break;
        case 7: r = kInt(inp[j]); break;
        case 8: r = kConvert(inp[j]); break;
        case 9: r = kDenorm(inp[j]); break;
        case 10: r = kProbe(inp[j]); break;
        case 11: r = kSoftFast(inp[j]); break;
        case 12: r = kTransc(inp[j]); break;
        case 16: r = kLogCmp(inp[j]); break;
        case 13: r = kTranscHw(inp[j]); break;
        case 14: r = kNoiseQ(inp[j], iters, seed); break;
        case 15: r = kNoiseSafe(inp[j], iters); break;
        case 50: r = bFbmQ(i, iters, seed); break;
        case 20: r = bFbm(i, iters, seed); break;
        case 21: r = bDivHw(i, iters, seed); break;
        case 22: r = bDivSoft(i, iters, seed); break;
        case 23: r = bSqrtHw(i, iters, seed); break;
        case 24: r = bSqrtSoft(i, iters, seed); break;
        case 25: r = bSinHw(i, iters, seed); break;
        case 26: r = bSinSoft(i, iters, seed); break;
        case 27: r = bExp2Hw(i, iters, seed); break;
        case 28: r = bExp2Soft(i, iters, seed); break;
        case 40: r = bDivFast(i, iters, seed); break;
        case 41: r = bSqrtFast(i, iters, seed); break;
        case 42: r = bExpHw(i, iters, seed); break;
        case 43: r = bExpSoft(i, iters, seed); break;
        case 44: r = bLogHw(i, iters, seed); break;
        case 45: r = bLogSoft(i, iters, seed); break;
        case 46: r = bAtan2Hw(i, iters, seed); break;
        case 47: r = bAtan2Soft(i, iters, seed); break;
        case 48: r = bPowHw(i, iters, seed); break;
        case 49: r = bPowSoft(i, iters, seed); break;
        case 51: r = bDivNormal(i, iters, seed); break;
        case 52: r = bDivRcp(i, iters, seed); break;
        case 53: r = bDivDet(i, iters, seed); break;
        case 54: r = bDivNormalDet(i, iters, seed); break;
        case 55: r = bDivFastHw(i, iters, seed); break;
        case 56: r = bDivNormalHw(i, iters, seed); break;
        case 30: r = xUnary(base + uint(j)); break;
        case 31: r = xFast(base + uint(j)); break;
        case 32: r = xTransc(base + uint(j)); break;
        default: return -1;
        }
        outp[j] = r;
    }
    return 0;
}

// ---- terrain pipeline on the CPU: the same per-cell operators as the GPU
// tiles (slang/bx_terrain.slang), run as in-place sweeps over rows
// row0..row1-1 of a 2^log2W square map. A different schedule than the GPU's,
// but the same unique fixed point. The caller runs bands of rows on several
// threads such that no two concurrent bands are adjacent.
//
// op 0: heights   a = h bits, b = h keys, c = initial W
// op 1: relax     a = aux, b = values (in place), forward sweep; mode as relaxCell
// op 2: relax     the same, backward sweep
// op 3: receivers a = W keys, b = dist, c = receivers, d = exit pointers
// Returns 1 if a relaxation changed any value, else 0.
export __extern_cpp int bx_terrain(int op, uint* a, uint* b, uint* c, uint* d, int log2W, int row0, int row1, uint mode)
{
    int w = 1 << log2W;
    uint n = uint(w) * uint(w);
    int changed = 0;
    for (int r = row0; r < row1; r++)
    {
        int y = op == 2 ? row1 - 1 - (r - row0) : r;
        for (int xs = 0; xs < w; xs++)
        {
            int x = op == 2 ? w - 1 - xs : xs;
            uint i = uint(y * w + x);
            bool edge = x == 0 || y == 0 || x == w - 1 || y == w - 1;
            if (op == 0)
            {
                uint hb = asuint(exampleHeight(uint(x), uint(y)));
                uint hk = hkey(hb);
                a[i] = hb;
                b[i] = hk;
                c[i] = edge ? hk : INF;
                continue;
            }
            uint nv[8], na[8], nidx[8];
            uint valid = 0u;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + ndx(k), ny = y + ndy(k);
                bool on = nx >= 0 && ny >= 0 && nx < w && ny < w;
                uint j = on ? uint(ny * w + nx) : i;
                valid |= on ? 1u << uint(k) : 0u;
                nv[k] = b[j];
                na[k] = a[j];
                nidx[k] = j;
            }
            if (op == 3)
            {
                uint2 rr = receiverCell(a[i], b[i], i, valid, na, nv, nidx, n);
                c[i] = rr.x;
                d[i] = rr.y;
                continue;
            }
            uint nvv = relaxCell(mode, b[i], a[i], i, edge, valid, nv, na);
            if (nvv != b[i])
            {
                b[i] = nvv;
                changed = 1;
            }
        }
    }
    return changed;
}
