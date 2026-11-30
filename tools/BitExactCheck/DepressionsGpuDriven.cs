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
    /// without the host. W keys into <paramref name="W"/>.</summary>
    public void RecordFillBasins(List<GpuDevice.Step> steps, GpuBuffer hk, GpuBuffer W, int log2W)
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
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        uint g = Groups(n), gN = Groups(N);
        steps.Add(new(Bn("bn_rcv"), [hk, rA], pc, g));
        RecordJumps(steps, T("t_jump_self"), rA, rB, new KernelParams((uint)n, 0, 0, 0), g, JumpBatches(n), cJ);
        steps.Add(new(Bn("bn_label"), [rA, cb, bs], pc, gN));
        int rounds = Log2Ceil(N) + 2, inner = JumpBatches(N);
        steps.Add(Loop(cO, gN, 1));
        for (int r = 0; r < rounds; r++)
        {
            steps.Add(new(Bn("bn_cache"), [cb, bs, cc, sl], pc, 0, cO));
            steps.Add(new(Bn("bn_edges"), [hk, cc, null, sl], pc, 0, cO));
            steps.Add(new(Bn("bn_hook"), [sl, cc, pA, cO], pc, 0, cO));
            steps.Add(Loop(cO, gN, 0, last: r == rounds - 1));     // no hook: done
            steps.Add(new(Bn("bn_mutual"), [pA, pB, null], pc, 0, cO));
            RecordJumps(steps, Bn("bn_jump"), pB, pA, pc, gN, inner, cI, parent: cO);
            steps.Add(new(Bn("bn_update"), [pB, bs], pc, 0, cO));
        }
        steps.Add(new(Bn("bn_final"), [hk, cb, bs, W], pc, g));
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
