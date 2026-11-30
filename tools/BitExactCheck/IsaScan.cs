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

    /// <summary>
    /// The descriptor bindings a module declares (set, binding, VkDescriptorType,
    /// count), from its OpVariable / OpDecorate / OpType* instructions, for any
    /// module (not only this runner's fixed layout).
    /// </summary>
    public static List<(uint Set, uint Binding, uint Type, uint Count)> Bindings(byte[] spv)
    {
        var w = new uint[spv.Length / 4];
        Buffer.BlockCopy(spv, 0, w, 0, spv.Length);
        var set = new Dictionary<uint, uint>(); var bind = new Dictionary<uint, uint>();
        var bufferBlock = new HashSet<uint>();
        var ptr = new Dictionary<uint, (uint Sc, uint Pointee)>();
        var image = new Dictionary<uint, (uint Dim, uint Sampled)>();
        var arr = new Dictionary<uint, (uint Elem, uint LenId)>();
        var rtarr = new Dictionary<uint, uint>();
        var sampler = new HashSet<uint>(); var sampled = new HashSet<uint>(); var accel = new HashSet<uint>();
        var consts = new Dictionary<uint, uint>();
        var vars = new List<(uint Id, uint Type, uint Sc)>();
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (n == 0) break;
            switch (op)
            {
                case 71 when n >= 4 && w[i + 2] == 34: set[w[i + 1]] = w[i + 3]; break;      // DescriptorSet
                case 71 when n >= 4 && w[i + 2] == 33: bind[w[i + 1]] = w[i + 3]; break;     // Binding
                case 71 when n >= 3 && w[i + 2] == 3: bufferBlock.Add(w[i + 1]); break;      // BufferBlock
                case 32: ptr[w[i + 1]] = (w[i + 2], w[i + 3]); break;                        // OpTypePointer
                case 25: image[w[i + 1]] = (w[i + 3], w[i + 7]); break;                      // OpTypeImage
                case 26: sampler.Add(w[i + 1]); break;
                case 27: sampled.Add(w[i + 1]); break;
                case 28: arr[w[i + 1]] = (w[i + 2], w[i + 3]); break;                        // OpTypeArray
                case 29: rtarr[w[i + 1]] = w[i + 2]; break;                                  // OpTypeRuntimeArray
                case 5341: accel.Add(w[i + 1]); break;
                case 43 when n >= 4: consts[w[i + 2]] = w[i + 3]; break;                     // OpConstant
                case 59: vars.Add((w[i + 2], w[i + 1], w[i + 3])); break;                    // OpVariable
            }
            i += (int)n;
        }
        var list = new List<(uint, uint, uint, uint)>();
        foreach (var (id, type, sc) in vars)
        {
            if (!bind.TryGetValue(id, out uint b)) continue;
            uint s = set.GetValueOrDefault(id);
            uint t = ptr.TryGetValue(type, out var p) ? p.Pointee : type, count = 1;
            if (arr.TryGetValue(t, out var a)) { count = consts.GetValueOrDefault(a.LenId, 1u); t = a.Elem; }
            else if (rtarr.TryGetValue(t, out var e)) t = e;
            uint dt = sc switch
            {
                12 => 7u,                                                                   // StorageBuffer
                2 => bufferBlock.Contains(t) ? 7u : 6u,                                     // Uniform: BufferBlock or UBO
                _ => image.TryGetValue(t, out var im) ? (im.Dim == 5 ? (im.Sampled == 2 ? 5u : 4u) : (im.Sampled == 2 ? 3u : 2u))
                   : sampler.Contains(t) ? 0u : sampled.Contains(t) ? 1u : accel.Contains(t) ? 1000150000u : 7u,
            };
            list.Add((s, b, dt, count));
        }
        return list;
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
                ulong ip = dev.InspectionPipeline(module, e, Bindings(bytes));
                string? isa = dev.Disassembly(ip) ?? dev.ExecutableInfo(ip);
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
