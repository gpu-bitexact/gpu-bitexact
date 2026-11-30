using BitExact;
using BitExact.Cpu;

namespace BitExactCheck;

/// <summary>One kernel run over one input set.</summary>
/// <param name="Expectation">"exact" if the rules say the GPU must match the CPU,
/// "unreliable" if the operation is known not to be specified exactly.</param>
public sealed record TestCase(
    string Kernel, string Set, string[] Lanes, bool[] FloatLanes, string Expectation,
    uint Iters, Func<U4[]>? MakeInputs, int Count, Func<int, U4[], U4> Cpu)
{
    public string Id => $"{Kernel}/{Set}";
    public bool Generated => MakeInputs is null;
}

public static class Suite
{
    public const int N = 65536;
    static uint B(float f) => BitConverter.SingleToUInt32Bits(f);
    static readonly KernelParams P0 = new(N, 0, 0, 0);

    static U4[] Gen(uint seed, Func<Rng, U4> f)
    {
        var r = new Rng(seed);
        var a = new U4[N];
        for (int i = 0; i < N; i++) a[i] = f(r);
        return a;
    }

    static float Sign(Rng r) => (r.Next() & 1) == 0 ? 1f : -1f;

    /// <summary>Coordinate sets: near the origin and progressively farther away,
    /// where a float has fewer and fewer fraction bits.</summary>
    public static readonly (string Name, Func<Rng, float> Coord)[] CoordSets =
    [
        ("origin", r => r.Range(-256f, 256f)),
        ("far-1e5", r => Sign(r) * 1e5f + r.Range(-512f, 512f)),
        ("far-1e6", r => Sign(r) * 1e6f + r.Range(-512f, 512f)),
        ("far-4e6", r => Sign(r) * 4e6f + r.Range(-512f, 512f)),
        ("far-1.6e7", r => Sign(r) * 1.6e7f + r.Range(-512f, 512f)),
        // |x| in [2^-20, 2): small but no subnormal intermediates expected.
        ("small", r => Sign(r) * MathF.ScaleB(1f + r.Unit(), -r.Int(0, 21))),
        // |x| in [2^-70, 2^-20): products of fractions can fall below 2^-126.
        ("tiny", r => Sign(r) * MathF.ScaleB(1f + r.Unit(), -r.Int(21, 71))),
        // Fixed-point coordinates: multiples of 2^-16, many of them near zero.
        ("grid-2^-16", r => ((r.Next() & 1) == 0 ? r.Int(-64, 65) : r.Int(-(1 << 24), 1 << 24)) * (1f / 65536f)),
    ];

    static U4[] Coords(uint seed, Func<Rng, float> c) =>
        Gen(seed, r => new U4(B(c(r)), B(c(r)), B(c(r)), r.Next()));

    static readonly uint[] Edge =
    [
        0x00000000, 0x80000000, 0x00000001, 0x80000001, 0x007FFFFF, 0x00800000, 0x00800001, 0x3F800000,
        0xBF800000, 0x3F800001, 0x3F7FFFFF, 0x40000000, 0x3F000000, 0x7F7FFFFF, 0xFF7FFFFF, 0x7F800000,
        0xFF800000, 0x7FC00000, 0x7F800001, 0xFFC00000, 0x40490FDB, 0x4B000000, 0x4B7FFFFF, 0x34000000,
        0x33800000, 0x00400000, 0x3FB504F3, 0x42FE0000, 0xC2FC0000, 0x43000000, 0xC3000000, 0x46000000,
    ];

    static U4[] MathTypical() => Gen(0x3A7u, r =>
    {
        float z = (r.Next() & 1) == 0 ? r.Range(-8192f, 8192f) : r.Range(-4f, 4f);
        float w = (r.Next() & 1) == 0 ? r.Range(-130f, 130f) : r.Range(-1f, 1f);
        return new U4(B(r.Normal(-20, 20, false)), B(r.Normal(-20, 20)), B(z), B(w));
    });

    static U4[] MathBits()
    {
        var a = Gen(0x51B5u, r => new U4(r.Next(), r.Next(), r.Next(), r.Next()));
        int k = 0;
        foreach (uint x in Edge)
            foreach (uint y in Edge)
                a[k++] = new U4(x, y, x, y);
        return a;
    }

    static U4[] IntInputs() => Gen(0x1D7u, r =>
    {
        int a = (int)r.Next();
        int b = (r.Next() & 1) == 0 ? r.Int(1, 17) * (int)Sign(r) : (int)r.Next();
        if (b == 0) b = 3;
        if (a == int.MinValue && b == -1) b = 1;
        int bp = (r.Next() & 1) == 0 ? r.Int(1, 1000) : (int)(r.Next() >> 1) | 1;
        return new U4((uint)a, (uint)b, (uint)bp, 0);
    });

    static U4[] ConvertInputs() => Gen(0xC0Fu, r =>
    {
        uint w;
        do w = r.Next(); while (Ulp.IsNaN(w));
        return new U4(r.Next(), r.Next(), B(r.Range(-2.1e9f, 2.1e9f)), w);
    });

    static readonly float[] DenormY =
    [
        1f, 0.5f, 2f, 0.25f, -1f, 1f / 1024f, 1024f, 0f, -0f, 1.5f, 3f, 1e-30f, -1e-30f,
        BitConverter.UInt32BitsToSingle(0x00000010), BitConverter.UInt32BitsToSingle(0x00800000), 0.75f,
    ];

    static U4[] DenormInputs() => Gen(0xD3Au, r =>
    {
        uint x = (r.Next() & 3) switch
        {
            0 => (r.Next() & 0x807FFFFFu) | 1u,                       // subnormal
            1 => (r.Next() & 0x80000000u) | (1u << 23) | (r.Next() & 0x7FFFFF), // smallest normal binade
            2 => (r.Next() & 0x80000000u) | ((uint)r.Int(1, 8) << 23) | (r.Next() & 0x7FFFFF),
            _ => B(r.Normal(-126, -100)),                              // tiny normals
        };
        if (((x >> 23) & 0xFF) == 0 && (x & 0x7FFFFF) == 0) x |= 1;
        float y = DenormY[r.Int(0, DenormY.Length)];
        return new U4(x, B(y), 0, 0);
    });

    static U4[] ReduceInputs() => Gen(0x4EDu, r => new U4(B(r.Normal(-12, 12)), 0, 0, 0));

    static Func<int, U4[], U4> Each(Func<U4, KernelParams, U4> f, KernelParams p) => (i, inp) => f(inp[i], p);

    public static List<TestCase> All()
    {
        var t = new List<TestCase>();
        t.Add(new("t_hash", "random", ["pcg", "pcg3d.x^y", "pcg3d.z", "pcg4d.w"], [false, false, false, false], "exact",
            0, () => Gen(0x4A5u, r => new U4(r.Next(), r.Next(), r.Next(), r.Next())), N, Each(Kernels.THash, P0)));
        uint s = 100;
        foreach (var (name, c) in CoordSets)
        {
            s++;
            uint seed = s;
            t.Add(new("t_value", name, ["value2", "value3"], [true, true], "exact", 0, () => Coords(seed, c), N, Each(Kernels.TValue, P0)));
            t.Add(new("t_grad", name, ["grad2", "grad3"], [true, true], "exact", 0, () => Coords(seed + 50, c), N, Each(Kernels.TGrad, P0)));
            var pf = new KernelParams(N, 8, 0, 0);
            t.Add(new("t_fbm", name, ["fbm3x8"], [true], "exact", 8, () => Coords(seed + 90, c), N, Each(Kernels.TFbm, pf)));
        }
        t.Add(new("t_muladd", "typical", ["a*b+c", "a*b-c", "a*b+c*d", "c-a*b"], [true, true, true, true], "exact",
            0, () => Gen(0x3ADDu, r => new U4(B(r.Normal(-10, 10)), B(r.Normal(-10, 10)), B(r.Normal(-10, 10)), B(r.Normal(-10, 10)))), N, Each(Kernels.TMulAdd, P0)));
        t.Add(new("t_hwmath", "typical", ["a/b", "sqrt", "sin", "exp2"], [true, true, true, true], "unreliable", 0, MathTypical, N, Each(Kernels.THwMath, P0)));
        t.Add(new("t_hwmath", "bits", ["a/b", "sqrt", "sin", "exp2"], [true, true, true, true], "unreliable", 0, MathBits, N, Each(Kernels.THwMath, P0)));
        t.Add(new("t_softmath", "typical", ["softDiv", "softSqrt", "softSin", "softExp2"], [true, true, true, true], "exact", 0, MathTypical, N, Each(Kernels.TSoftMath, P0)));
        t.Add(new("t_softmath", "bits", ["softDiv", "softSqrt", "softSin", "softExp2"], [true, true, true, true], "exact", 0, MathBits, N, Each(Kernels.TSoftMath, P0)));
        t.Add(new("t_int", "random", ["a%b (OpSRem)", "a/b (OpSDiv)", "floorMod", "floorDiv"], [false, false, false, false], "mixed", 0, IntInputs, N, Each(Kernels.TInt, P0)));
        t.Add(new("t_convert", "random", ["int->float", "uint->float", "float->int", "floor"], [true, true, false, true], "exact", 0, ConvertInputs, N, Each(Kernels.TConvert, P0)));
        t.Add(new("t_denorm", "subnormal", ["x*y", "x+y", "x-y", "floor(x)"], [true, true, true, true], "device", 0, DenormInputs, N, Each(Kernels.TDenorm, P0)));
        t.Add(new("t_reduce", "256/group", ["tree sum", "subgroup sum", "lanes"], [true, true, false], "mixed", 0, ReduceInputs, N / 256, (g, inp) => default));

        var pb = new KernelParams(N, 64, 7, 0);
        var pfb = new KernelParams(N, 8, 7, 0);
        t.Add(new("b_fbm", "chain", ["fbm3x8"], [true], "exact", 8, null, N, (i, _) => Kernels.BFbm((uint)i, pfb)));
        t.Add(new("b_div_hw", "chain64", ["q=a/(q+b)"], [true], "unreliable", 64, null, N, (i, _) => Kernels.BDiv((uint)i, pb, false)));
        t.Add(new("b_div_soft", "chain64", ["q=softDiv(a,q+b)"], [true], "exact", 64, null, N, (i, _) => Kernels.BDiv((uint)i, pb, true)));
        t.Add(new("b_sqrt_hw", "chain64", ["q=sqrt(q+a)"], [true], "unreliable", 64, null, N, (i, _) => Kernels.BSqrt((uint)i, pb, false)));
        t.Add(new("b_sqrt_soft", "chain64", ["q=softSqrt(q+a)"], [true], "exact", 64, null, N, (i, _) => Kernels.BSqrt((uint)i, pb, true)));
        t.Add(new("b_sin_hw", "chain64", ["q=sin(q+a)"], [true], "unreliable", 64, null, N, (i, _) => Kernels.BSin((uint)i, pb, false)));
        t.Add(new("b_sin_soft", "chain64", ["q=softSin(q+a)"], [true], "exact", 64, null, N, (i, _) => Kernels.BSin((uint)i, pb, true)));
        t.Add(new("b_exp2_hw", "chain64", ["q=exp2(-q)+a"], [true], "unreliable", 64, null, N, (i, _) => Kernels.BExp2((uint)i, pb, false)));
        t.Add(new("b_exp2_soft", "chain64", ["q=softExp2(-q)+a"], [true], "exact", 64, null, N, (i, _) => Kernels.BExp2((uint)i, pb, true)));
        return t;
    }

    public static KernelParams ParamsFor(TestCase tc) => tc.Kernel switch
    {
        "t_reduce" => new KernelParams(N, 0, 0, 0),
        _ when tc.Generated => new KernelParams((uint)tc.Count, tc.Iters, 7, 0),
        _ => new KernelParams((uint)tc.Count, tc.Iters, 0, 0),
    };
}
