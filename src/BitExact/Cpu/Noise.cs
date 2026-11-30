using static BitExact.Cpu.Hash;

namespace BitExact.Cpu;

/// <summary>
/// C# mirror of shaders/lib/bx_noise.slang. Same expressions, same order.
/// RyuJIT on x64 evaluates float arithmetic in binary32 with SSE scalar
/// instructions and does not contract a*b+c into an FMA on its own
/// (see RULES.md, "CPU reference"), so these are exact mirrors.
/// </summary>
public static class Noise
{
    public static float Fade3(float t) => (t * t) * (3.0f - 2.0f * t);

    public static float Fade5(float t) => ((t * t) * t) * (t * (t * 6.0f - 15.0f) + 10.0f);

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static float ValueNoise2(float x, float y, uint seed)
    {
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        int ix = (int)fx;
        int iy = (int)fy;
        float tx = Fade3(x - fx);
        float ty = Fade3(y - fy);
        float v00 = UnitFloat(HashCell2(ix, iy, seed));
        float v10 = UnitFloat(HashCell2(ix + 1, iy, seed));
        float v01 = UnitFloat(HashCell2(ix, iy + 1, seed));
        float v11 = UnitFloat(HashCell2(ix + 1, iy + 1, seed));
        return Lerp(Lerp(v00, v10, tx), Lerp(v01, v11, tx), ty);
    }

    public static float ValueNoise3(float x, float y, float z, uint seed)
    {
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        float fz = MathF.Floor(z);
        int ix = (int)fx;
        int iy = (int)fy;
        int iz = (int)fz;
        float tx = Fade3(x - fx);
        float ty = Fade3(y - fy);
        float tz = Fade3(z - fz);
        float v000 = UnitFloat(HashCell3(ix, iy, iz, seed));
        float v100 = UnitFloat(HashCell3(ix + 1, iy, iz, seed));
        float v010 = UnitFloat(HashCell3(ix, iy + 1, iz, seed));
        float v110 = UnitFloat(HashCell3(ix + 1, iy + 1, iz, seed));
        float v001 = UnitFloat(HashCell3(ix, iy, iz + 1, seed));
        float v101 = UnitFloat(HashCell3(ix + 1, iy, iz + 1, seed));
        float v011 = UnitFloat(HashCell3(ix, iy + 1, iz + 1, seed));
        float v111 = UnitFloat(HashCell3(ix + 1, iy + 1, iz + 1, seed));
        float a = Lerp(Lerp(v000, v100, tx), Lerp(v010, v110, tx), ty);
        float b = Lerp(Lerp(v001, v101, tx), Lerp(v011, v111, tx), ty);
        return Lerp(a, b, tz);
    }

    public static float Grad2(uint h, float x, float y)
    {
        uint k = h & 7u;
        float sx = (k & 1u) == 0u ? x : -x;
        float sy = (k & 2u) == 0u ? y : -y;
        float axis = (k & 2u) == 0u ? sx : ((k & 1u) == 0u ? y : -y);
        return k < 4u ? axis : (sx + sy);
    }

    public static float Grad3(uint h, float x, float y, float z)
    {
        uint k = h & 15u;
        float u = k < 8u ? x : y;
        float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
        return ((k & 1u) == 0u ? u : -u) + ((k & 2u) == 0u ? v : -v);
    }

    public static float GradNoise2(float x, float y, uint seed)
    {
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        int ix = (int)fx;
        int iy = (int)fy;
        float dx = x - fx;
        float dy = y - fy;
        float u = Fade5(dx);
        float v = Fade5(dy);
        float n00 = Grad2(HashCell2(ix, iy, seed), dx, dy);
        float n10 = Grad2(HashCell2(ix + 1, iy, seed), dx - 1.0f, dy);
        float n01 = Grad2(HashCell2(ix, iy + 1, seed), dx, dy - 1.0f);
        float n11 = Grad2(HashCell2(ix + 1, iy + 1, seed), dx - 1.0f, dy - 1.0f);
        return Lerp(Lerp(n00, n10, u), Lerp(n01, n11, u), v);
    }

    public static float GradNoise3(float x, float y, float z, uint seed)
    {
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        float fz = MathF.Floor(z);
        int ix = (int)fx;
        int iy = (int)fy;
        int iz = (int)fz;
        float dx = x - fx;
        float dy = y - fy;
        float dz = z - fz;
        float ex = dx - 1.0f;
        float ey = dy - 1.0f;
        float ez = dz - 1.0f;
        float u = Fade5(dx);
        float v = Fade5(dy);
        float w = Fade5(dz);
        float n000 = Grad3(HashCell3(ix, iy, iz, seed), dx, dy, dz);
        float n100 = Grad3(HashCell3(ix + 1, iy, iz, seed), ex, dy, dz);
        float n010 = Grad3(HashCell3(ix, iy + 1, iz, seed), dx, ey, dz);
        float n110 = Grad3(HashCell3(ix + 1, iy + 1, iz, seed), ex, ey, dz);
        float n001 = Grad3(HashCell3(ix, iy, iz + 1, seed), dx, dy, ez);
        float n101 = Grad3(HashCell3(ix + 1, iy, iz + 1, seed), ex, dy, ez);
        float n011 = Grad3(HashCell3(ix, iy + 1, iz + 1, seed), dx, ey, ez);
        float n111 = Grad3(HashCell3(ix + 1, iy + 1, iz + 1, seed), ex, ey, ez);
        float a = Lerp(Lerp(n000, n100, u), Lerp(n010, n110, u), v);
        float b = Lerp(Lerp(n001, n101, u), Lerp(n011, n111, u), v);
        return Lerp(a, b, w);
    }

    public static float Fbm3(float x, float y, float z, uint seed, uint octaves)
    {
        float sum = 0.0f;
        float amp = 0.5f;
        for (uint o = 0u; o < octaves; o++)
        {
            sum = sum + amp * GradNoise3(x, y, z, seed + o * 0x9E3779B9u);
            x = x * 2.0f;
            y = y * 2.0f;
            z = z * 2.0f;
            amp = amp * 0.5f;
        }
        return sum;
    }
}
