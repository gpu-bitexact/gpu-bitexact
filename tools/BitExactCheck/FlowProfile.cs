using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Where the time of the flow-accumulation example goes on a device: per-pass
/// GPU timestamps, plus micro-probes for sequential bandwidth, random gathers,
/// integer atomics and submission overhead.
/// </summary>
public static class FlowProfile
{
    const int WG = 256;
    static uint Groups(int n) => (uint)((n + WG - 1) / WG);

    public static string Run(GpuDevice dev, int log2W, Action<string> log)
    {
        var sb = new StringBuilder();
        int w = 1 << log2W, n = w * w;
        var temps = new List<GpuBuffer>();
        GpuBuffer Temp(int words, MemoryKind k = MemoryKind.DeviceOnly) { var b = dev.CreateBuffer((ulong)words * 4, k); temps.Add(b); return b; }
        try
        {
            ulong module = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, $"primitives.{Shaders.Pipeline}.spv")));
            ulong P(string e) => dev.Pipeline(module, e);
            uint g = Groups(n);
            var pc = new KernelParams((uint)n, 8, 0xF10Au, (uint)log2W);
            var hBuf = Temp(n);
            var pA = Temp(n); var pB = Temp(n); var sA = Temp(n); var sB = Temp(n);

            // ---- the real sequence, timed per step
            var steps = new List<GpuDevice.Step> { new(P("f_height"), [hBuf], pc, g), new(P("f_receiver"), [hBuf, pA, sA], pc, g) };
            var labels = new List<string> { "height", "receiver" };
            int rounds = 0;
            for (long reach = 1; reach < n; reach <<= 1, rounds++)
            {
                steps.Add(new(P("f_copy"), [sA, sB], pc, g)); labels.Add($"copy {rounds}");
                steps.Add(new(P("f_accum"), [pA, sA, sB], pc, g)); labels.Add($"accum {rounds}");
                steps.Add(new(P("f_jump"), [pA, pB], pc, g)); labels.Add($"jump {rounds}");
                (sA, sB) = (sB, sA); (pA, pB) = (pB, pA);
            }
            dev.RunSequence(steps); // warm-up
            var per = new double[steps.Count];
            var sw = Stopwatch.StartNew();
            double total = dev.RunSequence(steps, per);
            double wallOne = sw.Elapsed.TotalMilliseconds;
            double Sum(string prefix) => labels.Select((l, i) => (l, i)).Where(t => t.l.StartsWith(prefix)).Sum(t => per[t.i]);

            // Cells whose pointer is not yet the outlet, per round (CPU mirror).
            var cpu = Primitives.FlowCpu(log2W, 0xF10Au, 8);
            var ptr = (uint[])cpu.Receivers.Clone();
            var active = new int[rounds];
            for (int r = 0; r < rounds; r++)
            {
                int a = 0; foreach (var p in ptr) if (p != n) a++;
                active[r] = a;
                var nx = new uint[n];
                Parallel.For(0, n, j => nx[j] = ptr[j] == n ? (uint)n : ptr[ptr[j]]);
                ptr = nx;
            }

            sb.AppendLine($"#### {w}² on {dev.Info.Name}");
            sb.AppendLine();
            sb.AppendLine($"- memory: {dev.MemoryLayout}; device-only buffers in type {dev.DeviceOnlyType}");
            sb.AppendLine($"- whole sequence, one submit: {total / 1000:F2} ms GPU ({steps.Count} dispatches; wall clock incl. submit and wait {wallOne:F2} ms)");
            sb.AppendLine($"- height map (8-octave fixed-point fBm): {Sum("height") / 1000:F2} ms; receivers: {Sum("receiver") / 1000:F2} ms");
            sb.AppendLine($"- {rounds} rounds: copy {Sum("copy") / 1000:F2} ms, accumulate (atomics) {Sum("accum") / 1000:F2} ms, pointer jump {Sum("jump") / 1000:F2} ms");
            sb.AppendLine();
            sb.AppendLine("| round | cells not yet at the outlet | copy µs | accumulate µs | jump µs |");
            sb.AppendLine("|---|---|---|---|---|");
            for (int r = 0; r < rounds; r++)
            {
                int b = 2 + 3 * r;
                sb.AppendLine($"| {r} | {active[r]} | {per[b]:F0} | {per[b + 1]:F0} | {per[b + 2]:F0} |");
            }
            sb.AppendLine();

            // ---- micro-probes on n-word buffers
            var rng = new Rng(0x51u);
            var perm = Enumerable.Range(0, n).Select(i => (uint)i).ToArray();
            for (int i = n - 1; i > 0; i--) { int j = (int)(rng.Next() % (uint)(i + 1)); (perm[i], perm[j]) = (perm[j], perm[i]); }
            var up = Temp(n, MemoryKind.Upload);
            perm.CopyTo(up.AsSpan<uint>());
            var randP = Temp(n); var seqP = Temp(n); var x = Temp(n); var y = Temp(n);
            var seqData = Enumerable.Range(0, n).Select(i => (uint)((i + 1) % n)).ToArray();
            var up2 = Temp(n, MemoryKind.Upload);
            seqData.CopyTo(up2.AsSpan<uint>());
            dev.RunSequence([new(P("f_copy"), [up, randP], pc, g), new(P("f_copy"), [up2, seqP], pc, g), new(P("f_copy"), [up2, x], pc, g)]);

            double Time(ulong pipe, GpuBuffer?[] bufs, int reps = 5)
            {
                var st = Enumerable.Range(0, reps).Select(_ => new GpuDevice.Step(pipe, bufs, pc, g)).ToList();
                var pt = new double[reps];
                dev.RunSequence(st, pt);
                return pt.Skip(1).Min();
            }
            double mb = n * 4.0 / 1e6;
            double tCopy = Time(P("f_copy"), [x, y]);
            double tJumpSeq = Time(P("f_jump"), [seqP, y]);
            double tJumpRand = Time(P("f_jump"), [randP, y]);
            double tAccSeq = Time(P("f_accum"), [seqP, x, y]);
            double tAccRand = Time(P("f_accum"), [randP, x, y]);
            double tPlainRand = Time(P("f_accum_plain"), [randP, x, y]);
            sb.AppendLine("| probe | µs | effective |");
            sb.AppendLine("|---|---|---|");
            sb.AppendLine($"| copy {n} words (read + write) | {tCopy:F0} | {2 * mb / tCopy * 1e3:F1} GB/s |");
            sb.AppendLine($"| pointer jump, P = sequential (j+1) | {tJumpSeq:F0} | {3 * mb / tJumpSeq * 1e3:F1} GB/s (3 words per cell) |");
            sb.AppendLine($"| pointer jump, P = random permutation | {tJumpRand:F0} | {3 * mb / tJumpRand * 1e3:F1} GB/s; ×{tJumpRand / tJumpSeq:F1} the sequential |");
            sb.AppendLine($"| accumulate (atomic add), P = sequential | {tAccSeq:F0} | |");
            sb.AppendLine($"| accumulate (atomic add), P = random permutation | {tAccRand:F0} | ×{tAccRand / tAccSeq:F1} the sequential |");
            sb.AppendLine($"| same, plain store instead of atomic, random | {tPlainRand:F0} | atomics cost ×{tAccRand / tPlainRand:F2} |");
            sb.AppendLine();

            // ---- submission: one submit per dispatch instead of one per sequence
            sw.Restart();
            double gpuSum = 0;
            foreach (var st in steps) gpuSum += dev.RunSequence([st]);
            double wallMany = sw.Elapsed.TotalMilliseconds;
            sb.AppendLine($"- one submit + wait per dispatch: GPU sum {gpuSum / 1000:F2} ms, wall clock {wallMany:F2} ms (vs {wallOne:F2} ms in one submit)");
            sb.AppendLine();
            log($"  flowprof {w}² on {dev.Info.Name}: {total / 1000:F1} ms");
            return sb.ToString();
        }
        finally
        {
            foreach (var b in temps) b.Dispose();
        }
    }
}
