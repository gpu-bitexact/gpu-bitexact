// The device self-test kernel body. Wrap it in a compute entry point named
// `probe` (see shaders/selftest.slang) and run it with DeviceProbe.Run (C#) or
// examples/MinimalCpp (C++): one dispatch over a fixed 64-entry table,
// compared bit for bit with the CPU. The table includes inputs where a fused
// multiply-add differs from a separate multiply and add, fBm far from the
// origin, the software math and integer helpers.
module bx_probe;
import bx_hash;
import bx_noise;
import bx_softmath;

float f(uint bits) { return asfloat(bits); }
uint u(float x) { return asuint(x); }

public uint4 kProbe(uint4 v)
{
    float a = f(v.x), b = f(v.y), c = f(v.z);
    uint mix = softDivBits(v.x, v.y) ^ (softSqrtBits(v.y) * 3u) ^ (u(softSin(c)) * 5u) ^ (u(softExp2(a * 0.25f)) * 7u)
             ^ (softDivFastBits(v.y, v.x) * 11u) ^ (softSqrtFastBits(v.z) * 13u);
    float q = gradNoise3Q(int(v.w), int(v.x), int(v.y >> 16u), v.z & 0xFFFFu, v.z >> 16u, v.w & 0xFFFFu, v.y);
    return uint4(u(a * b + c),                // contraction detector
                 u(fbm3(a, b, c, v.w, 6u)),   // noise, possibly far from the origin
                 mix,                         // software math
                 uint(floorMod(int(v.w), 7)) ^ (v.w * 2654435761u) ^ u(float(int(v.w))) ^ u(q));
}
