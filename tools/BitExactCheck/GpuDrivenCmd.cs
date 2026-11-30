using System.Diagnostics;
using System.Text;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Erosion steps host-driven (a host wait after every batch of rounds, as in
/// rounds 4–6) against GPU-driven (one command buffer for the whole run):
/// submissions, GPU time, wall time, and the bits.
/// </summary>
public static class GpuDrivenCmd
{
    public static string Run(GpuDevice dev, int log2W, int steps, int repeats, Action<string> log, Erosion.Outcome? cpu, int tileBound = 0)
    {
        var sb = new StringBuilder();
        int n = 1 << (2 * log2W);
        Erosion.Outcome? hostRes = null, gpuRes = null;
        var hostRows = new List<(long subs, double gpu, double wall)>();
        var gpuRows = new List<(long subs, double gpu, double wall, int recorded, bool fell, ulong bytes)>();
        var cmpRows = new List<(long subs, double gpu, double wall, int recorded, bool fell, ulong bytes)>();
        Erosion.Outcome? cmpRes = null;
        for (int r = 0; r < repeats; r++)        // interleaved
        {
            log($"  {1 << log2W}² x{steps} on {dev.Info.Name}: host-driven, repeat {r + 1}");
            long s0 = dev.Submits;
            var sw = Stopwatch.StartNew();
            hostRes = Erosion.Gpu(dev, log2W, steps, basins: true);
            hostRows.Add((dev.Submits - s0, hostRes.Ms, sw.Elapsed.TotalMilliseconds));
            log($"  {1 << log2W}² x{steps} on {dev.Info.Name}: GPU-driven, repeat {r + 1}");
            s0 = dev.Submits;
            sw.Restart();
            gpuRes = Erosion.GpuDriven(dev, log2W, steps, out bool fell, out int recorded, out ulong bytes, tileRoundBound: tileBound);
            gpuRows.Add((dev.Submits - s0, gpuRes.Ms, sw.Elapsed.TotalMilliseconds, recorded, fell, bytes));
            log($"  {1 << log2W}² x{steps} on {dev.Info.Name}: GPU-driven, compact buffers, repeat {r + 1}");
            s0 = dev.Submits;
            sw.Restart();
            cmpRes = Erosion.GpuDriven(dev, log2W, steps, out fell, out recorded, out bytes, compact: true, tileRoundBound: tileBound);
            cmpRows.Add((dev.Submits - s0, cmpRes.Ms, sw.Elapsed.TotalMilliseconds, recorded, fell, bytes));
        }
        static double Med(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToArray(); return a[a.Length / 2]; }
        static int Same(uint[] a, uint[] b) => a.Zip(b).Count(t => t.First == t.Second);
        string C(uint[] a, uint[] b) => Same(a, b) == a.Length ? "=" : $"{Same(a, b)}/{a.Length}";
        string vsCpu(Erosion.Outcome o) => cpu is null ? "" : $"; vs CPU: heights {C(o.Heights, cpu.Heights)}, area {C(o.LastArea, cpu.LastArea)}";
        bool Eq(Erosion.Outcome a, Erosion.Outcome b) => C(a.Heights, b.Heights) == "=" && C(a.LastArea, b.LastArea) == "=";
        Check.Expect(Eq(gpuRes!, hostRes!) && Eq(cmpRes!, hostRes!) && (cpu is null || Eq(hostRes!, cpu)),
            $"gpudriven {1 << log2W}² x{steps} on {dev.Info.Name}: runs differ");
        var g0 = gpuRows[0];
        sb.AppendLine($"| {1 << log2W}² ×{steps} | host-driven (Borůvka, BFS frontier; host checks every batch) | {hostRows[0].subs} | {Med(hostRows.Select(x => x.gpu)):F1} | {Med(hostRows.Select(x => x.wall)):F1} | rounds {string.Join(",", hostRes!.Rounds)}{vsCpu(hostRes)} |");
        sb.AppendLine($"| {1 << log2W}² ×{steps} | GPU-driven (Borůvka, active tiles; {g0.recorded} steps recorded{(gpuRows.Any(x => x.fell) ? ", FELL BACK" : "")}) | {g0.subs} | {Med(gpuRows.Select(x => x.gpu)):F1} | {Med(gpuRows.Select(x => x.wall)):F1} | rounds {string.Join(",", gpuRes!.Rounds)}; vs host-driven: heights {C(gpuRes.Heights, hostRes.Heights)}, area {C(gpuRes.LastArea, hostRes.LastArea)}{vsCpu(gpuRes)} |");
        var c0 = cmpRows[0];
        sb.AppendLine($"| {1 << log2W}² ×{steps} | GPU-driven, compact buffers{(cmpRows.Any(x => x.fell) ? ", FELL BACK" : "")} | {c0.subs} | {Med(cmpRows.Select(x => x.gpu)):F1} | {Med(cmpRows.Select(x => x.wall)):F1} | vs host-driven: heights {C(cmpRes!.Heights, hostRes.Heights)}, area {C(cmpRes.LastArea, hostRes.LastArea)} |");
        sb.AppendLine($"|  | device-local bytes per cell (GPU-driven run, all buffers) | {g0.bytes / (double)n:F1} | compact: {c0.bytes / (double)n:F1} | {g0.bytes / 1048576.0:F0} MiB / {c0.bytes / 1048576.0:F0} MiB | |");
        return sb.ToString();
    }
}
