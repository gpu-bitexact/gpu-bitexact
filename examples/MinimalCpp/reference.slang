// CPU reference of shaders.slang, from the same library code: slangc turns it
// into C++ (build.ps1), compiled without floating-point contraction.
import bx_noise;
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

// Same layout as the `heights` kernel: cell i is world (originX + (i & 255), i >> 8) / 64.
export __extern_cpp void bx_ref_heights(uint* outp, int n, uint octaves, uint seed, uint originX)
{
    for (int i = 0; i < n; i++)
    {
        uint x = originX + (uint(i) & 255u), y = uint(i) >> 8u;
        outp[i] = asuint(fbm3Q(int(x >> 6u), int(y >> 6u), 0, (x & 63u) << 10u, (y & 63u) << 10u, 0u, seed, octaves));
    }
}
