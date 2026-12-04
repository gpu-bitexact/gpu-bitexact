using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// GPU-driven recording of the depression pipeline: the convergence tests run
/// on the GPU, so a whole pipeline goes into one command buffer and the host
/// does not wait between rounds. Every loop is recorded with a fixed number of
/// batches. Its dispatches are indirect from control words that bn_loop
/// (slang/bx_basins.slang, bxLoop) sets to 0 groups once a batch changes nothing,
/// so the rest of the batches cost an empty dispatch each.
///
/// The bounds come from the algorithms:
/// <list type="bullet">
///   <item>Pointer jumping needs ceil(log2 n) rounds.</item>
///   <item>Borůvka needs ceil(log2 N) rounds, because every round at least
///     halves the number of basins.</item>
///   <item>Only the flat distances (active tiles) depend on the map. Their
///     bound is <see cref="TileRoundBound"/>.</item>
/// </list>
/// A loop that is still changing in its last batch sets the sticky status
/// word (<see cref="Status"/>). The caller reads it once at the end and redoes
/// the work with the host-driven loops. The results are fixed points, so they
/// are bit-identical either way.
/// </summary>
public sealed partial class Depressions
{
    GpuBuffer? _status;
    /// <summary>Status word 0: 1 if some recorded loop needed more batches than its bound.</summary>
    public GpuBuffer Status => _status ??= Temp(8);
    /// <summary>Rounds of active tiles recorded for the flat distances (0 = w / 8, at least 64).</summary>
    public int TileRoundBound;

    static int Log2Ceil(long n) { int k = 0; while ((1L << k) < n) k++; return k; }
    /// <summary>Batches of 4 rounds for a pointer-jumping loop over n elements:
    /// enough to converge, plus the batch that sees no change.</summary>
    public static int JumpBatches(long n) => (Log2Ceil(n) + 3) / 4 + 1;

    GpuBuffer Ctl() => Temp(8);
    /// <summary>bn_loop (slang/bx_basins.slang, bxLoop) on the control words <paramref name="ctl"/>.</summary>
    public GpuDevice.Step Loop(GpuBuffer ctl, uint groups, uint mode, bool last = false, GpuBuffer? parent = null) =>
        new(Bn("bn_loop"), [null, Status, parent, ctl], new KernelParams(groups, mode, mode == 1 ? (parent is null ? 0u : 1u) : last ? 1u : 0u, 0), 1);

    /// <summary>Clears the status word; record it first.</summary>
    public GpuDevice.Step ClearStatus() => Fill(Status, 8, 0);

    /// <summary>A loop of batches of 4 dispatches of <paramref name="kernel"/> on
    /// (cur, other, -, ctl), ping-pong; an even count per batch keeps the result in cur.</summary>
    void RecordJumps(List<GpuDevice.Step> steps, ulong kernel, GpuBuffer cur, GpuBuffer other, KernelParams pc, uint groups, int batches, GpuBuffer ctl, GpuBuffer? parent = null)
    {
        steps.Add(Loop(ctl, groups, 1, parent: parent));
        for (int b = 0; b < batches; b++)
        {
            for (int k = 0; k < 4; k++)
            {
                steps.Add(new(kernel, [cur, other, null, ctl], pc, 0, ctl));
                (cur, other) = (other, cur);
            }
            steps.Add(Loop(ctl, groups, 0, last: b == batches - 1));
        }
    }

    GpuBuffer[]? _gdCtl;

    /// <summary>FillBasins, recorded: Borůvka rounds and their pointer jumping
    /// without the host. W keys into <paramref name="W"/>; with
    /// <paramref name="mst"/>, raw saddle keys and the spanning-tree edges
    /// appended to it instead (W is not written), as FillBasins.</summary>
    public void RecordFillBasins(List<GpuDevice.Step> steps, GpuBuffer hk, GpuBuffer W, int log2W, GpuBuffer? mst = null)
    {
        int n = 1 << (2 * log2W), N = n + 1;
        if (Scratch is not null) { _bnN = n; _bnTemps = [Scratch.PA, Scratch.PB, Scratch.Cb, Scratch.Bs, Scratch.Cc, Scratch.Sl, Scratch.PA, Scratch.PB]; }
        else if (_bnTemps is null || _bnN != n)
        {
            _bnN = n;
            _bnTemps = [Temp(n), Temp(n), Temp(n), Temp(2L * N), Temp(2L * n), Temp(2L * N), Temp(3L * N), Temp(2L * N)];
        }
        _gdCtl ??= [Ctl(), Ctl(), Ctl()];
        GpuBuffer cJ = _gdCtl[0], cO = _gdCtl[1], cI = _gdCtl[2];
        var t = _bnTemps;
        GpuBuffer rA = t[0], rB = t[1], cb = t[2], bs = t[3], cc = t[4], sl = t[5], pA = t[6], pB = t[7];
        var pc = new KernelParams((uint)n, mst is null ? 0u : 1u, 0, (uint)log2W);
        uint g = Groups(n), gN = Groups(N);
        steps.Add(new(Bn("bn_rcv"), [hk, rA], pc, g));
        RecordJumps(steps, T("t_jump_self"), rA, rB, new KernelParams((uint)n, 0, 0, 0), g, JumpBatches(n), cJ);
        steps.Add(new(Bn("bn_label"), [rA, cb, bs], pc, gN));
        int rounds = Log2Ceil(N) + 2, inner = JumpBatches(N);
        steps.Add(Loop(cO, gN, 1));
        for (int r = 0; r < rounds; r++)
        {
            steps.Add(new(Bn("bn_cache"), [cb, bs, cc, sl], pc, 0, cO));
            steps.Add(new(Bn(EdgesKernel), [hk, cc, null, sl], pc with { Iters = pc.Iters | EdgeModeBits }, 0, cO));
            steps.Add(new(Bn("bn_hook"), [sl, cc, pA, cO], pc, 0, cO));
            steps.Add(Loop(cO, gN, 0, last: r == rounds - 1));     // no hook: done
            steps.Add(new(Bn("bn_mutual"), [pA, pB, mst], pc, 0, cO));
            RecordJumps(steps, Bn("bn_jump"), pB, pA, pc, gN, inner, cI, parent: cO);
            steps.Add(new(Bn("bn_update"), [pB, bs], pc, 0, cO));
        }
        if (mst is null) steps.Add(new(Bn("bn_final"), [hk, cb, bs, W], pc, g));
    }

    /// <summary>Borůvka rounds that hooked in the last recorded fill.</summary>
    public int RecordedFillRounds() => Math.Max(0, (int)Read(_gdCtl![1], 5)[4] - 1);

    /// <summary>Hooking rounds recorded for the components (0 = 2 ceil(log2 n)).
    /// The number of rounds depends on the map: 14 at 1024² and 16 at 4096²
    /// here, so the default leaves a margin of about 3.</summary>
    public int CompRoundBound;

    /// <summary>ComponentsBasins, recorded: batches of 2 hooking rounds (copy
    /// P to Q, hook into Q, jump back into P), so the labels end in
    /// <paramref name="P"/>.</summary>
    public void RecordComponents(List<GpuDevice.Step> steps, GpuBuffer W, GpuBuffer P, GpuBuffer Q, int log2W, GpuBuffer ctl)
    {
        int n = 1 << (2 * log2W);
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        uint g = Groups(n);
        int rounds = CompRoundBound > 0 ? CompRoundBound : 2 * Log2Ceil(n);
        int batches = (rounds + 1) / 2 + 1;
        steps.Add(new(Bn("cc_init"), [null, P], pc, g));
        steps.Add(Loop(ctl, g, 1));
        for (int b = 0; b < batches; b++)
        {
            for (int k = 0; k < 2; k++)
            {
                steps.Add(new(Pr("f_copy"), [P, Q], pc, 0, ctl));
                steps.Add(new(Bn("cc_hook"), [W, P, Q, ctl], pc, 0, ctl));
                steps.Add(new(Bn("cc_jump"), [Q, P, null, ctl], pc, 0, ctl));
            }
            steps.Add(Loop(ctl, g, 0, last: b == batches - 1));
        }
    }

    /// <summary>Batches that ran in a recorded loop (control word 4).</summary>
    public int BatchesRan(GpuBuffer ctl) => (int)Read(ctl, 5)[4];

    /// <summary>
    /// RunGpu, GPU-driven: the whole pipeline (Borůvka fill, active-tile
    /// distances, components, receivers, exits, roots, lake statistics,
    /// drainage area) in one submission. If a loop overflowed its bound, the
    /// host-driven pipeline (same methods) runs instead, in a fresh instance.
    /// Per-stage times are not available (NaN); DistPasses is the recorded
    /// bound of active-tile rounds.
    /// </summary>
    Result RunGpuDriven(int log2W, uint seed, uint octaves)
    {
        int w = 1 << log2W, n = w * w;
        uint g = Groups(n);
        var pc = new KernelParams((uint)n, octaves, seed, (uint)log2W);
        var pc0 = new KernelParams((uint)n, 0, 0, 0);
        var h = Temp(n); var hk = Temp(n); var W = Temp(n);
        var dA = Temp(n); var lA = Temp(n); var lB = Temp(n);
        var rcv = Temp(n); var eA = Temp(n); var eB = Temp(n);
        var rcv0 = Temp(n); var dummy = Temp(n); var rA = Temp(n); var rB = Temp(n);
        var stats = Temp(4L * n);
        GpuBuffer cC = Ctl(), cE = Ctl(), cR = Ctl();
        var st = new List<GpuDevice.Step> { ClearStatus(), new(Pr("f_height"), [h], pc, g), new(T("t_init"), [h, hk, W], pc, g) };
        RecordFillBasins(st, hk, W, log2W);
        st.Add(new(T("t_flat_init"), [W, dA, lA], pc, g));
        RecordDistBlocks(st, W, dA, log2W);
        RecordComponents(st, W, lA, lB, log2W, cC);
        st.Add(new(T("t_receiver"), [W, dA, rcv, eA], pc, g));
        RecordJumps(st, T("t_jump_self"), eA, eB, pc0, g, JumpBatches(n), cE);
        st.Add(new(Pr("f_receiver"), [h, rcv0, dummy], pc, g));
        st.Add(new(T("t_root_init"), [rcv0, rA], pc, g));
        RecordJumps(st, T("t_jump_self"), rA, rB, pc0, g, JumpBatches(n), cR);
        st.Add(Fill(stats, 4 * n, 0));
        st.Add(new(T("t_lake_count"), [W, lA, hk, stats], pc, g));
        st.Add(new(T("t_catchment"), [rA, lA, null, stats], pc, g));
        var area = RecordAccumulate(st, rcv, n);
        int recorded = st.Count;
        RunAll(st);
        if (!StatusOk())
        {
            using var host = new Depressions(_dev) { UseBasins = true, UseBlocks = true };
            var r = host.RunGpu(log2W, seed, octaves);
            GpuUs += host.GpuUs;
            r.Us = GpuUs;
            r.FellBack = true;
            r.Recorded = recorded;
            return r;
        }
        int w8 = TileRoundBound > 0 ? TileRoundBound : Math.Max(64, w / 8);
        var res = new Result
        {
            FillPasses = RecordedFillRounds(), DistPasses = w8, LabelPasses = 2 * BatchesRan(cC),
            ExitRounds = 4 * BatchesRan(cE), RootRounds = 4 * BatchesRan(cR), AccumRounds = BatchesRan(_acTemps![5]),
            Us = GpuUs, FillUs = double.NaN, DistUs = double.NaN, LabelUs = double.NaN, Recorded = recorded,
        };
        res.HeightBits = Read(h, n); res.W = Read(W, n); res.Dist = Read(dA, n); res.Label = Read(lA, n);
        res.Receiver = Read(rcv, n); res.Exit = Read(eA, n); res.Root = Read(rA, n); res.Area = Read(area, n);
        res.Stats = Read(stats, 4 * n);
        return res;
    }

    /// <summary>DistBlocks, recorded: a fixed number of active-tile rounds
    /// (<see cref="TileRoundBound"/>); bk_args already stops the dispatches
    /// when no tile is active.</summary>
    public void RecordDistBlocks(List<GpuDevice.Step> steps, GpuBuffer W, GpuBuffer dist, int log2W)
    {
        int n = 1 << (2 * log2W), w = 1 << log2W, tiles = (w / TS) * (w / TS);
        if (_bkTemps is null || _bkN != n)
        {
            _bkN = n;
            _bkTemps = [Temp(4L + 2 * tiles), Temp(4L + 2 * tiles), Temp(8)];
        }
        GpuBuffer cur = _bkTemps[0], nxt = _bkTemps[1], ctl = _bkTemps[2];
        var pc = new KernelParams((uint)n, 1, 0, (uint)log2W);
        steps.Add(Fill(cur, 4 + 2 * tiles, 0));
        steps.Add(Fill(nxt, 4 + 2 * tiles, 0));
        steps.Add(new(T("bk_seed"), [W, dist, null, cur], pc, Groups(n)));
        int bound = TileRoundBound > 0 ? TileRoundBound : Math.Max(64, w / 8);
        for (int round = 1; round <= bound; round++)
        {
            steps.Add(new(T("bk_args"), [null, nxt, cur, ctl], pc, 1));
            steps.Add(new(T("bk_relax"), [W, dist, cur, nxt], new KernelParams((uint)n, 1, (uint)round, (uint)log2W), 0, ctl));
            (cur, nxt) = (nxt, cur);
        }
        steps.Add(new(T("bk_args"), [null, nxt, cur, ctl], pc, 1));
        steps.Add(Loop(ctl, 0, 2));                                 // no tile may be left
    }

    GpuBuffer[]? _acTemps;
    int _acN;

    /// <summary>
    /// The compact buffer plan. The stages run one after the other, so the
    /// Borůvka scratch (13 N words) also holds what the later stages of a step
    /// need. The initial receiver chain lives in pA/pB, which the Borůvka
    /// rounds only write later. After the fill, the buffers are reused as
    /// follows:
    /// <list type="bullet">
    ///   <item>Cb: flat distance, then the accumulation pointers;</item>
    ///   <item>Cc: labels, then the second pointer buffer;</item>
    ///   <item>Sl: exits, then the first sum buffer;</item>
    ///   <item>PB: the second sum buffer, then the second triple buffer;</item>
    ///   <item>Bs: the drainage area;</item>
    ///   <item>PA: the first triple buffer.</item>
    /// </list>
    /// Allocate with <see cref="AllocScratch"/>.
    /// </summary>
    public sealed record SharedScratch(GpuBuffer Cb, GpuBuffer Bs, GpuBuffer Cc, GpuBuffer Sl, GpuBuffer PA, GpuBuffer PB);
    public SharedScratch? Scratch;

    public SharedScratch AllocScratch(int n)
    {
        long N = n + 1L;
        return Scratch = new(Temp(n), Temp(2 * N), Temp(2L * n), Temp(2 * N), Temp(3 * N), Temp(3 * N));
    }

    /// <summary>Accumulate, recorded (it already stops on the GPU; here with
    /// device-local control words armed by a kernel and reused buffers).</summary>
    public GpuBuffer RecordAccumulate(List<GpuDevice.Step> steps, GpuBuffer receivers, int n)
    {
        if (_acTemps is null || _acN != n)
        {
            _acN = n;
            _acTemps = Scratch is null ? [Temp(n), Temp(n), Temp(n), Temp(n), Temp(n), Ctl()]
                                       : [Scratch.Cb, Scratch.Cc, Scratch.Sl, Scratch.PB, Scratch.Bs, Ctl()];
        }
        GpuBuffer pA = _acTemps[0], pB = _acTemps[1], sA = _acTemps[2], sB = _acTemps[3], result = _acTemps[4], ctl = _acTemps[5];
        uint g = Groups(n);
        var pc = new KernelParams((uint)n, 0, 0, 0);
        steps.Add(Loop(ctl, g, 1));
        steps.Add(new(Pr("f_copy"), [receivers, pA], pc, g));
        steps.Add(Fill(sA, n, 1));
        var s0 = sA; var s1 = sB;
        for (long reach = 1; reach < n; reach <<= 1)
        {
            steps.Add(new(Pr("f_copy"), [sA, sB], pc, g, ctl));
            steps.Add(new(Pr("f_accum"), [pA, sA, sB], pc, g, ctl));
            steps.Add(new(Pr("f_jump_flag"), [pA, pB, null, ctl], pc, g, ctl));
            steps.Add(new(Pr("f_ctl"), [null, null, null, ctl], pc, 1));
            (sA, sB) = (sB, sA); (pA, pB) = (pB, pA);
        }
        steps.Add(new(Pr("f_pick"), [s0, s1, result, ctl], pc, g));
        return result;
    }

    /// <summary>The recorded steps in as few submissions as GpuDevice allows (one
    /// unless there are more than GpuDevice.MaxSteps).</summary>
    public void RunAll(List<GpuDevice.Step> steps)
    {
        for (int i = 0; i < steps.Count; i += GpuDevice.MaxSteps)
            GpuUs += _dev.RunSequence(steps.GetRange(i, Math.Min(GpuDevice.MaxSteps, steps.Count - i)));
        steps.Clear();
    }

    public bool StatusOk() => Read(Status, 1)[0] == 0;
}
