namespace BitExact.Cpu;

/// <summary>
/// C# mirror of slang/bx_field.slang: integer 3D fields for material per cell.
/// Integer arithmetic only (C# int and uint wrap unchecked; shifts here never
/// reach 32), so every result equals the GPU's bit for bit.
/// </summary>
public static class IntField
{
    public static uint Pack(uint slot, uint dist, uint aux) => (slot & 0xFFu) | (Math.Min(dist, 255u) << 8) | ((aux & 0xFFFFu) << 16);

    public static int FloorShr(int a, int s) => (int)((((uint)a ^ 0x80000000u) >> s) - (0x80000000u >> s));
    public static uint Mul24(uint a, uint b) => (a & 0xFFFFFFu) * (b & 0xFFFFFFu);
    public static int AddW(int a, int b) => (int)((uint)a + (uint)b);
    public static uint Abs(int a) => a < 0 ? 0u - (uint)a : (uint)a;

    public static uint Isqrt(uint x)
    {
        uint r = 0, bit = 1u << 30;
        while (bit > x) bit >>= 2;
        while (bit != 0)
        {
            if (x >= r + bit) { x -= r + bit; r = (r >> 1) + bit; }
            else r >>= 1;
            bit >>= 2;
        }
        return r;
    }

    public static uint Hash3(int x, int y, int z, uint seed) =>
        Hash.Pcg(((uint)x * 0x8DA6B343u) ^ ((uint)y * 0xD8163841u) ^ ((uint)z * 0xCB1AB31Fu) ^ seed);

    public static uint Fade12(uint f, int s)
    {
        uint t = (f << 12) >> s;
        uint t2 = Mul24(t, t) >> 12;
        return Mul24(t2, 12288u - 2u * t) >> 12;
    }

    public static uint Lerp12(uint a, uint b, uint w) => (Mul24(a, 4096u - w) + Mul24(b, w)) >> 12;

    public static uint ValueNoise3(int x, int y, int z, int s, uint seed)
    {
        int cx = FloorShr(x, s), cy = FloorShr(y, s), cz = FloorShr(z, s);
        uint m = (1u << s) - 1u;
        uint wx = Fade12((uint)x & m, s), wy = Fade12((uint)y & m, s), wz = Fade12((uint)z & m, s);
        uint V(int dx, int dy, int dz) => Hash3(cx + dx, cy + dy, cz + dz, seed) >> 16;
        uint a = Lerp12(Lerp12(V(0, 0, 0), V(1, 0, 0), wx), Lerp12(V(0, 1, 0), V(1, 1, 0), wx), wy);
        uint b = Lerp12(Lerp12(V(0, 0, 1), V(1, 0, 1), wx), Lerp12(V(0, 1, 1), V(1, 1, 1), wx), wy);
        return Lerp12(a, b, wz);
    }

    public static uint ValueFbm3(int x, int y, int z, int s, int octaves, uint seed)
    {
        uint sum = 0;
        for (int o = 0; o < octaves; o++)
            sum += ValueNoise3(x, y, z, s - o, seed + (uint)o * 0x9E3779B9u) >> (o + 1);
        return sum;
    }

    public record struct Worley(uint D1, uint D2, uint Id, int Fx, int Fy, int Fz);

    const uint HX = 0x8DA6B343u, HY = 0xD8163841u, HZ = 0xCB1AB31Fu;

    public static Worley Worley3(int x, int y, int z, int s, uint wx, uint wy, uint wz, uint seed)
    {
        uint d1 = 0xFFFFFFFFu, d2 = 0xFFFFFFFFu, hw = 0;
        int fx0 = x, fy0 = y, fz0 = z;
        uint m = (1u << s) - 1u;
        int cx0 = FloorShr(x, s), cy0 = FloorShr(y, s), cz0 = FloorShr(z, s);
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = cx0 + dx, cy = cy0 + dy, cz = cz0 + dz;
                    uint h = Hash3(cx, cy, cz, seed);
                    int fx = (int)(((uint)cx << s) + (h & m));
                    int fy = (int)(((uint)cy << s) + ((h >> 10) & m));
                    int fz = (int)(((uint)cz << s) + ((h >> 20) & m));
                    uint ex = Mul24(Abs((int)((uint)x - (uint)fx)), wx), ey = Mul24(Abs((int)((uint)y - (uint)fy)), wy), ez = Mul24(Abs((int)((uint)z - (uint)fz)), wz);
                    uint d = Mul24(ex, ex) + Mul24(ey, ey) + Mul24(ez, ez);
                    if (d < d1) { d2 = d1; d1 = d; hw = h; fx0 = fx; fy0 = fy; fz0 = fz; }
                    else if (d < d2) d2 = d;
                }
        return new Worley(d1, d2, Hash.Pcg(hw ^ 0x2545F491u), fx0, fy0, fz0);
    }
    public static int PlaneCoord(int x, int y, int z, int nx, int ny, int nz) =>
        (int)((uint)x * (uint)nx + (uint)y * (uint)ny + (uint)z * (uint)nz);

    public static (int Band, int Dist) Band(int coord, uint t)
    {
        int band = Hash.FloorDiv(coord, (int)t);
        uint pos = (uint)Hash.FloorMod(coord, (int)t);
        return (band, (int)Math.Min(pos, t - 1u - pos));
    }

    public static int Fold(int u, uint P, uint A)
    {
        uint q = (uint)Hash.FloorMod(u, (int)P);
        uint tri = Abs((int)(2u * q) - (int)P);
        return (int)((A * (P - tri)) / P);
    }

    // ------------------------------------------------------------ examples

    public static uint Parting(int x, int y, int z, uint seed)
    {
        int warp = (int)(ValueNoise3(x, y, z, 5, seed) >> 10);
        var bed = Band(AddW(PlaneCoord(x, y, z, 2, 16, 1), warp), 80u);
        var jx = Band(AddW(PlaneCoord(x, y, z, 16, 1, 0), (int)(Hash3(bed.Band, 0, 0, seed ^ 0x51u) >> 28)), 112u);
        var jz = Band(AddW(PlaneCoord(x, y, z, 0, 0, 16), (int)(Hash3(bed.Band, 0, 1, seed ^ 0x52u) >> 28)), 176u);
        uint d = (uint)bed.Dist, fam = 1;
        if ((uint)jx.Dist < d) { d = (uint)jx.Dist; fam = 2; }
        if ((uint)jz.Dist < d) { d = (uint)jz.Dist; fam = 3; }
        uint rock = (Hash3(bed.Band, 7, 0, seed) >> 8) % 3u;
        return Pack(rock, d, fam);
    }

    public static uint Nodules(int x, int y, int z, uint seed)
    {
        const int s = 4;
        int cx0 = FloorShr(x, s), cy0 = FloorShr(y, s), cz0 = FloorShr(z, s);
        uint pot = 0;
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = cx0 + dx, cy = cy0 + dy, cz = cz0 + dz;
                    uint h = Hash3(cx, cy, cz, seed);
                    if (((h >> 12) & 3u) != 0) continue;
                    int fx = (int)(((uint)cx << s) + (h & 15u)), fy = (int)(((uint)cy << s) + ((h >> 4) & 15u)), fz = (int)(((uint)cz << s) + ((h >> 8) & 15u));
                    uint ex = Abs((int)((uint)x - (uint)fx)), ey = Abs((int)((uint)y - (uint)fy)) * 3u, ez = Abs((int)((uint)z - (uint)fz));
                    uint d2 = Mul24(ex, ex) + Mul24(ey, ey) + Mul24(ez, ez);
                    uint R = 6u + ((h >> 14) & 7u);
                    if (d2 < R * R) pot += R * R - d2;
                }
        const uint T = 40, rind = 24;
        uint slot = pot >= T + rind ? 1u : pot >= T ? 2u : 0u;
        return Pack(slot, pot >> 2, 0);
    }
    public static uint Pebbles(int x, int y, int z, uint seed)
    {
        var w = Worley3(x, y, z, 3, 4, 6, 4, seed);
        uint r = 10u + (w.Id & 15u) * 3u / 2u;
        uint d = Isqrt(w.D1);
        bool inside = d < r;
        uint slot = inside ? 1u + (w.Id >> 4) % 3u : 0u;
        return Pack(slot, inside ? r - d : d - r, w.Id >> 16);
    }

    public static uint Vein(int x, int y, int z, uint seed)
    {
        int u = PlaneCoord(x, y, z, 16, 3, 5);
        int fold = Fold(PlaneCoord(x, y, z, 0, 16, 2), 640u, 96u);
        int warp = (int)(ValueFbm3(x, y, z, 4, 2, seed) >> 10);
        var band = Band(AddW(AddW(u, fold), warp), 1536u);
        uint d = (uint)band.Dist;
        const uint core = 20, wall = 16;
        uint slot = d < core ? 1u : d < core + wall ? 2u : 0u;
        uint dist = slot == 1 ? (core - 1u - d) * 8u / core : slot == 2 ? 0u : (d - core - wall) >> 4;
        return Pack(slot, dist, (uint)band.Band);
    }

    public static uint Lenses(int x, int y, int z, uint seed)
    {
        var layer = Band(y, 6u);
        uint pos = (uint)Hash.FloorMod(y, 6);
        uint n = ValueNoise3(x, (int)((uint)layer.Band * 64u), z, 3, seed);
        uint thick = n > 40000u ? (n - 40000u) >> 13 : 0u;
        const uint mid = 3;
        uint dv = pos > mid ? pos - mid : mid - pos;
        uint slot = dv * 2u < thick ? 1u : 0u;
        return Pack(slot, dv, (uint)layer.Band);
    }

    public static uint Log(int x, int y, int z, uint seed)
    {
        int bx = FloorShr(x, 4), by = FloorShr(y, 4);
        uint lx = (uint)x & 15u, ly = (uint)y & 15u;
        if (lx == 0 || ly == 0 || lx == 15 || ly == 15) return Pack(2, 0, 0);
        uint h = Hash3(bx, by, 0, seed);
        int cx = 14 + (int)(h & 3u), cy = 14 + (int)((h >> 2) & 3u);
        int dx = (int)(lx * 2u + 1u) - cx, dy = (int)(ly * 2u + 1u) - cy;
        uint r2 = (uint)(dx * dx + dy * dy);
        uint wob = ValueNoise3(x, y, z, 3, seed ^ 0xB0Bu) >> 12;
        uint ring = (Isqrt(r2 * 16u) + wob) >> 3;
        uint slot = ring >= 6u ? 1u : 0u;
        return Pack(slot, ring, 0);
    }
}
