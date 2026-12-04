using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// <c>divbench</c> (round 14): 64 chained divisions per thread for the chosen kernels from one
/// module variant, GPU timestamps, median of repeats. <c>--kernels</c> picks them (a driver
/// that cannot build one would stop the process), <c>--variant</c> the module (precise, audit).
/// </summary>
public static class DivBench
{
    public static readonly string[] Default = ["b_div_hw", "b_div_fast_hw", "b_div_fast", "b_div_det", "b_div_normal_hw", "b_div_normal", "b_div_normal_det", "b_div_normal_e2s1", "b_div_normal_e3s2", "b_div_rcp"];

    public static string Run(GpuDevice dev, byte[] spirv, string variant, string[] kernels, int repeats, Action<string> log)
    {
        uint n = dev.Info.DeviceType == "cpu" ? 1u << 16 : 1u << 20;
        const uint iters = 64;
        ulong module = dev.LoadModule(spirv);   // as built (RTE declared), like the exhaustive checks
        using var outBuf = dev.CreateBuffer((ulong)n * 16, MemoryKind.DeviceOnly);
        var sb = new StringBuilder();
        sb.AppendLine($"{dev.Info.Name}, {variant} module, {n} threads × {iters} chained divisions, median of {repeats}:");
        sb.AppendLine();
        sb.AppendLine("| kernel | GPU µs | ns per division |");
        sb.AppendLine("|---|---|---|");
        foreach (var k in kernels)
        {
            log($"divbench: {k}");
            ulong pipe = dev.Pipeline(module, k);
            var p = new KernelParams(n, iters, 0xD1Bu, 0);
            dev.Dispatch(pipe, null, outBuf, p, n / 64);
            var t = new List<double>();
            for (int r = 0; r < repeats; r++) t.Add(dev.Dispatch(pipe, null, outBuf, p, n / 64)[0]);
            double us = t.OrderBy(x => x).ElementAt(t.Count / 2);
            sb.AppendLine($"| {k} | {us:F1} | {us * 1000 / ((double)n * iters):F4} |");
        }
        return sb.ToString();
    }
}
