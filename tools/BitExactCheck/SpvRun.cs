using System.Diagnostics;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// One dispatch of any SPIR-V compute module with its own bindings (set 0
/// storage buffers) and push constants, for repro packages that do not follow
/// this runner's fixed layout.
/// </summary>
/// <remarks>
/// Options: <c>--spv file</c>, <c>--entry main</c>, <c>--push file</c>,
/// <c>--bind 0=file,1=file,2=size:580</c> (a binding without a file is zero-filled),
/// <c>--groups x[,y,z]</c>, <c>--expect binding:offset:file</c> (word compare),
/// <c>--dump binding:file</c> (write the buffer after the dispatch, also after a failure; repeatable with ';'),
/// <c>--watch binding:word</c> (print the word whenever it changes during the dispatch),
/// <c>--timeout-ms</c>, <c>--expect-device name-substring</c>, <c>--repeat n</c>.
/// </remarks>
public static class SpvRun
{
    public static string Run(GpuDevice dev, Dictionary<string, string> opts, Action<string> log)
    {
        // --expect-device: refuse to build or dispatch on any other device (guards against a
        // wrong --device index when a module is known to hang somewhere).
        if (opts.TryGetValue("expect-device", out var wantDev) && !dev.Info.Name.Contains(wantDev, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"device {dev.Info.Name} does not match --expect-device {wantDev}");
        var bytes = File.ReadAllBytes(opts["spv"]);
        string entry = opts.GetValueOrDefault("entry", "main");
        var bindings = IsaScan.Bindings(bytes);
        var buffers = new Dictionary<(uint, uint), GpuBuffer>();
        var sw = Stopwatch.StartNew();
        ulong module = dev.LoadModule(bytes);
        ulong pipe = dev.InspectionPipeline(module, entry, bindings);
        double buildS = sw.Elapsed.TotalSeconds;
        log($"  pipeline built in {buildS:F1} s");
        try
        {
            foreach (var spec in opts.GetValueOrDefault("bind", "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = spec.Split('=', 2);
                uint b = uint.Parse(kv[0]);
                byte[] init = kv[1].StartsWith("size:") ? new byte[int.Parse(kv[1][5..])] : File.ReadAllBytes(kv[1]);
                var buf = dev.CreateBuffer((ulong)Math.Max(init.Length, 4), MemoryKind.Readback);
                buf.AsSpan<byte>().Clear();
                init.CopyTo(buf.AsSpan<byte>());
                buffers[(0, b)] = buf;
            }
            byte[] push = opts.TryGetValue("push", out var pf) ? File.ReadAllBytes(pf) : [];
            var g = opts.GetValueOrDefault("groups", "1").Split(',').Select(uint.Parse).ToArray();
            uint timeout = uint.Parse(opts.GetValueOrDefault("timeout-ms", "20000"));
            sw.Restart();
            string status;
            double us = double.NaN;
            // --watch b:w: print word w of binding b whenever it changes during the dispatch
            // (host-visible memory; shows whether the GPU's writes reach the host before the fence).
            Action? watch = null;
            if (opts.TryGetValue("watch", out var ws))
            {
                var wp = ws.Split(':');
                var wb = buffers[(0, uint.Parse(wp[0]))];
                int wi = int.Parse(wp[1]);
                uint last = uint.MaxValue;
                var wsw = Stopwatch.StartNew();
                watch = () =>
                {
                    uint v = System.Threading.Volatile.Read(ref wb.AsSpan<uint>()[wi]);
                    if (v != last) { log($"    {wsw.Elapsed.TotalMilliseconds,9:F1} ms: word {wi} = {v}"); last = v; }
                };
            }
            // --repeat n: dispatch n times with the same buffers (some implementations, such as
            // lavapipe, compile the shader at the first dispatch, not at pipeline creation).
            int repeat = int.Parse(opts.GetValueOrDefault("repeat", "1"));
            double wallMs = 0;
            status = "";
            for (int r = 0; r < repeat; r++)
            {
                sw.Restart();
                try { us = dev.DispatchInspection(pipe, buffers, push, g[0], g.Length > 1 ? g[1] : 1, g.Length > 2 ? g[2] : 1, timeout, watch); status = "ok"; }
                catch (Exception ex) { status = ex.Message; }
                wallMs = sw.Elapsed.TotalMilliseconds;
                log($"  dispatch {r + 1}: {status}, GPU {us:F1} µs, wall {wallMs:F1} ms");
                if (status != "ok") break;
            }
            string verdict = "";
            if (status == "ok" && opts.TryGetValue("expect", out var ex2))
            {
                var p = ex2.Split(':', 3);
                var want = File.ReadAllBytes(p[2]);
                var got = buffers[(0, uint.Parse(p[0]))].AsSpan<byte>().Slice(int.Parse(p[1]), want.Length).ToArray();
                verdict = got.AsSpan().SequenceEqual(want) ? ", bit-identical" : $", DIFFERENT (first word got 0x{BitConverter.ToUInt32(got, 0):X8}, want 0x{BitConverter.ToUInt32(want, 0):X8})";
            }
            // Dumped also after a failure: host-visible system memory the GPU wrote before
            // a lost device or a timeout is still mapped and readable.
            if (opts.TryGetValue("dump", out var dumps))
                foreach (var d in dumps.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = d.Split(':', 2);
                    File.WriteAllBytes(p[1], buffers[(0, uint.Parse(p[0]))].AsSpan<byte>().ToArray());
                }
            return $"| {Path.GetFileName(opts["spv"])} | {dev.Info.Name} | {buildS:F1} s | {status}{verdict} | {us:F1} µs | {wallMs:F1} ms |";
        }
        finally { foreach (var b in buffers.Values) b.Dispose(); }
    }

    /// <summary>
    /// The poison check (RULES.md §12): the module as it is, then with its
    /// uninitialised locals filled with zero, 0xA5A5A5A5 and NaN
    /// (<see cref="BitExact.SpirvDebug.PoisonLocals"/>), every build with the loop
    /// watchdog. Every buffer must end byte-identical to the first run's, and
    /// no watchdog may trip. Options as for <see cref="Run"/>, plus
    /// <c>--watchdog-binding n</c> (default: one past the module's highest set-0
    /// binding) and <c>--watchdog-limit n</c> (default 10^6 for the first run,
    /// then 16 times its back edges, at least 10^4), <c>--dump-modules dir</c>
    /// (write the four builds; with <c>--no-dispatch</c> only that).
    /// </summary>
    public static string Poison(GpuDevice dev, Dictionary<string, string> opts, Action<string> log) => Poison(dev, opts, log, true, out _);

    /// <summary><see cref="Poison(GpuDevice, Dictionary{string, string}, Action{string})"/>; with
    /// <paramref name="requireClean"/> false a problem is not a failed check (for fixtures that must fail).</summary>
    public static string Poison(GpuDevice dev, Dictionary<string, string> opts, Action<string> log, bool requireClean, out int problems)
    {
        if (opts.TryGetValue("expect-device", out var wantDev) && !dev.Info.Name.Contains(wantDev, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"device {dev.Info.Name} does not match --expect-device {wantDev}");
        var spv = File.ReadAllBytes(opts["spv"]);
        string entry = opts.GetValueOrDefault("entry", "main");
        var declared = IsaScan.Bindings(spv);
        uint wdBinding = opts.TryGetValue("watchdog-binding", out var wbs) ? uint.Parse(wbs)
            : declared.Where(b => b.Set == 0).Select(b => b.Binding + 1).DefaultIfEmpty(0u).Max();
        var specs = opts.GetValueOrDefault("bind", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2)).ToDictionary(kv => uint.Parse(kv[0]), kv => kv[1].StartsWith("size:") ? new byte[int.Parse(kv[1][5..])] : File.ReadAllBytes(kv[1]));
        byte[] push = opts.TryGetValue("push", out var pf) ? File.ReadAllBytes(pf) : [];
        var g = opts.GetValueOrDefault("groups", "1").Split(',').Select(uint.Parse).ToArray();
        uint timeout = uint.Parse(opts.GetValueOrDefault("timeout-ms", "20000"));
        uint? fixedLimit = opts.TryGetValue("watchdog-limit", out var wl) ? uint.Parse(wl) : null;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Loop watchdog at set 0, binding {wdBinding}.");
        sb.AppendLine();
        sb.AppendLine("| build | locals poisoned | pipeline build | result | back edges (limit) | watchdog | buffers vs. first run |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        Dictionary<uint, byte[]>? reference = null;
        uint referenceEdges = 0;
        bool referenceTripped = false;
        int bad = 0;
        foreach (var pattern in new BitExact.PoisonPattern?[] { null, BitExact.PoisonPattern.Zero, BitExact.PoisonPattern.A5, BitExact.PoisonPattern.NaN })
        {
            int poisoned = 0;
            var m = pattern is null ? spv : BitExact.SpirvDebug.PoisonLocals(spv, pattern.Value, out poisoned);
            // After a first run that tripped, keep its limit: its count says nothing about the normal work.
            uint limit = fixedLimit ?? (reference is null || referenceTripped ? 1_000_000u : Math.Max(10_000u, 16u * referenceEdges));
            m = BitExact.SpirvDebug.AddLoopWatchdog(m, 0, wdBinding, limit, out var loops);
            if (opts.TryGetValue("dump-modules", out var dmDir))
            {
                Directory.CreateDirectory(dmDir);
                File.WriteAllBytes(Path.Combine(dmDir, $"{Path.GetFileNameWithoutExtension(opts["spv"])}.{pattern?.ToString() ?? "plain"}.spv"), m);
                if (opts.ContainsKey("no-dispatch")) continue;
            }
            var buffers = new Dictionary<(uint, uint), GpuBuffer>();
            try
            {
                foreach (var (b, init) in specs)
                {
                    var buf = dev.CreateBuffer((ulong)Math.Max(init.Length, 4), MemoryKind.Readback);
                    buf.AsSpan<byte>().Clear(); init.CopyTo(buf.AsSpan<byte>());
                    buffers[(0, b)] = buf;
                }
                var wd = dev.CreateBuffer((ulong)(4 * (2 + loops.Count)), MemoryKind.Readback);
                wd.AsSpan<byte>().Clear();
                buffers[(0, wdBinding)] = wd;
                var sw = Stopwatch.StartNew();
                ulong pipe = dev.InspectionPipeline(dev.LoadModule(m), entry, IsaScan.Bindings(m));
                double buildS = sw.Elapsed.TotalSeconds;
                string status;
                try { dev.DispatchInspection(pipe, buffers, push, g[0], g.Length > 1 ? g[1] : 1, g.Length > 2 ? g[2] : 1, timeout); status = "ok"; }
                catch (Exception ex) { status = ex.Message; }
                var counters = wd.AsSpan<uint>();
                uint edges = counters[0], tripped = counters[1];
                var result = specs.Keys.ToDictionary(b => b, b => buffers[(0, b)].AsSpan<byte>().ToArray());
                string same;
                if (reference is null) { reference = result; referenceEdges = edges; referenceTripped = tripped != 0; same = "(reference)"; }
                else
                {
                    var diff = result.Where(kv => !kv.Value.AsSpan().SequenceEqual(reference[kv.Key])).Select(kv => kv.Key).ToArray();
                    same = diff.Length == 0 ? "identical" : "**differ: binding " + string.Join(", ", diff) + "**";
                    if (diff.Length > 0) bad++;
                }
                if (status != "ok" || tripped != 0) bad++;
                string trip = tripped == 0 ? "not tripped"
                    : $"**tripped in loop {tripped - 1}** (function %{loops[(int)tripped - 1].Function}, header %{loops[(int)tripped - 1].Header})";
                string name = pattern?.ToString() ?? "as built";
                sb.AppendLine($"| {name} | {(pattern is null ? "-" : poisoned.ToString())} | {buildS:F1} s | {status} | {edges} ({limit}) | {trip} | {same} |");
                log($"  poison {name}: {status}, {edges} back edges, {(tripped == 0 ? "no trip" : "tripped")}, {same}");
            }
            finally { foreach (var b in buffers.Values) b.Dispose(); }
            if (dev.Abandoned) { sb.AppendLine("| (stopped: a dispatch timed out, the device is abandoned) | | | | | | |"); bad++; break; }
        }
        sb.AppendLine();
        sb.AppendLine(bad == 0 ? "No dependence on uninitialised locals, no runaway loop." : $"**{bad} problem(s).**");
        if (requireClean) Check.Expect(bad == 0, $"spvrun --poison: {bad} problem(s) in {Path.GetFileName(opts["spv"])}");
        problems = bad;
        return sb.ToString();
    }
}
