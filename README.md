# gpu-bitexact

Bit-exact compute across GPU vendors and the CPU, with Vulkan and Slang.

Procedural generation, simulation and lockstep games often need *the same
input to give the same bits on every machine*. GPUs are usually ruled out
because vendors round differently. This repository shows that a disciplined
subset of float math is bit-exact across vendors, packages that subset as a
small Slang library with a C# reference implementation, and measures where the
boundaries are and what they cost.

**Result so far** (NVIDIA RTX 3080 Ti + AMD Radeon iGPU, Vulkan 1.3 and 1.4):
hashes, value/gradient noise, fBm, a fixed-point noise interface, software
division, sqrt, sin, exp2, exp, log, atan2 and pow, and the parallel building
blocks here (tree reduction, scan, radix sort, flow accumulation on a height
map) are bit-identical to the CPU and to each other when compiled with
`slangc -fp-mode precise` (unary functions and divisions checked on all 2^32
inputs). Hardware `/`, `sqrt` and transcendentals are not. Subnormal numbers
are the remaining hazard of plain float code; the fixed-point interface removes
it by construction. Full numbers: [REPORT.md](REPORT.md). The rules:
[RULES.md](RULES.md).

## Layout

| path | what |
|---|---|
| `shaders/lib/bx_hash.slang` | PCG hashes, lattice hashes, `unitFloat`, `floorMod`/`floorDiv` |
| `shaders/lib/bx_noise.slang` | value noise 2D/3D, gradient noise 2D/3D, fBm (add/sub/mul/floor only); fixed-point `gradNoise3Q`/`valueNoise3Q`/`fbm3Q` and float wrappers `gradNoise3Safe`/`fbm3Safe` |
| `shaders/lib/bx_softmath.slang` | correctly rounded `softDiv`/`softSqrt` (integer) and `softDivFast`/`softSqrtFast` (hardware estimate + exact integer correction); deterministic `softSin`/`softCos`/`softExp2`/`softExp`/`softLog`/`softLog2`/`softAtan`/`softAtan2`/`softPow` |
| `shaders/lib/bx_kernels.slang` | per-element bodies of all test/bench kernels, shared by the GPU and the Slang CPU build |
| `shaders/kernels.slang` | GPU entry points for tests, benchmarks, exhaustive runs and the self-test |
| `shaders/primitives.slang` | fixed-shape reduction, scan, stable radix sort, flow accumulation |
| `shaders/cpu/bx_cpu.slang` | CPU export of `bx_kernels` (slangc → C++ → DLL) |
| `src/BitExact/Cpu/` | hand-written C# reference: the same functions, same operation order |
| `src/BitExact/Vulkan/` | minimal hand-written Vulkan bindings (no dependencies) and a compute runner |
| `src/BitExact/DeviceProbe.cs` | run-time device self-test: pass → use the GPU, fail → fall back to the CPU |
| `src/BitExact/SpirvInfo.cs` | SPIR-V scanner: are all float ops decorated `NoContraction`? |
| `tools/BitExactCheck/` | the harness: `info`, `cpu`, `compare`, `bench`, `probe`, `exhaustive`, `slangcpu`, `prims`, `all` |
| `results/` | raw output of the runs behind REPORT.md |

## Requirements

- .NET 10 SDK
- Vulkan SDK (for `slangc`; tested with 1.4.363.0, slangc 2026.17) and a Vulkan 1.2+ driver
- Optional, for the Slang-generated CPU reference: a C++ compiler (`slangc`
  finds MSVC on Windows; `clang++` is used if on PATH)
- No NuGet packages, no native libraries beyond the Vulkan loader

## Run

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.363.0'
./scripts/build-shaders.ps1                       # shaders/bin/{kernels,primitives}.<variant>.spv
./scripts/build-cpu.ps1                           # shaders/bin/bx_cpu.{msvc,clang}.dll (needs a C++ compiler)
dotnet build tools/BitExactCheck -c Release
dotnet run --project tools/BitExactCheck -c Release -- all --out results/mine.md
```

Useful options: `--api 1.3,1.4`, `--device 0`, `--validation` (Khronos
validation layer), `--cpu-exhaustive` (soft sqrt vs `sqrtss` on all 2^32
inputs). `exhaustive` runs all 2^32 inputs through the GPU (`--set
unary,fast,transc`; a few minutes per device). `slangcpu` compares the
Slang-generated CPU DLLs with the hand-written C#; `prims` runs the parallel
building blocks and the flow-accumulation example.
`--add-icd <path/to/icd.json>` adds a Vulkan driver for this process only
(sets `VK_ADD_DRIVER_FILES`; `--only-icd` sets `VK_DRIVER_FILES` instead),
e.g. an unpacked, not installed, Mesa lavapipe as a software third
reference. It does not fuse multiply-add, so agreement with it is not
cross-vendor evidence.
Implicit Vulkan layers (overlays, capture tools) are disabled for the run; pass
`--keep-implicit-layers` to keep them.

## Using the library

1. Copy `shaders/lib/*.slang` and import the modules; compile with
   `-fp-mode precise`.
2. For the CPU path, either use the C# files in `src/BitExact/Cpu/` (or port
   them), or generate it from the same Slang source with `scripts/build-cpu.ps1`
   (see RULES.md, "Single source").
3. At start-up, run `DeviceProbe.Run(device, spirv)`; if it fails, use the CPU
   path.
4. Follow [RULES.md](RULES.md) for your own kernels; add a CPU-vs-GPU test for
   each one.

## Contributing results

The interesting data is on hardware we don't have (Intel, Apple via MoltenVK,
mobile, Linux drivers, older NVIDIA/AMD generations). Run `all` and
`exhaustive` and send the generated Markdown.

## License

[MIT](LICENSE).

## Acknowledgements

The code is original, but some numbers and methods come from earlier work:
- `softSin`/`softCos` use the pi/2 reduction constants and minimax polynomial
  coefficients of the Cephes Math Library (`sinf.c`, Stephen L. Moshier).
- `softSqrtBits` follows the bit-by-bit square-root scheme of fdlibm
  `e_sqrtf.c` (Sun Microsystems).
- `softLog`/`softLog2` follow the fdlibm/FreeBSD `e_logf.c` reduction and
  coefficients; `softExp` uses the fdlibm `expf` two-part ln 2; `softAtan`
  uses the Cephes `atanf` reduction and polynomial.
- The PCG hashes are from Jarzynski & Olano, *Hash Functions for GPU
  Rendering*, JCGT 9(3), 2020; the quintic fade and gradient set from
  K. Perlin, *Improving Noise*, 2002.
- The flow-accumulation example follows the idea of FastFlow (Pacific Graphics
  2024): parallel accumulation along receiver trees with pointer jumping. The
  code here is a simplified version written for this repository (integer
  atomic adds, a virtual outlet node, no depression routing).

More sources, including the projects whose findings RULES.md builds on, are
listed at the end of [RULES.md](RULES.md).
