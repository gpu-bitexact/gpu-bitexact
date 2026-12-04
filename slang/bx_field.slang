// bx_field: integer 3D fields for deciding, cell by cell, which material fills
// a point of a solid. Every function takes integer cell coordinates, a seed and
// integer parameters and returns integers; there is no float arithmetic at
// all, so the result is the same bits on every Vulkan device, on the CPU (C#
// mirror src/BitExact/Cpu/IntField.cs) and in a fragment shader.
//
// Integer rules (RULES.md §6): unsigned wrap for every product and sum that
// can overflow (C++ signed overflow is undefined), no signed shift right of a
// negative value (bxFloorShr instead), no signed / or %, no shift by >= 32.
//
// Primitives:
//   bxHash3         lattice hash, 32 bits
//   bxValueNoise3   trilinear value noise, 16 bits, cells of 2^s
//   bxValueFbm3     octaves of it
//   bxWorley3       nearest and second nearest feature point, anisotropic
//   bxPlaneCoord    signed coordinate along an integer normal (dip, strike)
//   bxBand          band index and distance to the nearest band boundary
//   bxFold          triangular fold (folded sheets)
//   bxIsqrt         floor square root
// Examples (one per kind of field), each returning bxFieldPack(slot, dist,
// aux): bxExampleParting, bxExampleNodules, bxExamplePebbles, bxExampleVein,
// bxExampleLenses, bxExampleLog. They are examples of how to combine the
// primitives; a caller writes its own recipes the same way.
module bx_field;

import bx_hash;

// ---------------------------------------------------------------- helpers

// Output word: slot (bits 0..7), distance class (8..15, clamped to 255),
// auxiliary value (16..31, e.g. which feature or which family).
public uint bxFieldPack(uint slot, uint dist, uint aux)
{
    return (slot & 0xFFu) | (min(dist, 255u) << 8u) | ((aux & 0xFFFFu) << 16u);
}

// floor(a / 2^s) for 0 <= s <= 31, without a signed shift.
public int bxFloorShr(int a, uint s)
{
    return int(((uint(a) ^ 0x80000000u) >> s) - (0x80000000u >> s));
}

// a * b for a, b < 2^24 (the masks change nothing there; they let AMD's
// compiler use v_mul_u32_u24, full rate, instead of v_mul_lo_u32).
public uint bxMul24(uint a, uint b) { return (a & 0xFFFFFFu) * (b & 0xFFFFFFu); }

// a + b with wrapping (no signed overflow on any target).
public int bxAddW(int a, int b) { return int(uint(a) + uint(b)); }

// |a| as uint (|INT_MIN| = 2^31).
public uint bxAbs(int a) { return a < 0 ? 0u - uint(a) : uint(a); }

// floor(sqrt(x)), exact for every 32-bit x.
public uint bxIsqrt(uint x)
{
    uint r = 0u, bit = 1u << 30u;
    while (bit > x)
        bit >>= 2u;
    while (bit != 0u)
    {
        if (x >= r + bit)
        {
            x -= r + bit;
            r = (r >> 1u) + bit;
        }
        else
            r >>= 1u;
        bit >>= 2u;
    }
    return r;
}

// ---------------------------------------------------------------- hashes and noise

// Lattice hash of an integer point. Three odd multipliers spread the axes,
// pcg mixes (Jarzynski & Olano 2020).
public uint bxHash3(int3 p, uint seed)
{
    return pcg((uint(p.x) * 0x8DA6B343u) ^ (uint(p.y) * 0xD8163841u) ^ (uint(p.z) * 0xCB1AB31Fu) ^ seed);
}
// (The same multipliers as BX_HX, BX_HY, BX_HZ below.)

// Smoothstep weight 3t^2 - 2t^3 of t = f / 2^s, in units of 2^-12 (0..4096).
public uint bxFade12(uint f, uint s)
{
    uint t = (f << 12u) >> s;                          // f < 2^s, s <= 12: t < 4096
    uint t2 = bxMul24(t, t) >> 12u;
    return bxMul24(t2, 12288u - 2u * t) >> 12u;
}

// (a (4096 - w) + b w) / 4096 for a, b < 2^16, w <= 4096.
public uint bxLerp12(uint a, uint b, uint w)
{
    return (bxMul24(a, 4096u - w) + bxMul24(b, w)) >> 12u;
}

// Value noise in [0, 65535] on a lattice of 2^s cells (1 <= s <= 12).
public uint bxValueNoise3(int3 p, uint s, uint seed)
{
    int3 c = int3(bxFloorShr(p.x, s), bxFloorShr(p.y, s), bxFloorShr(p.z, s));
    uint m = (1u << s) - 1u;
    uint wx = bxFade12(uint(p.x) & m, s), wy = bxFade12(uint(p.y) & m, s), wz = bxFade12(uint(p.z) & m, s);
    uint v000 = bxHash3(c, seed) >> 16u;
    uint v100 = bxHash3(c + int3(1, 0, 0), seed) >> 16u;
    uint v010 = bxHash3(c + int3(0, 1, 0), seed) >> 16u;
    uint v110 = bxHash3(c + int3(1, 1, 0), seed) >> 16u;
    uint v001 = bxHash3(c + int3(0, 0, 1), seed) >> 16u;
    uint v101 = bxHash3(c + int3(1, 0, 1), seed) >> 16u;
    uint v011 = bxHash3(c + int3(0, 1, 1), seed) >> 16u;
    uint v111 = bxHash3(c + int3(1, 1, 1), seed) >> 16u;
    uint a = bxLerp12(bxLerp12(v000, v100, wx), bxLerp12(v010, v110, wx), wy);
    uint b = bxLerp12(bxLerp12(v001, v101, wx), bxLerp12(v011, v111, wx), wy);
    return bxLerp12(a, b, wz);
}

// Octaves o = 0..octaves-1 on lattices 2^(s - o) (s - octaves + 1 >= 1),
// weight 2^-(o + 1): result in [0, 65535].
public uint bxValueFbm3(int3 p, uint s, uint octaves, uint seed)
{
    uint sum = 0u;
    for (uint o = 0u; o < octaves; o++)
        sum += bxValueNoise3(p, s - o, seed + o * 0x9E3779B9u) >> (o + 1u);
    return sum;
}

// ---------------------------------------------------------------- Worley

// Nearest (d1) and second nearest (d2) squared distance to one feature point
// per lattice cell of 2^s (1 <= s <= 10), the distance measured with integer
// weights per axis (1..15; a larger weight flattens the shapes along that
// axis). id = a hash of the nearest feature's cell (for its size, kind...),
// f = the nearest feature point. Ties go to the first cell in z, y, x order.
//
// Cost: one pcg per cell (the axis products of bxHash3 are stepped, not
// multiplied: 27 cells, 2 multiplies each), the feature offset taken from
// bits 0..29 of that hash, and one more pcg for the winner's id.
public struct BxWorley
{
    public uint d1;
    public uint d2;
    public uint id;
    public int3 f;
};

public static const uint BX_HX = 0x8DA6B343u;
public static const uint BX_HY = 0xD8163841u;
public static const uint BX_HZ = 0xCB1AB31Fu;

public BxWorley bxWorley3(int3 p, uint s, uint3 weight, uint seed)
{
    BxWorley r;
    r.d1 = 0xFFFFFFFFu;
    r.d2 = 0xFFFFFFFFu;
    r.id = 0u;
    r.f = p;
    uint m = (1u << s) - 1u, hw = 0u;
    int3 c0 = int3(bxFloorShr(p.x, s), bxFloorShr(p.y, s), bxFloorShr(p.z, s));
    uint hz = uint(c0.z - 1) * BX_HZ;
    for (int dz = -1; dz <= 1; dz++, hz += BX_HZ)
    {
        uint hy = uint(c0.y - 1) * BX_HY;
        for (int dy = -1; dy <= 1; dy++, hy += BX_HY)
        {
            uint hx = uint(c0.x - 1) * BX_HX;
            for (int dx = -1; dx <= 1; dx++, hx += BX_HX)
            {
                uint h = pcg(hx ^ hy ^ hz ^ seed);              // = bxHash3(cell, seed)
                int3 c = c0 + int3(dx, dy, dz);
                int3 f = int3(int((uint(c.x) << s) + (h & m)),
                              int((uint(c.y) << s) + ((h >> 10u) & m)),
                              int((uint(c.z) << s) + ((h >> 20u) & m)));
                // |p - f| < 2^(s + 1) <= 2^11, times a weight <= 15: below 2^15.
                uint ex = bxMul24(bxAbs(int(uint(p.x) - uint(f.x))), weight.x);
                uint ey = bxMul24(bxAbs(int(uint(p.y) - uint(f.y))), weight.y);
                uint ez = bxMul24(bxAbs(int(uint(p.z) - uint(f.z))), weight.z);
                uint d = bxMul24(ex, ex) + bxMul24(ey, ey) + bxMul24(ez, ez);
                if (d < r.d1)
                {
                    r.d2 = r.d1;
                    r.d1 = d;
                    hw = h;
                    r.f = f;
                }
                else if (d < r.d2)
                    r.d2 = d;
            }
        }
    }
    r.id = pcg(hw ^ 0x2545F491u);
    return r;
}
// ---------------------------------------------------------------- planes, bands, folds

// n . p with wrapping arithmetic. With |n_i| <= 127 it is exact while
// |p_i| < 2^24 / 3 (about 5.6 million cells); beyond that it wraps (the
// pattern repeats), the same on every device.
public int bxPlaneCoord(int3 p, int3 n)
{
    return int(uint(p.x) * uint(n.x) + uint(p.y) * uint(n.y) + uint(p.z) * uint(n.z));
}

// Bands of width t (t >= 1) along a coordinate: x = band index, y = distance
// to the nearest band boundary in coordinate units (0 next to a boundary).
public int2 bxBand(int coord, uint t)
{
    int band = floorDiv(coord, int(t));
    uint pos = uint(floorMod(coord, int(t)));
    return int2(band, int(min(pos, t - 1u - pos)));
}

// Triangular wave of period P (P >= 2) and amplitude A: 0 .. A .. 0.
public int bxFold(int u, uint P, uint A)
{
    uint q = uint(floorMod(u, int(P)));
    uint tri = bxAbs(int(2u * q) - int(P));             // P .. 0 .. P
    return int((A * (P - tri)) / P);
}

// ---------------------------------------------------------------- examples
// Slots: 0 is the host (matrix) material of each example, others as listed.

// Weak planes (bedding, two joint sets): slot = rock type of the bed (0..2),
// dist = distance to the nearest weak plane in 1/16 cell, aux = which family
// is nearest (1 bedding, 2 joints across x, 3 joints across z).
public uint bxExampleParting(int3 p, uint seed)
{
    // Bedding dips gently (normal 2:16:1); 5-cell beds, a slow warp.
    int warp = int(bxValueNoise3(p, 5u, seed) >> 10u);          // 0..63
    int2 bed = bxBand(bxAddW(bxPlaneCoord(p, int3(2, 16, 1)), warp), 80u);
    // Joint sets: near-vertical planes every 7 and 11 cells.
    int2 jx = bxBand(bxAddW(bxPlaneCoord(p, int3(16, 1, 0)), int(bxHash3(int3(bed.x, 0, 0), seed ^ 0x51u) >> 28u)), 112u);
    int2 jz = bxBand(bxAddW(bxPlaneCoord(p, int3(0, 0, 16)), int(bxHash3(int3(bed.x, 0, 1), seed ^ 0x52u) >> 28u)), 176u);
    uint d = uint(bed.y), fam = 1u;
    if (uint(jx.y) < d) { d = uint(jx.y); fam = 2u; }
    if (uint(jz.y) < d) { d = uint(jz.y); fam = 3u; }
    uint rock = (bxHash3(int3(bed.x, 7, 0), seed) >> 8u) % 3u;
    return bxFieldPack(rock, d, fam);
}

// Clustered nodules: several cores per 16-cell lattice cell add their
// potentials (max(0, R^2 - d^2), flattened 3:1 along y like nodules squeezed
// by bedding); slot 1 = nodule, 2 = its rind, 0 = matrix; dist = potential
// class (0 outside, rising towards the cores); aux = 0.
public uint bxExampleNodules(int3 p, uint seed)
{
    const uint s = 4u;
    int3 c0 = int3(bxFloorShr(p.x, s), bxFloorShr(p.y, s), bxFloorShr(p.z, s));
    uint pot = 0u;
    uint hz = uint(c0.z - 1) * BX_HZ;
    for (int dz = -1; dz <= 1; dz++, hz += BX_HZ)
    {
        uint hy = uint(c0.y - 1) * BX_HY;
        for (int dy = -1; dy <= 1; dy++, hy += BX_HY)
        {
            uint hx = uint(c0.x - 1) * BX_HX;
            for (int dx = -1; dx <= 1; dx++, hx += BX_HX)
            {
                uint h = pcg(hx ^ hy ^ hz ^ seed);
                if (((h >> 12u) & 3u) != 0u)
                    continue;                                       // a quarter of the cells hold a core
                int3 c = c0 + int3(dx, dy, dz);
                int3 f = int3(int((uint(c.x) << s) + (h & 15u)), int((uint(c.y) << s) + ((h >> 4u) & 15u)), int((uint(c.z) << s) + ((h >> 8u) & 15u)));
                uint ex = bxAbs(int(uint(p.x) - uint(f.x))), ey = bxAbs(int(uint(p.y) - uint(f.y))) * 3u, ez = bxAbs(int(uint(p.z) - uint(f.z)));
                uint d2 = bxMul24(ex, ex) + bxMul24(ey, ey) + bxMul24(ez, ez);   // ex, ez < 32, ey < 96
                uint R = 6u + ((h >> 14u) & 7u);                    // 6..13 cells
                if (d2 < R * R)
                    pot += R * R - d2;
            }
        }
    }
    const uint T = 40u, rind = 24u;
    uint slot = pot >= T + rind ? 1u : pot >= T ? 2u : 0u;
    return bxFieldPack(slot, pot >> 2u, 0u);
}
// Rounded pebbles in a matrix: one pebble per 8-cell lattice cell, an
// ellipsoid flattened along y (weights 4, 6, 4), radius 2.5..5.5 cells; slot
// 1..3 = pebble rock (by the pebble's hash), 0 = matrix; dist = distance to
// the pebble surface in quarter cells (inside or outside); aux = pebble hash.
public uint bxExamplePebbles(int3 p, uint seed)
{
    BxWorley w = bxWorley3(p, 3u, uint3(4u, 6u, 4u), seed);
    uint r = 10u + (w.id & 15u) * 3u / 2u;                         // radius in quarter cells: 10..32
    uint d = bxIsqrt(w.d1);                                         // quarter cells
    bool inside = d < r;
    uint slot = inside ? 1u + (w.id >> 4u) % 3u : 0u;
    return bxFieldPack(slot, inside ? r - d : d - r, w.id >> 16u);
}

// A folded vein continuous across blocks: the sheet n . p + fold(m . p) +
// warp = const; slot 1 = vein core, 2 = its 1-cell wall, 0 = host rock;
// dist = mineral grade class in the core (0 at the edge, up to 7 at the
// centre), distance from the vein in cells outside; aux = which vein (index
// of the parallel sheet).
public uint bxExampleVein(int3 p, uint seed)
{
    int u = bxPlaneCoord(p, int3(16, 3, 5));                       // sheet normal, ~16 units per cell
    int fold = bxFold(bxPlaneCoord(p, int3(0, 16, 2)), 640u, 96u);   // folds every 40 cells, 6 cells deep
    int warp = int(bxValueFbm3(p, 4u, 2u, seed) >> 10u);            // 0..63
    int2 band = bxBand(bxAddW(bxAddW(u, fold), warp), 1536u);       // parallel veins every 96 cells
    uint d = uint(band.y);                                          // to the sheet, 1/16 cell
    uint core = 20u, wall = 16u;
    uint slot = d < core ? 1u : d < core + wall ? 2u : 0u;
    uint dist = slot == 1u ? (core - 1u - d) * 8u / core : slot == 2u ? 0u : (d - core - wall) >> 4u;
    return bxFieldPack(slot, dist, uint(band.x));
}

// Segregation lenses: thin horizontal lenses (ice lenses, cherty layers) in
// 6-cell layers, present where a 2D noise of x, z is high; slot 1 = lens, 0
// = host; dist = vertical distance to the lens middle in cells; aux = layer.
public uint bxExampleLenses(int3 p, uint seed)
{
    int2 layer = bxBand(p.y, 6u);
    uint pos = uint(floorMod(p.y, 6));
    uint n = bxValueNoise3(int3(p.x, int(uint(layer.x) * 64u), p.z), 3u, seed);
    uint thick = n > 40000u ? (n - 40000u) >> 13u : 0u;              // 0..3 cells
    uint mid = 3u;
    uint dv = pos > mid ? pos - mid : mid - pos;
    uint slot = dv * 2u < thick ? 1u : 0u;
    return bxFieldPack(slot, dv, uint(layer.x));
}

// A square log along z filling a 16 x 16 cross-section: bark (slot 2) on the
// outer cell, sapwood (1) and heartwood (0) by the ring radius around a
// pith offset by the block's hash, rings wobbled by noise; dist = ring index;
// aux = 0.
public uint bxExampleLog(int3 p, uint seed)
{
    int bx = bxFloorShr(p.x, 4u), by = bxFloorShr(p.y, 4u);
    uint lx = uint(p.x) & 15u, ly = uint(p.y) & 15u;
    if (lx == 0u || ly == 0u || lx == 15u || ly == 15u)
        return bxFieldPack(2u, 0u, 0u);
    uint h = bxHash3(int3(bx, by, 0), seed);
    int cx = 14 + int(h & 3u), cy = 14 + int((h >> 2u) & 3u);        // pith in half cells, near the middle
    int dx = int(lx * 2u + 1u) - cx, dy = int(ly * 2u + 1u) - cy;
    uint r2 = uint(dx * dx + dy * dy);                              // half cells squared
    uint wob = bxValueNoise3(p, 3u, seed ^ 0xB0Bu) >> 12u;           // 0..15
    uint ring = (bxIsqrt(r2 * 16u) + wob) >> 3u;                     // ~1 ring per cell
    uint slot = ring >= 6u ? 1u : 0u;
    return bxFieldPack(slot, ring, 0u);
}
