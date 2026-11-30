using System.Text;
using System.Text.RegularExpressions;
using BitExact.Vulkan;

namespace BitExactCheck;

/// <summary>
/// Driver ISA of every entry point of some modules (VK_AMD_shader_info): counts
/// of the float multiply-add instructions, which NoContraction should keep out.
/// </summary>
public static class IsaScan
{
    public static string[] EntryPoints(byte[] spv)
    {
        var w = new uint[spv.Length / 4];
        Buffer.BlockCopy(spv, 0, w, 0, spv.Length);
        var names = new List<string>();
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (op == 15)
            {
                var bytes = new List<byte>();
                for (int j = i + 3; j < i + n; j++)
                    for (int b = 0; b < 4; b++) { byte c = (byte)(w[j] >> (8 * b)); if (c == 0) goto done; bytes.Add(c); }
                done:
                names.Add(Encoding.ASCII.GetString(bytes.ToArray()));
            }
            i += (int)Math.Max(n, 1u);
        }
        return names.ToArray();
    }

    static readonly Regex Fused = new(@"\bv_(mad|mac|fma|fmac|fmamk|fmaak|madmk|madak|pk_fma|dot2)[a-z0-9_]*f32[a-z0-9_]*", RegexOptions.Compiled);
    static readonly Regex Legacy = new(@"\bv_(mad|mac)_legacy[a-z0-9_]*", RegexOptions.Compiled);

    /// <summary>Any SPIR-V files (for example an application's own kernels, with and
    /// without DenormPreserve): the multiply-add instructions per entry point, and
    /// the full ISA written to <paramref name="dumpDir"/>.</summary>
    public static string RunFiles(GpuDevice dev, IEnumerable<string> files, string? dumpDir, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| file | entry | multiply-add instructions | float add / sub / mul instructions |");
        sb.AppendLine("|---|---|---|---|");
        var plain = new Regex(@"\bv_(add|sub|subrev|mul)_f32[a-z0-9_]*", RegexOptions.Compiled);
        foreach (var f in files)
        {
            var bytes = File.ReadAllBytes(f);
            ulong module = dev.LoadModule(bytes);
            foreach (var e in EntryPoints(bytes))
            {
                string? isa = dev.Disassembly(dev.Pipeline(module, e));
                if (isa is null) { sb.AppendLine($"| {Path.GetFileName(f)} | {e} | no ISA | |"); continue; }
                if (dumpDir is not null)
                {
                    Directory.CreateDirectory(dumpDir);
                    File.WriteAllText(Path.Combine(dumpDir, $"{Path.GetFileNameWithoutExtension(f)}.{e}.isa.txt"), isa);
                }
                string Count(Regex r) => string.Join(", ", r.Matches(isa).GroupBy(x => x.Value).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}"));
                string fm = Count(Fused);
                sb.AppendLine($"| {Path.GetFileName(f)} | {e} | {(fm.Length == 0 ? "none" : fm)} | {Count(plain)} |");
                log($"  isa {Path.GetFileName(f)} {e}");
            }
        }
        return sb.ToString();
    }

    public static string Run(GpuDevice dev, IEnumerable<string> modules, IEnumerable<string> variants, string? dumpDir, Action<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| module | entry | " + string.Join(" | ", variants.Select(v => $"{v}: multiply-add instructions")) + " |");
        sb.AppendLine("|---|---|" + string.Concat(variants.Select(_ => "---|")));
        foreach (var m in modules)
        {
            var spvs = variants.Select(v => Path.Combine(Shaders.Dir, $"{m}.{v}.spv")).ToArray();
            if (!File.Exists(spvs[0])) continue;
            var entries = EntryPoints(File.ReadAllBytes(spvs[0]));
            var mods = spvs.Select(p => File.Exists(p) ? dev.LoadModule(File.ReadAllBytes(p)) : 0UL).ToArray();
            foreach (var e in entries)
            {
                var cells = new List<string>();
                for (int k = 0; k < mods.Length; k++)
                {
                    if (mods[k] == 0) { cells.Add("—"); continue; }
                    string? isa;
                    try { isa = dev.Disassembly(dev.Pipeline(mods[k], e)); }
                    catch (Exception ex) { cells.Add("error: " + ex.Message); continue; }
                    if (isa is null) { cells.Add("no ISA"); continue; }
                    if (dumpDir is not null)
                    {
                        Directory.CreateDirectory(dumpDir);
                        File.WriteAllText(Path.Combine(dumpDir, $"{m}.{e}.{variants.ElementAt(k)}.isa.txt"), isa);
                    }
                    var counts = Fused.Matches(isa).Select(x => x.Value.Split('_').Length > 2 ? x.Value : x.Value)
                        .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}");
                    string c = string.Join(", ", counts);
                    cells.Add(c.Length == 0 ? "none" : c);
                }
                if (cells.Any(c => c != "none")) sb.AppendLine($"| {m} | {e} | " + string.Join(" | ", cells) + " |");
                log($"  isa {m} {e}: {string.Join(" | ", cells)}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("Entries with no multiply-add instruction in any variant are not listed.");
        return sb.ToString();
    }
}
