using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BitExact.Cpu;
using BitExact.Vulkan;
using static BitExact.Vulkan.Vk;

namespace BitExactCheck;

/// <summary>
/// GPU &lt;-&gt; CPU communication: copy latency and bandwidth by memory type and
/// queue, fixed costs of a submission, overlap of copies with compute,
/// interference of background compute with a frame-like load, a resident
/// pipeline against per-step readback, stitching on the GPU against a CPU
/// round trip, memory per cell, point queries. GPU times come from
/// timestamps; host-side times are wall clock (median of repetitions; a series
/// whose 90th percentile is more than twice its median is measured once more,
/// marked †).
/// </summary>
public static unsafe class Transfer
{
    const int WG = 256;
    static uint Groups(long n) => (uint)((n + WG - 1) / WG);
    static readonly long[] Sizes = [4L << 10, 16L << 10, 64L << 10, 256L << 10, 1L << 20, 4L << 20, 16L << 20, 64L << 20, 256L << 20];
    static string Sz(long b) => b >= 1L << 30 ? $"{b >> 30} GB" : b >= 1 << 20 ? $"{b >> 20} MB" : $"{b >> 10} KB";
    static double Med(IReadOnlyCollection<double> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }
    static double Pct(IReadOnlyCollection<double> v, double p) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[Math.Min(a.Length - 1, (int)(p * a.Length))]; }
    static string F(double v) => double.IsNaN(v) ? "–" : v >= 100 ? $"{v:F0}" : v >= 10 ? $"{v:F1}" : $"{v:F2}";
    static string GBs(long bytes, double us) => double.IsNaN(us) || us <= 0 ? "–" : $"{bytes / us / 1000:F1}";

    /// <summary>Wall-clock series with the outlier rule: if p90 &gt; 2 × median, measure once more and mark it.</summary>
    static (double Median, bool Rerun) Wall(int reps, Func<double> once)
    {
        var a = new List<double>();
        for (int i = 0; i < reps; i++) a.Add(once());
        if (Pct(a, 0.9) <= 2 * Med(a)) return (Med(a), false);
        var b = new List<double>();
        for (int i = 0; i < reps; i++) b.Add(once());
        return (Med(b), true);
    }
    static string W((double Median, bool Rerun) w) => F(w.Median) + (w.Rerun ? " †" : "");

    static double Us(Stopwatch sw) => sw.Elapsed.TotalMicroseconds;

    // ------------------------------------------------------------ memory types

    public sealed record Mem(int D, int HV, int HVC, int DV, string Note);

    public static Mem Types(GpuDevice dev)
    {
        int Find(Func<uint, bool> ok, Func<int, ulong>? rank = null)
        {
            var c = Enumerable.Range(0, dev.MemoryTypeCount).Where(i => ok(dev.MemoryTypeInfo(i).Flags)).ToList();
            if (c.Count == 0) return -1;
            return rank is null ? c[0] : c.OrderByDescending(rank).First();
        }
        ulong HeapOf(int t) => t < 0 ? 0 : dev.HeapInfo(dev.MemoryTypeInfo(t).Heap).Size;
        int d = Find(f => (f & MEM_DEVICE_LOCAL) != 0 && (f & MEM_HOST_VISIBLE) == 0, HeapOf);
        if (d < 0) d = Find(f => (f & MEM_DEVICE_LOCAL) != 0, HeapOf);
        int hv = Find(f => (f & (MEM_HOST_VISIBLE | MEM_HOST_COHERENT)) == (MEM_HOST_VISIBLE | MEM_HOST_COHERENT) && (f & (MEM_DEVICE_LOCAL | MEM_HOST_CACHED)) == 0);
        int hvc = Find(f => (f & (MEM_HOST_VISIBLE | MEM_HOST_COHERENT | MEM_HOST_CACHED)) == (MEM_HOST_VISIBLE | MEM_HOST_COHERENT | MEM_HOST_CACHED) && (f & MEM_DEVICE_LOCAL) == 0);
        int dv = Find(f => (f & (MEM_DEVICE_LOCAL | MEM_HOST_VISIBLE | MEM_HOST_COHERENT)) == (MEM_DEVICE_LOCAL | MEM_HOST_VISIBLE | MEM_HOST_COHERENT), HeapOf);
        string note;
        ulong dvHeap = HeapOf(dv), dHeap = HeapOf(d);
        if (dev.Info.DeviceType == "integrated")
            note = $"integrated GPU: device-local memory is carved out of system RAM; device-local host-visible heap {Sz((long)dvHeap)}";
        else if (dv < 0) note = "no device-local host-visible memory";
        else if (dvHeap > (300UL << 20) && dvHeap * 10 >= dHeap * 9)
            note = $"resizable BAR on: device-local host-visible heap {Sz((long)dvHeap)} (VRAM heap {Sz((long)dHeap)})";
        else note = $"resizable BAR off: device-local host-visible window {Sz((long)dvHeap)} (VRAM heap {Sz((long)dHeap)})";
        return new(d, hv, hvc, dv, note);
    }

    static string Flags(uint f) => (f & MEM_DEVICE_LOCAL) != 0 ? "device-local" + ((f & MEM_HOST_VISIBLE) != 0 ? ", host-visible" + ((f & MEM_HOST_CACHED) != 0 ? ", cached" : "") : "")
        : (f & MEM_HOST_VISIBLE) != 0 ? "host-visible" + ((f & MEM_HOST_CACHED) != 0 ? ", cached" : ", uncached (write-combined)") : "none";

    public static string Facts(GpuDevice dev)
    {
        var sb = new StringBuilder();
        var m = Types(dev);
        sb.AppendLine($"- queues: {dev.QueueFamilies}; opened: {string.Join(", ", dev.LaneNames)}");
        sb.AppendLine($"- memory: {dev.MemoryLayout}");
        sb.AppendLine($"- {m.Note}");
        string T(int t) => t < 0 ? "none" : $"type {t} ({Flags(dev.MemoryTypeInfo(t).Flags)}, heap {dev.MemoryTypeInfo(t).Heap})";
        sb.AppendLine($"- D = {T(m.D)}; HV = {T(m.HV)}; HVC = {T(m.HVC)}; DV = {T(m.DV)}");
        return sb.ToString();
    }

    // ------------------------------------------------------------ helpers

    static double GpuCopy(GpuLane lane, GpuBuffer src, GpuBuffer dst, long size)
    {
        lane.Begin(0);
        lane.Stamp(true);
        lane.Copy(src, dst, (ulong)size);
        lane.Stamp();
        lane.Barrier();
        lane.End();
        lane.Submit(signal: false);
        lane.Wait(0);
        var t = lane.Stamps(0, 2);
        return t.Length == 2 ? t[1] - t[0] : double.NaN;
    }

    static void Copy(void* src, void* dst, long size) => Buffer.MemoryCopy(src, dst, size, size);

    static int Reps(long size) => (int)Math.Clamp((64L << 20) / size, 3, 20);

    // ------------------------------------------------------------ 1. copies

    public static string Copies(GpuDevice dev, Action<string> log)
    {
        var sb = new StringBuilder();
        var m = Types(dev);
        long max = Sizes[^1];
        var D = dev.CreateBufferOfType((ulong)max, m.D)!;
        var D2 = dev.CreateBufferOfType((ulong)max, m.D)!;
        var HV = m.HV >= 0 ? dev.CreateBufferOfType((ulong)max, m.HV) : null;
        var HVC = m.HVC >= 0 ? dev.CreateBufferOfType((ulong)max, m.HVC) : null;
        GpuBuffer? DV = null;
        long dvMax = 0;
        if (m.DV >= 0)
            foreach (long s in Sizes.Reverse())
                if ((DV = dev.CreateBufferOfType((ulong)s, m.DV)) != null) { dvMax = s; break; }
        byte* host = (byte*)NativeMemory.AlignedAlloc((nuint)max, 4096);
        byte* host2 = (byte*)NativeMemory.AlignedAlloc((nuint)max, 4096);
        for (long i = 0; i < max; i += 8) *(ulong*)(host + i) = (ulong)i * 0x9E3779B97F4A7C15UL;
        new Span<byte>(host2, (int)max).Clear();
        var lanes = dev.LaneNames.Where(n => n != "main-2").Select(n => dev.Lane(n)).ToList();
        try
        {
            // GPU copy time by queue (timestamps).
            sb.AppendLine("GPU copy time by queue (µs, timestamps; median). up = HV → D (staging upload), down = D → HVC (readback into cached memory), down-uc = D → HV (uncached), D→D = within VRAM:");
            sb.AppendLine();
            var cols = new List<(string Name, Func<GpuLane, long, double> Run)>();
            if (HV != null) cols.Add(("up", (l, s) => GpuCopy(l, HV, D, s)));
            if (HVC != null) cols.Add(("down", (l, s) => GpuCopy(l, D, HVC, s)));
            if (HV != null) cols.Add(("down-uc", (l, s) => GpuCopy(l, D, HV, s)));
            if (DV != null) cols.Add(("up from DV", (l, s) => s <= dvMax ? GpuCopy(l, DV, D, s) : double.NaN));
            var header = new List<string>();
            foreach (var l in lanes) foreach (var c in cols) header.Add($"{c.Name} {l.Name}");
            header.Add("D→D main");
            sb.AppendLine("| size | " + string.Join(" | ", header) + " |");
            sb.AppendLine("|---|" + string.Concat(Enumerable.Repeat("---|", header.Count)));
            var big = new Dictionary<string, double>();
            foreach (long s in Sizes)
            {
                log($"  copies {Sz(s)} on {dev.Info.Name}");
                var row = new List<string>();
                foreach (var l in lanes)
                    foreach (var c in cols)
                    {
                        if (l.TimestampBits == 0) { row.Add("no timestamps"); continue; }
                        var t = new List<double>();
                        for (int r = 0; r < Reps(s); r++) t.Add(c.Run(l, s));
                        double med = Med(t);
                        row.Add(F(med));
                        if (s == max || (c.Name == "up from DV" && s == dvMax)) big[$"{c.Name} {l.Name}"] = med;
                    }
                var dd = new List<double>();
                for (int r = 0; r < Reps(s); r++) dd.Add(GpuCopy(lanes[0], D, D2, s));
                row.Add(F(Med(dd)));
                if (s == max) big["D→D main"] = Med(dd);
                sb.AppendLine($"| {Sz(s)} | " + string.Join(" | ", row) + " |");
            }
            sb.AppendLine();
            sb.AppendLine("Bandwidth at the largest size (GB/s): " + string.Join("; ", big.Select(kv => $"{kv.Key} {GBs(kv.Key.StartsWith("up from DV") ? dvMax : max, kv.Value)}")));
            sb.AppendLine();

            // Host side (wall clock).
            sb.AppendLine("Host side (µs, wall clock, median): memcpy into / out of mapped memory.");
            sb.AppendLine();
            sb.AppendLine("| size | into HV (write-combined) | out of HVC (cached) | out of HV (uncached) | into DV (BAR) | out of DV (BAR, ≤ 16 MB) | pageable → pageable (reference) |");
            sb.AppendLine("|---|---|---|---|---|---|---|");
            foreach (long s in Sizes)
            {
                string M(GpuBuffer? b, bool into, long limit = long.MaxValue)
                {
                    if (b is null || s > limit || (ulong)s > b.Size) return "–";
                    return W(Wall(Reps(s), () => { var sw = Stopwatch.StartNew(); if (into) Copy(host, b.Mapped, s); else Copy(b.Mapped, host2, s); return Us(sw); }));
                }
                string P = W(Wall(Reps(s), () => { var sw = Stopwatch.StartNew(); Copy(host, host2, s); return Us(sw); }));
                sb.AppendLine($"| {Sz(s)} | {M(HV, true)} | {M(HVC, false)} | {M(HV, false, 16L << 20)} | {M(DV, true, dvMax)} | {M(DV, false, Math.Min(dvMax, 16L << 20))} | {P} |");
            }
            sb.AppendLine();

            // End to end (wall clock): host data to device-local and back.
            var tl = lanes.FirstOrDefault(l => l.Name == "transfer") ?? lanes[0];
            var ml = lanes[0];
            sb.AppendLine($"End to end (µs, wall clock, median): upload = memcpy into HV + record + submit + copy to D + fence wait; readback = record + submit + copy D → HVC + fence wait + memcpy out; direct = memcpy into DV only (the GPU can read it in place).");
            sb.AppendLine();
            sb.AppendLine($"| size | upload via {tl.Name} | upload via {ml.Name} | upload direct to DV | readback via {tl.Name} | readback via {ml.Name} |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (long s in Sizes)
            {
                string Up(GpuLane l) => HV is null ? "–" : W(Wall(Reps(s), () =>
                {
                    var sw = Stopwatch.StartNew();
                    Copy(host, HV.Mapped, s);
                    l.Begin(0); l.Copy(HV, D, (ulong)s); l.Barrier(); l.End(); l.Submit(signal: false); l.Wait(0);
                    return Us(sw);
                }));
                string Down(GpuLane l) => HVC is null ? "–" : W(Wall(Reps(s), () =>
                {
                    var sw = Stopwatch.StartNew();
                    l.Begin(0); l.Copy(D, HVC, (ulong)s); l.Barrier(); l.End(); l.Submit(signal: false); l.Wait(0);
                    Copy(HVC.Mapped, host2, s);
                    return Us(sw);
                }));
                string Direct = DV is null || s > dvMax ? "–" : W(Wall(Reps(s), () => { var sw = Stopwatch.StartNew(); Copy(host, DV.Mapped, s); return Us(sw); }));
                sb.AppendLine($"| {Sz(s)} | {Up(tl)} | {Up(ml)} | {Direct} | {Down(tl)} | {Down(ml)} |");
            }
            sb.AppendLine();
        }
        finally
        {
            foreach (var l in lanes) l.Dispose();
            D.Dispose(); D2.Dispose(); HV?.Dispose(); HVC?.Dispose(); DV?.Dispose();
            NativeMemory.AlignedFree(host); NativeMemory.AlignedFree(host2);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------ 2. fixed costs

    public static string Fixed(GpuDevice dev, Action<string> log)
    {
        var sb = new StringBuilder();
        ulong mod = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "transfer.precise.spv")));
        ulong spin = dev.Pipeline(mod, "x_spin");
        var outb = dev.CreateBuffer(4096, MemoryKind.DeviceOnly);
        var tiny = new GpuDevice.Step(spin, [null, outb], new KernelParams(256, 1, 0, 0), 1);
        const int K = 64;
        var main = dev.Lane("main", K);
        var others = dev.LaneNames.Where(n => n != "main").Select(n => dev.Lane(n, 4)).ToList();
        try
        {
            log($"  fixed costs on {dev.Info.Name}");
            int N = 500;
            sb.AppendLine("Wall clock per submission (µs; median / 90th / 99th percentile over " + N + "):");
            sb.AppendLine();
            sb.AppendLine("| what | median | p90 | p99 |");
            sb.AppendLine("|---|---|---|---|");
            void Row(string what, Func<int, double> once)
            {
                for (int i = 0; i < 20; i++) once(i);       // warm-up
                var a = new List<double>();
                for (int i = 0; i < N; i++) a.Add(once(i));
                bool rerun = false;
                if (Pct(a, 0.9) > 2 * Med(a)) { a.Clear(); for (int i = 0; i < N; i++) a.Add(once(i)); rerun = true; }
                sb.AppendLine($"| {what}{(rerun ? " †" : "")} | {F(Med(a))} | {F(Pct(a, 0.9))} | {F(Pct(a, 0.99))} |");
            }
            foreach (var l in new[] { main }.Concat(others))
                Row($"empty command buffer, submit + fence wait ({l.Name})", i =>
                {
                    var sw = Stopwatch.StartNew();
                    l.Begin(0); l.End(); l.Submit(signal: false); l.Wait(0);
                    return Us(sw);
                });
            Row("one tiny dispatch, submit + fence wait (main)", i =>
            {
                var sw = Stopwatch.StartNew();
                main.Begin(0); main.Dispatch(tiny); main.End(); main.Submit(signal: false); main.Wait(0);
                return Us(sw);
            });
            Row("one tiny dispatch, submit + timeline semaphore host wait (main)", i =>
            {
                var sw = Stopwatch.StartNew();
                main.Begin(i % K); main.Dispatch(tiny); main.End(); ulong v = main.Submit(); main.WaitTimeline(v);
                return Us(sw);
            });
            Row("one tiny dispatch through the harness RunSequence (descriptor set, submit, vkQueueWaitIdle)", i =>
            {
                var sw = Stopwatch.StartNew();
                dev.RunSequence([tiny]);
                return Us(sw);
            });
            sb.AppendLine();

            // K dependent tiny dispatches: one command buffer, K chained submissions, K host round trips.
            log($"  {K} dispatches on {dev.Info.Name}");
            var one = new List<double>(); var oneGpu = new List<double>();
            var chain = new List<double>(); var chainGpu = new List<double>();
            var trips = new List<double>();
            for (int rep = 0; rep < 21; rep++)
            {
                var sw = Stopwatch.StartNew();
                main.Begin(0); main.Stamp(true);
                for (int k = 0; k < K; k++) { if (k > 0) main.Barrier(); main.Dispatch(tiny); }
                main.Stamp(); main.End(); main.Submit(signal: false); main.Wait(0);
                one.Add(Us(sw));
                var st = main.Stamps(0, 2); oneGpu.Add(st[1] - st[0]);

                sw.Restart();
                ulong first = 0;
                for (int k = 0; k < K; k++)
                {
                    main.Begin(k); main.Stamp(true); main.Dispatch(tiny); main.Stamp(); main.End();
                    ulong v = main.Submit(k > 0 ? [(main, main.TimelineValue)] : null);
                    if (k == 0) first = v;
                }
                main.WaitTimeline(main.TimelineValue);
                chain.Add(Us(sw));
                for (int k = 0; k < K; k++) main.Wait(k);
                chainGpu.Add(main.Stamps(K - 1, 2)[1] - main.Stamps(0, 1)[0]);

                sw.Restart();
                for (int k = 0; k < K; k++) { main.Begin(0); main.Dispatch(tiny); main.End(); main.Submit(signal: false); main.Wait(0); }
                trips.Add(Us(sw));
            }
            sb.AppendLine($"{K} dependent tiny dispatches (µs, median of 21; wall clock and GPU span from timestamps):");
            sb.AppendLine();
            sb.AppendLine("| how | wall | GPU span |");
            sb.AppendLine("|---|---|---|");
            sb.AppendLine($"| one command buffer, barriers between dispatches, one submit | {F(Med(one))} | {F(Med(oneGpu))} |");
            sb.AppendLine($"| {K} submissions chained by a timeline semaphore (GPU waits), one host wait | {F(Med(chain))} | {F(Med(chainGpu))} |");
            sb.AppendLine($"| {K} submissions, host waits for each | {F(Med(trips))} | – |");
            sb.AppendLine();

            // Hand-over latency on the GPU: B starts after A ends.
            log($"  hand-over on {dev.Info.Name}");
            var spinA = new GpuDevice.Step(spin, [null, outb], new KernelParams(1u << 16, 2000, 0, 0), Groups(1 << 16));
            sb.AppendLine("Hand-over: A (a short kernel) on the main queue, then B (a timestamp and a 4-byte copy) once A is done; gap = B's first timestamp − A's last (µs, median of 51). Comparing timestamps of two queues assumes they share one time base; a negative gap would show they do not.");
            sb.AppendLine();
            sb.AppendLine("| B on | B waits on the GPU (timeline semaphore) | host waits for A's fence, then submits B |");
            sb.AppendLine("|---|---|---|");
            var small = dev.CreateBuffer(256, MemoryKind.DeviceOnly);
            var small2 = dev.CreateBuffer(256, MemoryKind.DeviceOnly);
            foreach (var b in new[] { main }.Concat(others))
            {
                if (b.TimestampBits == 0) { sb.AppendLine($"| {b.Name} | no timestamps | |"); continue; }
                var gpuGap = new List<double>(); var hostGap = new List<double>();
                for (int rep = 0; rep < 51; rep++)
                {
                    for (int mode = 0; mode < 2; mode++)
                    {
                        main.Begin(0); main.Dispatch(spinA); main.Stamp(); main.End();
                        ulong va = main.Submit();
                        int bs = b == main ? 1 : 0;
                        if (mode == 1) main.Wait(0);
                        b.Begin(bs); b.Stamp(true); b.Copy(small, small2, 4); b.End();
                        b.Submit(mode == 0 ? [(main, va)] : null, signal: false);
                        b.Wait(bs); main.Wait(0);
                        double gap = b.Stamps(bs, 1)[0] - main.Stamps(0, 1)[0];
                        (mode == 0 ? gpuGap : hostGap).Add(gap);
                    }
                }
                sb.AppendLine($"| {b.Name} | {F(Med(gpuGap))} | {F(Med(hostGap))} |");
            }
            small.Dispose(); small2.Dispose();
            sb.AppendLine();
        }
        finally
        {
            main.Dispose();
            foreach (var l in others) l.Dispose();
            outb.Dispose();
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------ 3. overlap

    /// <summary>Iterations of x_spin on 2^20 threads, or passes of x_touch over 16 Mi words, for about <paramref name="targetUs"/> µs on the main queue.</summary>
    static uint Calibrate(GpuLane main, Func<uint, GpuDevice.Step> step, uint start, double targetUs)
    {
        uint it = start;
        for (int k = 0; k < 6; k++)
        {
            main.Begin(0); main.Stamp(true); main.Dispatch(step(it)); main.Stamp(); main.End(); main.Submit(signal: false); main.Wait(0);
            var t = main.Stamps(0, 2);
            double us = t[1] - t[0];
            if (Math.Abs(us - targetUs) < 0.1 * targetUs) break;
            it = (uint)Math.Clamp(it * targetUs / Math.Max(us, 1), 1, 1 << 24);
        }
        return it;
    }

    public static string Overlap(GpuDevice dev, Action<string> log)
    {
        var sb = new StringBuilder();
        var m = Types(dev);
        ulong mod = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "transfer.precise.spv")));
        const int threads = 1 << 20, words = 16 << 20;
        long bytes = 256L << 20;
        var outb = dev.CreateBuffer(4096, MemoryKind.DeviceOnly);
        var A = dev.CreateBufferOfType((ulong)words * 4, m.D)!;
        var B = dev.CreateBufferOfType((ulong)words * 4, m.D)!;
        var D = dev.CreateBufferOfType((ulong)bytes, m.D)!;
        var HV = dev.CreateBufferOfType((ulong)bytes, m.HV >= 0 ? m.HV : m.HVC)!;
        GpuDevice.Step Spin(uint it) => new(dev.Pipeline(mod, "x_spin"), [null, outb], new KernelParams(threads, it, 0, 0), Groups(threads));
        GpuDevice.Step Touch(uint it) => new(dev.Pipeline(mod, "x_touch"), [A, B], new KernelParams(words, it, 0, 0), Groups(words));
        var main = dev.Lane("main");
        var others = dev.LaneNames.Where(n => n != "main").Select(n => dev.Lane(n)).ToList();
        try
        {
            log($"  overlap on {dev.Info.Name}");
            uint spinIt = Calibrate(main, Spin, 256, 20000);
            uint touchIt = Calibrate(main, Touch, 4, 20000);
            sb.AppendLine($"A 256 MB upload (HV → D) on another queue while the main queue runs about 20 ms of compute: an ALU-bound kernel (x_spin, {spinIt} iterations on 2^20 threads) or a memory-bound one (x_touch, {touchIt} passes over 64 MB). Times in ms from timestamps, median of 5; span = last end − first start over both queues.");
            sb.AppendLine();
            sb.AppendLine("| load | copy on | load alone | copy alone | load while copying | copy while loading | span together | serial on main (load then copy) | saved |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var (name, step) in new[] { ("ALU", Spin(spinIt)), ("memory", Touch(touchIt)) })
                foreach (var x in others)
                {
                    if (x.TimestampBits == 0) { sb.AppendLine($"| {name} | {x.Name} | no timestamps | | | | | | |"); continue; }
                    var la = new List<double>(); var ca = new List<double>(); var lt = new List<double>(); var ct = new List<double>(); var span = new List<double>(); var ser = new List<double>();
                    for (int rep = 0; rep < 5; rep++)
                    {
                        main.Begin(0); main.Stamp(true); main.Dispatch(step); main.Stamp(); main.End(); main.Submit(signal: false); main.Wait(0);
                        var s = main.Stamps(0, 2); la.Add(s[1] - s[0]);
                        ca.Add(GpuCopy(x, HV, D, bytes));
                        main.Begin(0); main.Stamp(true); main.Dispatch(step); main.Stamp(); main.End();
                        x.Begin(0); x.Stamp(true); x.Copy(HV, D, (ulong)bytes); x.Stamp(); x.End();
                        main.Submit(signal: false); x.Submit(signal: false);
                        main.Wait(0); x.Wait(0);
                        var a = main.Stamps(0, 2); var b = x.Stamps(0, 2);
                        lt.Add(a[1] - a[0]); ct.Add(b[1] - b[0]);
                        span.Add(Math.Max(a[1], b[1]) - Math.Min(a[0], b[0]));
                        main.Begin(0); main.Stamp(true); main.Dispatch(step); main.Barrier(); main.Copy(HV, D, (ulong)bytes); main.Stamp(); main.End(); main.Submit(signal: false); main.Wait(0);
                        var c = main.Stamps(0, 2); ser.Add(c[1] - c[0]);
                    }
                    double saved = Med(ser) - Med(span);
                    sb.AppendLine($"| {name} | {x.Name} | {F(Med(la) / 1000)} | {F(Med(ca) / 1000)} | {F(Med(lt) / 1000)} | {F(Med(ct) / 1000)} | {F(Med(span) / 1000)} | {F(Med(ser) / 1000)} | {F(saved / 1000)} ms ({100 * saved / Med(ser):F0}%) |");
                }
            sb.AppendLine();
        }
        finally
        {
            main.Dispose(); foreach (var l in others) l.Dispose();
            outb.Dispose(); A.Dispose(); B.Dispose(); D.Dispose(); HV.Dispose();
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------ 4. frames with background compute

    public static string Frames(VkContext ctx, int index, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("A frame-like load on the main queue (about 4 ms of compute per frame: 3 ms ALU + 1 ms memory, one submission per frame, two frames in flight, 150 frames), submitted back to back (the GPU is never idle) or paced at 60 Hz (a submission every 16.7 ms), while background compute chunks (memory-bound x_touch, about 2 ms or 10 ms each, three in flight) run on another queue, or one chunk is recorded into every frame. Frame = GPU time from its first to its last timestamp; interval = start to start. ms, from timestamps; background work = chunks completed × chunk time alone, per second of wall clock.");
        sb.AppendLine();
        sb.AppendLine("| pacing | background | queue priority | frame median | frame p95 | frame max | interval median | interval p95 | background ms of work per s |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (float prio in new[] { 1f, 0f })
        {
            using var dev = ctx.Open(index, new DeviceOptions(Lanes: true, AsyncPriority: prio));
            var m = Types(dev);
            ulong mod = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "transfer.precise.spv")));
            const int threads = 1 << 20, words = 16 << 20;
            var outb = dev.CreateBuffer(4096, MemoryKind.DeviceOnly);
            var A = dev.CreateBufferOfType((ulong)words * 4, m.D)!; var B = dev.CreateBufferOfType((ulong)words * 4, m.D)!;
            var C = dev.CreateBufferOfType((ulong)words * 4, m.D)!; var E = dev.CreateBufferOfType((ulong)words * 4, m.D)!;
            GpuDevice.Step Spin(uint it) => new(dev.Pipeline(mod, "x_spin"), [null, outb], new KernelParams(threads, it, 0, 0), Groups(threads));
            GpuDevice.Step Touch(uint it, GpuBuffer a, GpuBuffer b) => new(dev.Pipeline(mod, "x_touch"), [a, b], new KernelParams(words, it, 0, 0), Groups(words));
            var main = dev.Lane("main", 2);
            uint spinIt = Calibrate(main, Spin, 64, 3000);
            uint touchIt = Calibrate(main, i => Touch(i, A, B), 1, 1000);
            uint bg2 = Calibrate(main, i => Touch(i, C, E), 1, 2000);
            uint bg10 = Calibrate(main, i => Touch(i, C, E), 4, 10000);
            var bgNames = dev.LaneNames.Where(n => n is "async-compute" or "main-2").ToList();
            var cases = new List<(string Bg, string? Lane, uint It)> { ("none", null, 0), ("2 ms chunk recorded into every frame's submission (main)", "inframe", bg2) };
            foreach (var n in bgNames) { cases.Add(($"2 ms chunks on {n}", n, bg2)); cases.Add(($"10 ms chunks on {n}", n, bg10)); }
            if (prio == 0f) cases.RemoveRange(0, 2);
            foreach (bool paced in new[] { false, true })
            foreach (var (bgName, laneName, it) in cases)
            {
                double chunkMs = it == bg2 ? 2 : 10;
                log($"  frames: {bgName}, priority {prio} on {dev.Info.Name}");
                bool inFrame = laneName == "inframe";
                GpuLane? bg = laneName is null || inFrame ? null : dev.Lane(laneName, 3);
                var frame = new List<double>(); var start = new List<double>();
                int chunks = 0;
                var sw = Stopwatch.StartNew();
                const int Frames = 150;
                for (int f = 0; f < Frames + 2; f++)
                {
                    if (paced) while (sw.Elapsed.TotalMilliseconds < f * (1000.0 / 60)) { }
                    if (bg != null)
                        for (int s = 0; s < 3; s++)
                            if (bg.Done(s))
                            {
                                if (sw.ElapsedTicks > 0 && f > 0) chunks++;
                                bg.Begin(s); bg.Dispatch(Touch(it, C, E)); bg.End(); bg.Submit(signal: false);
                            }
                    int slot = f & 1;
                    if (f >= 2)
                    {
                        main.Wait(slot);
                        var t = main.Stamps(slot, 2);
                        frame.Add(t[1] - t[0]); start.Add(t[0]);
                    }
                    if (f >= Frames) continue;
                    main.Begin(slot); main.Stamp(true); main.Dispatch(Spin(spinIt)); main.Barrier(); main.Dispatch(Touch(touchIt, A, B));
                    if (inFrame) { main.Barrier(); main.Dispatch(Touch(it, C, E)); chunks++; }
                    main.Stamp(); main.End(); main.Submit(signal: false);
                }
                double wallS = sw.Elapsed.TotalSeconds;
                bg?.Dispose();
                var iv = start.Zip(start.Skip(1), (a, b) => b - a).ToList();
                string P = laneName is null || inFrame ? "–" : $"{prio:F0} (main queue 1)";
                sb.AppendLine($"| {(paced ? "60 Hz" : "back to back")} | {bgName} | {P} | {F(Med(frame) / 1000)} | {F(Pct(frame, 0.95) / 1000)} | {F(frame.Max() / 1000)} | {F(Med(iv) / 1000)} | {F(Pct(iv, 0.95) / 1000)} | {(laneName is null ? "–" : F(chunks * chunkMs / wallS))} |");
            }
            main.Dispose();
            outb.Dispose(); A.Dispose(); B.Dispose(); C.Dispose(); E.Dispose();
        }
        sb.AppendLine();
        return sb.ToString();
    }

    // ------------------------------------------------------------ 5. resident pipeline vs per-step readback

    public static string Resident(GpuDevice dev, int log2W, int steps, Action<string> log)
    {
        var sb = new StringBuilder();
        int w = 1 << log2W, n = w * w;
        var m = Types(dev);
        ulong mod = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "transfer.precise.spv")));
        const int side = 256;
        int qWords = side * side / 2;
        var tl = dev.LaneNames.Contains("transfer") ? dev.Lane("transfer") : dev.Lane("main");
        var rb = dev.CreateBufferOfType(8UL * (ulong)n, m.HVC >= 0 ? m.HVC : m.HV)!;
        var q = dev.CreateBuffer((ulong)qWords * 4, MemoryKind.DeviceOnly);
        var qr = dev.CreateBufferOfType((ulong)qWords * 4, m.HVC >= 0 ? m.HVC : m.HV)!;
        var hostH = new uint[n]; var hostA = new uint[n]; var hostQ = new uint[qWords];
        var pcq = new KernelParams((uint)qWords, side, (uint)((w / 2 - side / 2) | ((w / 2 - side / 2) << 16)), (uint)log2W);
        double ReadRegion(GpuBuffer h)
        {
            var sw = Stopwatch.StartNew();
            dev.RunSequence([new(dev.Pipeline(mod, "x_quant"), [h, q], pcq, Groups(qWords))]);
            tl.Begin(0); tl.Copy(q, qr, (ulong)qWords * 4); tl.Barrier(); tl.End(); tl.Submit(signal: false); tl.Wait(0);
            qr.AsSpan<uint>().CopyTo(hostQ);
            return Us(sw);
        }
        sb.AppendLine($"{steps} erosion steps on the {w}² map (basin-merging fill, BFS flat distances, receivers, drainage area, implicit erosion), heights resident on the GPU. Per-step readback copies heights and drainage area (2 × {Sz(4L * n)}) on the {tl.Name} queue into cached host memory and out to arrays. Region = a {side}² window of heights quantized to 16 bits on the GPU ({Sz(qWords * 4L)}).");
        sb.AppendLine();
        sb.AppendLine("| mode | wall ms total | GPU ms (pipeline) | readback ms (wall) | host-waited submissions per step | final heights |");
        sb.AppendLine("|---|---|---|---|---|---|");
        using (var warm = dev.CreateBuffer(4UL * (ulong)n, MemoryKind.DeviceOnly)) ReadRegion(warm);     // warm-up: pipeline creation
        uint[]? reference = null;
        foreach (var mode in new[] { "resident, region read once at the end", "resident, region read after every step", "full readback after every step" })
        {
            log($"  resident: {mode} on {dev.Info.Name}");
            double readUs = 0;
            Erosion.AfterStep = mode switch
            {
                "full readback after every step" => (s, h, a) =>
                {
                    var sw = Stopwatch.StartNew();
                    tl.Begin(0); tl.Copy(h, rb, 4UL * (ulong)n); tl.Copy(a, rb, 4UL * (ulong)n, 0, 4UL * (ulong)n); tl.Barrier(); tl.End(); tl.Submit(signal: false); tl.Wait(0);
                    var span = new ReadOnlySpan<uint>(rb.Mapped, 2 * n);
                    span[..n].CopyTo(hostH); span[n..].CopyTo(hostA);
                    readUs += Us(sw);
                },
                "resident, region read after every step" => (s, h, a) => readUs += ReadRegion(h),
                _ => null,
            };
            if (mode.StartsWith("resident, region read once")) Erosion.AfterStep = (s, h, a) => { if (s == steps - 1) readUs += ReadRegion(h); };
            long sub0 = dev.Submits;
            var sw0 = Stopwatch.StartNew();
            var o = Erosion.Gpu(dev, log2W, steps, basins: true);
            double wall = sw0.Elapsed.TotalMilliseconds;
            long subs = dev.Submits - sub0;
            Erosion.AfterStep = null;
            reference ??= o.Heights;
            sb.AppendLine($"| {mode} | {wall:F0} | {o.Ms:F0} | {readUs / 1000:F1} | {subs / (double)steps:F0} | {(o.Heights.AsSpan().SequenceEqual(reference) ? "identical" : "DIFFERENT")} |");
        }
        sb.AppendLine();
        sb.AppendLine("Wall ms includes building the map, two full reads by the harness at the end (heights and area, the same in every mode) and the host waits of the convergence checks.");
        sb.AppendLine();
        tl.Dispose(); rb.Dispose(); q.Dispose(); qr.Dispose();
        return sb.ToString();
    }

    // ------------------------------------------------------------ 6. stitching: GPU vs a CPU round trip

    public static string Stitch(GpuDevice dev, int log2W, int log2T, Action<string> log)
    {
        var sb = new StringBuilder();
        int w = 1 << log2W, n = w * w;
        var m = Types(dev);
        using var d = new Depressions(dev) { UseBasins = true };
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        ulong terr = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"terrain.{Shaders.Pipeline}.spv")));
        var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W);
        var h = d.Temp(n); var hk = d.Temp(n); var W = d.Temp(n); var W2 = d.Temp(n);
        var tl = dev.LaneNames.Contains("transfer") ? dev.Lane("transfer") : dev.Lane("main");
        var HVC = dev.CreateBufferOfType(4UL * (ulong)n, m.HVC >= 0 ? m.HVC : m.HV)!;
        var HV = dev.CreateBufferOfType(4UL * (ulong)n, m.HV >= 0 ? m.HV : m.HVC)!;
        log($"  stitch {w}² on {dev.Info.Name}");
        d.Run([new(dev.Pipeline(prim, "f_height"), [h], pc, Groups(n)), new(dev.Pipeline(terr, "t_init"), [h, hk, W], pc, Groups(n))]);
        // (a) whole map on the GPU.
        var gpuMs = new List<double>(); var gpuWall = new List<double>();
        uint[] Wgpu = [];
        for (int rep = 0; rep < 3; rep++)
        {
            d.Run([new(dev.Pipeline(terr, "t_init"), [h, hk, W], pc, Groups(n))]);
            double t0 = d.GpuUs;
            var sw = Stopwatch.StartNew();
            d.FillBasins(hk, W, log2W, out _);
            gpuWall.Add(sw.Elapsed.TotalMilliseconds);
            gpuMs.Add((d.GpuUs - t0) / 1000);
            if (rep == 0) Wgpu = d.Read(W, n);
        }
        // (b) CPU round trip: read the keys back, perimeter-graph fill on the CPU, upload W.
        var down = new List<double>(); var cpu = new List<double>(); var up = new List<double>(); var total = new List<double>();
        var tiles = new List<double>(); var graph = new List<double>(); var apply = new List<double>();
        uint[] Wcpu = [];
        int labels = 0;
        for (int rep = 0; rep < 3; rep++)
        {
            var sw = Stopwatch.StartNew();
            tl.Begin(0); tl.Copy(hk, HVC, 4UL * (ulong)n); tl.Barrier(); tl.End(); tl.Submit(signal: false); tl.Wait(0);
            var keys = new ReadOnlySpan<uint>(HVC.Mapped, n).ToArray();
            double t1 = sw.Elapsed.TotalMilliseconds;
            Wcpu = Stitching.PerimeterFill(keys, log2W, log2T, out labels, out var tm);
            double t2 = sw.Elapsed.TotalMilliseconds;
            Wcpu.AsSpan().CopyTo(new Span<uint>(HV.Mapped, n));
            tl.Begin(0); tl.Copy(HV, W2, 4UL * (ulong)n); tl.Barrier(); tl.End(); tl.Submit(signal: false); tl.Wait(0);
            double t3 = sw.Elapsed.TotalMilliseconds;
            down.Add(t1); cpu.Add(t2 - t1); up.Add(t3 - t2); total.Add(t3);
            tiles.Add(tm.Tiles); graph.Add(tm.Graph); apply.Add(tm.Apply);
        }
        bool same = Wgpu.AsSpan().SequenceEqual(Wcpu);
        int T = 1 << log2T;
        long perimeterCells = (long)(w / T) * (w / T) * (4L * T - 4);
        sb.AppendLine($"Fill of the {w}² map (W, height keys): (a) basin merging on the whole map on the GPU; (b) read the keys back, per-tile priority-flood ({T}² tiles, 16 threads) and perimeter graph ({labels} labels) on the CPU, upload W. ms, median of 3; GPU ms from timestamps, the rest wall clock. W of (a) and (b): **{(same ? "identical" : "DIFFERENT")}** in all {n} cells.");
        sb.AppendLine();
        sb.AppendLine("| path | GPU ms | readback | CPU: tiles / graph / apply | upload | end to end (wall) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.AppendLine($"| (a) whole map on the GPU | {F(Med(gpuMs))} | – | – | – | {F(Med(gpuWall))} |");
        sb.AppendLine($"| (b) CPU round trip | – | {F(Med(down))} | {F(Med(tiles))} / {F(Med(graph))} / {F(Med(apply))} | {F(Med(up))} | {F(Med(total))} |");
        sb.AppendLine();
        sb.AppendLine($"Data a perimeter-only hybrid would move (per-tile fill on the GPU, graph on the CPU): {perimeterCells} tile-edge cells × (W, label) = {Sz(perimeterCells * 8)} down, one level per label = {Sz(perimeterCells * 4)} up.");
        sb.AppendLine();
        tl.Dispose(); HVC.Dispose(); HV.Dispose();
        return sb.ToString();
    }

    // ------------------------------------------------------------ 7. memory per cell

    public static string Vram(GpuDevice dev, int[] sizes, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Peak bytes of buffers the harness allocates for one run (it keeps every temporary alive, so this is an upper bound for the same algorithms), per cell of the map:");
        sb.AppendLine();
        sb.AppendLine("| run | map | peak | bytes per cell |");
        sb.AppendLine("|---|---|---|---|");
        var per = new Dictionary<string, double>();
        foreach (int lg in sizes)
        {
            int n = 1 << (2 * lg);
            foreach (var (name, run) in new (string, Action)[]
            {
                ("depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area)", () => { using var d = new Depressions(dev) { UseBasins = true, UseFrontier = true }; d.RunGpu(lg, 0xF10Au, 8); }),
                ("erosion step (same routing + implicit solve)", () => { Erosion.G = 0; Erosion.SedRounds = 0; Erosion.Gpu(dev, lg, 1, basins: true); }),
                ("erosion step with sediment (8 Jacobi rounds)", () => { Erosion.G = 0.5f; Erosion.SedRounds = 8; try { Erosion.Gpu(dev, lg, 1, basins: true); } finally { Erosion.G = 0; Erosion.SedRounds = 0; } }),
            })
            {
                log($"  vram {name} {1 << lg}² on {dev.Info.Name}");
                ulong baseB = dev.AllocatedBytes;
                dev.PeakAllocatedBytes = baseB;
                run();
                ulong peak = dev.PeakAllocatedBytes - baseB;
                double bpc = peak / (double)n;
                per[name] = Math.Max(per.GetValueOrDefault(name), bpc);
                sb.AppendLine($"| {name} | {1 << lg}² | {Sz((long)peak)} | {bpc:F1} |");
            }
        }
        sb.AppendLine();
        sb.AppendLine("Largest square map whose buffers fit a budget (side = √(budget / bytes per cell); in brackets the largest power of two, which the kernels need):");
        sb.AppendLine();
        sb.AppendLine("| run | bytes per cell | 4 GB | 6 GB | 8 GB | half of 4 GB | half of 6 GB | half of 8 GB |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var (name, bpc) in per)
        {
            string S(double gb) { double side = Math.Sqrt(gb * (1L << 30) / bpc); int p2 = 1 << (int)Math.Floor(Math.Log2(side)); return $"{side:F0} ({p2})"; }
            sb.AppendLine($"| {name} | {bpc:F1} | {S(4)} | {S(6)} | {S(8)} | {S(2)} | {S(3)} | {S(4)} |");
        }
        sb.AppendLine();
        return sb.ToString();
    }

    // ------------------------------------------------------------ 8. point queries

    public static string Points(GpuDevice dev, int log2W, Action<string> log)
    {
        var sb = new StringBuilder();
        int w = 1 << log2W, n = w * w;
        var m = Types(dev);
        ulong mod = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "transfer.precise.spv")));
        ulong prim = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
        var h = dev.CreateBuffer(4UL * (ulong)n, MemoryKind.DeviceOnly);
        dev.RunSequence([new(dev.Pipeline(prim, "f_height"), [h], new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W), Groups(n))]);
        const int maxQ = 4096;
        var coords = dev.CreateBufferOfType(maxQ * 4, m.DV >= 0 ? m.DV : m.HV)!;
        var res = dev.CreateBufferOfType(maxQ * 4, m.HVC >= 0 ? m.HVC : m.HV)!;
        var main = dev.Lane("main");
        // Full copy of the heights on the host, for the CPU side and the check.
        var hr = dev.CreateBufferOfType(4UL * (ulong)n, m.HVC >= 0 ? m.HVC : m.HV)!;
        main.Begin(0); main.Copy(h, hr, 4UL * (ulong)n); main.Barrier(); main.End(); main.Submit(signal: false); main.Wait(0);
        var hostF = new ReadOnlySpan<uint>(hr.Mapped, n).ToArray();
        hr.Dispose();
        var hostQ = new ushort[n];
        for (int i = 0; i < n; i++) hostQ[i] = (ushort)Math.Clamp(MathF.Floor((BitConverter.UInt32BitsToSingle(hostF[i]) + 2f) * 16384f), 0f, 65535f);
        var rnd = new Random(11);
        sb.AppendLine($"Heights at K random cells of the {w}² map. GPU: write K indices into mapped memory, one dispatch, fence wait, read K results (wall clock, median of 200). CPU: look up a host copy (wall clock per query over 10^7 queries).");
        sb.AppendLine();
        sb.AppendLine("| K | GPU round trip µs | per query µs | GPU results = host copy |");
        sb.AppendLine("|---|---|---|---|");
        try
        {
            foreach (int K in new[] { 1, 64, 4096 })
            {
                log($"  points K={K} on {dev.Info.Name}");
                var idx = new uint[K];
                bool ok = true;
                var step = new GpuDevice.Step(dev.Pipeline(mod, "x_point"), [h, res, coords], new KernelParams((uint)K, 0, 0, 0), Groups(K));
                var r = Wall(200, () =>
                {
                    for (int i = 0; i < K; i++) idx[i] = (uint)rnd.Next(n);
                    var sw = Stopwatch.StartNew();
                    idx.AsSpan().CopyTo(coords.AsSpan<uint>());
                    main.Begin(0); main.Dispatch(step); main.Barrier(); main.End(); main.Submit(signal: false); main.Wait(0);
                    var outv = res.AsSpan<uint>()[..K];
                    double us = Us(sw);
                    for (int i = 0; i < K; i++) if (outv[i] != hostF[idx[i]]) ok = false;
                    return us;
                });
                sb.AppendLine($"| {K} | {W(r)} | {F(r.Median / K)} | {(ok ? "yes" : "NO")} |");
            }
            sb.AppendLine();
            var qi = new int[1 << 20];
            for (int i = 0; i < qi.Length; i++) qi[i] = rnd.Next(n);
            long acc = 0;
            var sw2 = Stopwatch.StartNew();
            for (int rep = 0; rep < 10; rep++) for (int i = 0; i < qi.Length; i++) acc += hostQ[qi[i]];
            double nsQ = sw2.Elapsed.TotalNanoseconds / (10.0 * qi.Length);
            sw2.Restart();
            for (int rep = 0; rep < 10; rep++) for (int i = 0; i < qi.Length; i++) acc += hostF[qi[i]];
            double nsF = sw2.Elapsed.TotalNanoseconds / (10.0 * qi.Length);
            sb.AppendLine($"CPU lookup (random cells, one thread): 16-bit copy ({Sz(2L * n)}) {nsQ:F1} ns per query; 32-bit copy ({Sz(4L * n)}) {nsF:F1} ns per query (checksum {acc & 0xFFFF}).");
            sb.AppendLine();
        }
        finally
        {
            main.Dispose(); h.Dispose(); coords.Dispose(); res.Dispose();
        }
        return sb.ToString();
    }
}
