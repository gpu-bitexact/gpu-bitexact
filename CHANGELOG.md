# Changelog

The version is that of the Slang library (`slang/VERSION`). The harness,
self-tests and documentation change with it. Measurements are in
[REPORT.md](REPORT.md), raw data in `results/`. Dates are those of the
commit.

## 0.13.1 (2026-12-04)

Output bit-identical to 0.13.0 (all 2^32 inputs of every soft division on
lavapipe, Intel iGPU and RTX 5070 Ti; the Slang CPU builds).

- `softDivFast`: one call of the slow path at the end instead of three
  early returns, so each use inlines the long division once; the candidate
  is clamped to 24 bits and the remainder product masked, as in
  `softDivNormal`. In an application's two largest hydrology kernels this
  takes the inlined `softDivBits` copies from 476 to 160 and the SPIR-V
  from 3.4 to 2.3 MB, and their pipeline build time on the RTX 5070 Ti
  (621.47) from 99 / 101 s to 34 s.
- `softDivNormal`: no slow path. The estimate is the `softDivDet` one with
  one correction step (`BX_DIVN_EST`, default 2; 3 = one Newton step and
  two correction steps). Over all 2^23 divisor significands × 512 hashed
  dividends the estimate was never further off than the steps correct, and
  all 2^32 inputs match. On the RTX 5070 Ti 22% faster than 0.13.0.
- Harness: `divest --clamp`, kernels `x_divn2`, `b_div_normal_e2s1`,
  `b_div_normal_e3s2`, `exhaustive --set divn2`.

## 0.13.0 (2026-12-04)

Output bit-identical to 0.12.0 (all 2^32 inputs of every soft division, on
lavapipe, AMD, Intel, RTX 5070 Ti and RTX 3080 Ti).

- `softDivFast` and `softDivNormal` (round 14): the quotient estimate no
  longer uses hardware division. It is the `bx_detmath` seed, one Newton
  step and one residual step (`BX_DIV_EST`, default 3; 2 is the
  `softDivDet` estimate, 0 the old hardware one).
  - Why: NVIDIA 616.64 on Blackwell stops the process building a pipeline
    with an inlined fp32 `a / b` under RoundingModeRTE (round 13; fixed in
    621.47).
  - Cost: on NVIDIA 4–12% faster than the inlined hardware estimate, and
    1.6–3.0 times faster than the DontInline call that `BX_AUDIT` builds
    made; on the AMD iGPU 19–23% slower.
  - The estimate is more than one ulp off, so the exact slow path runs, for
    about 650 of 2^32 inputs. That count is the same on every device.
- New: `softDivFastHw`, `softDivNormalHw` (the previous versions),
  `detRcpSeed`.
- Harness: `divest` (estimate accuracy on the CPU), `divbench`,
  `exhaustive --set fasthw`, kernels `b_div_fast_hw`, `b_div_normal_hw`,
  `x_fasthw`.

## Round 13 (2026-12-04)

The library is unchanged (0.12.0).

- Measured on a second machine: RTX 5070 Ti (Blackwell, 616.64) and an
  Intel integrated GPU (101.8331). All bit-identical. On the 5070 Ti, build
  with `-DBX_AUDIT`: its compiler crashes on inlined division in modules
  that declare RoundingModeRTE (RULES.md §2, REPORT.md round 13).
- Harness: command `devopen` (create and destroy each device once, no
  shader).

## 0.12.0 (2026-12-04)

New module; the output of every existing function is unchanged.

- `bx_field` (round 12): integer-only 3D fields that decide the material of
  each cell of a solid, for a fragment shader (one evaluation per texel) and
  the CPU (one evaluation per cell when a block is opened up) with the same
  bits. Primitives `bxHash3`, `bxValueNoise3`, `bxValueFbm3`, `bxWorley3`
  (anisotropic, one `pcg` per cell), `bxPlaneCoord`, `bxBand`, `bxFold`,
  `bxIsqrt`, `bxFloorShr`, `bxMul24`, `bxAddW`; examples
  `bxExampleParting`, `bxExampleNodules`, `bxExamplePebbles`,
  `bxExampleVein`, `bxExampleLenses`, `bxExampleLog`. C# mirror
  `BitExact.Cpu.IntField`.
- Harness: command `field` (large-sample check against the C# mirror, cost
  per evaluation), kernels `x_field_a`, `x_field_b`, `b_fld_*`, an audit
  row for them; `ExhaustiveRun.Run` takes a sample count.

## 0.11.0 (2026-12-04)

The library's output is bit-identical to 0.10.0 on every device that ran it
correctly before; on lavapipe `softSqrt` of a subnormal is now right.

- `bx_basins`: dense basin merging is the default path. Basins are numbered
  densely (`bxDenseMark`, `bxDenseCount`, `bxDenseLabel`) and the edges
  between basins listed once (`bxDenseEdge`, `bxDenseOutlet`; 2 words per
  edge, the basins looked up per round); each Borůvka round then runs on the
  M + 1 nodes and the live edges only (kernels `bc_*`, every flag of
  `bn_edges`: raw keys, caller edge keys, outlets). Same W, spanning-tree
  edges, rounds and pointer jumps as `bn_*`, which stay in the library and are
  the reference in the harness (`FillBasinsSparse`, command `dense`). Sparse
  outputs on request (`bc_rootof`, `bc_sparse_*`). At 4096² the fill is
  71–81% faster; the GPU-driven version (`RecordFillBasins`) uses the shared
  scratch plan and reports more basins or edges than it holds through the
  status word.
- `bx_softmath`: `softSqrtBits` selects sqrt(±0) = ±0 at the end instead of
  returning early. With the early return lavapipe (Mesa 26.3.1) returned the
  input for every subnormal input taken from push constants; AMD and NVIDIA
  were right. Same bits on every device.
- `bk_sweep` (round 11 probe, tiles in four colours) removed again: slower on
  AMD, and not worth a second flat-distance kernel (REPORT.md, round 11).
- Harness: `RecordJumps` can bind a third buffer and take its group count
  from indirect arguments (`bc_groups`).

## 0.10.0 (2026-12-04)

The library's output is bit-identical to 0.9.0: the changed functions give
the same bits for every input, checked exhaustively or against the CPU
reference on lavapipe, the AMD iGPU and the RTX 3080 Ti (REPORT.md, round 11).

- `bx_basins`: the first frontier of the flat-distance BFS holds only the
  sources that have an equal-W neighbour (`bxFlatInitCell`; `bxFlatInit`
  pushes only those). The GPU kernel `fd_init` aggregates the pushes per
  workgroup. About 0.5% of the cells instead of about half; the init kernel
  is 47–57% faster. Same distances.
- `bx_noise`: `gradNoise3Q` (and so `fbm3Q`) flushes subnormals only at the
  last lerp level; levels 1 and 2 cannot make one. fBm is 24% (AMD) and 32%
  (NVIDIA) faster. C#: `FixedNoise.GradNoise3Q` / `Fbm3Q` still flush after
  every operation and are the reference; `GradNoise3QLean` / `Fbm3QLean`
  mirror the library and count subnormal results.
- `bx_softmath`: in `softDivNormal`, `softDivRcp` and `softDivNormalDet` the
  remainder's factors are masked to 24 bits, so AMD uses `v_mul_u32_u24`;
  in every correction step (also `softDivFast` and `softDivDet`) d × m is a
  select instead of a multiply.
- Round 11 probes that were not adopted are gone from the library again:
  edge pruning in `bn_edges` (`BX_PRUNE`, `BX_PRUNE64`, `bn_edges_pa`,
  `bn_edges_pa64`) and `softDivDetE` / `rcpEstEstrin5`. Their data are in
  REPORT.md and results/2026-12-04-round11-probes.md.
- Harness: exhaustive sets `noiseq` (GPU, kernel `x_noiseq`) and
  `noiseqcpu` (the C# mirror against the reference, with a subnormal count).
- Round 11, second batch (probes; results/2026-12-04-round11-batch2.md):
  - `bx_basins`: dense basin merging (`bxDense*`; kernels `bc_*`): basins
    numbered densely, the edges between basins listed once, each Borůvka
    round on the basins and the live edges only. Same bits as `bn_*`.
    `bxBasinMutual`, `bxBasinJump` and `bxBasinUpdate` have variants on a
    node count (`…N`).
  - `shaders/terrain.slang`: `bk_sweep` (flat distance by tiles in four
    colours, swept in four directions). Same bits as `bk_relax`.
  - Harness: commands `dense` and `sweep`.
- RULES §5: drop a subnormal flush only with an interval argument and an
  exhaustive check on a flushing device. §7: pruning an atomic min needs a
  load that cannot tear below the slot.
- `SpirvStats` (C#) and `bitexact-check spvstats`: the size of each entry
  point after full inlining (each function times its call paths), and the
  functions with the most code. Real calls are counted by call path; code
  slangc already inlined is found through `-g` debug info, by function and
  source line. Copies of inlined code are a lower bound, because slangc
  does not give every inlined call its own record. Code sizes exclude debug
  instructions and constants only they use, so `-g` and plain builds measure
  the same. Above 4 MiB is a failed check, above 2 MiB a warning.
  `--compile --device i` times pipeline creation plus a zero-group dispatch
  of the module without debug info (`SpirvStats.CodeOnly`). Fixture
  `shaders/size/copies.slang`, built plain and with `-g`. In the CI shaders
  job, and with `--compile` in the lavapipe job.
- RULES §13: keep each entry point small after full inlining. Records the
  NVIDIA 610.74 crash in `vkCreateComputePipelines` on an 8.9 MB entry point
  (application line) and lavapipe compile times. Also records that AMD
  26.11.2 crashes building a `slangc -g` module.
- Test tools turn the drivers' on-disk shader caches off by default:
  `DriverShaderCache` (C#), the harness and the C# self-test take
  `--driver-cache off|keep|<dir>`, and the C++ self-test takes
  `--keep-driver-cache`.
  - NVIDIA on Windows: Vulkan pipelines go to `%LOCALAPPDATA%\NVIDIA\GLCache`.
    `__GL_SHADER_DISK_CACHE_PATH` moves them, and a path that does not exist
    disables the cache. `__GL_SHADER_DISK_CACHE=0` has no effect there.
  - Mesa: `MESA_SHADER_CACHE_DISABLE`.
  - AMD on Windows: no known switch.
- `isa --spv` builds pipelines on every device (ISA only where
  VK_AMD_shader_info exists).
- `isa --spv` on devices without VK_AMD_shader_info reports the driver's
  statistics through VK_KHR_pipeline_executable_properties (NVIDIA:
  registers, binary size, stack, local and shared memory).
- `GpuDevice.DispatchInspection` and the `spvrun` command: one dispatch of
  any SPIR-V compute module with its own storage-buffer bindings and push
  constants, with a fence timeout, for repro packages that do not follow the
  harness layout. `--expect-device` refuses any other device.
  `--watch b:w` prints a word of host-visible memory while the dispatch
  runs, and `--dump` also writes the buffers after a lost device.
  `--repeat n` dispatches n times: lavapipe compiles the shader at the first
  dispatch, which can take minutes for a large module.
- `GpuDevice.DispatchInspection`: a fence timeout throws
  `TimeoutException` and marks the device `Abandoned`. Its buffers, pools
  and the device are then not freed, because the dispatch may still be
  writing them (use after free, 0xC0000005 on lavapipe and AMD). RULES §13:
  lavapipe compiles at the first dispatch.
- `SpirvDebug` (library): `PoisonLocals` fills uninitialised function
  locals and `OpUndef` with zero, 0xA5A5A5A5 or NaN; `AddLoopWatchdog` ends
  runaway loops at a limit and records which loop tripped. `spvrun --poison`
  runs any module unpoisoned and three ways poisoned, all with the
  watchdog, and requires identical buffers. `poison-fixtures` (also in the
  lavapipe CI job) checks the method on `shaders/poison`. RULES §12.
- `bx_basins` (library): caller edge keys and outlets on the grid. Flag
  `BX_EDGE_KEYS` reads 4 order-preserving keys per cell (forward edges E, S,
  SE, SW) instead of max(h(u), h(v)), without D8 merging. Flag `BX_OUTLETS`
  makes the sea reachable only through caller-marked outlets: a virtual edge
  to O per outlet cell, key = level << 32 | (4 count + u). W is INF where no
  outlet is reached. New: `bxBasinLabelEx`, `bxBasinEdgesEx`,
  `bxFillBasinsSerialEx`, `bxOutletKey`; `bn_label` and `bn_edges` take the
  flags in `mode` bits 1 and 2 (outlets in b2). With both flags off every
  result keeps its bits. The nested tree always has O as a leaf. CPU
  library ABI 2 (`bxb_fill_ex`).
- `basinext`: the GPU kernels (software devices too), the Slang CPU library
  and a C# reference by other algorithms (minimax Dijkstra from the sea,
  Kruskal over all node pairs) on seven cases of edge keys and outlets.
  Also in the lavapipe CI job (`--dll none`). All "=" on lavapipe, the AMD
  iGPU and the RTX 3080 Ti (`results/2026-12-01-basins-caller-keys.md`).
- Round 10: an application kernel that hangs on NVIDIA 610.74 (TDR), with
  what a loop watchdog and the driver statistics showed; open
  (`results/2026-11-30-round10-nvidia-hang.md`, RULES §13).

## 0.9.0 (2026-11-30)

The Slang code is unchanged from 0.8.0. The version marks a change in the
rules for compiling and loading it, and the round 9 and 10 measurements.

### Rules and library

- **DenormPreserve 32, where the device reports `shaderDenormPreserveFloat32`**
  (RULES §2), on top of RoundingModeRTE 32 everywhere. Apply it at load time
  with `SpirvPatch.AddDenormPreserve` or `SpirvPatch.ForDevice(spirv,
  device.Info)`. `DeviceProbe`, both examples and the C++ self-test do.
  - Why: an application kernel on AMD (RDNA2, 26.11.2, proprietary
    compiler) passed the audit and the self-test but differed from the CPU
    in 43% of its points. With DenormPreserve declared as well, every point
    matched. The cause is not located, and kernels built here to reproduce
    it do not (REPORT, round 10).
  - Measured on that driver: no bit changes in any exact test or terrain
    pipeline. Hardware `a/b` is 2.8× slower, and the software divisions
    that use it as an estimate are 17–20% slower. Everything else is
    level.
  - NVIDIA and lavapipe do not report the feature and do not get it.
- **AMD LLPC passes with RoundingModeRTE.** Self-test v3 (Radeon 880M
  25.12.1, RX 9070 XT 26.11.2): YES, all probe entries and the 1024²
  depressions identical. The control without float controls still fails
  entry 3, so the declaration is the fix (REPORT R9.4).
- **Intel.** Intel UHD (Tiger Lake, driver 30.0.101.1660) differs in 3/64
  fBm entries. It is not pursued for now. The self-test rejects the device
  (CPU path), and hardware reports are welcome.
- **README.** It now says what a self-test pass does not show: whoever
  generates shared data should compare their own kernels with the CPU.

### Harness

- **Every loop of the pipeline GPU-driven.** Components (equal-W labels),
  the lake spill tree (Borůvka on the raw saddle keys) and the sediment
  rounds of the erosion step are recorded GPU-driven too, so no loop waits
  for the host.
  - `depressions --methods 4` runs the whole depression pipeline in one
    submission.
  - `spilltree` gets a GPU-driven row next to the host-driven one.
  - `gpudriven --sediment G:rounds` runs erosion with deposition.
  - Same bits as the host-driven runs and the CPU reference (REPORT,
    round 9).
- **Exit code.** `bitexact-check` exits with code 3 when a bit-identity
  check fails (audit, Slang CPU target, terrain pipelines).
- **New commands.**
  - `isa`: the driver's ISA through VK_AMD_shader_info, with the
    multiply-add instructions per entry point. It works for any SPIR-V file
    (`--spv`) and builds the layout from the module's bindings.
  - `madtie`, `shapes`: kernels built to reproduce the AMD mismatch.
  - `--pipeline-variant` selects the shader variant of the terrain
    pipelines.
- **C# self-test.** `--accept-software` counts a passing software device for
  the exit code (CI only).
- **C++ self-test v4** (report version 4, `declaredFloatControls` per
  device): DenormPreserve where reported.
- **Fixed.** `slangcpu` crashed because four division kernels of the suite
  were missing from the CPU export.

### Repository

- **CI workflow.**
  - C# build;
  - every shader compiled, `spirv-val`, and the audit with its bad samples;
  - the Slang CPU target against the C# reference;
  - self-tests and 1024² terrain checks on Mesa lavapipe (regression only,
    not GPU evidence).
- **Contributor files.** A hardware-report issue template, CONTRIBUTING.md
  and this changelog.

## 0.8.0 (2026-11-30)

### Library

- `bxLoop` (`slang/bx_basins.slang`) and the `bn_loop` kernel: loop control
  for pipelines recorded without the host between rounds. A loop is recorded
  as a fixed number of batches with indirect dispatches; `bxLoop` sets the
  group count to 0 once a batch changes nothing. A sticky status word
  reports a loop that needed more batches than recorded.
- `softDivDet`, `softDivDetBits` and `softDivNormalDet`,
  `softDivNormalDetBits` (`slang/bx_softmath.slang`): correctly rounded
  division without hardware division. The estimate is the `detRcp`
  reciprocal times the numerator plus one residual step. 0 mismatches over
  all 2^32 dividends and all 2^32 divisors on NVIDIA and AMD, and the slow
  path never ran. On NVIDIA under RoundingModeRTE it is 8% faster than
  `softDivFast`; on the AMD iGPU 25% slower. The defaults do not change.
- `detRcpSignificand` is public (`slang/bx_detmath.slang`).

### Harness

- `gpudriven`: erosion steps host-driven against GPU-driven. Three 4096²
  steps take one submission instead of 280, with the same bits.
- Compact buffer plan: later stages borrow the Borůvka scratch, 76 B per
  cell (1216 MiB at 4096²) instead of 136.
- `GpuDevice.RunSequence` shares descriptor sets between steps with the same
  buffers; up to 65536 steps per command buffer.

## 0.7.0 (2026-11-30)

### Library and build

- **Every module must declare RoundingModeRTE 32.** On AMD's LLPC compiler
  (Radeon 880M, 25.12.1; RX 9070 XT, 26.11.2), a module without any
  float-controls execution mode had `int(floor(x + 0.5))` evaluated without
  rounding `x + 0.5`, so `softExp2(0.49999997)` came out half the CPU value.
  Any float-controls mode fixed it.
  - slangc has no option for it: `scripts/Add-SpirvRte.ps1` and
    `SpirvPatch.AddRoundingModeRte` (C#) add the execution mode and the
    capability, with byte-identical results. `build-shaders.ps1` and both
    examples apply it.
  - `SpirvAudit` rejects an entry point without it. `DeviceProbe` and the
    C++ self-test reject a device without `shaderRoundingModeRTEFloat32`.
- Under RTE, NVIDIA 610.74 also keeps subnormals and rounds hardware
  division correctly (2.75× slower). The software divisions that use it as an
  estimate became 17–26% slower, `softPow` 14%; fBm 9–20% faster. Every
  library result keeps its bits.

### Self-test

- Self-test v3: the shipped probe declares RTE; the diagnostics keep the
  old form without float controls for comparison.
- Self-test v2 (same release): per-entry diagnostics and several compile
  variants. First external results of the C++ self-test: RTX 3050 Ti
  Laptop, RTX 5080, Radeon 880M, RX 9070 XT (also through Dozen), Intel UHD
  (Tiger Lake).
