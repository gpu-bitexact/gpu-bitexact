using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Flat distance by active tiles in four colours, swept inside each tile
/// (terrain.slang bk_sweep): the same fixed point as bk_relax (DistBlocks) and
/// the breadth-first search (DistFrontier), so the same bits.
/// </summary>
public sealed partial class Depressions
{
    GpuBuffer[]? _swTemps;
    int _swN;

    /// <summary>Flat distances into <paramref name="dist"/>; returns the rounds run
    /// (one colour per round). <see cref="SweepTileRuns"/> = tiles processed.</summary>
    public int DistSweep(GpuBuffer W, GpuBuffer dist, int log2W, int batch = 16)
    {
        int n = 1 << (2 * log2W), w = 1 << log2W, tiles = (w / TS) * (w / TS);
        int listWords = 5 * (4 + tiles) + tiles;
        if (_swTemps is null || _swN != n)
        {
            _swN = n;
            _swTemps = [Temp(listWords), Temp(8, MemoryKind.Upload)];
        }
        GpuBuffer lists = _swTemps[0], ctl = _swTemps[1];
        var pc = new KernelParams((uint)n, 1, 0, (uint)log2W);
        var steps = new List<GpuDevice.Step> { Fill(lists, listWords, 0), new(T("bk_sseed"), [W, dist, null, lists], pc, Groups(n)) };
        int round = 0;
        SweepTileRuns = 0;
        while (true)
        {
            for (int k = 0; k < batch; k++, round++)
            {
                var pr = new KernelParams((uint)n, 1, (uint)round, (uint)log2W);
                steps.Add(new(T("bk_sargs"), [null, null, lists, ctl], pr, 1));
                steps.Add(new(T("bk_sweep"), [W, dist, lists], pr, 0, ctl));
            }
            steps.Add(new(T("bk_sargs"), [null, null, lists, ctl], new KernelParams((uint)n, 1, (uint)round, (uint)log2W), 1));
            Run(steps);
            if (ctl.AsSpan<uint>()[4] == 0) break;
            if (round > 1 << 20) throw new InvalidOperationException("swept tiles did not finish");
        }
        return round;
    }
    public long SweepTileRuns;

    /// <summary>bk_sweep against bk_relax, the breadth-first search and the CPU, on the default test map.</summary>
    public static string SweepReport(GpuDevice dev, int[] sizes, int repeats, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| size | dist = CPU: BFS / bk_relax / bk_sweep | BFS GPU ms | bk_relax GPU ms (rounds) | bk_sweep GPU ms (rounds) |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (int lg in sizes)
        {
            int w = 1 << lg, n = w * w;
            log($"  sweep {w}² on {dev.Info.Name}: CPU reference");
            var cpu = RunCpu(lg, 0xF10Au, 8);
            using var d = new Depressions(dev) { UseBasins = true };
            var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)lg);
            uint g = Groups(n);
            var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n); var dist = d.Temp(n);
            d.Run([new(d.Pr("f_height"), [h], pc, g), new(d.T("t_init"), [h, hk, W], pc, g)]);
            d.FillBasins(hk, W, lg, out _);
            var t = new[] { new List<double>(), new List<double>(), new List<double>() };
            var ok = new string[3];
            int rBlk = 0, rSw = 0;
            for (int r = 0; r < repeats; r++)
                for (int v = 0; v < 3; v++)
                {
                    d.Run([d.Fill(dist, n, 0x5A5A5A5Au)]);
                    double t0 = d.GpuUs;
                    if (v == 0) d.DistFrontier(W, dist, lg);
                    else if (v == 1) rBlk = d.DistBlocks(W, dist, lg);
                    else rSw = d.DistSweep(W, dist, lg);
                    t[v].Add(d.GpuUs - t0);
                    if (r == 0)
                    {
                        var got = d.Read(dist, n);
                        bool same = got.AsSpan().SequenceEqual(cpu.Dist);
                        ok[v] = same ? "=" : $"**{got.Zip(cpu.Dist).Count(p => p.First != p.Second)} differ**";
                        Check.Expect(same, $"sweep {w}² variant {v} on {dev.Info.Name}: dist differs from the CPU");
                    }
                }
            double Med(List<double> x) { var s = x.OrderBy(v => v).ToArray(); return s[s.Length / 2]; }
            sb.AppendLine($"| {w}² | {ok[0]} / {ok[1]} / {ok[2]} | {Med(t[0]) / 1000:F2} | {Med(t[1]) / 1000:F2} ({rBlk}) | {Med(t[2]) / 1000:F2} ({rSw}) |");
        }
        return sb.ToString();
    }
}
