// CPU reference of the self-test kernel, generated from the same library
// code: slangc turns it into C++ (build.ps1), compiled without contraction.
import bx_probe;

// Arrays of 4 * n words (uint4 per entry).
export __extern_cpp void bx_ref_probe(uint* inp, uint* outp, int n)
{
    for (int i = 0; i < n; i++)
    {
        uint4 r = kProbe(uint4(inp[4 * i], inp[4 * i + 1], inp[4 * i + 2], inp[4 * i + 3]));
        outp[4 * i] = r.x; outp[4 * i + 1] = r.y; outp[4 * i + 2] = r.z; outp[4 * i + 3] = r.w;
    }
}
