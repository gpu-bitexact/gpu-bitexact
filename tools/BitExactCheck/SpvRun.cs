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
}
