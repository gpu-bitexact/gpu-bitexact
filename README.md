# gpu-bitexact

Bit-exact compute across GPU vendors and the CPU, with Vulkan and Slang.

Procedural generation, simulation and lockstep games often need *the same
input to give the same bits on every machine*. GPUs are usually ruled out
because vendors round differently. This repository shows that a disciplined
subset of float math is bit-exact across vendors, packages that subset as a
small Slang library with a C# reference implementation, and measures where the
boundaries are and what they cost.

**Result so far** (NVIDIA RTX 3080 Ti + AMD Radeon iGPU, Vulkan 1.3 and 1.4):
hashes, value noise, gradient noise and fBm are bit-identical to the CPU and to
each other when compiled with `slangc -fp-mode precise`; hardware `/`, `sqrt`,
`sin`, `exp2` are not, but the software versions here are (all 2^32 inputs
checked for sqrt, sin and exp2). The one remaining hazard is subnormal numbers.
Full numbers: [REPORT.md](REPORT.md). The rules: [RULES.md](RULES.md).

## Layout

| path | what |
|---|---|
| `shaders/lib/bx_hash.slang` | PCG hashes, lattice hashes, `unitFloat`, `floorMod`/`floorDiv` |
| `shaders/lib/bx_noise.slang` | value noise 2D/3D, gradient noise 2D/3D, fBm (add/sub/mul/floor only) |
| `shaders/lib/bx_softmath.slang` | correctly rounded integer `softDiv`/`softSqrt`; deterministic `softSin`/`softCos`/`softExp2` |
| `shaders/kernels.slang` | test, benchmark, exhaustive and self-test entry points |
| `src/BitExact/Cpu/` | C# reference: the same functions, same operation order |
| `src/BitExact/Vulkan/` | minimal hand-written Vulkan bindings (no dependencies) and a compute runner |
| `src/BitExact/DeviceProbe.cs` | run-time device self-test: pass → use the GPU, fail → fall back to the CPU |
| `src/BitExact/SpirvInfo.cs` | SPIR-V scanner: are all float ops decorated `NoContraction`? |
| `tools/BitExactCheck/` | the harness: `info`, `cpu`, `compare`, `bench`, `probe`, `exhaustive`, `all` |
| `results/` | raw output of the runs behind REPORT.md |

## Requirements

- .NET 10 SDK
- Vulkan SDK (for `slangc`; tested with 1.4.363.0, slangc 2026.17) and a Vulkan 1.2+ driver
- No NuGet packages, no native libraries beyond the Vulkan loader

## Run

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.363.0'
./scripts/build-shaders.ps1                       # shaders/bin/kernels.{default,fast,precise,precise-dp}.spv
dotnet build tools/BitExactCheck -c Release
dotnet run --project tools/BitExactCheck -c Release -- all --out results/mine.md
```

Useful options: `--api 1.3,1.4`, `--device 0`, `--validation` (Khronos
validation layer), `--cpu-exhaustive` (soft sqrt vs `sqrtss` on all 2^32
inputs). `exhaustive` runs all 2^32 inputs through the GPU (≈25–45 s per device).
Implicit Vulkan layers (overlays, capture tools) are disabled for the run; pass
`--keep-implicit-layers` to keep them.

## Using the library

1. Copy `shaders/lib/*.slang` and import the modules; compile with
   `-fp-mode precise`.
2. Use the C# files in `src/BitExact/Cpu/` (or port them) as the CPU path.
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
- The PCG hashes are from Jarzynski & Olano, *Hash Functions for GPU
  Rendering*, JCGT 9(3), 2020; the quintic fade and gradient set from
  K. Perlin, *Improving Noise*, 2002.

More sources, including the projects whose findings RULES.md builds on, are
listed at the end of [RULES.md](RULES.md).
