using System.Text;
using BitExact;

namespace BitExactCheck;

/// <summary>
/// The SPIR-V whitelist audit on the repository's own modules (must pass) and
/// on deliberately broken fixtures (must fail), including decorations
/// injected into an otherwise clean module.
/// </summary>
public static class AuditCheck
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("| module | entry points audited | expected | audit result |");
        sb.AppendLine("|---|---|---|---|");
        int wrong = 0;
        void Row(string name, byte[] spv, string[]? entries, bool shouldPass)
        {
            var r = SpirvAudit.Run(spv, entryPoints: entries);
            bool ok = r.Ok == shouldPass;
            if (!ok) wrong++;
            sb.AppendLine($"| {name} | {(entries is null ? "all" : string.Join(", ", entries))} | {(shouldPass ? "pass" : "reject")} | {(r.Ok ? "pass" : "reject")}: {r.Summary}{(ok ? "" : " **UNEXPECTED**")} |");
        }
        byte[] Load(string f) => File.ReadAllBytes(Path.Combine(Shaders.Dir, f));

        Row("selftest.precise (built with -DBX_AUDIT)", Load("selftest.precise.spv"), null, true);
        Row("kernels.audit", Load("kernels.audit.spv"), ["probe"], true);
        Row("kernels.audit", Load("kernels.audit.spv"), ["t_softfast", "t_transc", "t_noiseq", "b_div_dekker", "x_det", "x_det2"], true);
        Row("kernels.audit", Load("kernels.audit.spv"), ["x_noiseq", "x_divn", "x_ddet", "b_div_normal"], true);
        Row("kernels.audit (integer fields)", Load("kernels.audit.spv"), ["x_field_a", "x_field_b", "b_fld_parting", "b_fld_nodules", "b_fld_pebbles", "b_fld_vein", "b_fld_lenses", "b_fld_log", "b_fld_value", "b_fld_worley"], true);
        Row("kernels.precise (estimates inlined)", Load("kernels.precise.spv"), ["t_softfast"], false);
        Row("kernels.audit", Load("kernels.audit.spv"), ["t_hwmath"], false);
        Row("kernels.audit", Load("kernels.audit.spv"), ["t_reduce"], false);
        Row("kernels.default", Load("kernels.default.spv"), ["probe"], false);
        Row("primitives.audit", Load("primitives.audit.spv"), null, true);
        Row("terrain.audit", Load("terrain.audit.spv"), null, true);
        Row("basins.audit", Load("basins.audit.spv"), null, true);
        Row("fma.precise", Load("fma.precise.spv"), ["x_fma"], false);
        foreach (var f in Directory.GetFiles(Path.Combine(Shaders.Dir, "audit"), "*.spv").OrderBy(x => x))
        {
            string n = Path.GetFileNameWithoutExtension(f);
            Row($"audit/{n}", File.ReadAllBytes(f), null, n == "good_muladd.precise");
        }
        var good = Load(Path.Combine("audit", "good_muladd.precise.spv"));
        Row("good_muladd.precise + RelaxedPrecision", Inject(good, 0, null), null, false);
        Row("good_muladd.precise + FPFastMathMode AllowContract", Inject(good, 40, 0x10000), null, false);
        Row("good_muladd.precise + FPFastMathMode None", Inject(good, 40, 0), null, true);
        Row("good_muladd.precise without RoundingModeRTE", DropRte(good), null, false);
        // SpirvPatch.AddRoundingModeRte must restore exactly what the build script wrote.
        var repatched = SpirvPatch.AddRoundingModeRte(DropRte(good));
        bool same = repatched.AsSpan().SequenceEqual(good);
        if (!same) wrong++;
        Row($"good_muladd.precise without RoundingModeRTE, then SpirvPatch.AddRoundingModeRte ({(same ? "byte-identical to the build output" : "**differs from the build output**")})",
            repatched, null, true);
        var def = Load(Path.Combine("audit", "good_muladd.default.spv"));
        Row("good_muladd.default + SpirvPatch.AddRoundingModeRte (still no NoContraction)", SpirvPatch.AddRoundingModeRte(def), null, false);
        sb.AppendLine();
        sb.AppendLine(wrong == 0 ? "All verdicts as expected." : $"**{wrong} verdicts not as expected.**");
        Check.Expect(wrong == 0, $"audit: {wrong} verdicts not as expected");
        return sb.ToString();
    }

    /// <summary>Removes every OpExecutionMode ... RoundingModeRTE (the capability stays).</summary>
    static byte[] DropRte(byte[] spv)
    {
        var w = new uint[spv.Length / 4];
        Buffer.BlockCopy(spv, 0, w, 0, spv.Length);
        var o = new List<uint>(w.Take(5));
        int dropped = 0;
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (op == 16 && n >= 3 && w[i + 2] == 4462) dropped++;
            else o.AddRange(w.Skip(i).Take((int)n));
            i += (int)n;
        }
        if (dropped == 0) throw new InvalidOperationException("no RoundingModeRTE to remove");
        var b = new byte[o.Count * 4];
        Buffer.BlockCopy(o.ToArray(), 0, b, 0, b.Length);
        return b;
    }

    /// <summary>Adds OpDecorate %id decoration [operand] for the first decorated id.</summary>
    static byte[] Inject(byte[] spv, uint decoration, uint? operand)
    {
        var w = new uint[spv.Length / 4];
        Buffer.BlockCopy(spv, 0, w, 0, spv.Length);
        int at = -1; uint target = 0;
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (op == 71 && w[i + 2] == 42) { at = i + (int)n; target = w[i + 1]; }
            i += (int)n;
        }
        if (at < 0) throw new InvalidOperationException("no NoContraction decoration to imitate");
        var ins = operand is null ? new uint[] { (3u << 16) | 71, target, decoration } : [(4u << 16) | 71, target, decoration, operand.Value];
        var o = w.Take(at).Concat(ins).Concat(w.Skip(at)).ToArray();
        var b = new byte[o.Length * 4];
        Buffer.BlockCopy(o, 0, b, 0, b.Length);
        return b;
    }
}
