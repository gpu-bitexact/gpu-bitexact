using System.Text;
using BitExact;
using BitExact.Vulkan;
using BitExactCheck;

// bitexact-check: cross-vendor bit-exactness harness.
//
//   info        list devices for each API version; lint the SPIR-V variants
//   devopen     create and destroy each device once, no shader (first step on a new machine)
//   cpu         CPU-only checks (JIT contraction, soft div/sqrt vs IEEE, accuracy)
//   compare     run every test kernel on every device / API version / variant
//   bench       per-dispatch GPU time, NoContraction on/off, soft vs hardware
//   probe       run the device self-test on every device
//   exhaustive  all 2^32 inputs (--set unary,fast,divn,transc)
//   slangcpu    Slang-generated CPU DLLs vs the hand-written C#
//   prims       reduction, scan, radix sort, flow accumulation
//   flowprof    where the flow-accumulation time goes (per-pass timestamps)
//   depressions fill, flats, lakes, outlets, catchments, drainage (--sizes 10,12)
//   chunks      the depression pipeline chunk by chunk (--size 10)
//   erosion     implicit stream-power steps (--sizes 10:10,12:3)
//   cputerrain  the depression pipeline on the CPU: Slang DLL, lavapipe, C#
//   transfer    GPU <-> CPU communication: copies, submissions, queues, frames,
//               resident pipeline, stitching round trip, memory per cell, point queries
//   spvstats    entry-point size after full inlining, what makes it large (--compile times it)
//   all         info, cpu, probe, compare, bench, slangcpu, prims
//
// Options: --api 1.3,1.4   --device <index>   --out <file.md>   --validation
//          --add-icd <json> / --only-icd <json>  (extra Vulkan driver, this process only)
//          --shaders <dir>  --repeats <n>  --cpu-exhaustive

var opts = ParseArgs(args);
string cmd = opts.GetValueOrDefault("", "all");
if (opts.TryGetValue("shaders", out var sdir)) Shaders.Dir = sdir;
bool validation = opts.ContainsKey("validation");
uint[] apis = opts.GetValueOrDefault("api", "1.3,1.4").Split(',')
    .Select(s => s.Trim().Split('.')).Select(p => Vk.MakeVersion(uint.Parse(p[0]), uint.Parse(p[1]))).ToArray();
int? onlyDevice = opts.TryGetValue("device", out var ds) ? int.Parse(ds) : null;
if (opts.TryGetValue("pipeline-variant", out var pv)) Shaders.Pipeline = pv;
// The harness compiles many variants: driver disk caches off unless --driver-cache keep|<dir>.
Console.WriteLine(DriverShaderCache.Apply(opts.GetValueOrDefault("driver-cache")));
int repeats = int.Parse(opts.GetValueOrDefault("repeats", "50"));

// Extra Vulkan drivers for this process only (e.g. a software implementation
// unpacked somewhere, never installed): --add-icd adds to the system drivers,
// --only-icd replaces them. Nothing outside this process is changed.
if (opts.TryGetValue("add-icd", out var addIcd))
    Environment.SetEnvironmentVariable("VK_ADD_DRIVER_FILES", Path.GetFullPath(addIcd));
if (opts.TryGetValue("only-icd", out var onlyIcd))
    Environment.SetEnvironmentVariable("VK_DRIVER_FILES", Path.GetFullPath(onlyIcd));

// Implicit layers (overlays, capture tools) are not part of what is measured.
if (!opts.ContainsKey("keep-implicit-layers"))
    Environment.SetEnvironmentVariable("VK_LOADER_LAYERS_DISABLE", "~implicit~");

var md = new StringBuilder();
void Out(string s = "") { Console.WriteLine(s); md.AppendLine(s); }

Out($"# bitexact-check {cmd}");
Out();
Out($"- date: {DateTime.Now:yyyy-MM-dd HH:mm}");
Out($"- runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
Out($"- OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
Out();

switch (cmd)
{
    case "info": Info(); break;
    case "cpu": Cpu(); break;
    case "compare": Compare(); break;
    case "bench": Bench(); break;
    case "probe": Probe(); break;
    case "exhaustive": Exhaustive(); break;
    case "fma": Console.WriteLine(CpuChecks.FmaCheck()); break;
    case "slangcpu": SlangCpu(); break;
    case "prims": Prims(); break;
    case "flowprof": FlowProf(); break;
    case "depressions": DepressionsCmd(); break;
    case "chunks": ChunksCmd(); break;
    case "erosion": ErosionCmd(); break;
    case "cputerrain": CpuTerrainCmd(); break;
    case "features": Features(); break;
    case "devopen": DevOpen(); break;
    case "divbench":
    {
        Out("## Division estimates: cost (round 14)");
        Out();
        using var bctx = new VkContext(apis[^1], validation);
        string variant = opts.GetValueOrDefault("variant", "precise");
        var ks = opts.TryGetValue("kernels", out var kl) ? kl.Split(',') : DivBench.Default;
        foreach (int i in DeviceIndices(bctx))
        {
            using var dev = bctx.Open(i);
            Out(DivBench.Run(dev, Shaders.Load(variant), variant, ks, int.Parse(opts.GetValueOrDefault("repeats", "7")), Console.WriteLine));
        }
        break;
    }
    case "divest":
        Out("## Quotient estimates without hardware division: distance from the correctly rounded quotient"); Out();
        Out(opts.ContainsKey("clamp") ? DivEstimate.Clamp(Console.WriteLine) : DivEstimate.Run(int.Parse(opts.GetValueOrDefault("dividends-log2", "8")), Console.WriteLine));
        break;
    case "fmaprobe": FmaProbe(); break;
    case "logulp": Out("## Table log vs rational log: all positive normal inputs"); Out(); Out(CpuChecks.LogUlpExhaustive(Console.WriteLine)); break;
    case "spilltree": SpillTreeCmd(); break;
    case "sedmap":
        {
            var sp = opts.GetValueOrDefault("sediment", "0.5:8").Split(':');
            var sz = opts.GetValueOrDefault("sizes", "10:10").Split(':');
            Out("## Sediment: where the deposit goes");
            Out();
            Out(SedimentMap.Run(int.Parse(sz[0]), int.Parse(sz[1]), float.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(sp[1]), opts.GetValueOrDefault("png")));
            break;
        }
    case "stitch":
        Out("## Region stitching vs the whole map (CPU)");
        Out();
        foreach (var spec in opts.GetValueOrDefault("sizes", "10:7").Split(','))
        {
            var sp = spec.Split(':');
            Out(Stitching.Run(int.Parse(sp[0]), int.Parse(sp[1]), Console.WriteLine));
        }
        break;
    case "transfer": TransferCmd(); break;
    case "gpudriven": GpuDrivenRun(); break;
    case "cppfixture": CppFixture(); break;
    case "basinlib": BasinLibCmd(); break;
    case "basinext": BasinExtCmd(); break;
    case "audit": Out("## SPIR-V whitelist audit"); Out(); Out(AuditCheck.Run()); break;
    case "madtie": MadTieCmd(); break;
    case "shapes":
        {
            // --all (s_remap over all 2^32 inputs)  --threads 65536  --disasm <dir>
            Out("## Kernel shapes that change AMD's code generation (shaders/shapes.slang)");
            Out();
            foreach (uint api in apis)
            {
                using var ctx = new VkContext(api, validation);
                foreach (int i in DeviceIndices(ctx))
                {
                    using var dev = ctx.Open(i, new DeviceOptions(ShaderInfo: true));
                    Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
                    Out();
                    Out(Shapes.Report(dev, Console.WriteLine, opts.ContainsKey("all"), uint.Parse(opts.GetValueOrDefault("threads", "65536")),
                        opts.TryGetValue("disasm", out var dd) ? Path.Combine(dd, new string(dev.Info.Name.Where(char.IsLetterOrDigit).ToArray())) : null));
                }
            }
            break;
        }
    case "isa":
        {
            // --modules kernels,terrain  --variants precise,precise-dp  --disasm <dir>
            Out("## Driver ISA: float multiply-add instructions per entry point (VK_AMD_shader_info)");
            Out();
            using var ctx = new VkContext(apis[^1], validation);
            foreach (int i in DeviceIndices(ctx))
            {
                // With --spv every device builds the pipelines (ISA only where VK_AMD_shader_info exists).
                if (!opts.ContainsKey("spv") && !ctx.Devices[i].Extensions.Contains("VK_AMD_shader_info")) continue;
                using var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true, ShaderInfo: true));
                Out($"### {dev.Info.Name}");
                Out();
                if (opts.TryGetValue("spv", out var spvFiles))
                {
                    Out(IsaScan.RunFiles(dev, spvFiles.Split(','), opts.GetValueOrDefault("disasm"), Console.WriteLine));
                    continue;
                }
                Out(IsaScan.Run(dev, opts.GetValueOrDefault("modules", "kernels,primitives,terrain,basins,selftest,madtie").Split(','),
                    opts.GetValueOrDefault("variants", "precise,precise-dp").Split(','), opts.GetValueOrDefault("disasm"), Console.WriteLine));
            }
            break;
        }
    case "spvrun":
        {
            // --spv f --entry main --push f --bind 0=f,1=size:N --groups 1 --expect b:off:f --dump b:f --timeout-ms 20000; needs --device
            if (onlyDevice is null) { Console.Error.WriteLine("spvrun needs --device <index>"); return 2; }
            using var ctx = new VkContext(apis[^1], validation);
            using var dev = ctx.Open(onlyDevice.Value, new DeviceOptions(Int64Atomics: true));
            if (opts.ContainsKey("poison"))
            {
                // --poison: uninitialised locals filled three ways, with the loop watchdog (RULES.md §12)
                Out($"## Poison check: {Path.GetFileName(opts["spv"])} on {dev.Info.Name}");
                Out();
                Out(SpvRun.Poison(dev, opts, Console.WriteLine));
                break;
            }
            Out("| module | device | pipeline build | result | GPU time | wall |");
            Out("|---|---|---|---|---|---|");
            Out(SpvRun.Run(dev, opts, Console.WriteLine));
            break;
        }
    case "poison-fixtures":
        {
            // shaders/poison: bad_* must be reported by the poison check, good_* must pass, on every device.
            Out("## Poison check fixtures (shaders/poison): bad_* must be reported, good_* must pass");
            Out();
            using var ctx = new VkContext(apis[^1], validation);
            var rows = new List<string>();
            foreach (int i in DeviceIndices(ctx))
            {
                using var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true));
                foreach (var f in Directory.GetFiles(Path.Combine(Shaders.Dir, "poison"), "*.precise.spv").OrderBy(x => x))
                {
                    string n = Path.GetFileName(f);
                    bool shouldPass = n.StartsWith("good_");
                    var o = new Dictionary<string, string> { ["spv"] = f, ["bind"] = "0=size:64", ["timeout-ms"] = "20000" };
                    SpvRun.Poison(dev, o, Console.WriteLine, false, out int problems);
                    bool ok = (problems == 0) == shouldPass;
                    Check.Expect(ok, $"poison-fixtures: {n} on {dev.Info.Name}: {problems} problem(s), expected {(shouldPass ? "none" : "some")}");
                    rows.Add($"| {dev.Info.Name} | {n} | {(shouldPass ? "pass" : "reported")} | {(problems == 0 ? "pass" : $"reported ({problems})")}{(ok ? "" : " **UNEXPECTED**")} |");
                }
            }
            Out("| device | fixture | expected | poison check |");
            Out("|---|---|---|---|");
            foreach (var r in rows) Out(r);
            break;
        }
    case "dense":
        {
            // --sizes 10,12 --repeats 3: basin merging on dense basin numbers (bc_*) against bn_*
            var sizes = opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse).ToArray();
            int reps = int.Parse(opts.GetValueOrDefault("repeats", "3"));
            Out("## Basin merging: dense basin numbers and the edges between basins (bc_*) against bn_*");
            Out();
            using var ctx = new VkContext(apis[^1], validation);
            foreach (int i in DeviceIndices(ctx))
            {
                using var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true));
                Out($"### {dev.Info.Name} ({dev.Info.DriverInfo}), API {Vk.VersionString(apis[^1])}");
                Out();
                Out(Depressions.DenseReport(dev, sizes, reps, Console.WriteLine));
            }
            break;
        }    case "field":
        {
            // --samples-log2 28 --repeats 5 [--cpu-only]: integer 3D fields (bx_field) against the C# mirror, and their cost
            int lg2 = int.Parse(opts.GetValueOrDefault("samples-log2", "28"));
            int reps = int.Parse(opts.GetValueOrDefault("repeats", "5"));
            Out("## Integer 3D fields (bx_field): bits against the C# mirror (IntField), cost of one evaluation");
            Out();
            Out(FieldCheck.SlotShares());
            Out();
            Out(FieldCheck.CpuBench());
            Out();
            if (opts.ContainsKey("cpu-only")) break;
            using var ctx = new VkContext(apis[^1], validation);
            foreach (int i in DeviceIndices(ctx))
            {
                using var dev = ctx.Open(i);
                ulong module = dev.LoadModule(Shaders.Load(opts.GetValueOrDefault("variant", "precise")));
                Out($"### {dev.Info.Name} ({dev.Info.DriverInfo}), API {Vk.VersionString(apis[^1])}");
                Out();
                Out($"{1UL << lg2} inputs per kernel (half a dense 512 × 512 × 1024 block around the origin, half hashed points anywhere):");
                Out();
                Out(FieldCheck.Check(dev, module, 1UL << lg2, Console.WriteLine));
                Out();
                Out(FieldCheck.Bench(dev, module, reps));
            }
            break;
        }    case "spvstats":
        {
            // --spv a,b --entry x --top 5 --warn-mb 2 --fail-mb 4 --compile (needs --device)
            Out("## SPIR-V size per entry point after full inlining");
            Out();
            VkContext? sctx = null;
            Out(SpvStatsCmd.Run(opts, () =>
            {
                if (onlyDevice is null) throw new ArgumentException("spvstats --compile needs --device <index>");
                sctx = new VkContext(apis[^1], validation);
                var d = sctx.Open(onlyDevice.Value, new DeviceOptions(Int64Atomics: true, ShaderFma: sctx.Devices[onlyDevice.Value].ShaderFmaFloat32));
                Out($"Compile times on {d.Info.Name}: pipeline creation plus one dispatch of zero work groups.");
                Out();
                return d;
            }, Console.WriteLine));
            sctx?.Dispose();
            break;
        }
    case "detulp":Out("## det tier: error over all 2^32 inputs (CPU mirror)"); Out(); Out(ExhaustiveRun.DetUlp(Console.WriteLine)); break;
    case "all": Info(); Cpu(); Probe(); Compare(); Bench(); SlangCpu(); Prims(); break;
    default: Console.Error.WriteLine($"unknown command '{cmd}'"); return 2;
}

if (opts.TryGetValue("out", out var outPath))
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
    File.WriteAllText(outPath, md.ToString());
    Console.WriteLine($"wrote {outPath}");
}
if (Check.Failures.Count > 0)
{
    Console.Error.WriteLine($"{Check.Failures.Count} check(s) failed:");
    foreach (var f in Check.Failures) Console.Error.WriteLine("  " + f);
    return 3;
}
return 0;

IEnumerable<int> DeviceIndices(VkContext ctx) =>
    onlyDevice is int d ? [d] : Enumerable.Range(0, ctx.Devices.Count);

void Prims()
{
    Out("## Deterministic parallel primitives and flow accumulation (precise variant)");
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            Console.WriteLine($"prims: API {Vk.VersionString(api)}, {dev.Info.Short}");
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out("| workload | GPU vs CPU | GPU time | notes |");
            Out("|---|---|---|---|");
            Out(Primitives.Report(dev, Console.WriteLine));
        }
    }
}

void FlowProf()
{
    Out("## Where the flow-accumulation time goes (precise variant)");
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            foreach (var lg in opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse))
                Out(FlowProfile.Run(dev, lg, Console.WriteLine));
        }
    }
}

void DepressionsCmd()
{
    Out("## Depression handling: fill, flats, lakes, drainage (precise variant)");
    Out();
    var cache = new SortedDictionary<int, Depressions.Result>();
    foreach (var lg in opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse))
    {
        Console.WriteLine($"depressions: CPU reference {1 << lg}^2");
        cache[lg] = Depressions.RunCpu(lg, 0xF10Au, 8);
    }
    Out("CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): " +
        string.Join("; ", cache.Select(kv => $"{1 << kv.Key}² {kv.Value.Us / 1000:F0} ms")));
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            bool basins = opts.ContainsKey("basins");
            using var dev = ctx.Open(i, basins ? new DeviceOptions(Int64Atomics: true) : null);
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out(Depressions.Report(dev, Console.WriteLine, cache, opts.TryGetValue("methods", out var ms) ? ms.Split(',').Select(int.Parse).ToArray() : basins ? [0, 1, 2, 3, 4] : [0]));
        }
    }
}

void ChunksCmd()
{
    int lg = int.Parse(opts.GetValueOrDefault("size", "10"));
    Out($"## Chunked computation of the {1 << lg}² depression pipeline (precise variant)");
    Out();
    Console.WriteLine("chunks: CPU reference");
    var cpu = Depressions.RunCpu(lg, 0xF10Au, 8);
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out(Chunks.Report(dev, lg, cpu, Console.WriteLine));
        }
    }
}

// Known answers for tools/SelfTestCpp: the DeviceProbe table and its pinned
// digest, and FNV-1a digests of the 1024² depression outputs of the CPU reference.
void CppFixture()
{
    string path = opts.GetValueOrDefault("file", "tools/SelfTestCpp/fixtures.h");
    ulong Fnv(IEnumerable<uint> words)
    {
        ulong h = 0xCBF29CE484222325UL;
        foreach (uint w in words) for (int b = 0; b < 4; b++) { h ^= (w >> (8 * b)) & 0xFF; h *= 0x100000001B3UL; }
        return h;
    }
    var sb = new StringBuilder();
    sb.AppendLine("// Generated by `dotnet run --project tools/BitExactCheck -c Release -- cppfixture`.");
    sb.AppendLine("// The same known answers as the C# self-test (src/BitExact/DeviceProbe.cs) and");
    sb.AppendLine("// the CPU reference of the depression pipeline (tools/BitExactCheck/Depressions.cs).");
    sb.AppendLine("#pragma once");
    sb.AppendLine("#include <cstdint>");
    sb.AppendLine();
    sb.AppendLine("// DeviceProbe.Inputs(): 64 entries of 4 words.");
    sb.AppendLine("static const uint32_t kProbeInputs[64 * 4] = {");
    foreach (var e in DeviceProbe.Inputs()) sb.AppendLine($"    0x{e.X:X8}u, 0x{e.Y:X8}u, 0x{e.Z:X8}u, 0x{e.W:X8}u,");
    sb.AppendLine("};");
    sb.AppendLine($"// FNV-1a 64 of the expected outputs (DeviceProbe.ExpectedDigest).");
    sb.AppendLine($"static const uint64_t kProbeDigest = 0x{DeviceProbe.ExpectedDigest:X16}ull;");
    sb.AppendLine();
    Console.WriteLine("cppfixture: CPU depression pipeline 1024^2");
    var r = Depressions.RunCpu(10, 0xF10Au, 8);
    sb.AppendLine("// Depression pipeline on the 1024^2 fixed-point fBm map (seed 0xF10A, 8 octaves):");
    sb.AppendLine("// FNV-1a 64 over the words of each output of the CPU reference (priority-flood, BFS).");
    sb.AppendLine($"static const uint64_t kDepHeights  = 0x{Fnv(r.HeightBits):X16}ull;");
    sb.AppendLine($"static const uint64_t kDepFilled   = 0x{Fnv(r.W):X16}ull;   // W, order-preserving height keys");
    sb.AppendLine($"static const uint64_t kDepFlatDist = 0x{Fnv(r.Dist):X16}ull;");
    sb.AppendLine($"static const uint64_t kDepReceiver = 0x{Fnv(r.Receiver):X16}ull;");
    sb.AppendLine($"static const uint64_t kDepArea     = 0x{Fnv(r.Area):X16}ull;");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    File.WriteAllText(path, sb.ToString().ReplaceLineEndings("\n"));
    Out($"wrote {path}");
}

// slang/bx_basins.slang: GPU kernels vs the Slang CPU library vs the C# references.
void BasinLibCmd()
{
    string dll = opts.GetValueOrDefault("dll", Path.Combine(Shaders.Dir, OperatingSystem.IsWindows() ? "bx_basins_cpu.clang.dll" : "bx_basins_cpu.clang.so"));
    var sizes = opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse).ToArray();
    Out("## Library module bx_basins: GPU, CPU library, C# reference");
    Out();
    using var ctx = new VkContext(apis[^1], validation);
    var devs = DeviceIndices(ctx).Where(i => ctx.Devices[i].DeviceType != "cpu").Select(i => ctx.Open(i, new DeviceOptions(Int64Atomics: true))).ToList();
    try { Out(BasinLib.Run(dll, sizes, () => devs, Console.WriteLine)); }
    finally { foreach (var d in devs) d.Dispose(); }
}

// bx_basins with caller edge keys and outlets: GPU kernels (every selected
// device, software ones too), the Slang CPU library (--dll none skips it), C# reference.
void BasinExtCmd()
{
    string dllOpt = opts.GetValueOrDefault("dll", Path.Combine(Shaders.Dir, OperatingSystem.IsWindows() ? "bx_basins_cpu.clang.dll" : "bx_basins_cpu.clang.so"));
    string? dll = dllOpt == "none" ? null : dllOpt;
    var sizes = opts.GetValueOrDefault("sizes", "9,11").Split(',').Select(int.Parse).ToArray();
    Out("## Library module bx_basins: caller edge keys and outlets");
    Out();
    using var ctx = new VkContext(apis[^1], validation);
    var devs = DeviceIndices(ctx).Select(i => ctx.Open(i, new DeviceOptions(Int64Atomics: true))).ToList();
    try { Out(BasinExt.Run(dll, sizes, devs, Console.WriteLine)); }
    finally { foreach (var d in devs) d.Dispose(); }
}

void TransferCmd()
{
    // --parts copies,fixed,overlap,frames,resident,stitch,vram,points  --sizes 12 (resident, stitch, points)  --steps 3
    var parts = opts.GetValueOrDefault("parts", "copies,fixed,overlap,frames,resident,stitch,vram,points").Split(',').ToHashSet();
    int lg = int.Parse(opts.GetValueOrDefault("sizes", "12").Split(',')[0]);
    int steps = int.Parse(opts.GetValueOrDefault("steps", "3"));
    Out("## GPU <-> CPU communication");
    Out();
    Out("GPU times from timestamps; host-side times are wall clock (median; a series whose 90th percentile exceeds twice its median was measured once more and is marked †).");
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            if (ctx.Devices[i].DeviceType == "cpu") continue;
            using (var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true, Lanes: true)))
            {
                Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
                Out();
                Out(Transfer.Facts(dev));
                if (parts.Contains("copies")) { Out("#### Copies"); Out(); Out(Transfer.Copies(dev, Console.WriteLine)); }
                if (parts.Contains("fixed")) { Out("#### Fixed costs"); Out(); Out(Transfer.Fixed(dev, Console.WriteLine)); }
                if (parts.Contains("overlap")) { Out("#### Copy and compute at the same time"); Out(); Out(Transfer.Overlap(dev, Console.WriteLine)); }
                if (parts.Contains("resident")) { Out("#### Resident pipeline vs per-step readback"); Out(); Out(Transfer.Resident(dev, lg, steps, Console.WriteLine)); }
                if (parts.Contains("stitch")) { Out("#### Stitching: GPU vs CPU round trip"); Out(); Out(Transfer.Stitch(dev, lg, 8, Console.WriteLine)); }
                if (parts.Contains("vram")) { Out("#### Device memory per cell"); Out(); Out(Transfer.Vram(dev, [11, 12], Console.WriteLine)); }
                if (parts.Contains("points")) { Out("#### Point queries"); Out(); Out(Transfer.Points(dev, lg, Console.WriteLine)); }
            }
            if (parts.Contains("frames")) { Out("#### Frame-like load with background compute"); Out(); Out(Transfer.Frames(ctx, i, Console.WriteLine)); }
        }
    }
}

void SpillTreeCmd()
{
    Out("## Lake spill tree (minimum spanning tree of the basin graph, raw saddle keys)");
    Out();
    var cache = new SortedDictionary<int, SpillTree.Tree>();
    foreach (var lg in opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse))
    {
        Console.WriteLine($"spilltree: CPU reference {1 << lg}^2");
        cache[lg] = SpillTree.RunCpu(lg);
    }
    Out("CPU reference (C#: own D8 basins, all cross-basin cell pairs, sort, Kruskal): " + string.Join("; ", cache.Select(kv => $"{1 << kv.Key}² {kv.Value.Ms:F0} ms")));
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true));
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out(SpillTree.Report(dev, cache, Console.WriteLine));
        }
    }
}

void GpuDrivenRun()
{
    Out("## Erosion steps: host-driven against GPU-driven (one command buffer)");
    Out();
    Out("Submissions include the initial height map and the final readbacks (host-driven: heights, area; GPU-driven: status, one control word block per step, heights, area). GPU ms = sum of the timestamped submissions; wall ms = the whole call, readbacks included. Median of interleaved repeats.");
    Out();
    if (opts.TryGetValue("sediment", out var sedOpt))      // --sediment G:rounds
    {
        var sp = sedOpt.Split(':');
        Erosion.G = float.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture);
        Erosion.SedRounds = sp.Length > 1 ? int.Parse(sp[1]) : 8;
        Out($"Sediment: deposition coefficient G = {Erosion.G}, {Erosion.SedRounds} Jacobi rounds per step.");
        Out();
    }
    int repeats = int.Parse(opts.GetValueOrDefault("repeats", "3"));
    var specs = opts.GetValueOrDefault("sizes", "10:3,12:3").Split(',').Select(x => x.Split(':')).Select(x => (lg: int.Parse(x[0]), steps: int.Parse(x[1]))).ToList();
    var cpu = new Dictionary<(int, int), Erosion.Outcome>();
    foreach (var (lg, steps) in specs.Where(x => x.lg <= 10)) { Console.WriteLine($"gpudriven: CPU reference {1 << lg}^2 x{steps}"); cpu[(lg, steps)] = Erosion.Cpu(lg, steps); }
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            if (ctx.Devices[i].DeviceType == "cpu") continue;
            using var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: true));
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out("| map | pipeline | submissions | GPU ms | wall ms | rounds per step, bits |");
            Out("|---|---|---|---|---|---|");
            foreach (var (lg, steps) in specs)
                Out(GpuDrivenCmd.Run(dev, lg, steps, repeats, Console.WriteLine, cpu.GetValueOrDefault((lg, steps)), int.Parse(opts.GetValueOrDefault("tilebound", "0"))).TrimEnd());
            Out();
        }
    }
}

void ErosionCmd()
{
    if (opts.TryGetValue("sediment", out var sedOpt))      // --sediment G:rounds
    {
        var sp = sedOpt.Split(':');
        Erosion.G = float.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture);
        Erosion.SedRounds = sp.Length > 1 ? int.Parse(sp[1]) : 8;
    }
    Out("## Stream-power erosion, implicit steps (precise variant)");
    Out();
    Out($"dt·K = {Erosion.DtK}, dt·U = {Erosion.DtU}, m = 1/2, n = 1; receivers over the depression-filled surface; lakes and the map edge are terminal.");
    if (Erosion.SedRounds > 0)
        Out($"Sediment: deposition coefficient G = {Erosion.G}, {Erosion.SedRounds} synchronous Jacobi rounds per step (upstream eroded volume in 64-bit fixed point, 2^-32 units).");
    Out();
    var cache = new SortedDictionary<(int, int), Erosion.Outcome>();
    foreach (var spec in opts.GetValueOrDefault("sizes", "10:10,12:3").Split(','))
    {
        var parts = spec.Split(':');
        int lg = int.Parse(parts[0]), steps = int.Parse(parts[1]);
        Console.WriteLine($"erosion: CPU reference {1 << lg}^2 x{steps}");
        cache[(lg, steps)] = Erosion.Cpu(lg, steps);
        if (Erosion.SedRounds > 0)
            Out($"{1 << lg}² ×{steps}: largest |h^(k+1) − h^(k)| per Jacobi round in the last step (CPU): " + string.Join(", ", Erosion.LastResiduals.Select(x => x.ToString("E2"))));
    }
    Out("CPU reference (C#, parallel where the GPU is): " + string.Join("; ", cache.Select(kv => $"{1 << kv.Key.Item1}² ×{kv.Key.Item2} {kv.Value.Ms:F0} ms ({kv.Value.RouteMs / kv.Value.Ms * 100:F0}% routing)")));
    Out();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            bool basins = opts.ContainsKey("basins");
            using var dev = ctx.Open(i, basins || Erosion.SedRounds > 0 ? new DeviceOptions(Int64Atomics: true) : null);
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out(Erosion.Report(dev, cache, Console.WriteLine, basins ? [false, true] : [false]));
        }
    }
}

void CpuTerrainCmd()
{
    Out("## No-GPU path: the depression pipeline on the CPU");
    Out();
    var sizes = opts.GetValueOrDefault("sizes", "10,12").Split(',').Select(int.Parse).ToArray();
    using var ctx = new VkContext(apis[^1], validation);
    int lvp = Enumerable.Range(0, ctx.Devices.Count).FirstOrDefault(i => ctx.Devices[i].DeviceType == "cpu", -1);
    Out(CpuTerrain.Report(sizes, lvp < 0 ? "(no software Vulkan device present; pass --add-icd to include lavapipe)" : null, lg =>
    {
        if (lvp < 0) return null;
        using var dev = ctx.Open(lvp);
        Console.WriteLine($"  lavapipe {1 << lg}^2");
        using var d = new Depressions(dev);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = d.RunGpu(lg, 0xF10Au, 8);
        return (sw.Elapsed.TotalMilliseconds, r);
    }, Console.WriteLine));
}

void Features()
{
    Out("## Device features relevant to bit-exactness");
    Out();
    Out("| device | API | VK_KHR_shader_fma | shaderFmaFloat32 | shaderInt64 | shaderBufferInt64Atomics | VK_KHR_shader_float_controls2 | DenormPreserve32 | DenormFlushToZero32 | RTE32 | SignedZeroInfNanPreserve32 |");
    Out("|---|---|---|---|---|---|---|---|---|---|---|");
    using var ctx = new VkContext(apis[^1], validation);
    foreach (var d in ctx.Devices)
        Out($"| {d.Name} | {Vk.VersionString(d.ApiVersion)} | {d.Extensions.Contains("VK_KHR_shader_fma")} | {d.ShaderFmaFloat32} | {d.ShaderInt64} | {d.BufferInt64Atomics} | {d.Extensions.Contains("VK_KHR_shader_float_controls2")} | {d.DenormPreserveF32} | {d.DenormFlushToZeroF32} | {d.RoundingRteF32} | {d.SignedZeroInfNanPreserveF32} |");
    Out();
}

// The smallest test of a new device: create it and destroy it once, no shader.
void DevOpen()
{
    Out("## Device create and destroy (no shader)");
    Out();
    Out("| device | driver | create ms | destroy ms |");
    Out("|---|---|---|---|");
    using var ctx = new VkContext(apis[^1], validation);
    foreach (int i in DeviceIndices(ctx))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var dev = ctx.Open(i, new DeviceOptions(Int64Atomics: ctx.Devices[i].BufferInt64Atomics));
        double create = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        dev.Dispose();
        Out($"| {ctx.Devices[i].Name} | {ctx.Devices[i].DriverName} {ctx.Devices[i].DriverInfo} | {create:F1} | {sw.Elapsed.TotalMilliseconds:F1} |");
    }
    Out();
}

void FmaProbe()
{
    Out("## OpFmaKHR probe (VK_KHR_shader_fma; second-generation baseline)");
    Out();
    using var ctx = new VkContext(apis[^1], validation);
    foreach (var info in ctx.Devices)
    {
        if (!info.ShaderFmaFloat32) { Out($"- {info.Name}: VK_KHR_shader_fma / shaderFmaFloat32 not available"); continue; }
        using var dev = ctx.Open(info.Index, new DeviceOptions(ShaderFma: true));
        ulong module = dev.LoadModule(File.ReadAllBytes(Path.Combine(Shaders.Dir, "fma.precise.spv")));
        static uint Canon(float v) => float.IsNaN(v) ? 0x7FC00000u : BitConverter.SingleToUInt32Bits(v);
        static float F(uint b) => BitConverter.UInt32BitsToSingle(b);
        static bool Tiny(float v) { uint m = BitConverter.SingleToUInt32Bits(v) & 0x7FFFFFFFu; return m != 0 && m < 0x00800000u; }
        static uint Lane(float a, float b, float c)
        {
            float r = MathF.FusedMultiplyAdd(a, b, c);
            return Tiny(a) || Tiny(b) || Tiny(c) || (BitConverter.SingleToUInt32Bits(r) & 0x7FFFFFFFu) < 0x00800000u ? 0xFFFFFFFFu : Canon(r);
        }
        Out("- " + ExhaustiveRun.Run(dev, module, "x_fma", ["fma(x, h1, h2)", "fma(h1, h2, x)", "markDiv(x, h) in safe band", "markDiv(h, x) in safe band"], x =>
        {
            float a = F(x), b = F(BitExact.Cpu.Hash.Pcg(x)), c = F(BitExact.Cpu.Hash.Pcg(x ^ 0x9E3779B9u));
            uint p0 = BitExact.Cpu.Hash.Pcg(x), p1 = BitExact.Cpu.Hash.Pcg(x ^ 0x85EBCA6Bu);
            uint d0 = ExhaustiveRun.InSafeBand(x, p0) ? BitExact.Cpu.SoftMath.SoftDivBits(x, p0) : 0u;
            uint d1 = ExhaustiveRun.InSafeBand(p1, x) ? BitExact.Cpu.SoftMath.SoftDivBits(p1, x) : 0u;
            return new BitExact.Cpu.U4(Lane(a, b, c), Lane(b, c, a), d0, d1);
        }, Console.WriteLine));
        Runner.BenchFilter = ["b_div_hw", "b_div_normal", "b_div_mark"];
        var res = Runner.Bench(Vk.VersionString(apis[^1]), dev, [("precise", module)], 1u << 22, repeats, 5);
        double hw = res.First(r => r.Kernel == "b_div_hw").MedianUs;
        Out($"- {info.Name}, 64-step division chains: " + string.Join(", ", res.Select(r => $"{r.Kernel} {r.MedianUs:F1} µs (×{r.MedianUs / hw:F2})")));
    }
    Out();
}

void MadTieCmd()
{
    // --threads 65536  --disasm <dir> (driver ISA through VK_AMD_shader_info, where available)
    Out("## Multiply-add ties in large kernels (shaders/madtie.slang)");
    Out();
    uint threads = uint.Parse(opts.GetValueOrDefault("threads", "65536"));
    string? disasmDir = opts.GetValueOrDefault("disasm");
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i, new DeviceOptions(ShaderInfo: disasmDir is not null));
            Out($"### {dev.Info.Name}, API {Vk.VersionString(api)}");
            Out();
            Out(MadTie.Report(dev, Console.WriteLine, threads, disasmDir is not null,
                disasmDir is null ? null : Path.Combine(disasmDir, new string(dev.Info.Name.Where(char.IsLetterOrDigit).ToArray()))));
        }
    }
}

void SlangCpu()
{
    var dlls = opts.GetValueOrDefault("dll", string.Join(",", Directory.GetFiles(Shaders.Dir, "bx_cpu.*.dll").OrderBy(x => x)))
        .Split(',', StringSplitOptions.RemoveEmptyEntries);
    Out("## Slang-generated CPU reference vs hand-written C#");
    Out();
    foreach (var d in dlls) Out($"- `{Path.GetFileName(d)}`");
    Out();
    Out(SlangCpuCheck.Compare(dlls));
    Out(SlangCpuCheck.Speed(dlls));
    if (opts.ContainsKey("cpu-exhaustive"))
    {
        foreach (var d in dlls) Out("- " + SlangCpuCheck.Exhaustive(d));
        Out();
    }
}

void Info()
{
    Out("## Devices");
    Out();
    using (var ctx = new VkContext(Vk.MakeVersion(1, 4), validation))
    {
        Out("| # | device | vendor | type | driver | driver version | Vulkan | conformance | subgroup | timestamp ns | denorm preserve f32 | denorm FTZ f32 | RTE f32 | signed-zero/inf/nan preserve f32 |");
        Out("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var d in ctx.Devices)
            Out($"| {d.Index} | {d.Name} | {d.Vendor} | {d.DeviceType} | {d.DriverName} {d.DriverInfo} | {d.DriverVersion} | {Vk.VersionString(d.ApiVersion)} | {d.Conformance} | {d.SubgroupSize} | {d.TimestampPeriodNs} | {d.DenormPreserveF32} | {d.DenormFlushToZeroF32} | {d.RoundingRteF32} | {d.SignedZeroInfNanPreserveF32} |");
    }
    Out();
    Out("## SPIR-V variants");
    Out();
    Out("| variant | SPIR-V | contractible float ops | with NoContraction | DenormPreserve 32 | entry points |");
    Out("|---|---|---|---|---|---|");
    foreach (var v in new[] { "default", "fast", "precise", "precise-dp" })
    {
        var path = Path.Combine(Shaders.Dir, $"kernels.{v}.spv");
        if (!File.Exists(path)) continue;
        var s = SpirvInfo.Parse(File.ReadAllBytes(path));
        Out($"| {v} | {s.VersionString} | {s.FloatOps} | {s.NoContractionOnFloatOps} | {s.DenormPreserve32} | {s.EntryPoints.Count} |");
    }
    Out();
}

void Cpu()
{
    Out("## CPU reference checks");
    Out();
    Out("```");
    Out(CpuChecks.FmaCheck().TrimEnd());
    Out(CpuChecks.SoftDivCheck());
    if (opts.ContainsKey("cpu-exhaustive")) Out(CpuChecks.SoftSqrtExhaustive());
    Out("```");
    Out();
    Out("Accuracy against a double-precision reference (2^20 uniform samples per row):");
    Out();
    Out(CpuChecks.Accuracy());
    Out("Software exp/log/atan2/pow (Slang CPU build) against a double-precision reference:");
    Out();
    Out(CpuChecks.AccuracySlang());
    Out(CpuChecks.FixedVsFloat());
    if (!DeviceProbe.CpuReferenceOk(out var dg))
        Out($"WARNING: probe CPU digest 0x{dg:X16} does not match the pinned value 0x{DeviceProbe.ExpectedDigest:X16}");
    else
        Out($"Probe CPU digest matches pinned value 0x{dg:X16}.");
    Out();
}

void Probe()
{
    Out("## Device self-test (probe)");
    Out();
    Out("| API | device | SPIR-V variant | result | detail | time ms |");
    Out("|---|---|---|---|---|---|");
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            // The audit build (precise + -DBX_AUDIT) keeps the exempted estimates out of line.
            foreach (var (v, lint) in new[] { ("audit", true), ("precise", true), ("default", true), ("default", false) })
            {
                var r = DeviceProbe.Run(dev, Shaders.Load(v), lint);
                string name = v == "audit" ? "precise + -DBX_AUDIT" : v == "precise" ? "precise (estimates inlined)" : lint ? v : $"{v} (lint off)";
                Out($"| {Vk.VersionString(api)} | {dev.Info.Name} | {name} | {(r.Passed ? "PASS" : "FAIL")} | {r.Reason} | {r.ElapsedMs:F1} |");
            }
        }
    }
    Out();
}

void Compare()
{
    var tests = Suite.All();
    var rows = new List<LaneResult>();
    var software = new HashSet<string>();
    var combos = new List<string>();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            if (dev.Info.DeviceType == "cpu") software.Add(dev.Info.Name);
            foreach (var v in Shaders.Variants)
            {
                if (!Shaders.Supported(dev.Info, v)) { Console.WriteLine($"skip {v} on {dev.Info.Name}: no DenormPreserve f32"); continue; }
                Console.WriteLine($"compare: API {Vk.VersionString(api)}, {dev.Info.Short}, {v}");
                ulong module = dev.LoadModule(Shaders.Load(v));
                rows.AddRange(Runner.Compare(Vk.VersionString(api), dev, v, module, tests));
                string combo = $"{v}@{Vk.VersionString(api)}";
                if (!combos.Contains(combo)) combos.Add(combo);
            }
        }
    }
    // Order columns by variant then API.
    combos = combos.OrderBy(c => Array.IndexOf(Shaders.Variants, c.Split('@')[0])).ThenBy(c => c).ToList();

    Out("## Bit-exact comparison against the CPU reference");
    Out();
    Out($"Each cell: `=` means all elements bit-identical to the CPU; otherwise identical/total and the largest ulp difference. {Suite.N} elements per input set unless noted (t_reduce: 256 groups).");
    Out();
    foreach (var dev in rows.Select(r => r.Device).Distinct())
    {
        Out($"### {dev}");
        Out();
        Out("| test | expect | lane | " + string.Join(" | ", combos) + " |");
        Out("|---|---|---|" + string.Concat(combos.Select(_ => "---|")));
        foreach (var g in rows.Where(r => r.Device == dev).GroupBy(r => (r.Test, r.Lane)))
        {
            var first = g.First();
            var cells = combos.Select(c =>
            {
                var r = g.FirstOrDefault(x => $"{x.Variant}@{x.Api}" == c);
                if (r is null) return "n/a";
                if (r.Same == r.Total) return "=";
                string ulp = r.MaxUlp == long.MaxValue ? "" : $" ≤{r.MaxUlp}ulp";
                return $"{r.Same}/{r.Total}{ulp}";
            });
            Out($"| {first.Test} | {first.Expectation} | {first.Lane} | " + string.Join(" | ", cells) + " |");
        }
        Out();
    }

    // GPU vs GPU: for each variant/API, which lanes differ between devices?
    Out("### GPU vs GPU (same variant and API, all devices)");
    Out();
    Out("Lanes where the devices do not all produce identical bits (precise-dp is compared only where supported):");
    Out();
    foreach (bool withSoftware in software.Count > 0 ? new[] { false, true } : new[] { false })
    {
        if (withSoftware)
            Out($"Including the software implementation ({string.Join(", ", software)}; it does not fuse multiply-add, so agreement with it is a third reference, not cross-vendor evidence):");
        else
            Out("Hardware GPUs only:");
        Out();
        foreach (var c in combos)
        {
            var sel = rows.Where(r => $"{r.Variant}@{r.Api}" == c && (withSoftware || !software.Contains(r.Device))).ToList();
            var diff = sel.GroupBy(r => (r.Test, r.Lane))
                .Where(g => g.Count() > 1 && g.Select(r => r.Digest).Distinct().Count() > 1)
                .Select(g => $"{g.Key.Test}[{g.Key.Lane}]").ToList();
            int devs = sel.Select(r => r.Device).Distinct().Count();
            Out($"- {c} ({devs} devices): " + (devs < 2 ? "single device" : diff.Count == 0 ? "none" : string.Join(", ", diff)));
        }
        Out();
    }
    Out();

    Out("### Mismatch examples (first differing element per lane, precise variant)");
    Out();
    foreach (var r in rows.Where(r => r.Variant == "precise" && r.Same != r.Total && r.Example != "").GroupBy(r => (r.Device, r.Test, r.Lane)).Select(g => g.First()))
        Out($"- {r.Device} API {r.Api} {r.Test} [{r.Lane}]: {r.Example}");
    Out();

    var csv = new StringBuilder("api,device,variant,test,expectation,lane,same,total,max_ulp\n");
    foreach (var r in rows)
        csv.AppendLine($"{r.Api},\"{r.Device}\",{r.Variant},{r.Test},{r.Expectation},\"{r.Lane}\",{r.Same},{r.Total},{(r.MaxUlp == long.MaxValue ? "inf" : r.MaxUlp.ToString())}");
    if (opts.TryGetValue("out", out var o))
        File.WriteAllText(Path.ChangeExtension(o, ".compare.csv"), csv.ToString());
}

void Bench()
{
    int rounds = int.Parse(opts.GetValueOrDefault("rounds", "7"));
    if (opts.TryGetValue("kernels", out var kf)) Runner.BenchFilter = kf.Split(',');
    int reps = int.Parse(opts.GetValueOrDefault("repeats", "15"));
    var res = new List<BenchResult>();
    foreach (uint api in apis)
    {
        using var ctx = new VkContext(api, validation);
        foreach (int i in DeviceIndices(ctx))
        {
            using var dev = ctx.Open(i);
            // Size the grid so a dispatch is long enough to time reliably.
            uint elements = dev.Info.DeviceType switch { "discrete" => 1u << 22, "cpu" => 1u << 16, _ => 1u << 20 };
            var modules = (opts.TryGetValue("variants", out var vl) ? vl.Split(',') : Shaders.Variants).Where(v => Shaders.Supported(dev.Info, v))
                .Select(v => (v, dev.LoadModule(Shaders.Load(v)))).ToList();
            Console.WriteLine($"bench: API {Vk.VersionString(api)}, {dev.Info.Short}, {elements} threads");
            res.AddRange(Runner.Bench(Vk.VersionString(api), dev, modules, elements, reps, rounds));
        }
    }
    Out("## Cost");
    Out();
    Out($"GPU time per dispatch from timestamps. Variants are interleaved over {rounds} rounds of {reps} dispatches; the value is the median of the per-round medians. b_fbm = 8 octaves of 3D gradient noise per thread; the other kernels run a dependent chain of 64 operations per thread (for division the divisor changes every step, so 1/b cannot be hoisted). Inputs are generated in the kernel, output goes to device-local memory.");
    Out();
    foreach (var g in res.GroupBy(r => (r.Device, r.Api)))
    {
        var vs = g.Select(r => r.Variant).Distinct().ToList();
        Out($"### {g.Key.Device}, API {g.Key.Api}, {g.First().Elements} threads");
        Out();
        Out("| kernel | " + string.Join(" | ", vs.Select(v => $"{v} µs")) + " | precise / default |" + (vs.Contains("precise-dp") ? " precise-dp / default |" : ""));
        Out("|---|" + string.Concat(vs.Select(_ => "---|")) + "---|" + (vs.Contains("precise-dp") ? "---|" : ""));
        foreach (var k in g.GroupBy(r => r.Kernel))
        {
            double d = k.First(r => r.Variant == "default").MedianUs, p = k.First(r => r.Variant == "precise").MedianUs;
            string row = $"| {k.Key} | " + string.Join(" | ", vs.Select(v => $"{k.First(r => r.Variant == v).MedianUs:F1}")) + $" | {p / d:F3} |";
            if (vs.Contains("precise-dp")) row += $" {k.First(r => r.Variant == "precise-dp").MedianUs / d:F3} |";
            Out(row);
        }
        Out();
        Out("| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |");
        Out("|---|---|---|---|---|");
        foreach (var (op, swk) in new[] { ("div", "b_div_soft"), ("div", "b_div_fast"), ("div", "b_div_normal"), ("div", "b_div_rcp"), ("div", "b_div_det"), ("div", "b_div_normal_det"), ("sqrt", "b_sqrt_soft"), ("sqrt", "b_sqrt_fast"),
                                          ("sin", "b_sin_soft"), ("exp2", "b_exp2_soft"), ("exp", "b_exp_soft"), ("log", "b_log_soft"),
                                          ("atan2", "b_atan2_soft"), ("pow", "b_pow_soft") })
        {
            var hw = g.FirstOrDefault(r => r.Kernel == $"b_{op}_hw" && r.Variant == "precise");
            var sw = g.FirstOrDefault(r => r.Kernel == swk && r.Variant == "precise");
            if (hw is null || sw is null) continue;
            double perOp = sw.MedianUs * 1000.0 / ((double)sw.Elements * sw.Iters);
            Out($"| {swk[2..]} | {hw.MedianUs:F1} | {sw.MedianUs:F1} | {sw.MedianUs / hw.MedianUs:F2} | {perOp:F4} |");
        }
        Out();
    }
}

void Exhaustive()
{
    var sets = opts.GetValueOrDefault("set", "unary,fast,transc").Split(',');
    Out("## Exhaustive checks (all 2^32 inputs, precise variant)");
    Out();
    if (sets.Contains("noiseqcpu"))
    {
        Out("- " + NoiseExhaustive.CpuExhaustive(Console.WriteLine));
        if (!opts.ContainsKey("device")) return;
    }
    using var ctx = new VkContext(apis[^1], validation);
    foreach (int i in DeviceIndices(ctx))
    {
        using var dev = ctx.Open(i);
        Console.WriteLine($"exhaustive: {dev.Info.Short}");
        ulong module = dev.LoadModule(Shaders.Load(opts.GetValueOrDefault("variant", "precise")));
        if (sets.Contains("unary"))
            Out($"- {dev.Info.Name} (API {Vk.VersionString(apis[^1])}): " + Runner.Exhaustive(dev, module, Console.WriteLine));
        if (sets.Contains("fast"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_fast", ["softDivFast(x, pcg(x))", "softDivFast(pcg(x'), x)", "softSqrtFast(x)"], ExhaustiveRun.FastRef, Console.WriteLine));
        if (sets.Contains("divn"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_divn", ["softDivNormal(x, pcg(x))", "softDivNormal(pcg(x'), x)", "softDivRcp(x, pcg(x))", "softDivRcp(pcg(x'), x)"], ExhaustiveRun.DivNRef, Console.WriteLine));
        if (sets.Contains("ddet"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_ddet", ["softDivDet(x, pcg(x))", "softDivDet(pcg(x'), x)", "softDivNormalDet(x, pcg(x)) in contract"], ExhaustiveRun.DDetRef, Console.WriteLine));
        if (sets.Contains("divn2"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_divn2", ["softDivNormal EST 2 + 1 step (x, pcg(x))", "EST 2 + 1 step (pcg(x'), x)", "EST 3 + 2 steps (x, pcg(x))", "EST 3 + 2 steps (pcg(x'), x)"], ExhaustiveRun.DivNRef, Console.WriteLine));
        if (sets.Contains("fasthw"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_fasthw", ["softDivFastHw(x, pcg(x))", "softDivFastHw(pcg(x'), x)", "softDivNormalHw(x, pcg(x)) in contract"], ExhaustiveRun.DDetRef, Console.WriteLine));
        if (sets.Contains("det"))
        {
            Out("- " + ExhaustiveRun.Run(dev, module, "x_det", ["detRcp(x)", "detSqrt(x)", "detRsqrt(x)", "detDiv(x, h)"], ExhaustiveRun.DetRef, Console.WriteLine));
            Out("- " + ExhaustiveRun.Run(dev, module, "x_det2", ["detDiv(h, x)", "crDivDekker(x, h)", "crDivDekker(h, x)"], ExhaustiveRun.Det2Ref, Console.WriteLine));
        }
        if (sets.Contains("noiseq"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_noiseq", ["gradNoise3Q", "fbm3Q (2 octaves)"], NoiseExhaustive.Ref, Console.WriteLine));
        if (sets.Contains("transc"))
            Out("- " + ExhaustiveRun.Run(dev, module, "x_transc", ["softExp(x)", "softLog(x)", "softAtan2(x, h)", "softPow(x, h)"], null, Console.WriteLine));
    }
    Out();
}

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (int i = 0; i < a.Length; i++)
    {
        if (a[i].StartsWith("--"))
        {
            string k = a[i][2..];
            if (i + 1 < a.Length && !a[i + 1].StartsWith("--")) d[k] = a[++i];
            else d[k] = "true";
        }
        else d[""] = a[i];
    }
    return d;
}
