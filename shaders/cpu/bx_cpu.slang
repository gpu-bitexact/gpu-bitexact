// CPU build of the same kernel bodies the GPU runs (shaders/lib/bx_kernels.slang).
// slangc turns this into C++ / a shared library; .NET calls bx_run through
// P/Invoke. Kernel ids must match BitExact.SlangCpu.KernelId.
//
// Build: scripts/build-cpu.ps1
import bx_kernels;

export __extern_cpp int bx_abi_version() { return 2; }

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
        case 30: r = xUnary(base + uint(j)); break;
        case 31: r = xFast(base + uint(j)); break;
        case 32: r = xTransc(base + uint(j)); break;
        default: return -1;
        }
        outp[j] = r;
    }
    return 0;
}
