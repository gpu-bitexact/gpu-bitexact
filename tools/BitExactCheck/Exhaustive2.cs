using System.Diagnostics;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// All 2^32 input bit patterns through a generated kernel (x_fast, x_transc),
/// compared bit for bit with a CPU reference: a C# function where one exists,
/// otherwise the Slang-generated CPU library.
/// </summary>
public static class ExhaustiveRun
{
    public static string Run(GpuDevice dev, ulong module, string kernel, string[] lanes, Func<uint, U4>? csRef, Action<string> log)
    {
        const uint chunk = 1u << 21;
        using var outBuf = dev.CreateBuffer((ulong)chunk * 16, MemoryKind.Readback);
        ulong pipe = dev.Pipeline(module, kernel);
        var bad = new long[4];
        var paths = new long[3, 4];
        var first = new string[4];
        var want = new U4[chunk];
        var sw = Stopwatch.StartNew();
        for (ulong baseBits = 0; baseBits < (1UL << 32); baseBits += chunk)
        {
            uint b0 = (uint)baseBits;
            dev.Dispatch(pipe, null, outBuf, new KernelParams(chunk, 0, 0, b0), chunk / 64);
            if (csRef is null)
                SlangCpuLib.Reference.RunParallel(kernel, ReadOnlySpan<U4>.Empty, want, 0, 0, b0);
            else
                Parallel.For(0, (int)chunk / 4096, blk => { for (int j = blk * 4096; j < blk * 4096 + 4096; j++) want[j] = csRef(b0 + (uint)j); });
            var got = outBuf.AsSpan<U4>().ToArray();
            var local = new long[4];
            object gate = new();
            Parallel.For(0, (int)chunk / 4096, blk =>
            {
                var l = new long[4];
                for (int j = blk * 4096; j < blk * 4096 + 4096; j++)
                    for (int k = 0; k < lanes.Length; k++)
                    {
                        uint g = Lane(got[j], k), w = Lane(want[j], k);
                        if (g == w) continue;
                        l[k]++;
                        if (first[k] is null)
                            lock (gate) first[k] ??= $"input {b0 + (uint)j:X8}: gpu {g:X8} cpu {w:X8}";
                    }
                lock (gate) for (int k = 0; k < 4; k++) local[k] += l[k];
            });
            for (int k = 0; k < 4; k++) bad[k] += local[k];
            if (kernel == "x_fast")
                foreach (var g in got)
                    for (int k = 0; k < 3; k++) paths[k, (g.W >> (2 * k)) & 3]++;
            if ((baseBits & 0x3FFFFFFF) == 0 && baseBits != 0)
                log($"  {dev.Info.Name} {kernel}: {baseBits >> 30}/4 done, {sw.Elapsed.TotalSeconds:F0}s");
        }
        var parts = lanes.Select((name, k) => $"{name}: {bad[k]} mismatches" + (bad[k] > 0 ? $" (first {first[k]})" : ""));
        string pathInfo = kernel != "x_fast" ? "" : "; paths (fast / special-or-subnormal / estimate too far off): " +
            string.Join(", ", Enumerable.Range(0, 3).Select(k => $"{lanes[k]} {paths[k, 0]}/{paths[k, 1]}/{paths[k, 2]}"));
        return $"{kernel} on {dev.Info.Name}: " + string.Join("; ", parts) + pathInfo + $"; {sw.Elapsed.TotalSeconds:F0}s; reference: " +
               (csRef is null ? Path.GetFileName(SlangCpuLib.Reference.Path) : "hand-written C#");
    }

    static uint Lane(U4 v, int k) => k switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };

    public static U4 FastRef(uint bits) =>
        new(SoftMath.SoftDivBits(bits, Hash.Pcg(bits)), SoftMath.SoftDivBits(Hash.Pcg(bits ^ 0x9E3779B9u), bits), SoftMath.SoftSqrtBits(bits), 0);
}
