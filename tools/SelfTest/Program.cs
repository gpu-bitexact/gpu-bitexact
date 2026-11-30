using System.Text;
using System.Text.Json;
using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

// bitexact-selftest: can this machine's Vulkan devices be trusted for
// bit-exact compute? Runs the device self-test (DeviceProbe) on every device
// and prints one verdict per device.
//
//   dotnet run --project tools/SelfTest -c Release [-- --spv <selftest.precise.spv>] [--add-icd <icd.json>]
//              [--json <file>] [--md <file>] [--bench]
//
// --json / --md write a summary per device (model, driver, API version, float
// controls, optional features, probe result and, with --bench, the speed of
// the software functions relative to the hardware instruction, measured with
// kernels.precise.spv).
//
// Exit code: 0 if at least one hardware device passed, 1 otherwise. With
// --accept-software a passing software device (lavapipe, SwiftShader) counts
// too: for CI regression runs on machines without a GPU, not as evidence.

string? spvPath = null, jsonPath = null, mdPath = null;
bool bench = args.Contains("--bench");
bool acceptSoftware = args.Contains("--accept-software");
// Driver disk caches off (each run compiles fresh variants), unless --driver-cache keep|<dir>.
string? cacheChoice = null;
for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--driver-cache") cacheChoice = args[i + 1];
Console.WriteLine(DriverShaderCache.Apply(cacheChoice));
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--spv") spvPath = args[i + 1];
    if (args[i] == "--add-icd") Environment.SetEnvironmentVariable("VK_ADD_DRIVER_FILES", Path.GetFullPath(args[i + 1]));
    if (args[i] == "--json") jsonPath = args[i + 1];
    if (args[i] == "--md") mdPath = args[i + 1];
}
spvPath ??= Locate("selftest.precise.spv");
if (spvPath is null || !File.Exists(spvPath))
{
    Console.Error.WriteLine("selftest.precise.spv not found; run scripts/build-shaders.ps1 or pass --spv");
    return 2;
}
Environment.SetEnvironmentVariable("VK_LOADER_LAYERS_DISABLE", "~implicit~");
var spirv = File.ReadAllBytes(spvPath);
var benchSpv = bench ? Locate("kernels.precise.spv") : null;

bool cpuOk = DeviceProbe.CpuReferenceOk(out ulong digest);
var audit = SpirvAudit.Run(spirv);
Console.WriteLine($"CPU reference: {(cpuOk ? "OK" : $"BROKEN (digest 0x{digest:X16}; is the JIT contracting?)")}");
Console.WriteLine($"SPIR-V: {Path.GetFileName(spvPath)}, audit {audit.Summary}");
Console.WriteLine();
Console.WriteLine($"{"#",-2} {"device",-36} {"type",-10} {"driver",-22} {"api",-8} {"denormals",-10} verdict");

int trusted = 0;
var rows = new List<Dictionary<string, object?>>();
using var ctx = new VkContext(Vk.MakeVersion(1, 3));
foreach (var info in ctx.Devices)
{
    string verdict;
    ProbeResult? r = null;
    Dictionary<string, double>? ratios = null;
    try
    {
        using var dev = ctx.Open(info.Index);
        r = DeviceProbe.Run(dev, spirv);
        bool software = info.DeviceType == "cpu";
        verdict = !r.Passed ? $"NO: {r.Reason}"
            : software ? "PASS, software implementation: a third reference, not evidence for GPUs"
            : "YES: bit-identical to the CPU reference";
        if (r.Passed && (!software || acceptSoftware)) trusted++;
        if (benchSpv != null && dev.HasTimestamps) ratios = Ratios(dev, File.ReadAllBytes(benchSpv));
    }
    catch (Exception e)
    {
        verdict = $"NO: {e.Message}";
    }
    string denorm = info.DenormPreserveF32 ? "can keep" : "may flush";
    Console.WriteLine($"{info.Index,-2} {Trim(info.Name, 36),-36} {info.DeviceType,-10} {Trim(info.DriverInfo, 22),-22} {Vk.VersionString(info.ApiVersion),-8} {denorm,-10} {verdict}");
    rows.Add(new()
    {
        ["index"] = info.Index,
        ["name"] = info.Name,
        ["vendor"] = info.Vendor,
        ["vendorId"] = $"0x{info.VendorId:X4}",
        ["deviceId"] = $"0x{info.DeviceId:X4}",
        ["type"] = info.DeviceType,
        ["driverName"] = info.DriverName,
        ["driverInfo"] = info.DriverInfo,
        ["driverVersion"] = info.DriverVersion,
        ["apiVersion"] = Vk.VersionString(info.ApiVersion),
        ["conformance"] = info.Conformance,
        ["floatControls"] = new Dictionary<string, object>
        {
            ["shaderDenormPreserveFloat32"] = info.DenormPreserveF32,
            ["shaderDenormFlushToZeroFloat32"] = info.DenormFlushToZeroF32,
            ["shaderRoundingModeRTEFloat32"] = info.RoundingRteF32,
            ["shaderSignedZeroInfNanPreserveFloat32"] = info.SignedZeroInfNanPreserveF32,
            ["denormBehaviorIndependence"] = info.DenormBehaviorIndependence,
        },
        ["features"] = new Dictionary<string, object>
        {
            ["VK_KHR_shader_fma.shaderFmaFloat32"] = info.ShaderFmaFloat32,
            ["shaderInt64"] = info.ShaderInt64,
            ["shaderBufferInt64Atomics"] = info.BufferInt64Atomics,
        },
        ["probe"] = r is null ? null : new Dictionary<string, object>
        {
            ["passed"] = r.Passed,
            ["reason"] = r.Reason,
            ["laneMismatches"] = ProbeResult.LaneNames.Zip(r.LaneMismatches).ToDictionary(p => p.First, p => (object)p.Second),
            ["ms"] = Math.Round(r.ElapsedMs, 2),
        },
        ["verdict"] = verdict,
        ["softwareOverHardware"] = ratios,
    });
}
Console.WriteLine();
Console.WriteLine(trusted > 0 ? $"{trusted} device(s) can be used for bit-exact results; use the CPU path elsewhere."
    : "No device passed: use the CPU path.");

var summary = new Dictionary<string, object?>
{
    ["tool"] = "bitexact-selftest",
    ["date"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
    ["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
    ["runtime"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
    ["scope"] = "Vulkan SPIR-V compiled with NoContraction (slangc -fp-mode precise); not WebGPU/WGSL",
    ["cpuReference"] = cpuOk ? "ok" : $"broken, digest 0x{digest:X16}",
    ["spirv"] = Path.GetFileName(spvPath),
    ["spirvAudit"] = audit.Summary,
    ["trustedDevices"] = trusted,
    ["devices"] = rows,
};
if (jsonPath != null)
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }) + "\n");
if (mdPath != null)
    File.WriteAllText(mdPath, Markdown(summary, rows));
return cpuOk && trusted > 0 ? 0 : 1;

// Median time of software function / hardware instruction, 2^20 threads,
// 64 calls per thread (the bench kernels of kernels.slang).
static Dictionary<string, double> Ratios(GpuDevice dev, byte[] spv)
{
    ulong module = dev.LoadModule(spv);
    const uint n = 1u << 20, groups = n / 64;
    using var outBuf = dev.CreateBuffer((ulong)n * 16, MemoryKind.DeviceOnly);
    double Time(string k, uint iters)
    {
        ulong p = dev.Pipeline(module, k);
        var pc = new KernelParams(n, iters, 7, 0);
        dev.Dispatch(p, null, outBuf, pc, groups, 2);
        var us = dev.Dispatch(p, null, outBuf, pc, groups, 15);
        Array.Sort(us);
        return us[us.Length / 2];
    }
    for (int w = 0; w < 10; w++) Time("b_fbm", 8);
    var pairs = new (string Name, string Soft, string Hw)[]
    {
        ("softDivFast / a÷b", "b_div_fast", "b_div_hw"),
        ("softDiv / a÷b", "b_div_soft", "b_div_hw"),
        ("detDiv / a÷b", "b_det_div", "b_div_hw"),
        ("softSqrtFast / sqrt", "b_sqrt_fast", "b_sqrt_hw"),
        ("softSin / sin", "b_sin_soft", "b_sin_hw"),
        ("softExp / exp", "b_exp_soft", "b_exp_hw"),
        ("softLog / log", "b_log_soft", "b_log_hw"),
        ("softPow / pow", "b_pow_soft", "b_pow_hw"),
    };
    var res = new Dictionary<string, double>();
    foreach (var (name, soft, hw) in pairs)
        res[name] = Math.Round(Time(soft, 64) / Time(hw, 64), 2);
    return res;
}

static string Markdown(Dictionary<string, object?> s, List<Dictionary<string, object?>> rows)
{
    var sb = new StringBuilder();
    sb.AppendLine("# bitexact-selftest summary");
    sb.AppendLine();
    foreach (var k in new[] { "date", "os", "runtime", "scope", "cpuReference", "spirv", "spirvAudit", "trustedDevices" })
        sb.AppendLine($"- {k}: {s[k]}");
    sb.AppendLine();
    sb.AppendLine("| # | device | type | driver | API | denorm preserve / flush | RTE | SZInfNan | FMA ext | int64 atomics | probe | verdict |");
    sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
    foreach (var r in rows)
    {
        var fc = (Dictionary<string, object>)r["floatControls"]!;
        var ft = (Dictionary<string, object>)r["features"]!;
        var pr = r["probe"] as Dictionary<string, object>;
        string probe = pr is null ? "not run" : (bool)pr["passed"] ? $"pass ({pr["ms"]} ms)" : $"fail: {pr["reason"]}";
        sb.AppendLine($"| {r["index"]} | {r["name"]} | {r["type"]} | {r["driverInfo"]} | {r["apiVersion"]} | {fc["shaderDenormPreserveFloat32"]} / {fc["shaderDenormFlushToZeroFloat32"]} | {fc["shaderRoundingModeRTEFloat32"]} | {fc["shaderSignedZeroInfNanPreserveFloat32"]} | {ft["VK_KHR_shader_fma.shaderFmaFloat32"]} | {ft["shaderBufferInt64Atomics"]} | {probe} | {r["verdict"]} |");
    }
    var withRatios = rows.Where(r => r["softwareOverHardware"] is not null).ToList();
    if (withRatios.Count > 0)
    {
        sb.AppendLine();
        sb.AppendLine("Software function time / hardware instruction time (median, 2^20 threads × 64 calls):");
        sb.AppendLine();
        var names = ((Dictionary<string, double>)withRatios[0]["softwareOverHardware"]!).Keys.ToList();
        sb.AppendLine("| device | " + string.Join(" | ", names) + " |");
        sb.AppendLine("|---|" + string.Concat(names.Select(_ => "---|")));
        foreach (var r in withRatios)
        {
            var d = (Dictionary<string, double>)r["softwareOverHardware"]!;
            sb.AppendLine($"| {r["name"]} | " + string.Join(" | ", names.Select(n => $"×{d[n]:F2}")) + " |");
        }
    }
    return sb.ToString();
}

static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

static string? Locate(string file)
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
    {
        var p = Path.Combine(d.FullName, "shaders", "bin", file);
        if (File.Exists(p)) return p;
    }
    return null;
}
