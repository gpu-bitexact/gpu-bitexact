# gpu-bitexact

Bit-exact compute across GPU vendors and the CPU, with Vulkan and Slang.

Procedural generation, simulation and lockstep games need *the same input to
give the same bits on every machine*. This repository shows that a
disciplined subset of float math is bit-exact across vendors, packages it as
a small Slang library with a CPU reference, and measures where the boundaries
are. Measured on an NVIDIA RTX 3080 Ti and an AMD Radeon iGPU (Vulkan 1.3 and
1.4), with Mesa lavapipe as a third, software reference: noise, fBm,
correctly rounded division and sqrt, sin/exp/log/atan2/pow, reductions,
scans, sorting, flow accumulation, depression filling, lakes and stream-power
erosion all give identical bits on every device and on the CPU.
Numbers: [REPORT.md](REPORT.md). Rules and their evidence: [RULES.md](RULES.md).

## 1. Can I trust the GPUs in this machine?

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.363.0'
./scripts/build-shaders.ps1
dotnet run --project tools/SelfTest -c Release
```

One line per Vulkan device: `YES` (bit-identical to the CPU reference), `NO`
with the reason, or `PASS, software implementation` for CPU drivers such as
lavapipe. The exit code is 0 if at least one hardware device passed.

## 2. Use it in your project

1. **Copy** `shaders/lib/*.slang` into your shader tree and `import` what you
   need (`bx_hash`, `bx_noise`, `bx_softmath`, `bx_terrain`).
2. **Compile with** `slangc -fp-mode precise` (puts `NoContraction` on every
   float operation; without it drivers fuse multiply-adds differently).
3. **Check the device at start-up** with the same SPIR-V you will run:
   ```csharp
   var probe = DeviceProbe.Run(device, spirv);   // src/BitExact/DeviceProbe.cs
   if (!probe.Passed) UseCpuPath();              // probe.Reason says why
   ```
   Your module needs a `probe` entry point; copy it from `shaders/selftest.slang`.
4. **Write kernels by the rules** (details in RULES.md):
   - only `+ - *`, comparisons, `floor`, integer and bit operations in float
     code; no hardware `/`, `sqrt`, `sin`, `exp`, `pow`: use `softDivFast`,
     `softSqrtFast`, `softSin`, `softExp`, `softLog`, `softAtan2`, `softPow`;
   - keep subnormals out: pass coordinates as integer cell + fraction
     (`gradNoise3Q`, `fbm3Q`), or flush with `ftz()`;
   - reduce in a fixed tree, never with float atomics; integer atomics are fine;
   - iterative algorithms: write them as fixed points of exact operators
     (min/max on keys, integer sums) and any schedule gives the same bits;
   - no `%` on negative ints (`floorMod`), no subgroup operations on floats.
5. **Pick a CPU path** for machines that fail the self-test: the C# mirror in
   `src/BitExact/Cpu/`, the same Slang compiled for the CPU
   (`scripts/build-cpu.ps1`, see RULES.md §9), or lavapipe running the same
   SPIR-V. Test your own kernels GPU-vs-CPU in CI.

## 3. Minimal example

[`examples/Minimal`](examples/Minimal): one Slang file (a 256² fixed-point fBm
height map plus the self-test entry) and 40 lines of C#: self-test, one
dispatch, bit-for-bit comparison with the CPU.

```powershell
& "$env:VULKAN_SDK\Bin\slangc.exe" examples/Minimal/heights.slang -I shaders/lib -target spirv -fvk-use-entrypoint-name -fp-mode precise -o examples/Minimal/heights.spv
dotnet run --project examples/Minimal -c Release
```

## 4. What is here

| path | what |
|---|---|
| `shaders/lib/bx_hash.slang` | PCG hashes, lattice hashes, `floorMod` / `floorDiv` |
| `shaders/lib/bx_noise.slang` | value / gradient noise, fBm; fixed-point `gradNoise3Q` / `fbm3Q`; `ftz` |
| `shaders/lib/bx_softmath.slang` | correctly rounded division and sqrt (integer, hardware-estimate + exact correction, normal-operand variant); sin, cos, exp2, exp, log, atan2, pow |
| `shaders/lib/bx_terrain.slang` | per-cell operators of the terrain pipeline (fill, flat routing, labels, drainage), shared by GPU and CPU |
| `shaders/primitives.slang` | fixed-tree reduction, scan, stable radix sort, flow accumulation by pointer jumping |
| `shaders/terrain.slang` | depression filling, lakes, outlets, chunked windows, implicit stream-power erosion |
| `shaders/selftest.slang` | the self-test kernel alone |
| `shaders/cpu/bx_cpu.slang` | CPU export of the same code (slangc → C++ → DLL) |
| `src/BitExact/` | C# reference (`Cpu/`), minimal Vulkan runner (`Vulkan/`), `DeviceProbe`, SPIR-V linter |
| `tools/SelfTest/` | the per-device verdict above |
| `tools/BitExactCheck/` | the measurement harness behind REPORT.md |

## 5. Reproduce the measurements

```powershell
./scripts/build-shaders.ps1
./scripts/build-cpu.ps1          # optional: Slang CPU DLLs (MSVC via slangc; clang++ if on PATH)
dotnet run --project tools/BitExactCheck -c Release -- all --out results/mine.md
```

Other commands: `exhaustive` (all 2^32 inputs; `--set unary,fast,divn,transc`),
`prims`, `flowprof`, `depressions`, `chunks`, `erosion`, `cputerrain`,
`slangcpu`. Options: `--api 1.3,1.4`, `--device <i>`, `--sizes 10,12`
(log2 of the map side), `--validation`. `--add-icd <icd.json>` adds a Vulkan
driver for this process only (`VK_ADD_DRIVER_FILES`; `--only-icd` uses
`VK_DRIVER_FILES`), e.g. an unpacked, not installed, lavapipe. Implicit layers
are disabled unless `--keep-implicit-layers`.

Requirements: .NET 10 SDK; Vulkan SDK (for `slangc`; tested with 1.4.363.0,
slangc 2026.17) and a Vulkan 1.2+ driver. No NuGet packages.

## Contributing results

The interesting data is on hardware we don't have (Intel, Apple via MoltenVK,
mobile, Linux drivers, older generations). Run `tools/SelfTest`, `all` and
`exhaustive`, and send the generated Markdown.

## License

[MIT](LICENSE).

## Acknowledgements

The code is original; methods and constants come from earlier work:
- `softSin`/`softCos`: Cephes `sinf.c` reduction constants and coefficients
  (S. L. Moshier); `softAtan`: Cephes `atanf`.
- `softSqrtBits`: the bit-by-bit scheme of fdlibm `e_sqrtf.c`; `softLog`:
  fdlibm/FreeBSD `e_logf.c`; `softExp`: the fdlibm two-part ln 2.
- PCG hashes: Jarzynski & Olano, *Hash Functions for GPU Rendering*, JCGT
  9(3), 2020; quintic fade and gradients: K. Perlin, *Improving Noise*, 2002.
- Flow accumulation by pointer jumping follows the idea of FastFlow (Pacific
  Graphics 2024).
- Depression filling: the iterative formulation of Planchon & Darboux
  (*Catena* 46, 2001); the CPU reference is priority-flood (Barnes, Lehman &
  Mulla, *Computers & Geosciences* 62, 2014).
- Erosion: the implicit stream-power step of Braun & Willett
  (*Geomorphology* 180–181, 2013).

More sources are listed at the end of [RULES.md](RULES.md).
