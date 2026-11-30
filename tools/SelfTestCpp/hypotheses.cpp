// Which probe entries are sensitive to which hardware or compiler behaviour?
// A development tool for reading failed device reports (build.ps1
// -Hypotheses builds it). Three experiments on the 64 probe entries:
//
//  1. The CPU reference of the probe parts (reference.slang, bx_ref_detail)
//     with x86 FTZ and/or DAZ set (subnormal results / inputs flushed, like a
//     GPU without DenormPreserve), and a copy compiled with FMA contraction
//     everywhere (bx_ref_detail_fma).
//  2. softSin and softExp2 written out with every multiply-add site numbered;
//     each site is fused on its own (std::fma) to see which single fusion
//     reproduces a given device's mismatch count.
//
// Prints every part that changes and the probe-lane counts.
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>
#include <xmmintrin.h>

#include "fixtures.h"

extern "C" void bx_ref_detail(uint32_t* inp, uint32_t* outp, int32_t n);
extern "C" void bx_ref_detail_fma(uint32_t* inp, uint32_t* outp, int32_t n);

static const int W = 176, kLibWords = 163;   // detail_body.slang: DETAIL_WORDS, DETAIL_INFO_FIRST
static const char* kNames[20] = { "a*b+c", "fbm3(a,b,c,w,6)", "softDivBits(x,y)", "softSqrtBits(y)", "softSin(c)", "softExp2(a*0.25)",
                                  "softDivFastBits(y,x)", "softSqrtFastBits(z)", "floorMod(int(w),7)", "float(int(w))", "gradNoise3Q",
                                  "gradNoise3 octave 0", "octave 1", "octave 2", "octave 3", "octave 4", "octave 5", "fbm sum", "a*0.25", "floor(c)" };

static void report(const char* what, const std::vector<uint32_t>& ref, const std::vector<uint32_t>& got)
{
    int lanes[4] = {}, n = 0;
    for (int e = 0; e < 64; e++)
    {
        bool cl = false, fl = false, sl = false, il = false;
        for (int k = 0; k < kLibWords; k++)
        {
            if (ref[e * W + k] == got[e * W + k]) continue;
            n++;
            if (k < 20)
                std::printf("  %-22s entry %2d %-22s in %08X %08X %08X %08X  ref %08X  got %08X\n", what, e, kNames[k],
                            kProbeInputs[4 * e], kProbeInputs[4 * e + 1], kProbeInputs[4 * e + 2], kProbeInputs[4 * e + 3], ref[e * W + k], got[e * W + k]);
            if (k == 0) cl = true;
            if (k == 1) fl = true;
            if (k >= 2 && k <= 7) sl = true;
            if (k >= 8 && k <= 10) il = true;
        }
        lanes[0] += cl; lanes[1] += fl; lanes[2] += sl; lanes[3] += il;
    }
    std::printf("%s: %d parts differ; probe lanes contraction %d, fbm %d, softmath %d, integer %d (of 64)\n\n", what, n, lanes[0], lanes[1], lanes[2], lanes[3]);
}

// ---- experiment 2: softSin / softExp2 with numbered multiply-add sites.
static float F(uint32_t b) { float f; std::memcpy(&f, &b, 4); return f; }
static uint32_t U(float f) { uint32_t b; std::memcpy(&b, &f, 4); return b; }
static unsigned gFuse;
static float ma(int site, float a, float b, float c)
{
    if (gFuse >> site & 1) return std::fma(a, b, c);
    volatile float p = a * b;   // rounded product
    return p + c;
}

static float softSin(float x)
{
    uint32_t ax = U(x) & 0x7FFFFFFFu;
    if (ax < 0x39800000u) return x;
    if (ax >= 0x7F800000u) return F(0x7FC00000u);
    float n = std::floor(ma(0, x, F(0x3F22F983u), 0.5f));
    float r = ma(1, -n, F(0x3FC90000u), x);
    r = ma(2, -n, F(0x39FDA000u), r);
    r = ma(3, -n, F(0x33A22169u), r);
    float n4 = ma(4, -4.0f, std::floor(n * 0.25f), n);
    uint32_t quad = (uint32_t)n4 & 3u;
    float z = r * r;
    float ps = ma(5, z, F(0xB94CA1F9u), F(0x3C08839Eu));
    ps = ma(6, z, ps, F(0xBE2AAAA3u));
    float s = ma(7, r * z, ps, r);
    float pc = ma(8, z, F(0x37CCF5CEu), F(0xBAB6061Au));
    pc = ma(9, z, pc, F(0x3D2AAAA5u));
    float c0 = ma(10, -0.5f, z, 1.0f);
    float c = ma(11, z * z, pc, c0);
    float res = (quad & 1u) == 0u ? s : c;
    return (quad & 2u) == 0u ? res : -res;
}

static float softExp2(float x)
{
    uint32_t ax = U(x) & 0x7FFFFFFFu;
    if (ax > 0x7F800000u) return F(0x7FC00000u);
    if (ax < 0x30000000u) return 1.0f;
    if (x >= 128.0f) return F(0x7F800000u);
    if (x < -126.0f) return 0.0f;
    float n = std::floor(x + 0.5f);
    float f = x - n;
    const uint32_t c[7] = { 0x3F317218u, 0x3E75FDF0u, 0x3D635847u, 0x3C1D955Bu, 0x3AAEC3FFu, 0x39218489u, 0x377FE5FEu };
    float p = F(c[6]);
    for (int k = 5; k >= 0; k--) p = ma(12 + (5 - k), f, p, F(c[k]));   // sites 12..17
    p = ma(18, f, p, 1.0f);
    uint32_t pb = U(p);
    int ef = int((pb >> 23) & 0xFFu) + int(n);
    if (ef <= 0) return 0.0f;
    if (ef >= 255) return F(0x7F800000u);
    return F((pb & 0x7FFFFFu) | (uint32_t(ef) << 23));
}

static void sites(const std::vector<uint32_t>& ref)
{
    gFuse = 0;
    int bad = 0;
    for (int e = 0; e < 64; e++)
        bad += U(softSin(F(kProbeInputs[4 * e + 2]))) != ref[e * W + 4] || U(softExp2(F(kProbeInputs[4 * e]) * 0.25f)) != ref[e * W + 5];
    std::printf("softSin/softExp2 written out: %d of 64 entries differ from the library (must be 0)\n", bad);
    static const char* name[19] = { "sin n=x*2/pi+0.5", "sin r-=n*p1", "sin r-=n*p2", "sin r-=n*p3", "sin n mod 4", "sin poly z*c3+c2",
                                    "sin poly z*()+c1", "sin s=r+(r*z)*P", "cos poly z*c3+c2", "cos poly z*()+c1", "cos 1-0.5z",
                                    "cos c=c0+(z*z)*P", "exp2 Horner 6", "exp2 Horner 5", "exp2 Horner 4", "exp2 Horner 3", "exp2 Horner 2",
                                    "exp2 Horner 1", "exp2 p=1+f*()" };
    for (int k = 0; k < 19; k++)
    {
        gFuse = 1u << k;
        int lane = 0;
        char list[256] = "";
        int p = 0;
        for (int e = 0; e < 64; e++)
        {
            bool ds = U(softSin(F(kProbeInputs[4 * e + 2]))) != ref[e * W + 4];
            bool de = U(softExp2(F(kProbeInputs[4 * e]) * 0.25f)) != ref[e * W + 5];
            if (ds || de) { lane++; p += std::snprintf(list + p, sizeof list - p, " %d", e); }
        }
        std::printf("  fuse only %-20s softmath lane %2d/64:%s\n", name[k], lane, list);
    }
    gFuse = 0;
    std::printf("\n");
}

int main()
{
    std::vector<uint32_t> in(kProbeInputs, kProbeInputs + 256), ref(64 * W), got(64 * W);
    bx_ref_detail(in.data(), ref.data(), 64);
    unsigned csr = _mm_getcsr();
    const struct { const char* name; unsigned bits; } modes[] = {
        { "FTZ (results flushed)", 0x8000u }, { "DAZ (inputs flushed)", 0x0040u }, { "FTZ + DAZ", 0x8040u } };
    for (auto& m : modes)
    {
        _mm_setcsr((csr & ~0x8040u) | m.bits);
        bx_ref_detail(in.data(), got.data(), 64);
        _mm_setcsr(csr);
        report(m.name, ref, got);
    }
    bx_ref_detail_fma(in.data(), got.data(), 64);
    report("FMA contraction", ref, got);
    sites(ref);
    return 0;
}
