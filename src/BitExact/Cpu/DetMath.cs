namespace BitExact.Cpu;

/// <summary>
/// C# mirror of shaders/lib/bx_detmath.slang (the "det" tier): the same
/// operations in the same order. Requires a runtime that does not contract
/// a*b+c (RyuJIT does not).
/// </summary>
public static class DetMath
{
    const uint SIGN = 0x80000000u, MANT = 0x007FFFFFu, QNAN = 0x7FC00000u, INFB = 0x7F800000u;
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);

    static float RcpCore(float m)
    {
        float y = F(0x4007C1F0u) + m * (F(0xBFBA2E8Cu) + m * F(0x3EA57EB5u));
        y = y * (2.0f - m * y);
        y = y * (2.0f - m * y);
        return y;
    }

    static float RsqrtCore(float m, bool odd)
    {
        float c0 = odd ? F(0x3F8EF8FDu) : F(0x3FCA319Du);
        float c1 = odd ? F(0xBE843CBAu) : F(0xBF3B02FDu);
        float c2 = odd ? F(0x3CD5DFDDu) : F(0x3E173B6Au);
        float y = c0 + m * (c1 + m * c2);
        float hm = 0.5f * m;
        y = y * (1.5f - hm * (y * y));
        y = y * (1.5f - hm * (y * y));
        return y;
    }

    static uint Assemble(uint s, float v, int scale)
    {
        uint vb = U(v);
        int re = (int)(vb >> 23) + scale;
        if (re <= 0) return s;
        if (re >= 255) return s | INFB;
        return s | ((uint)re << 23) | (vb & MANT);
    }

    public static uint RcpBits(uint b)
    {
        uint s = b & SIGN, eb = (b >> 23) & 0xFF;
        if (eb == 255) return (b & MANT) != 0 ? QNAN : s;
        if (eb == 0) return s | INFB;
        return Assemble(s, RcpCore(F(0x3F800000u | (b & MANT))), 127 - (int)eb);
    }

    public static uint DivBits(uint a, uint b)
    {
        uint s = (a ^ b) & SIGN;
        uint ea = (a >> 23) & 0xFF, eb = (b >> 23) & 0xFF;
        bool na = ea == 255 && (a & MANT) != 0, nb = eb == 255 && (b & MANT) != 0;
        if (na || nb || (ea == 255 && eb == 255) || (ea == 0 && eb == 0)) return QNAN;
        if (ea == 255 || eb == 0) return s | INFB;
        if (ea == 0 || eb == 255) return s;
        float q = F(0x3F800000u | (a & MANT)) * RcpCore(F(0x3F800000u | (b & MANT)));
        return Assemble(s, q, (int)ea - (int)eb);
    }

    static uint SqrtImpl(uint x, bool reciprocal)
    {
        uint s = x & SIGN, e = (x >> 23) & 0xFF;
        if (e == 255) return (x & MANT) != 0 || s != 0 ? QNAN : (reciprocal ? 0u : INFB);
        if (e == 0) return reciprocal ? s | INFB : s;
        if (s != 0) return QNAN;
        bool odd = (e & 1) == 0;
        float m = F((odd ? 0x40000000u : 0x3F800000u) | (x & MANT));
        int half = ((int)e - 127 - (odd ? 1 : 0)) / 2;
        float y = RsqrtCore(m, odd);
        return reciprocal ? Assemble(0, y, -half) : Assemble(0, m * y, half);
    }

    public static uint SqrtBits(uint x) => SqrtImpl(x, false);
    public static uint RsqrtBits(uint x) => SqrtImpl(x, true);
}
