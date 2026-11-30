// bx_noise: value noise, gradient noise and fBm built only from float
// add, sub, mul, floor, comparisons/selects and exact conversions.
//
// Determinism contract (see RULES.md):
//   * compile with `slangc -fp-mode precise` so every float op carries
//     SPIR-V NoContraction (no fused multiply-add),
//   * the C# mirror (src/BitExact/Cpu/Noise.cs) evaluates the same
//     expressions in the same order,
//   * every constant is exactly representable in binary32,
//   * randomness comes from integer hashes (bx_hash), never from float math.
//
// Expressions are written with explicit parentheses so the evaluation order is
// obvious and identical in Slang and C#.
module bx_noise;
import bx_hash;

// 3t^2 - 2t^3
public float fade3(float t)
{
    return (t * t) * (3.0f - 2.0f * t);
}

// 6t^5 - 15t^4 + 10t^3 (Perlin 2002), Horner form.
public float fade5(float t)
{
    return ((t * t) * t) * (t * (t * 6.0f - 15.0f) + 10.0f);
}

public float lerpx(float a, float b, float t)
{
    return a + (b - a) * t;
}

// ---------------------------------------------------------------- value noise

// 2D value noise in [0, 1).
public float valueNoise2(float x, float y, uint seed)
{
    float fx = floor(x);
    float fy = floor(y);
    int ix = int(fx);
    int iy = int(fy);
    float tx = fade3(x - fx);
    float ty = fade3(y - fy);
    float v00 = unitFloat(hashCell2(ix, iy, seed));
    float v10 = unitFloat(hashCell2(ix + 1, iy, seed));
    float v01 = unitFloat(hashCell2(ix, iy + 1, seed));
    float v11 = unitFloat(hashCell2(ix + 1, iy + 1, seed));
    return lerpx(lerpx(v00, v10, tx), lerpx(v01, v11, tx), ty);
}

// 3D value noise in [0, 1).
public float valueNoise3(float x, float y, float z, uint seed)
{
    float fx = floor(x);
    float fy = floor(y);
    float fz = floor(z);
    int ix = int(fx);
    int iy = int(fy);
    int iz = int(fz);
    float tx = fade3(x - fx);
    float ty = fade3(y - fy);
    float tz = fade3(z - fz);
    float v000 = unitFloat(hashCell3(ix, iy, iz, seed));
    float v100 = unitFloat(hashCell3(ix + 1, iy, iz, seed));
    float v010 = unitFloat(hashCell3(ix, iy + 1, iz, seed));
    float v110 = unitFloat(hashCell3(ix + 1, iy + 1, iz, seed));
    float v001 = unitFloat(hashCell3(ix, iy, iz + 1, seed));
    float v101 = unitFloat(hashCell3(ix + 1, iy, iz + 1, seed));
    float v011 = unitFloat(hashCell3(ix, iy + 1, iz + 1, seed));
    float v111 = unitFloat(hashCell3(ix + 1, iy + 1, iz + 1, seed));
    float a = lerpx(lerpx(v000, v100, tx), lerpx(v010, v110, tx), ty);
    float b = lerpx(lerpx(v001, v101, tx), lerpx(v011, v111, tx), ty);
    return lerpx(a, b, tz);
}

// ------------------------------------------------------------- gradient noise

// 8 gradients: 4 axis directions and 4 diagonals. Only negation and add.
public float grad2(uint h, float x, float y)
{
    uint k = h & 7u;
    float sx = (k & 1u) == 0u ? x : -x;
    float sy = (k & 2u) == 0u ? y : -y;
    float axis = (k & 2u) == 0u ? sx : ((k & 1u) == 0u ? y : -y);
    return k < 4u ? axis : (sx + sy);
}

// The 12 cube-edge gradients of Perlin's improved noise (16 entries).
public float grad3(uint h, float x, float y, float z)
{
    uint k = h & 15u;
    float u = k < 8u ? x : y;
    float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
    return ((k & 1u) == 0u ? u : -u) + ((k & 2u) == 0u ? v : -v);
}

// 2D gradient noise, roughly in [-1, 1].
public float gradNoise2(float x, float y, uint seed)
{
    float fx = floor(x);
    float fy = floor(y);
    int ix = int(fx);
    int iy = int(fy);
    float dx = x - fx;
    float dy = y - fy;
    float u = fade5(dx);
    float v = fade5(dy);
    float n00 = grad2(hashCell2(ix, iy, seed), dx, dy);
    float n10 = grad2(hashCell2(ix + 1, iy, seed), dx - 1.0f, dy);
    float n01 = grad2(hashCell2(ix, iy + 1, seed), dx, dy - 1.0f);
    float n11 = grad2(hashCell2(ix + 1, iy + 1, seed), dx - 1.0f, dy - 1.0f);
    return lerpx(lerpx(n00, n10, u), lerpx(n01, n11, u), v);
}

// 3D gradient noise (Perlin-style with hashed lattice), roughly in [-1, 1].
public float gradNoise3(float x, float y, float z, uint seed)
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
    return lerpx(a, b, w);
}

// ------------------------------------------------------------------------ fBm

// Fractal sum of gradient noise: lacunarity 2 and gain 0.5 (both exact).
// Each octave gets its own seed so octaves are uncorrelated.
public float fbm3(float x, float y, float z, uint seed, uint octaves)
{
    float sum = 0.0f;
    float amp = 0.5f;
    for (uint o = 0u; o < octaves; o++)
    {
        sum = sum + amp * gradNoise3(x, y, z, seed + o * 0x9E3779B9u);
        x = x * 2.0f;
        y = y * 2.0f;
        z = z * 2.0f;
        amp = amp * 0.5f;
    }
    return sum;
}
