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

// ==================================================== fixed-point interface
// Coordinates are an integer lattice cell plus a 16-bit fraction (units of
// 2^-16). Two properties follow:
//  * precision does not depend on the distance from the origin (the float
//    math only ever sees the in-cell offset), and
//  * with every float result passed through ftz() below, no subnormal value
//    can reach a float operation, on any device or on the CPU. ftz() works on
//    the bits, so it gives the same answer whether or not the hardware has
//    already flushed. This makes the result independent of the device's
//    denormal mode by construction, not just in tests.

// Software flush-to-zero: |x| < 2^-126 (including -0) becomes +0.
public float ftz(float x)
{
    return (asuint(x) & 0x7FFFFFFFu) < 0x00800000u ? 0.0f : x;
}

float addz(float a, float b) { return ftz(a + b); }
float subz(float a, float b) { return ftz(a - b); }
float mulz(float a, float b) { return ftz(a * b); }
float lerpz(float a, float b, float t) { return addz(a, mulz(subz(b, a), t)); }
float fade5z(float t) { return mulz(mulz(mulz(t, t), t), addz(mulz(t, subz(mulz(t, 6.0f), 15.0f)), 10.0f)); }
float fade3z(float t) { return mulz(mulz(t, t), subz(3.0f, mulz(2.0f, t))); }

// Negation is done on the sign bit so it cannot be a flushing float op.
float negb(float x) { return asfloat(asuint(x) ^ 0x80000000u); }

float grad3z(uint h, float x, float y, float z)
{
    uint k = h & 15u;
    float u = k < 8u ? x : y;
    float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
    return addz((k & 1u) == 0u ? u : negb(u), (k & 2u) == 0u ? v : negb(v));
}

// In-cell offset from a 16-bit fraction: exact, 0 or >= 2^-16.
float fracToFloat(uint f16) { return float(f16 & 0xFFFFu) * 1.52587890625e-5f; }

// Wrapping cell + 1. Done in uint because signed overflow is undefined in the
// C++ that slangc generates for the CPU target (SPIR-V and C# would wrap).
int inc(int c) { return int(uint(c) + 1u); }

// 3D gradient noise at cell (cx, cy, cz) + (fx, fy, fz) * 2^-16.
public float gradNoise3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed)
{
    float dx = fracToFloat(fx), dy = fracToFloat(fy), dz = fracToFloat(fz);
    float ex = dx - 1.0f, ey = dy - 1.0f, ez = dz - 1.0f; // exact: multiples of 2^-16 in [-1, 0)
    float u = fade5z(dx), v = fade5z(dy), w = fade5z(dz);
    float n000 = grad3z(hashCell3(cx, cy, cz, seed), dx, dy, dz);
    float n100 = grad3z(hashCell3(inc(cx), cy, cz, seed), ex, dy, dz);
    float n010 = grad3z(hashCell3(cx, inc(cy), cz, seed), dx, ey, dz);
    float n110 = grad3z(hashCell3(inc(cx), inc(cy), cz, seed), ex, ey, dz);
    float n001 = grad3z(hashCell3(cx, cy, inc(cz), seed), dx, dy, ez);
    float n101 = grad3z(hashCell3(inc(cx), cy, inc(cz), seed), ex, dy, ez);
    float n011 = grad3z(hashCell3(cx, inc(cy), inc(cz), seed), dx, ey, ez);
    float n111 = grad3z(hashCell3(inc(cx), inc(cy), inc(cz), seed), ex, ey, ez);
    float a = lerpz(lerpz(n000, n100, u), lerpz(n010, n110, u), v);
    float b = lerpz(lerpz(n001, n101, u), lerpz(n011, n111, u), v);
    return lerpz(a, b, w);
}

// Round 11 probe: gradNoise3Q with ftz() only where it can matter. Same bits
// as gradNoise3Q for every input (the argument is in REPORT.md, round 11):
//   * fade5 of a multiple of 2^-16 is 0 or >= ~2^-44.7, every intermediate too;
//   * grad3 is an exact multiple of 2^-16 (negb keeps it free of float ops);
//   * first-level lerps are 0 or >= ~2^-61, second-level differences 0 or
//     >= 2^-64, second-level products >= ~2^-108.7 and sums 0 or >= ~2^-108.7:
//     never subnormal;
//   * the third level can reach ~2^-131, so it keeps lerpz; its final ftz
//     also turns the -0 that the plain ops can give (where the flushing
//     version gave +0) back into +0. A signed zero never changes a non-zero
//     result of +, - or *.
float grad3n(uint h, float x, float y, float z)
{
    uint k = h & 15u;
    float u = k < 8u ? x : y;
    float v = k < 4u ? y : ((k == 12u || k == 14u) ? x : z);
    return ((k & 1u) == 0u ? u : negb(u)) + ((k & 2u) == 0u ? v : negb(v));
}

public float gradNoise3QLean(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed)
{
    float dx = fracToFloat(fx), dy = fracToFloat(fy), dz = fracToFloat(fz);
    float ex = dx - 1.0f, ey = dy - 1.0f, ez = dz - 1.0f;
    float u = fade5(dx), v = fade5(dy), w = fade5(dz);
    float n000 = grad3n(hashCell3(cx, cy, cz, seed), dx, dy, dz);
    float n100 = grad3n(hashCell3(inc(cx), cy, cz, seed), ex, dy, dz);
    float n010 = grad3n(hashCell3(cx, inc(cy), cz, seed), dx, ey, dz);
    float n110 = grad3n(hashCell3(inc(cx), inc(cy), cz, seed), ex, ey, dz);
    float n001 = grad3n(hashCell3(cx, cy, inc(cz), seed), dx, dy, ez);
    float n101 = grad3n(hashCell3(inc(cx), cy, inc(cz), seed), ex, dy, ez);
    float n011 = grad3n(hashCell3(cx, inc(cy), inc(cz), seed), dx, ey, ez);
    float n111 = grad3n(hashCell3(inc(cx), inc(cy), inc(cz), seed), ex, ey, ez);
    float a = lerpx(lerpx(n000, n100, u), lerpx(n010, n110, u), v);
    float b = lerpx(lerpx(n001, n101, u), lerpx(n011, n111, u), v);
    return lerpz(a, b, w);
}

// fbm3Q over gradNoise3QLean (the octave sum keeps addz and mulz).
public float fbm3QLean(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed, uint octaves)
{
    float sum = 0.0f;
    float amp = 0.5f;
    for (uint o = 0u; o < octaves; o++)
    {
        sum = addz(sum, mulz(amp, gradNoise3QLean(cx, cy, cz, fx, fy, fz, seed + o * 0x9E3779B9u)));
        doubleFixed(cx, fx);
        doubleFixed(cy, fy);
        doubleFixed(cz, fz);
        amp = amp * 0.5f;
    }
    return sum;
}

// 3D value noise in [0, 1) at a fixed-point coordinate.
public float valueNoise3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed)
{
    float tx = fade3z(fracToFloat(fx)), ty = fade3z(fracToFloat(fy)), tz = fade3z(fracToFloat(fz));
    float v000 = unitFloat(hashCell3(cx, cy, cz, seed));
    float v100 = unitFloat(hashCell3(inc(cx), cy, cz, seed));
    float v010 = unitFloat(hashCell3(cx, inc(cy), cz, seed));
    float v110 = unitFloat(hashCell3(inc(cx), inc(cy), cz, seed));
    float v001 = unitFloat(hashCell3(cx, cy, inc(cz), seed));
    float v101 = unitFloat(hashCell3(inc(cx), cy, inc(cz), seed));
    float v011 = unitFloat(hashCell3(cx, inc(cy), inc(cz), seed));
    float v111 = unitFloat(hashCell3(inc(cx), inc(cy), inc(cz), seed));
    float a = lerpz(lerpz(v000, v100, tx), lerpz(v010, v110, tx), ty);
    float b = lerpz(lerpz(v001, v101, tx), lerpz(v011, v111, tx), ty);
    return lerpz(a, b, tz);
}

// Doubles a fixed-point coordinate exactly (cell wraps modulo 2^32).
void doubleFixed(inout int c, inout uint f)
{
    uint f2 = (f & 0xFFFFu) << 1u;
    c = int(uint(c) * 2u + (f2 >> 16u));
    f = f2 & 0xFFFFu;
}

// fBm on fixed-point coordinates; octave scaling is integer doubling.
public float fbm3Q(int cx, int cy, int cz, uint fx, uint fy, uint fz, uint seed, uint octaves)
{
    float sum = 0.0f;
    float amp = 0.5f;
    for (uint o = 0u; o < octaves; o++)
    {
        sum = addz(sum, mulz(amp, gradNoise3Q(cx, cy, cz, fx, fy, fz, seed + o * 0x9E3779B9u)));
        doubleFixed(cx, fx);
        doubleFixed(cy, fy);
        doubleFixed(cz, fz);
        amp = amp * 0.5f;
    }
    return sum;
}

// --------------------------------------------------- thin float wrappers
// Split a float coordinate into cell + 16-bit fraction, then use the
// fixed-point functions. The fraction is truncated to 2^-16, so these are NOT
// equal to gradNoise3/fbm3 (which keep every fraction bit), and a float
// coordinate far from the origin has already lost fraction bits before the
// call: at |x| >= 2^8 the fraction has fewer than 16 bits; at |x| >= 2^23,
// none. Use the fixed-point functions directly with integer world positions
// where possible. Valid for |x| < 2^31.

void splitFloat(float x, out int c, out uint f)
{
    x = ftz(x);                        // floor() of a subnormal is device-defined
    float fl = floor(x);
    c = int(fl);
    f = uint((x - fl) * 65536.0f);     // x - fl is exact; truncates to 0..65535
}

public float gradNoise3Safe(float x, float y, float z, uint seed)
{
    int cx, cy, cz;
    uint fx, fy, fz;
    splitFloat(x, cx, fx);
    splitFloat(y, cy, fy);
    splitFloat(z, cz, fz);
    return gradNoise3Q(cx, cy, cz, fx, fy, fz, seed);
}

public float fbm3Safe(float x, float y, float z, uint seed, uint octaves)
{
    int cx, cy, cz;
    uint fx, fy, fz;
    splitFloat(x, cx, fx);
    splitFloat(y, cy, fy);
    splitFloat(z, cz, fz);
    return fbm3Q(cx, cy, cz, fx, fy, fz, seed, octaves);
}
