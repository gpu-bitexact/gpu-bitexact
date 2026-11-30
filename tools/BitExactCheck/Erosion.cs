using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Stream-power erosion steps (shaders/terrain.slang, e_*): route flow over the
/// depression-filled surface, accumulate drainage area, then solve the
/// implicit step by composing affine maps along the receivers. The CPU mirror
/// composes in the same synchronous rounds, so every rounding matches.
/// </summary>
public static class Erosion
{
    const int WG = 256;
    public static readonly float DtK = 2e-3f, DtU = 5e-5f;
    static uint Groups(int n) => (uint)((n + WG - 1) / WG);
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);

    public sealed record Outcome(uint[] Heights, uint[] LastArea, double Ms, int[] Rounds, double RouteMs);

    public static Outcome Gpu(GpuDevice dev, int log2W, int steps, bool basins = false)
    {
        int w = 1 << log2W, n = w * w;
        uint g = Groups(n);
        using var d = new Depressions(dev) { UseBasins = basins };
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "terrain.precise.spv")));
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "primitives.precise.spv")));
        ulong T(string e) => dev.Pipeline(terr, e);
        var pc = new KernelParams((uint)n, U(DtU), U(DtK), (uint)log2W);
        var h = d.Temp(n);
        d.Run([new(dev.Pipeline(prim, "f_height"), [h], new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W), g)]);
        var hk = d.Temp(n); var wA = d.Temp(n); var wB = d.Temp(n);
        var dA = d.Temp(n); var dB = d.Temp(n); var lab = d.Temp(n);
        var rcv = d.Temp(n); var exit = d.Temp(n); var p = d.Temp(n);
        var tA = d.Temp(3L * n); var tB = d.Temp(3L * n);
        var ctl = d.Temp(8, MemoryKind.Upload);
        var rounds = new int[steps];
        GpuBuffer area = h;
        double routeUs = 0;
        for (int s = 0; s < steps; s++)
        {
            double before = d.GpuUs;
            var pcr = new KernelParams((uint)n, 0, 0, (uint)log2W);
            d.Run([new(T("t_init"), [h, hk, wA], pcr, g)]);
            if (basins) d.FillBasins(hk, wA, log2W, out _);
            else d.Relax(0, hk, ref wA, ref wB, log2W);
            d.Run([new(T("t_flat_init"), [wA, dA, lab], pcr, g)]);
            if (basins) d.DistFrontier(wA, dA, log2W);
            else d.Relax(1, wA, ref dA, ref dB, log2W);
            d.Run([new(T("t_receiver"), [wA, dA, rcv, exit], pcr, g)]);
            area = d.Accumulate(rcv, n, out _);
            routeUs += d.GpuUs - before;
            d.Run([new(T("e_pointer"), [wA, hk, rcv, p], pc, g), new(T("e_coef"), [h, p, area, tA], pc, g)]);
            int r = 0;
            while (true)
            {
                ctl.AsSpan<uint>()[3] = 0;
                var st = new List<GpuDevice.Step>();
                for (int k = 0; k < 4; k++) { st.Add(new(T("e_jump"), [tA, tB, null, ctl], pc, g)); (tA, tB) = (tB, tA); }
                d.Run(st);
                r += 4;
                if (ctl.AsSpan<uint>()[3] == 0) break;
            }
            rounds[s] = r;
            d.Run([new(T("e_final"), [tA, h], pc, g)]);
        }
        return new(d.Read(h, n), d.Read(area, n), d.GpuUs / 1000, rounds, routeUs / 1000);
    }

    public static Outcome Cpu(int log2W, int steps)
    {
        int w = 1 << log2W, n = w * w;
        var sw = Stopwatch.StartNew();
        var h = Depressions.HeightsCpu(log2W, 0xF10Au, 8);
        uint[] lastArea = [];
        var rounds = new int[steps];
        double routeMs = 0;
        float diag = F(0x3F3504F3u);
        for (int s = 0; s < steps; s++)
        {
            double t0 = sw.Elapsed.TotalMilliseconds;
            var r = Depressions.RunCpu(log2W, 0, 0, h);
            routeMs += sw.Elapsed.TotalMilliseconds - t0;
            lastArea = r.Area;
            var hk = r.HeightBits.Select(Depressions.Key).ToArray();
            var a = new float[n]; var b = new float[n]; var p = new uint[n];
            Parallel.For(0, n, i =>
            {
                int x = i % w, y = i / w;
                bool lake = r.W[i] > hk[i];
                uint pi = lake ? (uint)n : r.Receiver[i];
                bool edge = x == 0 || y == 0 || x == w - 1 || y == w - 1;
                p[i] = pi;
                if (pi == n) { a[i] = edge ? h[i] : h[i] + DtU; b[i] = 0; return; }
                int px = (int)(pi % w), py = (int)(pi / w);
                float f = DtK * SoftMath.SoftSqrt((float)r.Area[i]);
                if (px != x && py != y) f = f * diag;
                float dd = 1.0f + f;
                a[i] = SoftMath.SoftDiv(h[i] + DtU, dd);
                b[i] = SoftMath.SoftDiv(f, dd);
            });
            int k = 0;
            while (true)
            {
                var na = new float[n]; var nb = new float[n]; var np = new uint[n];
                bool any = false;
                Parallel.For(0, n, () => false, (i, _, loc) =>
                {
                    uint pi = p[i];
                    if (pi == n) { na[i] = a[i]; nb[i] = b[i]; np[i] = pi; return loc; }
                    float prod = b[i] * a[pi];
                    na[i] = a[i] + prod;
                    nb[i] = b[i] * b[pi];
                    np[i] = p[pi];
                    return true;
                }, loc => { if (loc) any = true; });
                a = na; b = nb; p = np;
                k++;
                if (!any) break;
            }
            rounds[s] = (k + 3) / 4 * 4;                 // the GPU checks every 4 rounds
            h = a;
        }
        return new(h.Select(U).ToArray(), lastArea, sw.Elapsed.TotalMilliseconds, rounds, routeMs);
    }

    static int Same(uint[] a, uint[] b) { int s = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) s++; return s; }

    public static string Report(GpuDevice dev, IReadOnlyDictionary<(int, int), Outcome> cpu, Action<string> log, bool[]? methods = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| map | fill | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var ((lg, steps), c) in cpu)
        foreach (bool basins in methods ?? [false])
        {
            log($"  erosion {1 << lg}² x{steps} on {dev.Info.Name}{(basins ? " (basins)" : "")}");
            var g = Gpu(dev, lg, steps, basins);
            int n = 1 << (2 * lg);
            string C(uint[] x, uint[] y) => Same(x, y) == x.Length ? "=" : $"{Same(x, y)}/{x.Length}";
            var h0 = Depressions.HeightsCpu(lg, 0xF10Au, 8);
            double mean = 0, maxd = 0;
            for (int i = 0; i < n; i++) { double dd = F(c.Heights[i]) - h0[i]; mean += dd; maxd = Math.Max(maxd, Math.Abs(dd)); }
            sb.AppendLine($"| {1 << lg}² | {(basins ? "Borůvka + BFS frontier" : "tile relaxation")} | {steps} | {C(g.Heights, c.Heights)} / {C(g.LastArea, c.LastArea)} | {g.Ms:F0} ({g.RouteMs / g.Ms * 100:F0}% routing) | {g.Ms / steps:F1} | {string.Join(",", g.Rounds)} | mean {mean / n:E2}, max {maxd:E2} |");
        }
        return sb.ToString();
    }
}
