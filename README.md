<div align="center">

# gpu-bitexact

*Same input, same bits: deterministic compute across GPU vendors and the CPU, with Vulkan and Slang*

[Overview](#overview) • [Results](#results) • [Getting started](#getting-started) • [Pitfalls](#pitfalls) • [Cost](#cost) • [Talking to the GPU](#talking-to-the-gpu) • [Repository layout](#repository-layout)

</div>

Procedural generation, simulation and lockstep multiplayer need one input to
give the same bits on every machine. gpu-bitexact shows that a disciplined
subset of float math does that on GPUs from different vendors. It ships that
subset as a small Slang library with a CPU reference and a start-up
self-test, and it measures where the limits are.

> [!IMPORTANT]
> **Scope: Vulkan SPIR-V compiled with NoContraction** (`slangc -fp-mode precise`) **and RoundingModeRTE declared** (`scripts/Add-SpirvRte.ps1`).
> Nothing here applies to WebGPU/WGSL: WGSL source has no per-operation
> control over contraction, and the browser translates the shader again for
> its own back end. GLSL, HLSL/D3D and Metal used directly were not measured
> either.

## Overview

Every claim in this repository was measured on two GPUs from different
vendors, plus a software Vulkan driver and the CPU:

| device | type | driver | Vulkan |
|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | discrete | 610.74 | 1.4.341 |
| AMD Radeon Graphics (Ryzen 7 7800X3D) | integrated | 26.11.2 | 1.4.315 |
| Mesa lavapipe 26.3.1 (llvmpipe) | CPU, software | Mesa 26.3.1 | 1.4.363 |
| CPU reference | .NET 10 (C#) and the same Slang compiled for the CPU | | |

A second machine (round 13) added two more GPUs, for a subset of the checks
(columns on the right below):

| device | type | driver | Vulkan |
|---|---|---|---|
| NVIDIA GeForce RTX 5070 Ti (Blackwell) | discrete | 616.64 | 1.4.351 |
| Intel Graphics (Core Ultra 7 270K Plus) | integrated | 101.8331 | 1.4.328 |

The method is simple to state:

- use only operations whose result Vulkan defines exactly (`+ − ×`,
  comparisons, `floor`, integer and bit operations, with NoContraction);
- replace division, sqrt and transcendentals with software versions built
  from those operations;
- keep subnormals out of float arithmetic;
- write iterative algorithms as fixed points of exact operators, so the
  schedule cannot change the result;
- check the compiled SPIR-V against a whitelist and probe each device at
  start-up.

The full numbers are in [REPORT.md](REPORT.md). Each rule and its evidence
is in [RULES.md](RULES.md). Raw output is in [`results/`](results).

## Results

"=" means every output bit-identical to the CPU reference. "not run" means
the test was not run on that device.

| what | RTX 3080 Ti | AMD iGPU | lavapipe | RTX 5070 Ti | Intel iGPU |
|---|---|---|---|---|---|
| PCG hashes, value and gradient noise, 8-octave fBm (float and fixed-point) | = | = | = | = | = |
| `softDiv`, `softSqrt`, `softSin`, `softExp2`: all 2^32 inputs | = | = | sqrt, sin, exp2: = (round 13) | sqrt, sin, exp2: = | sqrt, sin, exp2: = |
| fast exact division and sqrt, exp, log, atan2, pow (typical and random bits) | = | = | = | division and sqrt: = on all 2^32 inputs (audit build†) | division and sqrt: = on all 2^32 inputs |
| `det` tier: reciprocal, division, sqrt, rsqrt, all 2^32 inputs | = | = | not run | not run | not run |
| table log/log2/pow (≤ 1 ulp), all 2^32 inputs | = | = | not run | not run | not run |
| fixed-tree reduction, prefix sum, stable radix sort | = | = | = | not run | not run |
| flow accumulation by pointer jumping, 1024² and 4096² | = | = | = | = (1024²) | = (1024²) |
| depression fill, flats, lakes, outlets, catchments, 1024² and 4096² | = | = | = (1024²) | = (1024²) | = (1024²) |
| depression fill by basin merging, flat distances by breadth-first search | = | = | = (1024²) | = (1024²) | = (1024²) |
| chunks in any size and order | = | = | = | not run | not run |
| implicit stream-power erosion step | = | = | = (1024²) | = (1024², audit build†) | = (1024²) |
| lake spill tree and nested depressions | = | = | = (1024², round 13) | = (1024²) | = (1024²) |
| sediment deposition (fixed-point sums, fixed Jacobi rounds) | = | = | not run | not run | not run |
| integer 3D fields (`bx_field`), 2^30 inputs | = | = | = | = | = |
| start-up self-test | YES | YES | PASS, software (not evidence for GPUs) | YES (audit build†) | YES |

† On the RTX 5070 Ti with driver 616.64, the compiler crashes on hardware
division inlined into a module that declares RoundingModeRTE. Round 13 used
`-DBX_AUDIT` to avoid it. Driver 621.47 fixes it. Since library 0.13.0,
`softDivFast` and `softDivNormal` use no hardware division at all, with the
same bits ([REPORT.md](REPORT.md), rounds 13 and 14).

What is **not** bit-exact, measured on the same devices:

| what | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| any float code compiled with `-fp-mode default` (`a*b+c*d`, fBm near the origin) | differs | differs |
| hardware `a/b`, `sqrt`, `sin`, `exp2`, `log`, `pow` | differs from the CPU | differs from the CPU and from NVIDIA |
| signed `%` with a negative operand | 21,626 of 65,536 right | right (by chance) |
| subgroup float sums | differ | differ |
| float arithmetic on subnormals | flushed | flushed (unless DenormPreserve) |

Tiles of a region can also be processed independently and joined exactly.
Per-tile depression fill and flow accumulation joined through perimeter
graphs give the whole-map result in every cell (CPU implementation, 1024²
and 4096²).

## Getting started

### Prerequisites

- **.NET 10 SDK** for the self-test, the C# reference and the measurement harness.
- **Vulkan SDK** for `slangc` (tested with 1.4.363.0, slangc 2026.17).
- **A Vulkan 1.2+ driver.** 64-bit integer atomics (`shaderBufferInt64Atomics`)
  are needed for the basin-merging fill and the sediment sums.
- Windows x64 was tested. Linux and macOS were not.
- No NuGet packages, no third-party code in the repository.

### Check the GPUs in a machine

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.363.0'
./scripts/build-shaders.ps1
dotnet run --project tools/SelfTest -c Release
```

The self-test prints one line per Vulkan device:

- `YES`: bit-identical to the CPU reference.
- `NO`, with the reason.
- `PASS, software implementation`: a CPU driver such as lavapipe.

The exit code is 0 if at least one hardware device passed. Options:

- `-- --json summary.json --md summary.md` writes a per-device summary: model,
  driver, API version, float-controls properties, `VK_KHR_shader_fma`, 64-bit
  atomics, SPIR-V audit and probe result. The summary contains no user names,
  paths, host names or serial numbers.
- `--bench` adds how much slower each software function is than the hardware
  instruction.
- [`tools/SelfTestCpp`](tools/SelfTestCpp) is the same self-test as one static C++
  executable, for machines without .NET. Its summary has the same fields.

> [!WARNING]
> **What a pass does and does not show.** The probe runs 64 fixed inputs
> through a few kernels: FMA detectors, fBm far from the origin, the software
> math, integer helpers. A pass shows that this driver compiles *those
> kernels* to the CPU's bits. It does not show that every kernel will be
> compiled the same way. A driver's code generation depends on the shape of
> the whole kernel: in round 10 an application kernel on AMD differed from
> the CPU in 43% of its points, while the probe passed and the same
> expression in a small kernel matched (REPORT, round 10).
>
> Whoever generates shared data (world generation, simulation state) should
> therefore also compare **their own kernels** with the CPU reference on
> each device class: scattered sample points across the input range, at
> start-up or in a test, plus exact ties if the inputs can produce them.
> Treat the self-test as a filter for devices that are known to be wrong,
> not as a proof that a device is right.

### Use the library

1. **Copy** [`slang/`](slang) into your shader tree, or add this repository as
   a git submodule. Then `import` what you need: `bx_hash`, `bx_noise`,
   `bx_softmath`, `bx_detmath`, `bx_terrain`, `bx_probe`, `bx_basins`. It is
   pure Slang with no bindings or host code (except the ready-to-compile
   kernel file `bx_basins_kernels.slang`); [slang/README.md](slang/README.md) lists the
   modules and the optional defines.
2. **Compile with `slangc -fp-mode precise`, then declare RoundingModeRTE.**
   `-fp-mode precise` puts NoContraction on every float operation, including
   those in imported modules. The execution mode RoundingModeRTE 32 must be
   on every entry point. slangc has no option for it, so patch the output
   with `scripts/Add-SpirvRte.ps1 my.spv` or, at run time, with
   `SpirvPatch.AddRoundingModeRte(spirv)`. Without it, AMD's LLPC compiler
   miscompiled `int(floor(x + 0.5))` (RULES.md §2).
3. **Check the device at start-up** with the same source and flags you ship:
   ```csharp
   var probe = DeviceProbe.Run(device, auditSpirv); // src/BitExact/DeviceProbe.cs
   if (!probe.Passed) UseCpuPath();                 // probe.Reason says why
   ```
   Your module needs a `probe` entry point; copy it from
   `shaders/selftest.slang`. Build the audited SPIR-V once more with
   `-DBX_AUDIT`. That build is identical except that the two hardware
   estimates the library corrects exactly stay out of line, so the audit can
   exempt exactly them. Ship the inlined build: it is faster.
4. **Write kernels by the rules** ([RULES.md](RULES.md)):
   - float code uses only `+ − ×`, comparisons, `floor`, integer and bit
     operations. Instead of `/`, `sqrt`, `sin`, `exp`, `log`, `atan2`, `pow`,
     use `softDivFast`, `softSqrtFast`, `softSin`, `softExp`, `softLog`,
     `softAtan2`, `softPow`;
   - pass coordinates as integer cell plus fraction (`gradNoise3Q`,
     `fbm3Q`), or flush with `ftz()`;
   - reduce in a fixed tree, never with float atomics. Integer atomics are fine;
   - write iterative algorithms as fixed points of exact operators (min/max
     on order-preserving integer keys, integer sums);
   - use `floorMod` instead of `%` on signed integers. No subgroup operations
     on floats.
5. **Keep a CPU path** for devices that fail the self-test. Three options:
   - the C# mirror in `src/BitExact/Cpu/`;
   - the same Slang compiled for the CPU (`scripts/build-cpu.ps1`, RULES.md §9);
   - lavapipe running the same SPIR-V.

> [!TIP]
> Test your own kernels GPU against CPU in CI. lavapipe runs on a machine
> without a GPU. It is a regression check, not cross-vendor evidence.

### Minimal examples

[`examples/Minimal`](examples/Minimal) is C#: one Slang file (a 256² fixed-point
fBm height map plus the probe entry point) and about 40 lines of host code.
It runs the self-test, one dispatch, and a bit-for-bit comparison with the CPU.

```powershell
& "$env:VULKAN_SDK\Bin\slangc.exe" examples/Minimal/heights.slang -I slang -target spirv -fvk-use-entrypoint-name -fp-mode precise -DBX_AUDIT -o examples/Minimal/heights.spv
dotnet run --project examples/Minimal -c Release
```

[`examples/MinimalCpp`](examples/MinimalCpp) does the same in C++ with the plain
Vulkan C API. The CPU reference is not hand-written: `slangc -target cpp`
generates it from the same library code, compiled with `-ffp-contract=off`.
It needs slangc, the Vulkan headers, and clang++ or g++. Vulkan is loaded at
run time.

```powershell
./examples/MinimalCpp/build.ps1      # builds shaders.spv, reference.cpp and minimal.exe, then runs it
```

## Pitfalls

Each of these was measured, and each one breaks bit-exactness silently.

**The `precise` keyword does nothing.** With slangc 2026.17 and the default
fp mode, `precise float r = a*b + c;` emits no NoContraction at all. Only the
compiler option `-fp-mode precise` works. `-fp-mode fast` gives byte-identical
SPIR-V to `-fp-mode default`.

> [!WARNING]
> Check the binary, not the source. `SpirvAudit.Run(spv)` rejects every float
> instruction that Vulkan does not define exactly. That includes `OpFDiv`, `Sqrt`,
> `FMin`/`FMax`, `FMix`, dot products, `OpFRem` and `OpSRem`, subgroup operations, float
> atomics, `RelaxedPrecision`, and float `+ − ×` without NoContraction.

**A negative remainder is undefined.** Signed `%` (OpSRem/OpSMod) with a
negative operand is poison in Vulkan unless `maintenance8` is enabled. The
RTX 3080 Ti returned wrong values for negative divisors (21,626 of 65,536
right). The AMD iGPU happened to be right. Use `floorMod` and `floorDiv`.

**Subnormals are flushed, and NVIDIA cannot be told not to.** The RTX 3080 Ti
reports `shaderDenormPreserveFloat32 = false` and flushes the operands and
results of add, sub and mul. The AMD iGPU flushes too unless DenormPreserve
is declared; without it, even `floor(-1e-40)` returns −0 instead of −1. The
CPU keeps subnormals. So DenormPreserve is not a cross-vendor answer. Keep
subnormals away from float arithmetic: the fixed-point noise (`gradNoise3Q`,
`fbm3Q`) passes every result through `ftz()`, a flush decided on the bits.

> [!NOTE]
> Both GPUs flushed the same way in every test and agreed with each other.
> The specification does not promise that, so it is not relied on.

**lavapipe is not evidence.** Mesa lavapipe gives the same bits as the CPU on
every exact lane. But it did not fuse `a*b+c`, `a*b-c` or `c-a*b` even
without NoContraction, so it misses the most common failure. A pass on
lavapipe says nothing about GPUs. The self-test reports it as `PASS, software
implementation`.

Two more were measured:

- Hardware division, sqrt and transcendentals are not correctly rounded and
  differ between vendors (division up to 2 ulp, sin far more).
- API 1.3 and 1.4 gave identical results on both drivers.

## Cost

Software function time divided by hardware instruction time, median over
2^20 threads × 64 calls (`tools/SelfTest -- --bench`):

| device | `softDivFast` | `softSqrtFast` | `softSin` | `softExp` | `softLog` | `softPow` | `detDiv` |
|---|---|---|---|---|---|---|---|
| RTX 3080 Ti | ×7.3 | ×6.1 | ×5.2 | ×5.7 | ×15.4 | ×25.6 | ×6.3 |
| AMD iGPU | ×11.3 | ×9.9 | ×9.4 | ×8.6 | ×31.2 (×16.6 with `-DBX_LOG_ARRAY`) | ×19.2 | ×9.6 |

- NoContraction itself costs 0–3.4% on fBm.
- The fixed-point fBm costs 1.84× (NVIDIA) and 1.38× (AMD) of the float fBm.

Whole pipelines on a 4096² map, GPU time:

| step | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| depression pipeline: fill, flats, labels, receivers, outlets, drainage area | 139 ms | 3.5 s |
| lake spill tree on top of it (GPU Borůvka) | 46 ms | 1.1 s |

The AMD iGPU is slower because of the hardware: about 64× less shader
throughput and 11–28× less memory bandwidth. Atomics and submission are not
the cause (REPORT.md R3.4).

## Talking to the GPU

Bit-exact kernels are only useful if an application can afford to feed them
and read them out. The communication costs below were measured on both GPUs
(RULES.md §13, REPORT.md round 6):

| | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| host ↔ VRAM copy bandwidth | 24–27 GB/s on any queue | 24–29 GB/s on the transfer queue, 6–8 GB/s on others |
| one submission + fence wait | 48–71 µs | 55–64 µs |
| 4 MB upload or readback, end to end (transfer queue) | 0.36–0.42 ms | 0.37–0.41 ms |
| 64 dependent dispatches: one command buffer / 64 host round trips | 0.54 / 5.6 ms | 0.14 / 4.2 ms |
| 4096² fill: whole map on the GPU / CPU stitching round trip | 47 / 944 ms | 1,594 / 787 ms |
| point query: GPU round trip / host copy | 57 µs / 3.5 ns | 63 µs / 2.3 ns |

> [!TIP]
> Keep intermediates on the GPU. Read final results back once, into cached
> host memory, through the transfer queue. Make convergence decisions on the
> GPU (indirect dispatch), not with host waits. For background work use a
> compute-only queue, never a second queue of the graphics family.

## Repository layout

| path | what |
|---|---|
| [`slang/`](slang) | **the library**: `bx_hash`, `bx_noise`, `bx_field` (integer-only 3D fields: material per cell), `bx_softmath` (`cr` tier, correctly rounded), `bx_detmath` (`det` tier, ≤ 3 ulp from `+ − ×` only), `bx_terrain` (per-cell terrain operators), `bx_probe` (self-test kernel), `bx_basins` (basin merging, lake spill tree, equal-W components, BFS flat distances; GPU kernels in `bx_basins_kernels`, CPU path in the same Slang) |
| `shaders/` | kernels of the harness: primitives (reduction, scan, radix sort, flow accumulation), terrain (fill, lakes, chunks, erosion), basins (basin merging, spill tree, flat distances, sediment), transfer (communication loads), audit samples, CPU export |
| `src/BitExact/` | C# reference (`Cpu/`), minimal Vulkan runner (`Vulkan/`, with `GpuLane` for several queues, fences and timeline semaphores), `DeviceProbe`, `SpirvAudit` |
| `tools/SelfTest/` | per-device verdict and summary |
| `tools/BitExactCheck/` | the measurement harness behind REPORT.md |
| `examples/` | `Minimal` (C#) and `MinimalCpp` (C++) |
| `docs/hardware-report.md` | how to send results from other hardware |
| `results/` | raw output of every measurement |

## Reproduce the measurements

```powershell
./scripts/build-shaders.ps1
./scripts/build-cpu.ps1          # optional: Slang CPU DLLs
dotnet run --project tools/BitExactCheck -c Release -- all --out results/mine.md
```

The harness has these commands:

- `exhaustive`: all 2^32 inputs (`--set unary,fast,divn,ddet,det,transc,noiseq`;
  `noiseqcpu` checks the C# mirror of the noise on the CPU).
- `prims` and `flowprof`: primitives and flow accumulation.
- `depressions`, `chunks`, `erosion`: the terrain steps. `--basins` adds basin
  merging and BFS flat distances; `--sediment G:rounds` adds deposition.
- `spilltree`, `sedmap`, `stitch`: spill tree, sediment map, tile joining.
- `field`: the integer 3D fields of `bx_field` against their C# mirror (large samples) and the cost of one evaluation per example (`--samples-log2 28`).
- `dense`: basin merging, the default dense path (`bc_*`) against the sparse
  reference (`bn_*`): bits, rounds, time, memory.
- `gpudriven`: erosion steps host-driven against GPU-driven (one command
  buffer; `--sediment G:rounds`). `depressions --methods 4` and `spilltree`
  include GPU-driven rows.
- `cputerrain`, `slangcpu`: CPU paths.
- `features`, `fmaprobe`, `detulp`, `logulp`, `audit`: device and accuracy checks.
- `spvstats`: the size of each entry point after full inlining, and the
  functions that make it large (RULES.md §13).
  - `--spv a.spv,b.spv`; without it, the repository's modules and a fixture
    that must be read right.
  - An entry point above `--fail-mb` (default 4 MiB) fails the check; above
    `--warn-mb` (default 2 MiB) it is marked.
  - Build with `slangc -g` to see code that slangc already inlined, by
    function and source line. Without `-g` only real calls are visible.
  - `--compile --device <i>` also times each entry point: pipeline creation
    plus one dispatch of zero work groups, which runs nothing but makes
    lavapipe compile. Use lavapipe: the AMD driver keeps its own cache, so it
    measures a module only the first time it sees it.
  - `--write-code-only <dir>` writes each module without debug information.
    `--compile` builds that form.
- `transfer`: copies, submission costs, queue overlap, background compute
  against a frame-like load, resident pipeline, stitching round trip,
  device memory per cell, point queries (`--parts`, `--sizes`, `--steps`).

Options:

- `--api 1.3,1.4`, `--device <i>`, `--sizes 10,12` (log2 of the map side),
  `--validation`.
- `--add-icd <icd.json>` adds a Vulkan driver for this process only (for
  example an unpacked lavapipe). `--only-icd` uses only that driver.
- Implicit layers are disabled unless `--keep-implicit-layers` is given.

**Driver shader caches.** Drivers keep every compiled pipeline in an on-disk
cache. A test run compiles many variants that nothing reads back, so the
harness and both self-tests turn the caches off by default.
- `--driver-cache keep` (C++ self-test: `--keep-driver-cache`) keeps them.
- `--driver-cache <dir>` moves them to `<dir>`.
- NVIDIA: on Windows its Vulkan cache is `%LOCALAPPDATA%\NVIDIA\GLCache`.
  `__GL_SHADER_DISK_CACHE_PATH` moves it, and a path that does not exist
  disables it. `__GL_SHADER_DISK_CACHE=0` had no effect on Windows; it is
  the Linux switch. With a moved cache, `__GL_SHADER_DISK_CACHE_SIZE`
  (bytes) caps it. Set these user-wide to move the cache for every program,
  for example onto an SSD. D3D programs use `DXCache` instead, which these
  variables do not touch.
- Mesa: `MESA_SHADER_CACHE_DISABLE=true`.
- AMD on Windows: no known switch. It fills a few tens of MB in
  `%LOCALAPPDATA%\AMD\VkCache`.
- Your own test tools that compile many shader variants should do the same
  (`DriverShaderCache.Disable()` in `src/BitExact/Vulkan`).

The exit code is 3 when a bit-identity check fails (audit, Slang CPU target,
terrain pipelines), so the commands work as a gate. CI runs them on Mesa
lavapipe; see [CONTRIBUTING.md](CONTRIBUTING.md) and
[CHANGELOG.md](CHANGELOG.md).

## Results from other hardware

External testers have run the self-test on NVIDIA Ampere and Blackwell,
AMD RDNA2 to RDNA4 (both AMD shader compilers) and one Intel GPU
(REPORT, rounds 7 and 9).

**Intel.** On Intel UHD Graphics of Tiger Lake with an old driver (Windows
30.0.101.1660), 3 of 64 fBm entries differ. The cause was not investigated,
and it is not pursued for now. The self-test rejects that device, so an
application falls back to the CPU path there. If you have an Intel GPU,
a hardware report is welcome; the mismatch will be looked at once someone
reports it.

Apple (through MoltenVK), mobile GPUs, Linux drivers (RADV, NVK, ANV) and
older generations have not been measured.
[docs/hardware-report.md](docs/hardware-report.md) says what to run, what
the summary contains, and gives a report template.

## Acknowledgements

The code is original. Methods and constants come from earlier work:

- `softSin`/`softCos`: Cephes `sinf.c` reduction constants and coefficients
  (S. L. Moshier); `softAtan`: Cephes `atanf`.
- `softSqrtBits`: the bit-by-bit scheme of fdlibm `e_sqrtf.c`. `softLog`:
  fdlibm/FreeBSD `e_logf.c`. `softExp`: the fdlibm two-part ln 2.
- Dekker division: T. J. Dekker, *A floating-point technique for extending
  the available precision*, Numer. Math. 18, 1971.
- PCG hashes: Jarzynski & Olano, *Hash Functions for GPU Rendering*, JCGT
  9(3), 2020. Quintic fade and gradients: K. Perlin, *Improving Noise*, 2002.
- Flow accumulation by pointer jumping follows FastFlow (Pacific Graphics 2024).
- Depression filling: Planchon & Darboux (*Catena* 46, 2001). CPU reference:
  priority-flood (Barnes, Lehman & Mulla, *Computers & Geosciences* 62, 2014).
  Basin merging: Borůvka's minimum spanning tree algorithm.
- Tile joining: Barnes, *Parallel priority-flood depression filling for
  trillion cell digital elevation models*, Computers & Geosciences 96, 2016.
  Flow accumulation across tiles follows the idea of Barnes, *Parallel
  non-divergent flow accumulation for trillion cell digital elevation models
  on desktops or clusters*, Environmental Modelling & Software 92, 2017.
- Erosion: the implicit stream-power step of Braun & Willett (*Geomorphology*
  180–181, 2013). Sediment: Davy & Lague (*JGR* 2009), in the form of Yuan et
  al. (*JGR Earth Surface* 2019).

Coefficients and methods borrowed from fdlibm and Cephes (no code copied) and the
fdlibm notice: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). More sources are listed at the end of [RULES.md](RULES.md).
