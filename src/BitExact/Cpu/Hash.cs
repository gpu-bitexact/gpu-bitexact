namespace BitExact.Cpu;

/// <summary>
/// C# mirror of shaders/lib/bx_hash.slang. Integer only; C# uint arithmetic
/// wraps modulo 2^32 (the project does not enable checked arithmetic).
/// </summary>
public static class Hash
{
    /// <summary>PCG hash (Jarzynski &amp; Olano, JCGT 2020).</summary>
    public static uint Pcg(uint v)
    {
        uint state = v * 747796405u + 2891336453u;
        uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
        return (word >> 22) ^ word;
    }

    public static (uint X, uint Y, uint Z) Pcg3d(uint x, uint y, uint z)
    {
        x = x * 1664525u + 1013904223u;
        y = y * 1664525u + 1013904223u;
        z = z * 1664525u + 1013904223u;
        x += y * z;
        y += z * x;
        z += x * y;
        x ^= x >> 16; y ^= y >> 16; z ^= z >> 16;
        x += y * z;
        y += z * x;
        z += x * y;
        return (x, y, z);
    }

    public static (uint X, uint Y, uint Z, uint W) Pcg4d(uint x, uint y, uint z, uint w)
    {
        x = x * 1664525u + 1013904223u;
        y = y * 1664525u + 1013904223u;
        z = z * 1664525u + 1013904223u;
        w = w * 1664525u + 1013904223u;
        x += y * w;
        y += z * x;
        z += x * y;
        w += y * z;
        x ^= x >> 16; y ^= y >> 16; z ^= z >> 16; w ^= w >> 16;
        x += y * w;
        y += z * x;
        z += x * y;
        w += y * z;
        return (x, y, z, w);
    }

    public static uint HashCell2(int x, int y, uint seed) => Pcg3d((uint)x, (uint)y, seed).X;

    public static uint HashCell3(int x, int y, int z, uint seed) => Pcg4d((uint)x, (uint)y, (uint)z, seed).X;

    /// <summary>Top 24 bits mapped to [0, 1); exact.</summary>
    public static float UnitFloat(uint h) => (float)(h >> 8) * 5.9604644775390625e-8f;

    /// <summary>Floor division for b &gt; 0 using only non-negative operands.</summary>
    public static int FloorDiv(int a, int b)
    {
        if (a >= 0) return (int)((uint)a / (uint)b);
        return -1 - (int)((uint)(-(a + 1)) / (uint)b);
    }

    /// <summary>Floor modulo for b &gt; 0 using only non-negative operands.</summary>
    public static int FloorMod(int a, int b)
    {
        if (a >= 0) return (int)((uint)a % (uint)b);
        return b - 1 - (int)((uint)(-(a + 1)) % (uint)b);
    }
}
