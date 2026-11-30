// bx_hash: integer hashes and integer helpers.
//
// Everything here is 32-bit unsigned/signed integer arithmetic. SPIR-V integer
// add/sub/mul wrap modulo 2^32 and unsigned div/rem are exact, so these
// functions return the same bits on every conforming Vulkan device and match
// the C# reference (src/BitExact/Cpu/Hash.cs) exactly.
//
// Pitfalls avoided on purpose (see RULES.md):
//   * no shift by >= 32 (undefined in SPIR-V, masked in C#),
//   * no signed % or / with negative operands (OpSRem/OpSMod/OpSDiv),
//   * no float hashes such as fract(sin(x) * big).
module bx_hash;

// PCG hash, single 32-bit input.
// Jarzynski & Olano, "Hash Functions for GPU Rendering", JCGT 9(3), 2020.
public uint pcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

// pcg3d, same paper. The in-place updates are sequential; order matters.
public uint3 pcg3d(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v;
}

// pcg4d, same paper.
public uint4 pcg4d(uint4 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.w;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v.w += v.y * v.z;
    v ^= v >> 16u;
    v.x += v.y * v.w;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v.w += v.y * v.z;
    return v;
}

// Lattice hashes: integer cell + seed -> 32 bits.
public uint hashCell2(int x, int y, uint seed)
{
    return pcg3d(uint3(uint(x), uint(y), seed)).x;
}

public uint hashCell3(int x, int y, int z, uint seed)
{
    return pcg4d(uint4(uint(x), uint(y), uint(z), seed)).x;
}

// Top 24 bits of h mapped to [0, 1). Exact: an integer below 2^24 converts to
// float exactly, and multiplying by 2^-24 is exact.
public float unitFloat(uint h)
{
    return float(h >> 8u) * 5.9604644775390625e-8f;
}

// Floor division / modulo for b > 0, using only non-negative operands so the
// result never depends on how a device implements signed div/rem.
public int floorDiv(int a, int b)
{
    if (a >= 0)
        return int(uint(a) / uint(b));
    return -1 - int(uint(-(a + 1)) / uint(b));
}

public int floorMod(int a, int b)
{
    if (a >= 0)
        return int(uint(a) % uint(b));
    return b - 1 - int(uint(-(a + 1)) % uint(b));
}
