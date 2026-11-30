using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExact;

public sealed record ProbeResult(bool Passed, string Reason, int[] LaneMismatches, double ElapsedMs)
{
    public static readonly string[] LaneNames = ["contraction", "fbm", "softmath", "integer"];
}

/// <summary>
/// Run-time self-test: one dispatch of the <c>probe</c> kernel over a fixed
/// 64-entry table, compared bit-for-bit with the CPU reference. A device that
/// fails must not be used for results that have to match other machines;
/// the caller should fall back to the CPU path.
///
/// The table includes inputs where a fused multiply-add gives a different
/// answer than separate multiply and add, noise far from the origin, and the
/// software math functions. The CPU side is itself pinned by a digest so a
/// broken CPU reference (e.g. a JIT that contracts) is detected too.
/// </summary>
public static class DeviceProbe
{
    public const int Count = 64;

    /// <summary>FNV-1a 64 of the expected outputs (all 64 x 4 words).</summary>
    public const ulong ExpectedDigest = 0x9B78E390FE58B358UL;

    public static U4[] Inputs()
    {
        var t = new U4[Count];
        var rng = new Rng(0xB17E8AC7u);
        // a*b + c with a = b = 1 + 2^-12, c = -(1 + 2^-11): exact product is
        // 1 + 2^-11 + 2^-24, which rounds to 1 + 2^-11, so separate mul+add
        // gives 0 while a fused multiply-add gives 2^-24.
        t[0] = new U4(0x3F800800u, 0x3F800800u, 0xBF801000u, 1u);
        t[1] = new U4(0xBF800800u, 0x3F800800u, 0x3F801000u, 2u);
        t[2] = new U4(0x3F800800u, 0x40000000u | 0x000800u, 0xC0001000u, 3u); // scaled variant
        t[3] = new U4(0x3FFFFFFFu, 0x3FFFFFFFu, 0xC0800000u, 4u);               // (2-2^-23)^2 - 4
        for (int i = 4; i < 32; i++)
        {
            // Far from the origin: |coord| in [1e5, 4e6], where a float has few fraction bits.
            float a = rng.Range(1e5f, 4e6f) * ((rng.Next() & 1) == 0 ? 1 : -1);
            float b = rng.Range(1e5f, 4e6f) * ((rng.Next() & 1) == 0 ? 1 : -1);
            float c = rng.Range(-1e6f, 1e6f);
            t[i] = new U4(Bits(a), Bits(b), Bits(c), rng.Next());
        }
        for (int i = 32; i < Count; i++)
            t[i] = new U4(Bits(rng.Normal(-8, 8)), Bits(rng.Normal(-8, 8, false)), Bits(rng.Normal(-4, 12)), rng.Next());
        return t;
    }

    static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);

    public static U4[] Expected()
    {
        var inp = Inputs();
        var o = new U4[Count];
        var p = new KernelParams(Count, 0, 0, 0);
        for (int i = 0; i < Count; i++) o[i] = Kernels.Probe(inp[i], p);
        return o;
    }

    public static ulong Digest(ReadOnlySpan<U4> v)
    {
        ulong h = 0xCBF29CE484222325UL;
        foreach (var e in v)
            foreach (uint w in new[] { e.X, e.Y, e.Z, e.W })
                for (int b = 0; b < 4; b++)
                {
                    h ^= (w >> (8 * b)) & 0xFF;
                    h *= 0x100000001B3UL;
                }
        return h;
    }

    /// <summary>Checks the CPU reference against the pinned digest.</summary>
    public static bool CpuReferenceOk(out ulong digest)
    {
        digest = Digest(Expected());
        return digest == ExpectedDigest;
    }

    /// <summary>Audits <paramref name="spirv"/> (see <see cref="SpirvAudit"/>), runs the
    /// probe kernel and compares with the CPU.
    /// <paramref name="lint"/> = false exists only for experiments.</summary>
    public static ProbeResult Run(GpuDevice device, byte[] spirv, bool lint = true)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lanes = new int[4];
        if (!CpuReferenceOk(out ulong cpuDigest))
            return new(false, $"CPU reference digest 0x{cpuDigest:X16} != pinned 0x{ExpectedDigest:X16}", lanes, 0);
        // The modules declare RoundingModeRTE 32 (RULES.md §2); a device that
        // cannot honour it may not run them.
        if (!device.Info.RoundingRteF32)
            return new(false, "shaderRoundingModeRTEFloat32 not supported", lanes, 0);
        if (lint)
        {
            // Whitelist audit of everything the probe entry point can reach
            // (SpirvAudit): NoContraction, RoundingModeRTE, no unlisted float
            // instructions, no relaxed-precision or fast-math flags, hardware
            // estimates only in the two exempted library helpers.
            var audit = SpirvAudit.Run(spirv, entryPoints: ["probe"]);
            if (!audit.Ok)
                return new(false, "SPIR-V audit: " + audit.Summary, lanes, 0);
        }

        // The float controls this device gets (RULES.md §2): RTE, plus
        // DenormPreserve where it reports shaderDenormPreserveFloat32.
        ulong module = device.LoadModule(SpirvPatch.ForDevice(spirv, device.Info));
        ulong pipe = device.Pipeline(module, "probe");
        using var input = device.CreateBuffer(Count * 16, MemoryKind.Upload);
        using var output = device.CreateBuffer(Count * 16, MemoryKind.Readback);
        Inputs().CopyTo(input.AsSpan<U4>());
        output.AsSpan<U4>().Fill(new U4(0xDEADBEEF, 0xDEADBEEF, 0xDEADBEEF, 0xDEADBEEF));
        device.Dispatch(pipe, input, output, new KernelParams(Count, 0, 0, 0), (Count + 63) / 64);

        var got = output.AsSpan<U4>();
        var want = Expected();
        for (int i = 0; i < Count; i++)
        {
            if (got[i].X != want[i].X) lanes[0]++;
            if (got[i].Y != want[i].Y) lanes[1]++;
            if (got[i].Z != want[i].Z) lanes[2]++;
            if (got[i].W != want[i].W) lanes[3]++;
        }
        sw.Stop();
        int bad = lanes.Sum();
        string reason = bad == 0 ? "all outputs bit-identical to CPU"
            : string.Join(", ", lanes.Select((n, k) => (n, k)).Where(x => x.n > 0).Select(x => $"{ProbeResult.LaneNames[x.k]}: {x.n}/{Count} differ"));
        return new(bad == 0, reason, lanes, sw.Elapsed.TotalMilliseconds);
    }
}
