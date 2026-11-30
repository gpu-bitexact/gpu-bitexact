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
    /// <summary>Deposition coefficient G and Jacobi rounds per step (0 = no sediment).</summary>
    public static float G = 0f;
    public static int SedRounds = 0;
    /// <summary>CPU side: largest |h^(k+1) - h^(k)| after each Jacobi round of the last step.</summary>
    public static double[] LastResiduals = [];
    /// <summary>GPU side: called after every step with (step, heights, drainage area).</summary>
    public static Action<int, GpuBuffer, GpuBuffer>? AfterStep;
    static uint Groups(int n) => (uint)((n + WG - 1) / WG);
    static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
    static uint U(float f) => BitConverter.SingleToUInt32Bits(f);

    public sealed record Outcome(uint[] Heights, uint[] LastArea, double Ms, int[] Rounds, double RouteMs);

    public static Outcome Gpu(GpuDevice dev, int log2W, int steps, bool basins = false)
    {
        int w = 1 << log2W, n = w * w;
        uint g = Groups(n);
        using var d = new Depressions(dev) { UseBasins = basins };
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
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
        GpuBuffer[]? sed = null;
        ulong bas = SedRounds > 0 ? dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"basins.{Shaders.Pipeline}.spv"))) : 0;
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
            d.Run([new(T("e_pointer"), [wA, hk, rcv, p], pc, g)]);
            int Solve(GpuBuffer hin, GpuBuffer hout)
            {
                d.Run([new(T("e_coef"), [hin, p, area, tA], pc, g)]);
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
                d.Run([new(T("e_final"), [tA, hout], pc, g)]);
                return r;
            }
            if (SedRounds == 0) rounds[s] = Solve(h, h);
            else
            {
                sed ??= [d.Temp(n), d.Temp(2L * n), d.Temp(2L * n), d.Temp(2L * n), d.Temp(n), d.Temp(n), d.Temp(n), d.Temp(n)];
                GpuBuffer hcur = sed[0], Q = sed[1], SA = sed[2], SB = sed[3], D = sed[4], hh = sed[5], PA = sed[6], PB = sed[7];
                ulong B(string e) => dev.Pipeline(bas, e);
                rounds[s] = Solve(h, hcur);
                for (int k = 0; k < SedRounds; k++)
                {
                    d.Run([new(B("s_q"), [h, hcur, p, Q], pc, g),
                           new(dev.Pipeline(prim, "f_copy"), [p, PA], pc, g),
                           new(dev.Pipeline(prim, "f_copy"), [Q, SA], new KernelParams(2u * (uint)n, 0, 0, 0), Groups(2 * n))]);
                    while (true)       // exact upstream sums by doubling, 4 rounds per check
                    {
                        ctl.AsSpan<uint>()[3] = 0;
                        var st = new List<GpuDevice.Step>();
                        for (int j = 0; j < 4; j++)
                        {
                            st.Add(new(dev.Pipeline(prim, "f_copy"), [SA, SB], new KernelParams(2u * (uint)n, 0, 0, 0), Groups(2 * n)));
                            st.Add(new(B("s_accum"), [PA, SA, SB], pc, g));
                            st.Add(new(dev.Pipeline(prim, "f_jump_flag"), [PA, PB, null, ctl], pc, g));
                            (SA, SB) = (SB, SA); (PA, PB) = (PB, PA);
                        }
                        d.Run(st);
                        if (ctl.AsSpan<uint>()[3] == 0) break;
                    }
                    d.Run([new(B("s_strict"), [SA, Q, p, D], pc, g),
                           new(B("s_hh"), [h, D, area, hh], new KernelParams((uint)n, U(DtU), U(G), (uint)log2W), g)]);
                    Solve(hh, hcur);
                }
                d.Run([new(dev.Pipeline(prim, "f_copy"), [hcur, h], pc, g)]);
            }
            AfterStep?.Invoke(s, h, area);
        }
        return new(d.Read(h, n), d.Read(area, n), d.GpuUs / 1000, rounds, routeUs / 1000);
    }

    /// <summary>
    /// The same erosion steps, recorded GPU-driven (DepressionsGpuDriven.cs).
    /// <list type="bullet">
    ///   <item>Every step of the run goes into one command buffer, with no host
    ///     wait between rounds, steps or stages.</item>
    ///   <item>Methods: Borůvka fill, active-tile flat distances, drainage area,
    ///     and the composition rounds of the implicit solve.</item>
    ///   <item>If any loop needed more batches than recorded (status word), the
    ///     heights are restored from a snapshot and the run is redone with the
    ///     host-driven loops.</item>
    /// </list>
    /// With sediment (<see cref="SedRounds"/>), each Jacobi round is recorded
    /// too: the upstream sums by doubling (batches of 4, bound
    /// <see cref="Depressions.JumpBatches"/>) and the solve of the round.
    /// <paramref name="fellBack"/> reports whether the fallback ran.
    /// </summary>
    /// <param name="compact">Use the compact buffer plan (Depressions.SharedScratch):
    /// stage buffers share the Borůvka scratch.</param>
    /// <param name="deviceBytes">Device-local bytes allocated for the run (all buffers live for the whole run).</param>
    public static Outcome GpuDriven(GpuDevice dev, int log2W, int steps, out bool fellBack, out int recorded, out ulong deviceBytes,
                                    bool compact = false, int tileRoundBound = 0)
    {
        int w = 1 << log2W, n = w * w;
        uint g = Groups(n);
        using var d = new Depressions(dev) { UseBasins = true, TileRoundBound = tileRoundBound };
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        ulong T(string e) => dev.Pipeline(terr, e);
        var pc = new KernelParams((uint)n, U(DtU), U(DtK), (uint)log2W);
        var pcr = new KernelParams((uint)n, 0, 0, (uint)log2W);
        ulong bytes0 = dev.AllocatedBytes;
        var h = d.Temp(n); var h0 = d.Temp(n);
        d.Run([new(dev.Pipeline(prim, "f_height"), [h], new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W), g)]);
        var hk = d.Temp(n); var wA = d.Temp(n);
        var rcv = d.Temp(n); var p = d.Temp(n);
        GpuBuffer dA, lab, exit, tA, tB;
        if (compact)
        {
            var sc = d.AllocScratch(n);
            (dA, lab, exit, tA, tB) = (sc.Cb, sc.Cc, sc.Sl, sc.PA, sc.PB);
        }
        else { dA = d.Temp(n); lab = d.Temp(n); exit = d.Temp(n); tA = d.Temp(3L * n); tB = d.Temp(3L * n); }
        var ctlE = Enumerable.Range(0, steps).Select(_ => d.Temp(8)).ToArray();
        // Sediment buffers. Compact: hcur, Q and SA borrow the scratch buffers
        // that hold distances, labels and exits (dead after the receivers); SB
        // borrows the second triple buffer tB (free outside a solve) and also
        // holds hh, which a solve reads only in e_coef, before e_jump writes tB;
        // D shares PA, which s_strict does not read.
        GpuBuffer hcur = h, Q = h, SA = h, SB = h, D = h, hh = h, PA = h, PB = h, cS = h, cD = h, cD2 = h;
        if (SedRounds > 0)
        {
            if (compact)
            {
                var sc = d.Scratch!;
                (hcur, Q, SA, SB) = (sc.Cb, sc.Cc, sc.Sl, sc.PB);
                PA = d.Temp(n); PB = d.Temp(n); D = PA; hh = SB;
            }
            else { hcur = d.Temp(n); Q = d.Temp(2L * n); SA = d.Temp(2L * n); SB = d.Temp(2L * n); D = d.Temp(n); hh = d.Temp(n); PA = d.Temp(n); PB = d.Temp(n); }
            cS = d.Temp(8); cD = d.Temp(8); cD2 = d.Temp(8);
        }
        ulong bas = SedRounds > 0 ? dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"basins.{Shaders.Pipeline}.spv"))) : 0;
        ulong B(string e) => dev.Pipeline(bas, e);
        ulong Pf(string e) => dev.Pipeline(prim, e);
        var pc2 = new KernelParams(2u * (uint)n, 0, 0, 0);
        uint g2 = Groups(2 * n);
        var st = new List<GpuDevice.Step> { d.ClearStatus(), new(dev.Pipeline(prim, "f_copy"), [h, h0], pcr, g) };
        GpuBuffer area = h;
        int eBatches = Depressions.JumpBatches(n);
        for (int s = 0; s < steps; s++)
        {
            st.Add(new(T("t_init"), [h, hk, wA], pcr, g));
            d.RecordFillBasins(st, hk, wA, log2W);
            st.Add(new(T("t_flat_init"), [wA, dA, lab], pcr, g));
            d.RecordDistBlocks(st, wA, dA, log2W);
            st.Add(new(T("t_receiver"), [wA, dA, rcv, exit], pcr, g));
            area = d.RecordAccumulate(st, rcv, n);
            st.Add(new(T("e_pointer"), [wA, hk, rcv, p], pc, g));
            void Solve(GpuBuffer hin, GpuBuffer hout, GpuBuffer ctl)
            {
                st.Add(new(T("e_coef"), [hin, p, area, tA], pc, g));
                // Composition rounds: batches of 4 ping-pong rounds, so the result stays in tA.
                st.Add(d.Loop(ctl, g, 1));
                for (int b = 0; b < eBatches; b++)
                {
                    for (int k = 0; k < 4; k++) { st.Add(new(T("e_jump"), [tA, tB, null, ctl], pc, 0, ctl)); (tA, tB) = (tB, tA); }
                    st.Add(d.Loop(ctl, g, 0, last: b == eBatches - 1));
                }
                st.Add(new(T("e_final"), [tA, hout], pc, g));
            }
            if (SedRounds == 0) { Solve(h, h, ctlE[s]); continue; }
            Solve(h, hcur, ctlE[s]);
            for (int k = 0; k < SedRounds; k++)
            {
                st.Add(new(B("s_q"), [h, hcur, p, Q], pc, g));
                st.Add(new(Pf("f_copy"), [p, PA], pc, g));
                st.Add(new(Pf("f_copy"), [Q, SA], pc2, g2));
                // Exact upstream sums by doubling; the copies of the 2n-word sums
                // run from their own control words cD2, armed while cD runs.
                st.Add(d.Loop(cD, g, 1));
                st.Add(d.Loop(cD2, g2, 1, parent: cD));
                for (int b = 0; b < eBatches; b++)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        st.Add(new(Pf("f_copy"), [SA, SB], pc2, 0, cD2));
                        st.Add(new(B("s_accum"), [PA, SA, SB], pc, 0, cD));
                        st.Add(new(Pf("f_jump_flag"), [PA, PB, null, cD], pc, 0, cD));
                        (SA, SB) = (SB, SA); (PA, PB) = (PB, PA);
                    }
                    st.Add(d.Loop(cD, g, 0, last: b == eBatches - 1));
                    st.Add(d.Loop(cD2, g2, 1, parent: cD));
                }
                st.Add(new(B("s_strict"), [SA, Q, p, D], pc, g));
                st.Add(new(B("s_hh"), [h, D, area, hh], new KernelParams((uint)n, U(DtU), U(G), (uint)log2W), g));
                Solve(hh, hcur, cS);
            }
            st.Add(new(Pf("f_copy"), [hcur, h], pc, g));
        }
        recorded = st.Count;
        d.RunAll(st);
        deviceBytes = dev.AllocatedBytes - bytes0;
        double gpuMs = d.GpuUs / 1000;
        fellBack = !d.StatusOk();
        if (fellBack)
        {
            var r = Gpu(dev, log2W, steps, basins: true);
            return r with { Ms = gpuMs + r.Ms };
        }
        var rounds = ctlE.Select(c => 4 * (int)d.Read(c, 5)[4]).ToArray();
        return new(d.Read(h, n), d.Read(area, n), gpuMs, rounds, double.NaN);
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
            var p0 = new uint[n];
            for (int i = 0; i < n; i++) p0[i] = r.W[i] > hk[i] ? (uint)n : r.Receiver[i];
            var hsolve = Solve(h, h, r, p0, w, diag, out int k0);
            rounds[s] = (k0 + 3) / 4 * 4;                 // the GPU checks every 4 rounds
            if (SedRounds > 0)
            {
                // Donor-first order for exact upstream sums.
                var order = new List<int>(n);
                var indeg = new int[n];
                for (int i = 0; i < n; i++) if (p0[i] != n) indeg[p0[i]]++;
                for (int i = 0; i < n; i++) if (indeg[i] == 0) order.Add(i);
                for (int t = 0; t < order.Count; t++) { uint pi = p0[order[t]]; if (pi != n && --indeg[pi] == 0) order.Add((int)pi); }
                var res = new double[SedRounds];
                for (int k = 0; k < SedRounds; k++)
                {
                    var q = new long[n]; var S = new long[n];
                    for (int i = 0; i < n; i++)
                        if (p0[i] != n) { float hs = h[i] + DtU; float diff = hs - hsolve[i]; q[i] = (long)(diff * 4294967296f); }
                    Array.Copy(q, S, n);
                    foreach (int i in order) if (p0[i] != n) S[p0[i]] += S[i];
                    var hh = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        float dd = p0[i] != n ? (float)(S[i] - q[i]) * F(0x2F800000u) : 0f;     // * 2^-32, exact
                        float dep = SoftMath.SoftDiv(G * dd, (float)r.Area[i]);
                        hh[i] = h[i] + dep;
                    }
                    var next = Solve(h, hh, r, p0, w, diag, out _);
                    double mx = 0;
                    for (int i = 0; i < n; i++) mx = Math.Max(mx, Math.Abs((double)next[i] - hsolve[i]));
                    res[k] = mx;
                    hsolve = next;
                }
                LastResiduals = res;
            }
            h = hsolve;
        }
        return new(h.Select(U).ToArray(), lastArea, sw.Elapsed.TotalMilliseconds, rounds, routeMs);
    }

    /// <summary>The implicit step for given source heights: coefficients from
    /// <paramref name="hin"/> (h, or h + dep), composed in synchronous rounds like the GPU.</summary>
    static float[] Solve(float[] h, float[] hin, Depressions.Result r, uint[] p0, int w, float diag, out int k)
    {
        int n = h.Length;
        var a = new float[n]; var b = new float[n]; var p = (uint[])p0.Clone();
        Parallel.For(0, n, i =>
        {
            int x = i % w, y = i / w;
            uint pi = p[i];
            bool edge = x == 0 || y == 0 || x == w - 1 || y == w - 1;
            if (pi == n) { a[i] = edge ? hin[i] : hin[i] + DtU; b[i] = 0; return; }
            int px = (int)(pi % w), py = (int)(pi / w);
            float f = DtK * SoftMath.SoftSqrt((float)r.Area[i]);
            if (px != x && py != y) f = f * diag;
            float dd = 1.0f + f;
            a[i] = SoftMath.SoftDiv(hin[i] + DtU, dd);
            b[i] = SoftMath.SoftDiv(f, dd);
        });
        k = 0;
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
        return a;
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
            Check.Expect(C(g.Heights, c.Heights) == "=" && C(g.LastArea, c.LastArea) == "=", $"erosion {1 << lg}² x{steps} on {dev.Info.Name}: differs from the CPU");
            var h0 = Depressions.HeightsCpu(lg, 0xF10Au, 8);
            double mean = 0, maxd = 0;
            for (int i = 0; i < n; i++) { double dd = F(c.Heights[i]) - h0[i]; mean += dd; maxd = Math.Max(maxd, Math.Abs(dd)); }
            sb.AppendLine($"| {1 << lg}² | {(basins ? "Borůvka + BFS frontier" : "tile relaxation")} | {steps} | {C(g.Heights, c.Heights)} / {C(g.LastArea, c.LastArea)} | {g.Ms:F0} ({g.RouteMs / g.Ms * 100:F0}% routing) | {g.Ms / steps:F1} | {string.Join(",", g.Rounds)} | mean {mean / n:E2}, max {maxd:E2} |");
        }
        return sb.ToString();
    }
}
