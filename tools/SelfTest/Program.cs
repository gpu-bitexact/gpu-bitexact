using BitExact;
using BitExact.Vulkan;

// bitexact-selftest: can this machine's Vulkan devices be trusted for
// bit-exact compute? Runs the device self-test (DeviceProbe) on every device
// and prints one verdict per device.
//
//   dotnet run --project tools/SelfTest -c Release [-- --spv <selftest.precise.spv>] [--add-icd <icd.json>]
//
// Exit code: 0 if at least one hardware device passed, 1 otherwise.

string? spvPath = null;
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--spv") spvPath = args[i + 1];
    if (args[i] == "--add-icd") Environment.SetEnvironmentVariable("VK_ADD_DRIVER_FILES", Path.GetFullPath(args[i + 1]));
}
spvPath ??= Locate("selftest.precise.spv");
if (spvPath is null || !File.Exists(spvPath))
{
    Console.Error.WriteLine("selftest.precise.spv not found; run scripts/build-shaders.ps1 or pass --spv");
    return 2;
}
Environment.SetEnvironmentVariable("VK_LOADER_LAYERS_DISABLE", "~implicit~");
var spirv = File.ReadAllBytes(spvPath);

bool cpuOk = DeviceProbe.CpuReferenceOk(out ulong digest);
Console.WriteLine($"CPU reference: {(cpuOk ? "OK" : $"BROKEN (digest 0x{digest:X16}; is the JIT contracting?)")}");
Console.WriteLine($"SPIR-V: {Path.GetFileName(spvPath)}, {(SpirvInfo.Parse(spirv).FullyNoContraction ? "every float op NoContraction" : "NOT compiled with -fp-mode precise")}");
Console.WriteLine();
Console.WriteLine($"{"#",-2} {"device",-36} {"type",-10} {"driver",-22} {"api",-8} {"denormals",-10} verdict");

int trusted = 0;
using var ctx = new VkContext(Vk.MakeVersion(1, 3));
foreach (var info in ctx.Devices)
{
    string verdict;
    try
    {
        using var dev = ctx.Open(info.Index);
        var r = DeviceProbe.Run(dev, spirv);
        bool software = info.DeviceType == "cpu";
        verdict = !r.Passed ? $"NO: {r.Reason}"
            : software ? "PASS, software implementation: a third reference, not evidence for GPUs"
            : "YES: bit-identical to the CPU reference";
        if (r.Passed && !software) trusted++;
    }
    catch (Exception e)
    {
        verdict = $"NO: {e.Message}";
    }
    string denorm = info.DenormPreserveF32 ? "can keep" : "may flush";
    Console.WriteLine($"{info.Index,-2} {Trim(info.Name, 36),-36} {info.DeviceType,-10} {Trim(info.DriverInfo, 22),-22} {Vk.VersionString(info.ApiVersion),-8} {denorm,-10} {verdict}");
}
Console.WriteLine();
Console.WriteLine(trusted > 0 ? $"{trusted} device(s) can be used for bit-exact results; use the CPU path elsewhere."
    : "No device passed: use the CPU path.");
return cpuOk && trusted > 0 ? 0 : 1;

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
