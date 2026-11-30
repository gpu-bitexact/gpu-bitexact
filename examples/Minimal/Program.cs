using BitExact;
using BitExact.Cpu;
using BitExact.Vulkan;

// Minimal use of the library: check the device, compute a height map on the
// GPU, and compare it bit for bit with the CPU. Compile heights.slang first
// (command at the top of that file), then: dotnet run --project examples/Minimal
const int Side = 256, N = Side * Side;
const uint Seed = 42, Octaves = 8, OriginX = 1_000_000;

// Declare RoundingModeRTE on every entry point (RULES.md §2; slangc has no
// option for it). DeviceProbe's audit rejects a module without it.
var spirv = SpirvPatch.AddRoundingModeRte(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "heights.spv")));
using var ctx = new VkContext(Vk.MakeVersion(1, 3));
using var dev = ctx.Open(0);

// 1. Self-test: if the device does not reproduce the CPU, do not use it.
var probe = DeviceProbe.Run(dev, spirv);
Console.WriteLine($"{dev.Info.Name}: self-test {(probe.Passed ? "passed" : "FAILED: " + probe.Reason)}");
if (!probe.Passed) return 1;

// 2. GPU: one dispatch, four heights per thread. DenormPreserve is added where
// the device reports it (RULES.md §2), as DeviceProbe did for the probe.
using var output = dev.CreateBuffer(N * 4, MemoryKind.Readback);
ulong pipe = dev.Pipeline(dev.LoadModule(SpirvPatch.ForDevice(spirv, dev.Info)), "heights");
dev.Dispatch(pipe, null, output, new KernelParams(N, Octaves, Seed, OriginX), N / 4 / 64);
var gpu = output.AsSpan<uint>();

// 3. CPU: the C# mirror of the same function.
int same = 0;
for (int i = 0; i < N; i++)
{
    uint x = OriginX + (uint)(i & 255), y = (uint)(i >> 8);
    float h = FixedNoise.Fbm3Q((int)(x >> 6), (int)(y >> 6), 0, (x & 63) << 10, (y & 63) << 10, 0, Seed, Octaves);
    if (BitConverter.SingleToUInt32Bits(h) == gpu[i]) same++;
}
Console.WriteLine($"{same}/{N} heights bit-identical to the CPU");
return same == N ? 0 : 1;
