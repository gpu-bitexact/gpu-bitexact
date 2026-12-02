using System.Diagnostics;
using System.Text;
using BitExact;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// <c>spvstats</c>: size of each entry point after full inlining, the
/// functions that make it large, and optionally the time a device takes to
/// compile it (<see cref="SpirvStats"/>).
/// </summary>
/// <remarks>
/// Options: <c>--spv a.spv,b.spv</c> (default: the repository's precise
/// modules and the shaders/size fixture checks), <c>--entry a,b</c>,
/// <c>--top n</c> (contributors listed, default 5), <c>--warn-mb x</c>
/// (default 2), <c>--fail-mb x</c> (default 4; an entry point above it is a
/// failed check), <c>--compile</c> with <c>--device n</c>: create each
/// entry point's pipeline and run one dispatch of zero work groups, which
/// makes lavapipe compile the shader (it compiles at the first dispatch, not at
/// pipeline creation) without running any invocation. Do that on a software
/// device or a GPU you know builds the module: pipeline creation is where a
/// driver crashed on a large module (RULES.md §13).
/// </remarks>
public static class SpvStatsCmd
{
    public static string Run(Dictionary<string, string> opts, Func<GpuDevice?> openDevice, Action<string> log)
    {
        double warnMb = double.Parse(opts.GetValueOrDefault("warn-mb", "2"), System.Globalization.CultureInfo.InvariantCulture);
        double failMb = double.Parse(opts.GetValueOrDefault("fail-mb", "4"), System.Globalization.CultureInfo.InvariantCulture);
        int top = int.Parse(opts.GetValueOrDefault("top", "5"));
        var only = opts.TryGetValue("entry", out var es) ? es.Split(',').ToHashSet() : null;
        var sb = new StringBuilder();
        _codeOnlyDir = opts.GetValueOrDefault("write-code-only");
        if (_codeOnlyDir is not null) Directory.CreateDirectory(_codeOnlyDir);
        GpuDevice? dev = opts.ContainsKey("compile") ? openDevice() : null;
        try
        {
            if (opts.TryGetValue("spv", out var files))
            {
                foreach (var f in files.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    sb.Append(Module(f, File.ReadAllBytes(f), only, top, warnMb, failMb, dev, log));
                return sb.ToString();
            }
            sb.AppendLine("Repository modules (precise builds); sizes in KiB of code after full inlining.");
            sb.AppendLine();
            foreach (var m in new[] { "kernels", "primitives", "terrain", "basins", "transfer", "madtie", "shapes", "selftest", "fma" })
                sb.Append(Module($"{m}.precise", File.ReadAllBytes(Path.Combine(Shaders.Dir, $"{m}.precise.spv")), only, top, warnMb, failMb, dev, log, summaryOnly: true));
            sb.Append(Fixtures(top, dev, log));
            return sb.ToString();
        }
        finally { dev?.Dispose(); }
    }

    static string Module(string name, byte[] spv, HashSet<string>? only, int top, double warnMb, double failMb, GpuDevice? dev, Action<string> log, bool summaryOnly = false)
    {
        var st = SpirvStats.Parse(spv, top);
        if (_codeOnlyDir is not null)
            File.WriteAllBytes(Path.Combine(_codeOnlyDir, (Path.GetFileName(name) is var b && b.EndsWith(".spv") ? b[..^4] : b) + ".code.spv"), SpirvStats.CodeOnly(spv));
        var sb = new StringBuilder();
        sb.AppendLine($"### {Path.GetFileName(name)}");
        sb.AppendLine();
        sb.AppendLine($"File {Kb(4.0 * st.FileWords)} KiB, code {Kb(4.0 * st.CodeWords)} KiB (module level {Kb(4.0 * st.ModuleLevelWords)} KiB), " +
            $"{(st.HasDebugInfo ? "with debug info: inlined copies are listed" : "no debug info: inlined copies are not visible (build with -g to see them)")}.");
        sb.AppendLine();
        var rows = st.Entries.Where(e => only is null || only.Contains(e.Name)).ToArray();
        // In a summary, only the five largest entry points and every one above the warning.
        var shown = summaryOnly ? rows.OrderByDescending(e => e.FlatWords).Where((e, k) => k < 5 || e.FlatBytes > warnMb * 1048576).ToArray() : rows;
        sb.AppendLine($"| entry point | functions | calls | reachable KiB | after full inlining KiB | {(dev is null ? "" : "compile s | ")}verdict | largest contributors (copies, KiB) |");
        sb.AppendLine($"|---|---|---|---|---|{(dev is null ? "" : "---|")}---|---|");
        foreach (var e in shown)
        {
            string verdict = e.FlatBytes > failMb * 1048576 ? $"**over {failMb} MiB**" : e.FlatBytes > warnMb * 1048576 ? $"over {warnMb} MiB (warning)" : "ok";
            Check.Expect(e.FlatBytes <= failMb * 1048576, $"spvstats: {name} {e.Name}: {e.FlatBytes / 1048576:F2} MiB after full inlining (limit {failMb} MiB)");
            string compile = "";
            if (dev is not null && UsesFma(spv) && !dev.Info.ShaderFmaFloat32)
                compile = "skipped (needs VK_KHR_shader_fma) | ";
            else if (dev is not null)
            {
                double s = CompileSeconds(dev, spv, e.Name);
                compile = $"{s:F2} | ";
                log($"  {name} {e.Name}: compiled in {s:F2} s");
            }
            string shares = string.Join("; ", e.Shares.Select(x => $"{x.Name} ×{x.Copies:G4}{(x.Inlined ? " inlined" : " called")} {Kb(4 * x.Words)}"));
            sb.AppendLine($"| {e.Name} | {e.Functions} | {e.CallSites} | {Kb(4.0 * e.ReachableWords)} | {Kb(e.FlatBytes)} | {compile}{verdict} | {(shares == "" ? "-" : shares)} |");
        }
        if (shown.Length < rows.Length) sb.AppendLine($"| ({rows.Length - shown.Length} smaller entry points) | | | | | {(dev is null ? "" : "| ")}ok | |");
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>Pipeline creation plus one dispatch of zero work groups, wall seconds.</summary>
    static double CompileSeconds(GpuDevice dev, byte[] spv, string entry)
    {
        // Without debug info: the AMD driver (26.11.2) crashed (0xC0000005) building a slangc -g module.
        var code = SpirvStats.CodeOnly(spv);
        // The first compile on a device also pays for the compiler's one-time setup: done once
        // untimed, on a copy with a larger id bound (other bytes, so no in-memory cache hit).
        if (_warmed.Add(dev))
        {
            var other = (byte[])code.Clone();
            BitConverter.GetBytes(BitConverter.ToUInt32(other, 12) + 1).CopyTo(other, 12);
            var m = dev.LoadModule(other);
            dev.DispatchInspection(dev.InspectionPipeline(m, entry, IsaScan.Bindings(other)), new Dictionary<(uint, uint), GpuBuffer>(), [], 0, 1, 1, 600_000);
        }
        var sw = Stopwatch.StartNew();
        ulong module = dev.LoadModule(code);
        ulong pipe = dev.InspectionPipeline(module, entry, IsaScan.Bindings(code));
        dev.DispatchInspection(pipe, new Dictionary<(uint, uint), GpuBuffer>(), [], 0, 1, 1, 600_000);
        return sw.Elapsed.TotalSeconds;
    }

    /// <summary>The module declares OpCapability FMAKHR. Building it on a device without the
    /// feature is invalid, and crashed lavapipe (0xC0000005).</summary>
    static bool UsesFma(byte[] spv)
    {
        for (int i = 20; i + 8 <= spv.Length;)
        {
            uint h = BitConverter.ToUInt32(spv, i);
            if ((h & 0xFFFF) == 17 && BitConverter.ToUInt32(spv, i + 4) == 6030) return true;   // OpCapability FMAKHR
            if ((h & 0xFFFF) == 54) return false;   // capabilities come first; stop at the first function
            i += 4 * (int)Math.Max(h >> 16, 1);
        }
        return false;
    }

    static string? _codeOnlyDir;

    static readonly HashSet<GpuDevice> _warmed = new(ReferenceEqualityComparer.Instance);

    static string Kb(double bytes) => (bytes / 1024).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>shaders/size/copies.slang, built without and with debug info: the expected verdicts.</summary>
    static string Fixtures(int top, GpuDevice? dev, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("### Fixture: shaders/size/copies.slang (one heavy function used 5 times)");
        sb.AppendLine();
        var plain = SpirvStats.Parse(File.ReadAllBytes(Path.Combine(Shaders.Dir, "size", "copies.precise.spv")), top);
        var dbg = SpirvStats.Parse(File.ReadAllBytes(Path.Combine(Shaders.Dir, "size", "copies.precise-g.spv")), top);
        int wrong = 0;
        void Row(string what, bool ok, string got)
        {
            if (!ok) wrong++;
            sb.AppendLine($"| {what} | {got}{(ok ? "" : " **UNEXPECTED**")} |");
        }
        SpirvEntryStats E(SpirvStats s, string n) => s.Entries.Single(e => e.Name == n);
        sb.AppendLine("| check | result |");
        sb.AppendLine("|---|---|");
        string Show(SpirvFunctionShare? s, SpirvEntryStats e) => s is null ? "none"
            : $"{s.Name} ×{s.Copies:G4} {(s.Inlined ? "inlined" : "called")}, {Kb(4 * s.Words)} of {Kb(e.FlatBytes)} KiB";
        Row("debug info seen only in the -g build", !plain.HasDebugInfo && dbg.HasDebugInfo, $"{plain.HasDebugInfo} / {dbg.HasDebugInfo}");
        foreach (var n in new[] { "e_inlined", "e_oneline", "e_called", "e_small" })
            Row($"{n}: same code size with and without -g", E(plain, n).FlatWords == E(dbg, n).FlatWords,
                $"{Kb(E(plain, n).FlatBytes)} / {Kb(E(dbg, n).FlatBytes)} KiB");
        var codePlain = SpirvStats.CodeOnly(File.ReadAllBytes(Path.Combine(Shaders.Dir, "size", "copies.precise.spv")));
        var codeDbg = SpirvStats.CodeOnly(File.ReadAllBytes(Path.Combine(Shaders.Dir, "size", "copies.precise-g.spv")));
        Row("code-only module (what --compile builds): same length from both builds, no debug info left",
            codePlain.Length == codeDbg.Length && !SpirvStats.Parse(codeDbg).HasDebugInfo && SpirvStats.Parse(codeDbg).CodeWords * 4 == codeDbg.Length - 20,
            $"{Kb(codePlain.Length)} / {Kb(codeDbg.Length)} KiB");
        var ei = E(dbg, "e_inlined");
        var inl = ei.Shares.FirstOrDefault();
        Row("e_inlined (-g): largest contributor is heavyInlined, 5 inlined copies, at least half the entry point",
            inl is not null && inl.Name.StartsWith("heavyInlined") && inl.Inlined && inl.Copies == 5 && 2 * inl.Words >= ei.FlatWords, Show(inl, ei));
        var eo = E(dbg, "e_oneline");
        var one = eo.Shares.FirstOrDefault();
        Row("e_oneline (-g): largest contributor is heavyInlined, at least half the entry point (copies: a lower bound)",
            one is not null && one.Name.StartsWith("heavyInlined") && one.Inlined && 2 * one.Words >= eo.FlatWords, Show(one, eo));
        var ec = E(plain, "e_called");
        var call = ec.Shares.FirstOrDefault();
        Row("e_called: largest contributor is heavyCalled, 5 call paths, at least half the entry point",
            call is not null && call.Name.StartsWith("heavyCalled") && !call.Inlined && call.Copies == 5 && 2 * call.Words >= ec.FlatWords, Show(call, ec));
        double ratio = E(plain, "e_called").FlatWords / E(plain, "e_inlined").FlatWords;
        Row("e_called and e_inlined within 25% after full inlining", ratio > 0.8 && ratio < 1.25, $"ratio {ratio:F2}");
        Row("e_small: a fifth of e_inlined or less", E(plain, "e_small").FlatWords * 5 <= E(plain, "e_inlined").FlatWords,
            $"{Kb(E(plain, "e_small").FlatBytes)} KiB");
        Row("e_small (-g): no heavy function listed", !E(dbg, "e_small").Shares.Any(s => s.Name.StartsWith("heavy")),
            string.Join("; ", E(dbg, "e_small").Shares.Select(s => Show(s, E(dbg, "e_small")))) is var ss && ss != "" ? ss : "none");
        sb.AppendLine();
        sb.AppendLine(wrong == 0 ? "All fixture checks as expected." : $"**{wrong} fixture checks not as expected.**");
        sb.AppendLine();
        Check.Expect(wrong == 0, $"spvstats: {wrong} fixture checks not as expected");
        sb.Append(Module("size/copies.precise-g", File.ReadAllBytes(Path.Combine(Shaders.Dir, "size", "copies.precise-g.spv")), null, top, 2, 4, dev, log));
        return sb.ToString();
    }
}
