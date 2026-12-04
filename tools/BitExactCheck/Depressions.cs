using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Depression handling (shaders/terrain.slang) on the GPU, and a CPU reference
/// built from different algorithms: priority-flood for the filled surface,
/// breadth-first search for flat distances and components.
/// </summary>
public sealed partial class Depressions : IDisposable
{
    const int WG = 256, TS = 32;
    public const uint INF = 0xFFFFFFFFu;
    readonly GpuDevice _dev;
    readonly ulong _prim, _terr;
    readonly List<GpuBuffer> _temps = new();
    readonly GpuBuffer _ctl;
    ulong _basins;
    public double GpuUs;
    /// <summary>Fill by basin merging (Borůvka) and label by min-hooking
    /// (shaders/basins.slang) instead of tile relaxation; the device must have
    /// been opened with 64-bit buffer atomics.</summary>
    public bool UseBasins;
    /// <summary>Flat distance by a level-synchronous breadth-first search
    /// (shaders/basins.slang, fd_*) instead of tile relaxation.</summary>
    public bool UseFrontier;
    /// <summary>Flat distance by active tiles (terrain.slang, bk_*): the tile
    /// relaxation, but each round only on tiles whose halo changed.</summary>
    public bool UseBlocks;
    /// <summary>RunGpu records the whole pipeline GPU-driven (DepressionsGpuDriven.cs):
    /// Borůvka, active tiles, hooking, one submission.</summary>
    public bool GpuDriven;
    /// <summary>Kernel of the first breadth-first frontier: fd_init, or fd_init_f
    /// (only sources with an equal-W neighbour, aggregated per workgroup).</summary>
    public string FlatInitKernel = DefaultFlatInit;
    /// <summary>Process-wide defaults (--flat-init, --edges): run the other commands with a variant.</summary>
    public static string DefaultFlatInit = "fd_init", DefaultEdges = "bn_edges";
    public static uint DefaultEdgeBits;
    /// <summary>Basin-merging edge kernel: bn_edges, or bn_edges_pa (BX_PRUNE with
    /// atomic loads); <see cref="EdgeModeBits"/> is or-ed into its mode (8 = BX_PRUNE).</summary>
    public string EdgesKernel = DefaultEdges;
    public uint EdgeModeBits = DefaultEdgeBits;

    public Depressions(GpuDevice dev)
    {
        _dev = dev;
        _prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        _terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        _ctl = Temp(8, MemoryKind.Upload);
    }

    public void Dispose() { foreach (var b in _temps) b.Dispose(); _temps.Clear(); }

    ulong T(string e) => _dev.Pipeline(_terr, e);
    ulong Pr(string e) => _dev.Pipeline(_prim, e);
    ulong Bn(string e)
    {
        if (_basins == 0) _basins = _dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"basins.{Shaders.Pipeline}.spv")));
        return _dev.Pipeline(_basins, e);
    }
    static uint Groups(int n) => (uint)((n + WG - 1) / WG);

    public GpuBuffer Temp(long words, MemoryKind kind = MemoryKind.DeviceOnly)
    {
        var b = _dev.CreateBuffer((ulong)Math.Max(words, 1) * 4, kind);
        _temps.Add(b);
        return b;
    }

    public void Run(List<GpuDevice.Step> steps)
    {
        if (steps.Count == 0) return;
        GpuUs += _dev.RunSequence(steps);
        steps.Clear();
    }

    /// <summary>A device-local buffer with these words (through an upload buffer and f_copy).</summary>
    public GpuBuffer Upload(uint[] data)
    {
        var up = _dev.CreateBuffer((ulong)Math.Max(data.Length, 1) * 4, MemoryKind.Upload);
        data.CopyTo(up.AsSpan<uint>());
        var dst = Temp(data.Length);
        _dev.RunSequence([new(Pr("f_copy"), [up, dst], new KernelParams((uint)data.Length, 0, 0, 0), Groups(data.Length))]);
        up.Dispose();
        return dst;
    }

    public uint[] Read(GpuBuffer src, int words)
    {
        var r = Temp(words, MemoryKind.Readback);
        _dev.RunSequence([new(Pr("f_copy"), [src, r], new KernelParams((uint)words, 0, 0, 0), Groups(words))]);
        var data = r.AsSpan<uint>().ToArray();
        _temps.Remove(r);
        r.Dispose();
        return data;
    }

    public GpuDevice.Step Fill(GpuBuffer dst, int words, uint value) =>
        new(T("t_fill"), [null, dst], new KernelParams((uint)words, 0, value, 0), Groups(words));

    /// <summary>Tile relaxation passes until a whole batch changes nothing; returns the passes run.</summary>
    public int Relax(uint mode, GpuBuffer aux, ref GpuBuffer cur, ref GpuBuffer other, int log2W, int batch = 8)
    {
        int w = 1 << log2W, n = w * w;
        uint tiles = (uint)((w / TS) * (w / TS));
        var pc = new KernelParams((uint)n, mode, 0, (uint)log2W);
        int passes = 0;
        while (true)
        {
            _ctl.AsSpan<uint>()[3] = 0;
            var steps = new List<GpuDevice.Step>();
            for (int k = 0; k < batch; k++)
            {
                steps.Add(new(T("t_relax"), [aux, cur, other, _ctl], pc, tiles));
                (cur, other) = (other, cur);
            }
            Run(steps);
            passes += batch;
            if (_ctl.AsSpan<uint>()[3] == 0) return passes;
            if (passes > 1 << 20) throw new InvalidOperationException("relaxation did not converge");
        }
    }

    /// <summary>E := E∘E until stable; returns the rounds run.</summary>
    public int JumpSelf(ref GpuBuffer cur, ref GpuBuffer other, int n, int batch = 4)
    {
        var pc = new KernelParams((uint)n, 0, 0, 0);
        int rounds = 0;
        while (true)
        {
            _ctl.AsSpan<uint>()[3] = 0;
            var steps = new List<GpuDevice.Step>();
            for (int k = 0; k < batch; k++)
            {
                steps.Add(new(T("t_jump_self"), [cur, other, null, _ctl], pc, Groups(n)));
                (cur, other) = (other, cur);
            }
            Run(steps);
            rounds += batch;
            if (_ctl.AsSpan<uint>()[3] == 0) return rounds;
        }
    }

    /// <summary>Drainage area for given receivers (pointer jumping, GPU-side early exit).</summary>
    public GpuBuffer Accumulate(GpuBuffer receivers, int n, out int rounds)
    {
        var pA = Temp(n); var pB = Temp(n); var sA = Temp(n); var sB = Temp(n);
        uint g = Groups(n);
        var pc = new KernelParams((uint)n, 0, 0, 0);
        var ctl = Temp(8, MemoryKind.Upload);
        new uint[] { g, 1, 1, 0, 0, 0, 0, 0 }.CopyTo(ctl.AsSpan<uint>());
        var steps = new List<GpuDevice.Step>
        {
            new(Pr("f_copy"), [receivers, pA], pc, g),
            Fill(sA, n, 1),
        };
        var s0 = sA; var s1 = sB;
        for (long reach = 1; reach < n; reach <<= 1)
        {
            steps.Add(new(Pr("f_copy"), [sA, sB], pc, g, ctl));
            steps.Add(new(Pr("f_accum"), [pA, sA, sB], pc, g, ctl));
            steps.Add(new(Pr("f_jump_flag"), [pA, pB, null, ctl], pc, g, ctl));
            steps.Add(new(Pr("f_ctl"), [null, null, null, ctl], pc, 1));
            (sA, sB) = (sB, sA); (pA, pB) = (pB, pA);
        }
        var result = Temp(n);
        steps.Add(new(Pr("f_pick"), [s0, s1, result, ctl], pc, g));
        Run(steps);
        rounds = (int)ctl.AsSpan<uint>()[4];
        return result;
    }

    // ------------------------------------------------- basin merging (Borůvka)

    GpuBuffer[]? _bnTemps;
    int _bnN;

    /// <summary>W keys into <paramref name="W"/> by basin merging; returns the
    /// Borůvka rounds; <paramref name="jumps"/> = pointer-jumping rounds.</summary>
    /// <summary>Basin of every cell (O = count) and basin state (node, a) of the last FillBasins call.</summary>
    public GpuBuffer BasinOfCell => _bnTemps![2];
    public GpuBuffer BasinState => _bnTemps![3];

    /// <summary>With <paramref name="mst"/> set, runs Borůvka on the raw saddle keys
    /// max(h(u), h(v)) instead and appends the spanning-tree edges to it (W is not written).
    /// <paramref name="edgeKeys"/> (4 per cell) and <paramref name="outlets"/> (outlet
    /// level per cell, INF = none) select the library's BX_EDGE_KEYS and BX_OUTLETS.</summary>
    public int FillBasins(GpuBuffer hk, GpuBuffer W, int log2W, out int jumps, GpuBuffer? mst = null,
                          GpuBuffer? edgeKeys = null, GpuBuffer? outlets = null)
    {
        int n = 1 << (2 * log2W), N = n + 1;
        if (_bnTemps is null || _bnN != n)
        {
            _bnN = n;
            _bnTemps = [Temp(n), Temp(n), Temp(n), Temp(2L * N), Temp(2L * n), Temp(2L * N), Temp(3L * N), Temp(2L * N)];
        }
        var t = _bnTemps;
        GpuBuffer rA = t[0], rB = t[1], cb = t[2], bs = t[3], cc = t[4], sl = t[5], pA = t[6], pB = t[7];
        uint mode = (mst is null ? 0u : 1u) | (edgeKeys is null ? 0u : 2u) | (outlets is null ? 0u : 4u);
        var pc = new KernelParams((uint)n, mode, 0, (uint)log2W);
        uint g = Groups(n), gN = Groups(N);
        jumps = 0;
        if (edgeKeys is null)
        {
            Run([new(Bn("bn_rcv"), [hk, rA], pc, g)]);
            jumps = JumpSelf(ref rA, ref rB, n);
        }
        var steps = new List<GpuDevice.Step> { new(Bn("bn_label"), [rA, cb, bs], pc, gN) };
        int rounds = 0;
        while (true)
        {
            _ctl.AsSpan<uint>()[3] = 0;
            steps.Add(new(Bn("bn_cache"), [cb, bs, cc, sl], pc, gN));
            steps.Add(new(Bn(EdgesKernel), [edgeKeys ?? hk, cc, outlets, sl], new KernelParams((uint)n, mode | EdgeModeBits, 0, (uint)log2W), g));
            steps.Add(new(Bn("bn_hook"), [sl, cc, pA, _ctl], pc, gN));
            Run(steps);
            if (_ctl.AsSpan<uint>()[3] == 0) break;
            rounds++;
            GpuBuffer cur = pB, other = pA;
            steps.Add(new(Bn("bn_mutual"), [pA, pB, mst], pc, gN));
            while (true)
            {
                _ctl.AsSpan<uint>()[3] = 0;
                for (int k = 0; k < 4; k++)
                {
                    steps.Add(new(Bn("bn_jump"), [cur, other, null, _ctl], pc, gN));
                    (cur, other) = (other, cur);
                }
                Run(steps);
                jumps += 4;
                if (_ctl.AsSpan<uint>()[3] == 0) break;
            }
            steps.Add(new(Bn("bn_update"), [cur, bs], pc, gN));   // runs with the next round's first batch
            if (rounds > 64) throw new InvalidOperationException("basin merging did not finish");
        }
        if (mst is null) Run([new(Bn("bn_final"), [hk, cb, bs, W], pc, g)]);
        return rounds;
    }

    GpuBuffer[]? _fdTemps;
    int _fdN;

    /// <summary>Flat distances into <paramref name="dist"/> by breadth-first search over
    /// equal-W cells; returns the number of levels (largest distance + 1).</summary>
    public int DistFrontier(GpuBuffer W, GpuBuffer dist, int log2W, int batch = 64)
    {
        int n = 1 << (2 * log2W);
        if (_fdTemps is null || _fdN != n)
        {
            _fdN = n;
            _fdTemps = [Temp(n + 4L), Temp(n + 4L), Temp(8, MemoryKind.Upload)];
        }
        GpuBuffer cur = _fdTemps[0], nxt = _fdTemps[1], ctl = _fdTemps[2];
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        var steps = new List<GpuDevice.Step> { Fill(cur, 1, 0), new(Bn(FlatInitKernel), [W, dist, cur], pc, Groups(n)) };
        int level = 0;
        while (true)
        {
            for (int k = 0; k < batch; k++)
            {
                steps.Add(new(Bn("fd_args"), [null, nxt, cur, ctl], pc, 1));
                steps.Add(new(Bn("fd_expand"), [W, dist, cur, nxt], new KernelParams((uint)n, 0, (uint)level, (uint)log2W), 0, ctl));
                (cur, nxt) = (nxt, cur);
                level++;
            }
            steps.Add(new(Bn("fd_args"), [null, nxt, cur, ctl], pc, 1));
            Run(steps);
            if (ctl.AsSpan<uint>()[0] == 0) break;
            if (level > n) throw new InvalidOperationException("breadth-first search did not finish");
        }
        // Levels actually used: the frontier of the last levels was empty; find the
        // largest distance on the host side is not needed, report the batch bound.
        return level;
    }

    GpuBuffer[]? _bkTemps;
    int _bkN;

    /// <summary>Flat distances into <paramref name="dist"/> by active tiles; returns the rounds run.</summary>
    public int DistBlocks(GpuBuffer W, GpuBuffer dist, int log2W, int batch = 16)
    {
        int n = 1 << (2 * log2W), w = 1 << log2W, tiles = (w / TS) * (w / TS);
        if (_bkTemps is null || _bkN != n)
        {
            _bkN = n;
            _bkTemps = [Temp(4L + 2 * tiles), Temp(4L + 2 * tiles), Temp(8, MemoryKind.Upload)];
        }
        GpuBuffer cur = _bkTemps[0], nxt = _bkTemps[1], ctl = _bkTemps[2];
        var pc = new KernelParams((uint)n, 1, 0, (uint)log2W);
        var steps = new List<GpuDevice.Step>
        {
            Fill(cur, 4 + 2 * tiles, 0), Fill(nxt, 4 + 2 * tiles, 0),
            new(T("bk_seed"), [W, dist, null, cur], pc, Groups(n)),
        };
        int round = 1;
        while (true)
        {
            for (int k = 0; k < batch; k++)
            {
                steps.Add(new(T("bk_args"), [null, nxt, cur, ctl], pc, 1));
                steps.Add(new(T("bk_relax"), [W, dist, cur, nxt], new KernelParams((uint)n, 1, (uint)round, (uint)log2W), 0, ctl));
                (cur, nxt) = (nxt, cur);
                round++;
            }
            steps.Add(new(T("bk_args"), [null, nxt, cur, ctl], pc, 1));
            Run(steps);
            if (ctl.AsSpan<uint>()[0] == 0) break;
            if (round > 1 << 20) throw new InvalidOperationException("active tiles did not finish");
        }
        return round - 1;
    }

    /// <summary>Equal-W components labelled by their smallest index, by min-hooking.</summary>
    public int ComponentsBasins(GpuBuffer W, GpuBuffer P, GpuBuffer Q, int log2W)
    {
        int n = 1 << (2 * log2W);
        var pc = new KernelParams((uint)n, 0, 0, (uint)log2W);
        uint g = Groups(n);
        var steps = new List<GpuDevice.Step> { new(Bn("cc_init"), [null, P], pc, g) };
        int rounds = 0;
        while (true)
        {
            _ctl.AsSpan<uint>()[3] = 0;
            for (int k = 0; k < 2; k++)
            {
                steps.Add(new(Pr("f_copy"), [P, Q], pc, g));
                steps.Add(new(Bn("cc_hook"), [W, P, Q, _ctl], pc, g));
                steps.Add(new(Bn("cc_jump"), [Q, P, null, _ctl], pc, g));
            }
            Run(steps);
            rounds += 2;
            if (_ctl.AsSpan<uint>()[3] == 0) return rounds;
            if (rounds > 1 << 16) throw new InvalidOperationException("components did not converge");
        }
    }

    // ------------------------------------------------------------------ result

    public sealed class Result
    {
        public uint[] HeightBits = [], W = [], Dist = [], Label = [], Receiver = [], Exit = [], Root = [], Area = [], Stats = [];
        public int FillPasses, DistPasses, LabelPasses, ExitRounds, RootRounds, AccumRounds;
        public double Us, FillUs, DistUs, LabelUs;
        public bool FellBack;
        public int Recorded;
    }

    public Result RunGpu(int log2W, uint seed, uint octaves)
    {
        if (GpuDriven) return RunGpuDriven(log2W, seed, octaves);
        int w = 1 << log2W, n = w * w;
        uint g = Groups(n);
        var pc = new KernelParams((uint)n, octaves, seed, (uint)log2W);
        var h = Temp(n); var hk = Temp(n);
        var wA = Temp(n); var wB = Temp(n);
        Run([new(Pr("f_height"), [h], pc, g), new(T("t_init"), [h, hk, wA], pc, g)]);
        var res = new Result();
        double t0 = GpuUs;
        // With basins: FillPasses = Borůvka rounds, LabelPasses = hooking rounds.
        if (UseBasins) res.FillPasses = FillBasins(hk, wA, log2W, out _);
        else res.FillPasses = Relax(0, hk, ref wA, ref wB, log2W);
        var W = wA;
        res.FillUs = GpuUs - t0;

        var dA = Temp(n); var dB = Temp(n); var lA = Temp(n); var lB = Temp(n);
        Run([new(T("t_flat_init"), [W, dA, lA], pc, g)]);
        t0 = GpuUs;
        // With the frontier: DistPasses = breadth-first levels run (in batches of 64).
        if (UseBlocks) res.DistPasses = DistBlocks(W, dA, log2W);
        else if (UseFrontier) res.DistPasses = DistFrontier(W, dA, log2W);
        else res.DistPasses = Relax(1, W, ref dA, ref dB, log2W);
        res.DistUs = GpuUs - t0;
        t0 = GpuUs;
        if (UseBasins) res.LabelPasses = ComponentsBasins(W, lA, lB, log2W);
        else res.LabelPasses = Relax(2, W, ref lA, ref lB, log2W);
        res.LabelUs = GpuUs - t0;

        var rcv = Temp(n); var eA = Temp(n); var eB = Temp(n);
        Run([new(T("t_receiver"), [W, dA, rcv, eA], pc, g)]);
        res.ExitRounds = JumpSelf(ref eA, ref eB, n);

        // Original D8 receivers and their roots (pits or edge outlets).
        var rcv0 = Temp(n); var dummy = Temp(n); var rA = Temp(n); var rB = Temp(n);
        Run([new(Pr("f_receiver"), [h, rcv0, dummy], pc, g), new(T("t_root_init"), [rcv0, rA], pc, g)]);
        res.RootRounds = JumpSelf(ref rA, ref rB, n);

        var stats = Temp(4L * n);
        Run([Fill(stats, 4 * n, 0),
             new(T("t_lake_count"), [W, lA, hk, stats], pc, g),
             new(T("t_catchment"), [rA, lA, null, stats], pc, g)]);

        var area = Accumulate(rcv, n, out res.AccumRounds);
        res.Us = GpuUs;
        res.HeightBits = Read(h, n); res.W = Read(W, n); res.Dist = Read(dA, n); res.Label = Read(lA, n);
        res.Receiver = Read(rcv, n); res.Exit = Read(eA, n); res.Root = Read(rA, n); res.Area = Read(area, n);
        res.Stats = Read(stats, 4 * n);
        return res;
    }

    // --------------------------------------------------------------- CPU side

    public static uint Key(uint bits) => bits ^ ((bits & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0x80000000u);
    public static uint Unkey(uint k) => k ^ ((k & 0x80000000u) != 0 ? 0x80000000u : 0xFFFFFFFFu);
    static readonly int[] Dx = [1, -1, 0, 0, 1, -1, 1, -1];
    static readonly int[] Dy = [0, 0, 1, -1, 1, 1, -1, -1];

    public static float[] HeightsCpu(int log2W, uint seed, uint octaves)
    {
        int w = 1 << log2W;
        var h = new float[w * w];
        Parallel.For(0, w, y =>
        {
            for (int x = 0; x < w; x++)
                h[y * w + x] = FixedNoise.Fbm3Q(x >> 6, y >> 6, 0, (uint)(x & 63) << 10, (uint)(y & 63) << 10, 0, seed, octaves);
        });
        return h;
    }

    /// <summary>Priority-flood (Barnes et al. 2014): the minimal depression-free surface.</summary>
    public static uint[] PriorityFlood(uint[] hk, int w)
    {
        int n = w * w;
        var W = new uint[n];
        var done = new bool[n];
        var pq = new PriorityQueue<int, uint>();
        for (int i = 0; i < n; i++)
        {
            int x = i % w, y = i / w;
            if (x == 0 || y == 0 || x == w - 1 || y == w - 1) { W[i] = hk[i]; done[i] = true; pq.Enqueue(i, hk[i]); }
        }
        while (pq.TryDequeue(out int c, out uint wc))
        {
            int x = c % w, y = c / w;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                int j = ny * w + nx;
                if (done[j]) continue;
                done[j] = true;
                W[j] = Math.Max(hk[j], wc);
                pq.Enqueue(j, W[j]);
            }
        }
        return W;
    }

    public static Result RunCpu(int log2W, uint seed, uint octaves, float[]? heights = null)
    {
        int w = 1 << log2W, n = w * w;
        var sw = Stopwatch.StartNew();
        var h = heights ?? HeightsCpu(log2W, seed, octaves);
        var res = new Result { HeightBits = h.Select(BitConverter.SingleToUInt32Bits).ToArray() };
        var hk = res.HeightBits.Select(Key).ToArray();
        var W = PriorityFlood(hk, w);
        res.W = W;
        bool Edge(int i) { int x = i % w, y = i / w; return x == 0 || y == 0 || x == w - 1 || y == w - 1; }
        IEnumerable<int> Nb(int i)
        {
            int x = i % w, y = i / w;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx >= 0 && ny >= 0 && nx < w && ny < w) yield return ny * w + nx;
            }
        }

        // Flat distances: multi-source BFS from drain cells over equal W.
        var dist = Enumerable.Repeat(INF, n).ToArray();
        var order = new int[n];
        int head = 0, tail = 0;
        for (int i = 0; i < n; i++)
            if (Edge(i) || Nb(i).Any(j => W[j] < W[i])) { dist[i] = 0; order[tail++] = i; }
        while (head < tail)
        {
            int c = order[head++];
            foreach (int j in Nb(c))
                if (W[j] == W[c] && dist[j] == INF) { dist[j] = dist[c] + 1; order[tail++] = j; }
        }
        res.Dist = dist;

        // Components of equal W, labelled by their smallest index.
        var label = Enumerable.Repeat(INF, n).ToArray();
        var stack = new Stack<int>();
        for (int i = 0; i < n; i++)
        {
            if (label[i] != INF) continue;
            label[i] = (uint)i; stack.Push(i);
            while (stack.Count > 0)
            {
                int c = stack.Pop();
                foreach (int j in Nb(c))
                    if (W[j] == W[i] && label[j] == INF) { label[j] = (uint)i; stack.Push(j); }
            }
        }
        res.Label = label;

        // Receivers on the filled surface.
        float diag = BitConverter.UInt32BitsToSingle(0x3F3504F3u);
        var rcv = new uint[n];
        Parallel.For(0, n, i =>
        {
            int x = i % w, y = i / w;
            float hc = BitConverter.UInt32BitsToSingle(Unkey(W[i]));
            float best = 0;
            uint r = (uint)n, flat = (uint)n;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                int j = ny * w + nx;
                if (W[j] < W[i])
                {
                    float drop = FixedNoise.Ftz(hc - BitConverter.UInt32BitsToSingle(Unkey(W[j])));
                    if (k >= 4) drop = FixedNoise.Ftz(drop * diag);
                    if (drop > best || r == n) { best = drop; r = (uint)j; }
                }
                else if (W[j] == W[i] && flat == n && dist[i] != 0 && dist[j] == dist[i] - 1)
                    flat = (uint)j;
            }
            if (r == n && dist[i] != 0) r = flat;
            rcv[i] = r;
        });
        res.Receiver = rcv;

        // Exit cell of every cell's flat, in BFS order (drains first).
        var exit = new uint[n];
        for (int t = 0; t < tail; t++) { int c = order[t]; exit[c] = dist[c] == 0 ? (uint)c : exit[rcv[c]]; }
        res.Exit = exit;

        // Roots of the original D8 receivers.
        var flow = new uint[n];
        Parallel.For(0, n, i =>
        {
            int x = i % w, y = i / w;
            float hc = h[i], best = 0;
            uint r = (uint)n;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k], ny = y + Dy[k];
                if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                int j = ny * w + nx;
                float drop = hc - h[j];
                if (k >= 4) drop = drop * diag;
                if (drop > best) { best = drop; r = (uint)j; }
            }
            flow[i] = r;
        });
        var root = Enumerable.Repeat(INF, n).ToArray();
        var path = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int c = i;
            path.Clear();
            while (root[c] == INF && flow[c] != n) { path.Add(c); c = (int)flow[c]; }
            uint r = root[c] != INF ? root[c] : (uint)c;
            root[c] = r;
            foreach (int p in path) root[p] = r;
        }
        res.Root = root;

        var stats = new uint[4L * n];
        for (int i = 0; i < n; i++)
        {
            stats[4 * label[i] + 1]++;
            if (W[i] > hk[i]) stats[4 * label[i]]++;
        }
        for (int i = 0; i < n; i++)
        {
            uint l = label[root[i]];
            if (stats[4 * l] != 0) stats[4 * l + 2]++;
        }
        res.Stats = stats;

        // Drainage area, donors first.
        var area = new uint[n];
        var indeg = new int[n];
        for (int i = 0; i < n; i++) { area[i] = 1; if (rcv[i] != n) indeg[rcv[i]]++; }
        var q = new int[n];
        head = 0; tail = 0;
        for (int i = 0; i < n; i++) if (indeg[i] == 0) q[tail++] = i;
        while (head < tail)
        {
            int i = q[head++];
            uint r = rcv[i];
            if (r == n) continue;
            area[r] += area[i];
            if (--indeg[r] == 0) q[tail++] = (int)r;
        }
        res.Area = area;
        res.Us = sw.Elapsed.TotalMilliseconds * 1000;
        return res;
    }

    // ------------------------------------------------------------------ report

    static int Same(uint[] a, uint[] b) { int s = 0; for (int i = 0; i < a.Length; i++) if (a[i] == b[i]) s++; return s; }

    public static string Report(GpuDevice dev, Action<string> log, IReadOnlyDictionary<int, Result> cpuCache, int[]? methods = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var (lg, cpu) in cpuCache)
            foreach (int method in methods ?? [0])
            {
                // 0: relaxation everywhere; 1: basins + hooking; 2: basins + hooking + frontier BFS;
                // 3: basins + hooking + active tiles; 4: as 3, GPU-driven (one submission)
                bool basins = method >= 1;
                int n = 1 << (2 * lg);
                log($"  depressions {1 << lg}² on {dev.Info.Name}, method {method}");
                using var d = new Depressions(dev) { UseBasins = basins, UseFrontier = method == 2, UseBlocks = method >= 3, GpuDriven = method == 4 };
                var g = d.RunGpu(lg, 0xF10Au, 8);
                string Cell(uint[] a, uint[] b) => Same(a, b) == a.Length ? "=" : $"{Same(a, b)}/{a.Length}";
                string cmp = string.Join(" / ", new[] { Cell(g.HeightBits, cpu.HeightBits), Cell(g.W, cpu.W), Cell(g.Dist, cpu.Dist), Cell(g.Label, cpu.Label),
                    Cell(g.Receiver, cpu.Receiver), Cell(g.Exit, cpu.Exit), Cell(g.Root, cpu.Root), Cell(g.Area, cpu.Area), Cell(g.Stats, cpu.Stats) });
                Check.Expect(cmp.Split(" / ").All(x => x == "="), $"depressions {1 << lg}² method {method} on {dev.Info.Name}: differs from the CPU");
                string mname = method switch { 0 => "relaxation / relaxation / relaxation", 1 => "Borůvka / relaxation / hooking", 2 => "Borůvka / BFS frontier / hooking", 3 => "Borůvka / active tiles / hooking", _ => $"GPU-driven: Borůvka / active tiles / hooking, 1 submission, {g.Recorded} steps{(g.FellBack ? ", FELL BACK" : "")}; dist = recorded bound" };
                sb.AppendLine($"| {1 << lg}² | {mname} | {cmp} | {g.Us / 1000:F1} ({g.FillUs / 1000:F1} / {g.DistUs / 1000:F1} / {g.LabelUs / 1000:F1}) | {g.FillPasses} / {g.DistPasses} / {g.LabelPasses}, {g.ExitRounds} / {g.RootRounds} / {g.AccumRounds} | {LakeSummary(cpu, n)} |");
            }
        return sb.ToString();
    }

    public static string LakeSummary(Result r, int n)
    {
        int lakes = 0; long submerged = 0; uint biggest = 0, biggestCatch = 0; uint maxArea = 0;
        for (int l = 0; l < n; l++)
        {
            uint s = r.Stats[4 * l];
            if (s == 0) continue;
            lakes++; submerged += s;
            if (s > biggest) { biggest = s; biggestCatch = r.Stats[4 * l + 2]; }
        }
        foreach (var a in r.Area) maxArea = Math.Max(maxArea, a);
        return $"{lakes} lakes, {submerged} lake cells, largest {biggest} cells (catchment {biggestCatch}); largest drainage area {maxArea}";
    }
}
