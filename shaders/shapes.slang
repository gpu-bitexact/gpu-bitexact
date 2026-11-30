// Kernel shapes that change AMD's code generation (round 10).
//
// An application kernel on AMD (RDNA2, proprietary compiler) differed from
// the CPU unless DenormPreserve 32 was declared. Its two builds differed in
// the driver's ISA in three ways, without any multiply-add instruction:
//   - `x * 0.5 + 0.5` rewritten as `(x + 1.0)` with the output modifier div:2;
//   - `|x| + 0` canonicalisations;
//   - values appended to local arrays at a variable index (count++) compiled
//     as a waterfall loop of v_movreld / v_readfirstlane instead of a chain of
//     selects.
// These kernels reproduce each shape in isolation, with a CPU mirror in
// tools/BitExactCheck/Shapes.cs.
import bx_hash;
import bx_softmath;

struct Params { uint count; uint iters; uint seed; uint base; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

// ------------------------------------------------------------ 1. remaps
// Every bit pattern x = base + id: x*0.5+0.5, applied once and twice, and two
// more power-of-two scalings next to an add.
[shader("compute")][numthreads(64, 1, 1)]
void s_remap(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= pc.count)
        return;
    float x = asfloat(pc.base + id.x);
    float a = x * 0.5f + 0.5f;
    float b = a * 0.5f + 0.5f;
    float c = x * 2.0f - 1.0f;
    float d = (x + 1.0f) * 0.25f;
    gOut[id.x] = uint4(asuint(a), asuint(b), asuint(c), asuint(d));
}

// ------------------------------------------------------------ 2. cell search
// A point (integer position ix, iz with a 16-bit fraction) looks at the 5x5
// cells around it. Each cell has a feature point and a weight; candidates
// closer than `reach` are appended to local arrays at index `count`. Then the
// nearest and second nearest distances, the nearest cell, and the smallest
// half-difference between candidate pairs.
static const int kCells = 25;
static const int kMax = 28;
static const float kReach = 300000.0f;

struct Cand { float d; uint cell; };

uint4 cellSearch(int ix, int iz, uint fx, uint fz, int cs, uint seed)
{
    float wx = (unitFloat(pcg(uint(ix) ^ seed)) - 0.5f) * 512.0f;
    float wz = (unitFloat(pcg(uint(iz) ^ seed ^ 0x9E3779B9u)) - 0.5f) * 512.0f;
    int a = floorDiv(ix, cs), b = floorDiv(iz, cs);
    float near[kMax];
    uint edge[kMax];
    int count = 0;
    for (int k = 0; k < kCells; k++)
    {
        int cx = a + (k % 5) - 2, cz = b + (k / 5) - 2;
        uint h = hashCell2(cx, cz, seed);
        float jx = unitFloat(h), jz = unitFloat(pcg(h));
        float weight = unitFloat(pcg(h ^ 0x85EBCA6Bu)) * 2048.0f;
        float dx = (float(ix - cx * cs) - jx * float(cs)) + (float(fx) * (1.0f / 65536.0f) + wx);
        float dz = (float(iz - cz * cs) - jz * float(cs)) + (float(fz) * (1.0f / 65536.0f) + wz);
        float d = softSqrt(dx * dx + dz * dz) - weight;
        if (d < kReach && count < kMax)
        {
            near[count] = d;
            edge[count] = h;
            count++;
        }
    }
    float d1 = 3.0e38f, d2 = 3.0e38f;
    uint e1 = 0u;
    for (int k = 0; k < count; k++)
    {
        float d = near[k];
        if (d < d1) { d2 = d1; d1 = d; e1 = edge[k]; }
        else if (d < d2) d2 = d;
    }
    float m = 3.0e38f;
    for (int k = 0; k < count; k++)
        for (int l = 0; l < k; l++)
        {
            float h = (near[k] - near[l]) * 0.5f;
            if (h <= kReach && h > 0.0f && h < m) m = h;
        }
    return uint4(asuint(d1), asuint(d2), e1, asuint(m));
}

// pc.seed = seed, pc.iters = cell size, pc.base selects the point set:
// 0 scattered points over +-2^22, 1 points along a line 2^-16 apart.
[shader("compute")][numthreads(64, 1, 1)]
void s_cells(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= pc.count)
        return;
    uint h = pcg(id.x * 0x9E3779B9u + pc.seed);
    int ix, iz;
    uint fx, fz;
    if (pc.base == 0u)
    {
        ix = int(h & 0x7FFFFFu) - 0x400000;
        iz = int(pcg(h) & 0x7FFFFFu) - 0x400000;
        fx = pcg(h ^ 1u) & 0xFFFFu;
        fz = pcg(h ^ 2u) & 0xFFFFu;
    }
    else
    {
        ix = 1234567 + int(id.x >> 16);
        iz = -765432;
        fx = id.x & 0xFFFFu;
        fz = 0x8000u;
    }
    gOut[id.x] = cellSearch(ix, iz, fx, fz, int(pc.iters), pc.seed);
}

// ------------------------------------------------------------ 3. under pressure
// The cell search with five parallel arrays (as in the application kernel),
// reads at a variable index in loops the compiler keeps, and 32 extra values
// live across the whole search, to push register allocation.
uint4 cellSearchHeavy(int ix, int iz, uint fx, uint fz, int cs, uint seed)
{
    float live[32];
    [ForceUnroll]
    for (int q = 0; q < 32; q++)
        live[q] = unitFloat(pcg(uint(ix) * 0x27D4EB2Fu + uint(q) + seed)) * 1000.0f;
    float wx = (unitFloat(pcg(uint(ix) ^ seed)) - 0.5f) * 512.0f;
    float wz = (unitFloat(pcg(uint(iz) ^ seed ^ 0x9E3779B9u)) - 0.5f) * 512.0f;
    int a = floorDiv(ix, cs), b = floorDiv(iz, cs);
    float near[kMax], wgt[kMax], ddx[kMax], ddz[kMax];
    uint edge[kMax];
    int count = 0;
    for (int k = 0; k < kCells; k++)
    {
        int cx = a + (k % 5) - 2, cz = b + (k / 5) - 2;
        uint h = hashCell2(cx, cz, seed);
        float jx = unitFloat(h), jz = unitFloat(pcg(h));
        float weight = unitFloat(pcg(h ^ 0x85EBCA6Bu)) * 2048.0f;
        float dx = (float(ix - cx * cs) - jx * float(cs)) + (float(fx) * (1.0f / 65536.0f) + wx);
        float dz = (float(iz - cz * cs) - jz * float(cs)) + (float(fz) * (1.0f / 65536.0f) + wz);
        float d = softSqrt(dx * dx + dz * dz) - weight;
        if (d < kReach && count < kMax)
        {
            near[count] = d; wgt[count] = weight; ddx[count] = dx; ddz[count] = dz; edge[count] = h;
            count++;
        }
    }
    float d1 = 3.0e38f, d2 = 3.0e38f, s = 0.0f;
    uint e1 = 0u;
    [loop]
    for (int k = 0; k < count; k++)
    {
        float d = near[k];
        if (d < d1) { d2 = d1; d1 = d; e1 = edge[k]; }
        else if (d < d2) d2 = d;
    }
    float m = 3.0e38f;
    [loop]
    for (int k = 0; k < count; k++)
    {
        [loop]
        for (int l = 0; l < k; l++)
        {
            float h = (near[k] - near[l]) * 0.5f;
            float g = (ddx[k] - ddx[l]) * (ddz[k] - ddz[l]) + (wgt[k] - wgt[l]);
            if (h <= kReach && h > 0.0f && h < m) { m = h; s = g; }
        }
    }
    float acc = 0.0f;
    [ForceUnroll]
    for (int q = 0; q < 32; q++)
        acc = acc + live[q] * float(q + 1);
    return uint4(asuint(d1), asuint(d2), e1 ^ asuint(s), asuint(m) ^ asuint(acc));
}

[shader("compute")][numthreads(64, 1, 1)]
void s_cells_heavy(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= pc.count)
        return;
    uint h = pcg(id.x * 0x9E3779B9u + pc.seed);
    int ix, iz;
    uint fx, fz;
    if (pc.base == 0u)
    {
        ix = int(h & 0x7FFFFFu) - 0x400000;
        iz = int(pcg(h) & 0x7FFFFFu) - 0x400000;
        fx = pcg(h ^ 1u) & 0xFFFFu;
        fz = pcg(h ^ 2u) & 0xFFFFu;
    }
    else
    {
        ix = 1234567 + int(id.x >> 16);
        iz = -765432;
        fx = id.x & 0xFFFFu;
        fz = 0x8000u;
    }
    gOut[id.x] = cellSearchHeavy(ix, iz, fx, fz, int(pc.iters), pc.seed);
}
