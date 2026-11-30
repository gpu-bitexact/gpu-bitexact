namespace BitExact;

/// <summary>Bit-level comparison helpers for binary32 values.</summary>
public static class Ulp
{
    public static bool IsNaN(uint bits) => (bits & 0x7FFFFFFFu) > 0x7F800000u;

    /// <summary>Maps float bits to an integer line where adjacent floats differ by 1
    /// (+0 and -0 both map to 0).</summary>
    public static long Ordered(uint bits) =>
        (bits & 0x80000000u) != 0 ? -(long)(bits & 0x7FFFFFFFu) : bits;

    /// <summary>Distance in units in the last place. Two NaNs are 0 apart; NaN vs
    /// a number is long.MaxValue.</summary>
    public static long Distance(uint a, uint b)
    {
        bool na = IsNaN(a), nb = IsNaN(b);
        if (na || nb) return na && nb ? 0 : long.MaxValue;
        return Math.Abs(Ordered(a) - Ordered(b));
    }
}

/// <summary>
/// Deterministic input generator built on the PCG hash. System.Random is not
/// used because its algorithm is not guaranteed stable across .NET versions.
/// </summary>
public sealed class Rng(uint seed)
{
    uint _counter;
    readonly uint _seed = Cpu.Hash.Pcg(seed);

    public uint Next() => Cpu.Hash.Pcg(_seed ^ Cpu.Hash.Pcg(_counter++));

    /// <summary>Uniform in [0, 1) with 24 bits.</summary>
    public float Unit() => Cpu.Hash.UnitFloat(Next());

    /// <summary>Uniform float in [lo, hi).</summary>
    public float Range(float lo, float hi) => lo + (hi - lo) * Unit();

    public int Int(int loInclusive, int hiExclusive) => loInclusive + (int)(Next() % (uint)(hiExclusive - loInclusive));

    /// <summary>Random finite normal float with exponent in [eLo, eHi] and random sign.</summary>
    public float Normal(int eLo, int eHi, bool allowNegative = true)
    {
        uint e = (uint)(Int(eLo, eHi + 1) + 127);
        uint s = allowNegative ? (Next() & 0x80000000u) : 0u;
        return BitConverter.UInt32BitsToSingle(s | (e << 23) | (Next() & 0x7FFFFFu));
    }
}
