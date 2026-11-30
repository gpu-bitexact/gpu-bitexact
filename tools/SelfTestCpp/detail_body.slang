// The parts of kProbe (slang/bx_probe.slang), word by word, plus the
// intermediate values of gradNoise3, softSin and softExp2; shared by the GPU
// kernel (detail.slang) and the CPU reference (reference.slang). The names
// are built in selftest.cpp (detailName) in the same order.
//
// Words 0..19 call the library functions as kProbe does. The intermediate
// values (20 and up) come from copies of the library code below, which a
// compiler may treat differently from the inlined original; they locate the
// operation that differs when the parts above already do.
// Words DETAIL_FIX_FIRST.. are candidate rewrites of softSin and softExp2
// that keep the IEEE result but put a barrier between a product and the add
// it feeds, so a compiler that fuses there anyway cannot (see fixSin).
// Words DETAIL_INFO_FIRST.. are hardware estimates and fast-path choices:
// informational, they may differ between devices without any output
// differing.
import bx_hash;
import bx_noise;
import bx_softmath;

#define DETAIL_WORDS 176
#define DETAIL_NOISE_FIRST 20
#define DETAIL_NOISE_WORDS 22
#define DETAIL_SIN_FIRST 152
#define DETAIL_EXP_FIRST 159
#define DETAIL_INFO_FIRST 163
#define DETAIL_FIX_FIRST 168

// Where the words go: the GPU kernel writes them straight to the buffer, the
// CPU reference to memory (a large local array instead was miscompiled by one
// GPU driver).
interface IDetailSink
{
    [mutating] void put(uint k, uint v);
}

// gradNoise3 (bx_noise) with its intermediate values.
float noiseParts<S : IDetailSink>(float x, float y, float z, uint seed, inout S o, uint at)
{
    float fx = floor(x);
    float fy = floor(y);
    float fz = floor(z);
    int ix = int(fx);
    int iy = int(fy);
    int iz = int(fz);
    float dx = x - fx;
    float dy = y - fy;
    float dz = z - fz;
    float ex = dx - 1.0f;
    float ey = dy - 1.0f;
    float ez = dz - 1.0f;
    float u = fade5(dx);
    float v = fade5(dy);
    float w = fade5(dz);
    float n000 = grad3(hashCell3(ix, iy, iz, seed), dx, dy, dz);
    float n100 = grad3(hashCell3(ix + 1, iy, iz, seed), ex, dy, dz);
    float n010 = grad3(hashCell3(ix, iy + 1, iz, seed), dx, ey, dz);
    float n110 = grad3(hashCell3(ix + 1, iy + 1, iz, seed), ex, ey, dz);
    float n001 = grad3(hashCell3(ix, iy, iz + 1, seed), dx, dy, ez);
    float n101 = grad3(hashCell3(ix + 1, iy, iz + 1, seed), ex, dy, ez);
    float n011 = grad3(hashCell3(ix, iy + 1, iz + 1, seed), dx, ey, ez);
    float n111 = grad3(hashCell3(ix + 1, iy + 1, iz + 1, seed), ex, ey, ez);
    float a = lerpx(lerpx(n000, n100, u), lerpx(n010, n110, u), v);
    float b = lerpx(lerpx(n001, n101, u), lerpx(n011, n111, u), v);
    o.put(at + 0, asuint(fx)); o.put(at + 1, asuint(fy)); o.put(at + 2, asuint(fz));
    o.put(at + 3, uint(ix)); o.put(at + 4, uint(iy)); o.put(at + 5, uint(iz));
    o.put(at + 6, asuint(dx)); o.put(at + 7, asuint(dy)); o.put(at + 8, asuint(dz));
    o.put(at + 9, asuint(u)); o.put(at + 10, asuint(v)); o.put(at + 11, asuint(w));
    o.put(at + 12, asuint(n000)); o.put(at + 13, asuint(n100)); o.put(at + 14, asuint(n010)); o.put(at + 15, asuint(n110));
    o.put(at + 16, asuint(n001)); o.put(at + 17, asuint(n101)); o.put(at + 18, asuint(n011)); o.put(at + 19, asuint(n111));
    o.put(at + 20, asuint(a)); o.put(at + 21, asuint(b));
    return lerpx(a, b, w);
}

// sinCosQuadrant (bx_softmath) for softSin, with its intermediate values.
void sinParts<S : IDetailSink>(float x, inout S o)
{
    float twoOverPi = asfloat(0x3F22F983u);
    float p1 = asfloat(0x3FC90000u);
    float p2 = asfloat(0x39FDA000u);
    float p3 = asfloat(0x33A22169u);
    float n = floor(x * twoOverPi + 0.5f);
    float r = ((x - n * p1) - n * p2) - n * p3;
    float n4 = n - 4.0f * floor(n * 0.25f);
    uint quad = uint(n4) & 3u;
    float z = r * r;
    float s = r + (r * z) * (asfloat(0xBE2AAAA3u) + z * (asfloat(0x3C08839Eu) + z * asfloat(0xB94CA1F9u)));
    float c = (1.0f - 0.5f * z) + (z * z) * (asfloat(0x3D2AAAA5u) + z * (asfloat(0xBAB6061Au) + z * asfloat(0x37CCF5CEu)));
    uint at = DETAIL_SIN_FIRST;
    o.put(at + 0, asuint(n)); o.put(at + 1, asuint(r)); o.put(at + 2, asuint(n4)); o.put(at + 3, quad);
    o.put(at + 4, asuint(z)); o.put(at + 5, asuint(s)); o.put(at + 6, asuint(c));
}

// softExp2 (bx_softmath) main path, with its intermediate values.
void exp2Parts<S : IDetailSink>(float x, inout S o)
{
    float n = floor(x + 0.5f);
    float f = x - n;
    float p = 1.0f + f * (asfloat(0x3F317218u) + f * (asfloat(0x3E75FDF0u) + f * (asfloat(0x3D635847u)
            + f * (asfloat(0x3C1D955Bu) + f * (asfloat(0x3AAEC3FFu) + f * (asfloat(0x39218489u)
            + f * asfloat(0x377FE5FEu)))))));
    uint at = DETAIL_EXP_FIRST;
    o.put(at + 0, asuint(n)); o.put(at + 1, asuint(f)); o.put(at + 2, asuint(p));
    o.put(at + 3, uint(int((asuint(p) >> 23) & 0xFFu) + int(n)));
}

// ---- fix candidates. Same IEEE results as the library code (the barrier
// only changes one NaN bit pattern that cannot occur there).
float keepSel(float t) { return asuint(t) == 0x7FC00001u ? 0.0f : t; }   // compare + select
float keepMin(float t) { return min(t, asfloat(0x7F800000u)); }           // min with +inf

// mode 1: select barrier on the last product of each polynomial; 2: min
// barrier there; 3: select barrier after every product.
float fixSin(float x, uint mode)
{
    if ((asuint(x) & 0x7FFFFFFFu) < 0x39800000u)
        return x;
    if ((asuint(x) & 0x7FFFFFFFu) >= 0x7F800000u)
        return asfloat(0x7FC00000u);
    bool all = mode == 3u;
    float twoOverPi = asfloat(0x3F22F983u);
    float p1 = asfloat(0x3FC90000u);
    float p2 = asfloat(0x39FDA000u);
    float p3 = asfloat(0x33A22169u);
    float t0 = x * twoOverPi;
    if (all) t0 = keepSel(t0);
    float n = floor(t0 + 0.5f);
    float m1 = n * p1, m2 = n * p2, m3 = n * p3;
    if (all) { m1 = keepSel(m1); m2 = keepSel(m2); m3 = keepSel(m3); }
    float r = ((x - m1) - m2) - m3;
    float n4 = n - 4.0f * floor(n * 0.25f);
    uint quad = uint(n4) & 3u;
    float z = r * r;
    float q1 = z * asfloat(0xB94CA1F9u);
    if (all) q1 = keepSel(q1);
    float q2 = z * (asfloat(0x3C08839Eu) + q1);
    if (all) q2 = keepSel(q2);
    float ts = (r * z) * (asfloat(0xBE2AAAA3u) + q2);
    float k1 = z * asfloat(0x37CCF5CEu);
    if (all) k1 = keepSel(k1);
    float k2 = z * (asfloat(0xBAB6061Au) + k1);
    if (all) k2 = keepSel(k2);
    float hz = 0.5f * z;
    if (all) hz = keepSel(hz);
    float tc = (z * z) * (asfloat(0x3D2AAAA5u) + k2);
    if (mode == 2u) { ts = keepMin(ts); tc = keepMin(tc); }
    else { ts = keepSel(ts); tc = keepSel(tc); }
    float s = r + ts;
    float c = (1.0f - hz) + tc;
    float res = (quad & 1u) == 0u ? s : c;
    return (quad & 2u) == 0u ? res : -res;
}

float fixExp2(float x, uint mode)
{
    uint ax = asuint(x) & 0x7FFFFFFFu;
    if (ax > 0x7F800000u)
        return asfloat(0x7FC00000u);
    if (ax < 0x30000000u)
        return 1.0f;
    if (x >= 128.0f)
        return asfloat(0x7F800000u);
    if (x < -126.0f)
        return 0.0f;
    bool all = mode == 3u;
    float n = floor(x + 0.5f);
    float f = x - n;
    float q = asfloat(0x377FE5FEu);
    uint c[6] = { 0x3F317218u, 0x3E75FDF0u, 0x3D635847u, 0x3C1D955Bu, 0x3AAEC3FFu, 0x39218489u };
    for (int k = 5; k >= 0; k--)
    {
        float t = f * q;
        if (all) t = keepSel(t);
        q = asfloat(c[k]) + t;
    }
    float t = f * q;
    t = mode == 2u ? keepMin(t) : keepSel(t);
    float p = 1.0f + t;
    uint pb = asuint(p);
    int ef = int((pb >> 23) & 0xFFu) + int(n);
    if (ef <= 0)
        return 0.0f;
    if (ef >= 255)
        return asfloat(0x7F800000u);
    return asfloat((pb & 0x7FFFFFu) | (uint(ef) << 23));
}

void probeDetail<S : IDetailSink>(uint4 v, inout S o)
{
    for (uint k = 0u; k < DETAIL_WORDS; k++)
        o.put(k, 0u);
    float a = asfloat(v.x), b = asfloat(v.y), c = asfloat(v.z);
    o.put(0, asuint(a * b + c));                                   // contraction lane
    o.put(1, asuint(fbm3(a, b, c, v.w, 6u)));                      // fbm lane
    uint divB = softDivBits(v.x, v.y), sqrtB = softSqrtBits(v.y);
    uint divF = softDivFastBits(v.y, v.x), sqrtF = softSqrtFastBits(v.z);
    o.put(2, divB);                                                // softmath lane, its six parts
    o.put(3, sqrtB);
    o.put(4, asuint(softSin(c)));
    o.put(5, asuint(softExp2(a * 0.25f)));
    o.put(6, divF);
    o.put(7, sqrtF);
    o.put(8, uint(floorMod(int(v.w), 7)));                         // integer lane, its parts
    o.put(9, asuint(float(int(v.w))));
    o.put(10, asuint(gradNoise3Q(int(v.w), int(v.x), int(v.y >> 16u), v.z & 0xFFFFu, v.z >> 16u, v.w & 0xFFFFu, v.y)));
    float x = a, y = b, z = c, amp = 0.5f, sum = 0.0f;          // fbm3, octave by octave
    for (uint k = 0u; k < 6u; k++)
    {
        float g = gradNoise3(x, y, z, v.w + k * 0x9E3779B9u);
        noiseParts(x, y, z, v.w + k * 0x9E3779B9u, o, DETAIL_NOISE_FIRST + k * DETAIL_NOISE_WORDS);
        o.put(11u + k, asuint(g));
        sum = sum + amp * g;
        x = x * 2.0f;
        y = y * 2.0f;
        z = z * 2.0f;
        amp = amp * 0.5f;
    }
    o.put(17, asuint(sum));                                        // must equal o[1]
    o.put(18, asuint(a * 0.25f));                                  // input of softExp2
    o.put(19, asuint(floor(c)));
    if ((v.z & 0x7FFFFFFFu) >= 0x39800000u && (v.z & 0x7FFFFFFFu) < 0x7F800000u)
        sinParts(c, o);
    float e = a * 0.25f;
    if ((asuint(e) & 0x7FFFFFFFu) >= 0x30000000u && e < 128.0f && e >= -126.0f)
        exp2Parts(e, o);
    // Informational: fast-path choice and hardware estimates.
    uint path;
    softDivFastPath(v.y, v.x, path);
    o.put(DETAIL_INFO_FIRST + 0, path);
    softSqrtFastPath(v.z, path);
    o.put(DETAIL_INFO_FIRST + 1, path);
    uint fa = v.y & 0x7FFFFFu, fb = v.x & 0x7FFFFFu;
    o.put(DETAIL_INFO_FIRST + 2, asuint(hwDivEstimate(asfloat((fa < fb ? 0x40000000u : 0x3F800000u) | fa), asfloat(0x3F800000u | fb))));
    o.put(DETAIL_INFO_FIRST + 3, asuint(hwSqrtEstimate(asfloat(0x3F800000u | (v.z & 0x7FFFFFu)))));
    o.put(DETAIL_INFO_FIRST + 4, asuint(sqrt(asfloat(v.z))));
    // Fix candidates (each must equal the CPU, and words 4/5 on the CPU).
    uint s1 = asuint(fixSin(c, 1u)), e1 = asuint(fixExp2(e, 1u)), s3 = asuint(fixSin(c, 3u)), e3 = asuint(fixExp2(e, 3u));
    o.put(DETAIL_FIX_FIRST + 0, s1);
    o.put(DETAIL_FIX_FIRST + 1, e1);
    o.put(DETAIL_FIX_FIRST + 2, asuint(fixSin(c, 2u)));
    o.put(DETAIL_FIX_FIRST + 3, asuint(fixExp2(e, 2u)));
    o.put(DETAIL_FIX_FIRST + 4, s3);
    o.put(DETAIL_FIX_FIRST + 5, e3);
    // The softmath lane of kProbe (bx_probe) with the candidates, modes 1 and 3.
    uint rest = divB ^ (sqrtB * 3u) ^ (divF * 11u) ^ (sqrtF * 13u);
    o.put(DETAIL_FIX_FIRST + 6, rest ^ (s1 * 5u) ^ (e1 * 7u));
    o.put(DETAIL_FIX_FIRST + 7, rest ^ (s3 * 5u) ^ (e3 * 7u));
}
