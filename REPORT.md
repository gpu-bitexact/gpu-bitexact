# Report, round 15 (2026-12-04): less inlined division code

**Answer.** Library 0.13.1 makes the two hydrology entry points of round
14 build 3 times faster on the 5070 Ti (621.47): 99 → 34 s and
101 → 34 s per pipeline. The output is bit-identical to 0.13.0.
- `softDivFast` inlines its exact slow path once instead of three times.
- `softDivNormal` drops its slow path: the bit-exact estimate with two
  Newton steps is always within the one correction step.

After full inlining, each entry point falls from 3.4 to 2.3 MB, and its
copies of the slow path from 476 to 160. Data:
[results](results/2026-12-04-round15-division-inlining.md).

## R15.1 Why dropping the slow path is safe

The estimates use only add, sub and mul, so they are the same on every
device, and the CPU counts them:
- over 2^32 significand pairs, the EST 2 estimate (two Newton steps) is
  never more than one ulp off;
- in the exhaustive kernels and at the top of the binade, it never reaches
  2.0, so the new clamp to 24 bits does not change a result.

Every soft division, on all 2^32 inputs on lavapipe, Intel and the 5070 Ti,
gave 0 mismatches. This is a measurement over 2^32 of the 2^46 significand
pairs, not a proof. The hardware-estimate versions keep their slow path.

## R15.2 Speed

64 chained divisions per thread, 5070 Ti: `softDivNormal` takes 121 µs,
against 156 µs in 0.13.0 (−22%); `softDivFast` is unchanged (171 against
173 µs). EST 2 with one step was faster than EST 3 with two steps on all
three devices (Intel 2311 against 2971 µs), so it is the default.

# Report, round 14 (2026-12-04): division without hardware division

**Answer.** The 5070 Ti compiler crash of round 13 is a bug in driver
616.64, fixed in 621.47:
- the minimal shader and all 173 library entry points that crashed on
  616.64 build on 621.47;
- 114 world-generation entry points of an application also build there.

Library 0.13.0 removes hardware division from `softDivFast` and
`softDivNormal` anyway. Their quotient estimate now uses only add, sub and
mul: a degree-2 seed, one Newton step and one residual step.

The output is bit-identical: all 2^32 inputs of every soft division match on
lavapipe, AMD, Intel, the RTX 5070 Ti and the RTX 3080 Ti. Data:
[results](results/2026-12-04-round14-division.md).

64 chained divisions per thread, ns per division:

| | AMD iGPU | RTX 5070 Ti (621.47) | RTX 3080 Ti |
|---|---|---|---|
| softDivFast, hardware estimate inlined (0.12.0) | 0.183 | 0.0027 | 0.0050 |
| softDivFast, hardware estimate as a DontInline call (`BX_AUDIT`) | 0.184 | 0.0077 | 0.0126 |
| **softDivFast, 0.13.0** | 0.218 | 0.0026 | 0.0044 |
| softDivNormal, hardware estimate inlined (0.12.0) | 0.148 | 0.0024 | 0.0043 |
| **softDivNormal, 0.13.0** | 0.183 | 0.0023 | 0.0038 |

## R14.1 Why it is safe to change the estimate

The exact integer correction after the estimate fixes the result. The
estimate only decides how often the slow path runs, and that path is exact
too (RULES §4). The new estimate is itself bit-exact on every device, so
its slow-path count is the same everywhere: 659 and 624 per 2^32 inputs.
The hardware estimate gave 1.5 million on AMD and 1.7 million on Intel.

On the CPU, over 2^31 significand pairs, the new estimate is within one ulp
except for 450 pairs. The two-Newton estimate of `softDivDet` is within one
ulp for every pair, but it is 2–6% slower on every GPU measured.

## R14.2 Who pays

- **NVIDIA.** Faster: 4–6% (5070 Ti) and 10–12% (3080 Ti) against the inlined hardware estimate, which
  RoundingModeRTE made correctly rounded and slow (R7). Against the
  DontInline call that `BX_AUDIT` builds made, it is 1.6–3.0 times faster.
- **AMD iGPU.** About 20% slower, because its hardware division is cheap.
- **Audit builds.** They no longer have a hardware call in every division:
  the default division paths are now the same code with and without
  `BX_AUDIT`.
- **The previous versions stay** as `softDivFastHw` and `softDivNormalHw`,
  and `BX_DIV_EST=0` makes them the default again.

## R14.3 Two slow builds on 621.47

Two entry points of the application's hydrology module take about 200 s
each to build on the 5070 Ti with 621.47. Each is 3.4 MB of SPIR-V after
full inlining. Larger entry points of another module build in 2 s, so the
time does not follow the size alone. The cause was not investigated.
(Round 15: the 200 s was the process's wall time, which includes a warm-up
build; the timed build was about 100 s.)

# Report, round 13 (2026-12-04): a second machine, Blackwell and Intel

**Answer.** A second machine adds an RTX 5070 Ti (Blackwell, 616.64) and an
integrated Intel GPU (101.8331, a third GPU vendor), plus its own lavapipe.
The suite ran on lavapipe first, then on the two GPUs, and every output is
bit-identical to the CPU reference on all three:

- the probe;
- softSqrt, softSin, softExp2, softDivFast, softSqrtFast, softDivNormal,
  softDivRcp, gradNoise3Q and fbm3Q, each on all 2^32 inputs;
- the 1024² terrain pipeline: fill, flats, lakes, spill tree, the basin
  library, erosion, GPU-driven loops;
- the R12 integer fields on 2^30 inputs.

One new failure, not in the bits: the 5070 Ti driver's shader compiler crashes
on hardware division in a module that declares RoundingModeRTE. Data:
[results](results/2026-12-04-round13-remote.md).

| device | driver | Vulkan | probe (RTE) | 2^32 sets | terrain 1024² | fields 2^30 |
|---|---|---|---|---|---|---|
| RTX 3080 Ti (Ampere, first machine) | 610.74 | 1.4.341 | PASS | = | = | = |
| Radeon integrated (RDNA2, first machine) | 26.11.2 | 1.4.315 | PASS | = | = | = |
| RTX 5070 Ti (Blackwell) | 616.64 | 1.4.351 | PASS (audit build) | = (division sets: audit build) | = (erosion, GPU-driven: audit build) | = |
| Intel Graphics (Arrow Lake, 0x7D67) | 101.8331 | 1.4.328 | PASS | = | = | = |
| lavapipe 26.3.1 (second machine) | Mesa 26.3.1 | 1.4.363 | PASS | = | = | = |

## R13.1 Intel: the third vendor passes

- **Probe.** It passes with RoundingModeRTE declared. Round 7's Intel UHD
  (Tiger Lake) failed fBm 3/64 with modules that declared no float
  controls. The `default` control (contraction allowed, no RTE) still fails
  here, in 4 lanes: contraction 22/64, fBm 40/64, softmath 58/64, integer
  44/64.
- **No 64-bit atomics on shared memory** (`shaderSharedInt64Atomics` = false).
  The library does not need them: no module declares a 64-bit Workgroup
  pointer, and its 64-bit atomics are all on buffers, which Intel supports.
- **A coarser division estimate.** Hardware `a / b` is too far off for
  softDivFast's one-step correction on 1,689,817 of 2^32 inputs (lavapipe
  and NVIDIA: 0). softDivFast then takes its exact slow path, and the result
  is still exact. That path had only been reached in CPU tests before.
- **Hardware sqrt** is not correctly rounded: 174,179,357 inputs are 1 ulp
  off. The library does not use it.

## R13.2 RTX 5070 Ti: compiler crash on division with RTE

`vkCreateComputePipelines` stops the process with 0x80000003 (a
breakpoint). There is no TDR, and the card keeps working. The crash needs
one fp32 `a / b` inlined into an entry point that declares RoundingModeRTE
32:

- without RTE, the same division builds;
- inside a DontInline function, the same division builds;
- sqrt builds either way.

With RTE, NVIDIA makes `a / b` correctly rounded (R7.4).

28 of the 173 entry points in the precise modules crash it, and every one
of them divides. The audit build (`-DBX_AUDIT`) keeps `hwDivEstimate` out of
line, and with it 18 of the 28 build. The other 10 divide in hardware on
purpose: they are tests, not library code. Applications that target this
driver should build with `-DBX_AUDIT`. The bits are the same, but NVIDIA
honours the call, and softDivFast becomes about 3.7 times slower.

The probe never reached its `default (lint off)` row on this card. That row
adds RTE to a module that divides inline.

## R13.3 Harness

`bitexact-check devopen` creates each device and destroys it once, with no
shader: the first step on a new machine. On the second machine the
harness and the SPIR-V were copied from the first one, so every device ran
the same bytes.

# Report, round 12 (2026-12-04): integer 3D fields for material per cell

**Answer.** A new module, `bx_field` (library 0.12.0), decides from an
integer cell coordinate, a seed and integer parameters which material slot
fills the cell, how far it is from the nearest interface (a distance class)
and an auxiliary value, with no float arithmetic. Primitives: lattice hash,
trilinear value noise and fBm with Q12 smoothstep weights, anisotropic
Worley (nearest and second nearest point), dipping planes and bands,
triangular folds, integer square root. Six examples: weak planes (dipping
beds and two joint sets), clustered nodules, rounded pebbles, a folded vein
continuous across blocks, segregation lenses, a log with bark and rings.
2^30 inputs per kernel (8 outputs) against the C# mirror: 0 mismatches on
lavapipe, the AMD iGPU and the RTX 3080 Ti. Data:
[results](results/2026-12-04-round12-fields.md).

| example | AMD ms, 1080p | RTX 3080 Ti ms, 1080p | AMD ISA instructions |
|---|---|---|---|
| weak planes | 2.46 | 0.147 | 354 |
| nodules | 6.44 | 0.647 | 1318 |
| pebbles | 9.14 | 0.850 | 1167 |
| vein | 3.32 | 0.229 | 480 |
| lenses | 1.41 | 0.072 | 289 |
| log | 1.73 | 0.179 | 349 |

"1080p" is one evaluation for every pixel of 1920 × 1080. On the RTX 3080
Ti every example fits a fragment shader easily; on the AMD iGPU the
Worley-based ones (27 cells) cost 6 to 9 ms a frame.

## R12.1 Rules for integer fields

- Every product and sum that can overflow is done in `uint` (signed overflow
  is undefined in a C++ build of the same source); floor division by a power
  of two avoids a signed shift (`bxFloorShr`).
- Products whose operands are below 2^24 are written `bxMul24`
  (`(a & 0xFFFFFF) * (b & 0xFFFFFF)`): AMD then uses `v_mul_u32_u24` (full
  rate) instead of `v_mul_lo_u32` (quarter rate).
- Worley hashes each cell once with `pcg`, its inputs stepped from cell to
  cell, instead of `pcg4d`. With the 24-bit products this took the Worley
  examples from 11.8 / 15.5 / 12.5 ms to 6.4 / 9.1 / 7.3 ms on AMD, with the
  bits checked again on every device.

# Report, round 11 (2026-12-04): cheaper kernels with the same bits

**Answer.** Seven probes, all bit-identical on lavapipe, the AMD iGPU and the RTX 3080
Ti. Four are faster and replace the originals (library 0.10.0 and 0.11.0);
three were removed again. The exhaustive runs also found a lavapipe
miscompile of `softSqrtBits` (R11.5), fixed in 0.11.0. Data:
[first batch](results/2026-12-04-round11-probes.md),
[second batch](results/2026-12-04-round11-batch2.md).

| change | bits | AMD | RTX 3080 Ti | in 0.10.0 |
|---|---|---|---|---|
| first BFS frontier: only sources with an equal-W neighbour, aggregated per workgroup (`fd_init`) | dist = CPU BFS | init kernel −57%, BFS −7% (4096²) | init kernel −47%, BFS level | yes |
| `gradNoise3Q`: no flush at lerp levels 1 and 2 | all 2^32 inputs = | fBm −24% | fBm −32% | yes |
| `softDivNormal`: 24-bit factors, d × m as a select | all 2^32 inputs = | −7% | level | yes |
| Borůvka edge atomics skipped when the key cannot win (plain, 32-bit or 64-bit atomic load) | W, basin state, spill tree = | +0.7 to +2.1% | −1.7 to +1.2% | no |
| `softDivDetE`: estimate from a degree-5 polynomial, one correction of up to 3 ulp | all 2^32 inputs =, 0 fallbacks | +20% | +23% | no |

## R11.1 Why the noise flushes were dead

`gradNoise3Q` works on a 16-bit fraction, so every operand is a multiple of
2^-16 or a fade weight of one:

- the fade weight of a multiple of 2^-16 is 0 or at least about 2^-44.7;
- a gradient value is an exact multiple of 2^-16;
- a first-level lerp is 0 or at least about 2^-61;
- a second-level difference is 0 or at least 2^-64, a product at least about
  2^-108.7, a sum 0 or at least 2^-108.7.

None of these is subnormal, so their flushes never fired. The third level can
reach about 2^-131 and keeps its flushes. A difference that is exactly zero
can now be −0 where the flush gave +0; that changes no non-zero result, and
the final flush turns −0 into +0. The C# version that flushes after every
operation stays the reference: all 2^32 inputs of `x_noiseq` agree, on the
CPU (0 subnormal results counted), on lavapipe (which flushes), on AMD and
on NVIDIA.

## R11.2 Why the two other probes were dropped

- **Edge pruning.** Each thread of `bn_edges` makes up to two 64-bit atomic
  minima. Reading the slot first and skipping a key that cannot win is safe
  (slots only fall during a round; a two-word read could tear low, so the
  whole-key test needs a 64-bit atomic load). It saves atomics in the first
  round only, and the extra load costs as much: no gain on either GPU.
- **`softDivDetE`.** Its estimate is more accurate than `softDivDet`'s (0 / 1 /
  2 ulp: 5137419 / 3220053 / 31136 of 2^23 significands, against 4834304 /
  3472997 / 81307), and it never needed the slow path. But on AMD its fast
  path is about 64 instructions against 45: the polynomial and Newton step
  cost as much as the old estimate, and the three-threshold correction more
  than the old ±1 step. The two quarter-rate `v_mul_lo_u32` it saves do not
  make up for that.

## R11.3 24-bit multiplies on AMD

In `softDivNormal` both factors of q × mb are below 2^24, but AMD's compiler
only saw it for q (clamped by `min`). With `& 0xFFFFFF` on both it uses
`v_mul_u32_u24` (full rate) instead of `v_mul_lo_u32` (quarter rate). The
step d × m with d in {−1, 0, 1} is now a select, in every correction loop.

## R11.4 Second batch: dense basin merging (adopted), swept tiles (dropped)

Both probes give the same bits as the kernels they would replace, on
lavapipe, AMD and the 3080 Ti
([data](results/2026-12-04-round11-batch2.md)).

| probe | AMD, 4096² | RTX 3080 Ti, 4096² | memory, 4096² | decision |
|---|---|---|---|---|
| Borůvka on dense basin numbers and a list of the edges between basins (`bc_*`) against `bn_*` | fill 983 → 286 ms (−71%) | fill 46.2 → 8.6 ms (−81%) | see below | default path in 0.11.0 |
| flat distance by swept tiles in four colours (`bk_sweep`) against `bk_relax` / BFS | 1324 ms against 561 / 332 | 29.0 ms against 57.5 / 51.9 | same | dropped |

**Dense basin merging.** After the D8 roots, the basins are numbered in the
order of their root cells (O last), and the edges between two basins are
listed once. Every Borůvka round then runs on the M + 1 nodes and the edges
still between two nodes, instead of on every cell. The slot keys keep the
original edge index and the fill keys are computed as in `bn_edges`, so every
choice is the same one and no new claim about the keys is needed. It
supports every flag of `bn_edges` (raw keys, caller edge keys, outlets).

**The edge lists are the largest buffers.** On this map 34.7% of the 2n grid
edges join two different D8 basins (225,013 basins at 4096², 75 cells on
average), not the 10–15% the design draft assumed. Budget with the measured
share, and note that it depends on the map: smaller basins, more edges.
0.11.0 stores 2 words per edge (edge index, raw key) and looks the basins up
in the cell array each round, half of the 4 words of the probe. Memory of the
host-driven fill at 4096², heights and W (128 MiB) included: 1024 MiB with `bn_*`, 555 MiB with the 4-word probe, 378 MiB in 0.11.0.

**GPU-driven.** `RecordFillBasins` records the dense fill in the buffers of
the shared scratch plan (13 N words, as before). They hold up to n/2 − 1
nodes and n − 1 edges per list; more set the status word and the caller redoes
the step host-driven (none did). Node kernels run on M + 1 threads through
indirect arguments (`bc_groups`).

**Swept tiles.** Inside a 32 × 32 tile a sweep takes 32 dependent steps with
a barrier each, where a Jacobi iteration takes one, and the four colours cut
the tiles that can run at once by four. The 3080 Ti gains (52 → 29 ms for
the flat distances at 4096²); the AMD iGPU loses four times over. Not worth a
second kernel to maintain: the BFS stays the default.

## R11.5 softSqrt on lavapipe

The exhaustive run of `softSqrtFast` found 16,777,214 mismatches on lavapipe
and none on AMD or NVIDIA: every subnormal input came back unchanged
(positive ones should give a normal root, negative ones NaN). The
library is meant to be exact there (`softSqrtBits` normalises subnormals in
integers), so this was a defect, not a gap in the contract.

- The SPIR-V is integer only. The same function gave the right bits when its
  input came from a buffer or a constant, and the wrong ones when it came from
  push constants plus the thread index. lavapipe (Mesa 26.3.1, LLVM 23)
  miscompiles it.
- The trigger was the early `return a` for ±0 at the top of `softSqrtBits`.
  0.11.0 computes the root for every input and selects ±0 at the end; the
  subnormal branch uses `firstbithigh(m | 1)`, the same value for m ≠ 0.
- After the change: all 2^32 inputs of `softSqrt` and `softSqrtFast` match on
  lavapipe, AMD and NVIDIA, and the C# and Slang CPU builds agree.
# Report, round 9 (2026-11-30): every loop GPU-driven, LLPC passes with RTE, CI

**Answer.** AMD's LLPC compiler passes the self-test once RoundingModeRTE
is declared, on both external LLPC devices (R9.4). The remaining
host-checked loops now run GPU-driven too, with
the same bits: the equal-W components, the lake spill tree and the sediment
rounds of the erosion step. No loop of the pipeline waits for the host.

- **Bits.** Every result is identical to the host-driven run and to the C#
  CPU reference on both GPUs, at 1024² and 4096². For erosion with sediment
  the CPU reference ran at 1024²; at 4096² the comparison is against the
  host-driven run.
- **Submissions.** Three erosion steps with sediment (8 Jacobi rounds each)
  take 8 submissions instead of 389 (1024²) or 523 (4096²).
- **Time.** On NVIDIA, wall time drops 9–36%, and GPU time is within ±6%.
  On the AMD iGPU, wall time is level to −10%.
- **Memory.** With sediment, the compact plan needs 84 B per cell:
  1344 MiB at 4096².
- **CI.** The repository now has a CI workflow (lavapipe regression, not GPU
  evidence), and `bitexact-check` exits with code 3 when a bit-identity
  check fails.

Same machine and drivers as rounds 7 and 8. The data are in `results/`:
[depressions](results/2026-11-30-round9-depressions-gpu-driven.md),
[spill tree](results/2026-11-30-round9-spilltree-gpu-driven.md),
[erosion with sediment](results/2026-11-30-round9-erosion-sediment-gpu-driven.md).

## R9.1 The new recordings

- **Components** (`cc_hook`, `cc_jump`). The loop runs in batches of two
  rounds (copy, hook, jump). The labels end in the same buffer, so no
  parity is needed.
  - The bound is not proven: the number of rounds depends on the map.
  - The harness records 2 ceil(log2 n) rounds: 40 at 1024², 48 at 4096².
    14 and 16 were needed.
  - A miss sets the status word, and the run falls back (none did).
- **Spill tree.** Borůvka in raw mode (raw saddle keys, the edges appended
  to a list) has the same bound as the fill: ceil(log2 N) + 2 rounds.
  - The fill and a copy of its basin state go in one submission, the raw
    run in a second.
  - The host still derives the tree from the edge list, as before.
- **Sediment rounds.** Each Jacobi round records:
  - the upstream sums by doubling (batches of 4, `JumpBatches(n)`);
  - `s_strict`, `s_hh`;
  - the composition rounds of its solve.

  The 2n-word copies of the sums need more groups than the other kernels
  of the loop. They run from a second control block, which `bn_loop`
  (mode 1 with a parent) arms after each batch only while the loop runs.
  The number of Jacobi rounds is fixed, so it needs no bound.
- **Depressions, whole pipeline.** `depressions --methods 4` records
  everything in one submission: fill, flat distances, components,
  receivers, exits, roots, lake statistics and drainage area. That is 1567
  steps at 1024² and 2697 at 4096².

## R9.2 Measurements

**Depressions** (one run, GPU ms; the host-driven run uses the same
methods, active tiles for the flat distances):

| map | device | host-driven | GPU-driven |
|---|---|---|---|
| 1024² | RTX 3080 Ti | 11.3 | 17.1 |
| 4096² | RTX 3080 Ti | 159.7 | 186.4 |
| 1024² | AMD iGPU | 128.2 | 132.9 |
| 4096² | AMD iGPU | 4488 | 4459 |

**Spill tree**, raw Borůvka only (one run, GPU ms):

| map | device | host-driven | GPU-driven |
|---|---|---|---|
| 1024² | RTX 3080 Ti | 2.4 | 6.5 |
| 4096² | RTX 3080 Ti | 49.0 | 55.6 |
| 1024² | AMD iGPU | 32.7 | 33.0 |
| 4096² | AMD iGPU | 1077 | 1055 |

- **What the GPU time does not show.** The host-driven GPU time leaves out
  the host waits between submissions. Wall time is what the GPU-driven
  recording saves.
- **The cost of the bound on NVIDIA.** The recorded Borůvka bound is 23
  rounds at 1024², and 6 were used. The other 17 rounds are empty indirect
  dispatches with their barriers, plus the nested jump loops. On NVIDIA that
  costs about 4 ms at 1024². It is invisible on the AMD iGPU, whose kernels
  take longer.

**Erosion with sediment**, three steps, G = 0.5, 8 Jacobi rounds per step
(median of 3 interleaved repeats):

| map ×3 steps | device | submissions | GPU ms, host-driven → GPU-driven → compact | wall ms, same order |
|---|---|---|---|---|
| 1024² | RTX 3080 Ti | 389 → 8 | 70.5 → 69.8 → 70.8 | 142.0 → 97.9 → 90.6 |
| 4096² | RTX 3080 Ti | 523 → 8 | 732.0 → 772.1 → 777.5 | 1000.7 → 909.8 → 865.5 |
| 1024² | AMD iGPU | 389 → 8 | 686.7 → 723.5 → 734.4 | 761.0 → 758.6 → 758.1 |
| 4096² | AMD iGPU | 523 → 8 | 24748 → 22725 → 24528 | 25828 → 23340 → 24878 |

- **Bits.** Heights and drainage area are identical in every row. At 1024²
  they also match the CPU reference with sediment.
- **Recorded steps.** 7130 (1024² ×3) and 10877 (4096² ×3).
- **Memory.**
  - One buffer per use: 180 B per cell.
  - Compact: 84 B per cell, 1344 MiB at 4096². The sediment buffers borrow
    the scratch left free after the receivers, plus the second triple
    buffer of the solve outside a solve. Only the two doubling pointer
    buffers are added.
- **One very long submission.** On the AMD iGPU, three 4096² steps with
  sediment are one submission of 23–25 s. It ran without a device loss
  here. An application must split this: one step or one Jacobi round per
  command buffer, back to back without host waits.

## R9.3 Continuous integration

`.github/workflows/ci.yml` runs on every push and pull request. Its Linux
jobs were written on Windows and are not verified on a runner yet.

| job | what it checks |
|---|---|
| C# build | the library, the harness, the C# self-test and the example build |
| shaders | every shader compiles in every variant, `spirv-val` accepts every module, the audit passes the modules and rejects the bad samples |
| CPU reference | the Slang CPU target against the C# reference: every exact test and the pinned probe digest |
| lavapipe | both self-tests, then depressions (all five methods), the spill tree and erosion at 1024² on Mesa's software Vulkan, against the CPU reference |

- **Exit codes.** `bitexact-check` now exits with code 3 when a check that
  must hold fails. Those checks are:
  - audit verdicts;
  - the Slang CPU target on exact tests, and the probe digest;
  - depressions, spill tree and erosion against the CPU;
  - GPU-driven against host-driven.

  Libraries deliberately built to contract (`-Hazard`, "fast" in the name)
  are not checked.
- **Self-test.** The C# self-test takes `--accept-software`, so that a
  passing lavapipe gives exit code 0 in CI.
- **Local check.** The same commands ran here on the lavapipe 26.3.1 ICD
  (`--only-icd`, API 1.3). All five depression methods, both spill-tree
  rows and both erosion rows were identical to the CPU, and every command
  exited with 0. The C# self-test gave "PASS, software" for lavapipe.
- **What the check found at once.** `slangcpu` crashed: four division
  kernels of the suite (`b_div_normal`, `b_div_rcp`, `b_div_det`,
  `b_div_normal_det`) were missing from the CPU export
  (`shaders/cpu/bx_cpu.slang`). Added; all four are identical to the
  reference in both CPU builds (clang, MSVC), and the probe digest is the
  pinned one.
- **lavapipe is a CPU implementation.** A pass catches regressions in the
  code. It says nothing about GPUs, which only hardware reports cover.

Also new: a hardware-report issue template
(`.github/ISSUE_TEMPLATE/hardware-report.yml`), CONTRIBUTING.md and
CHANGELOG.md.

## R9.4 External devices: self-test v3 on AMD LLPC

Two testers ran `bitexact-selftest-cpp` v3, which ships the probe with
RoundingModeRTE (R7.4). Only the model, the driver and the results are
recorded ([results](results/2026-11-30-round9-external-v3.md)).

| GPU | driver (compiler) | API | probe (RTE, shipped) | no-float-controls control | depressions 1024² |
|---|---|---|---|---|---|
| Radeon 880M (RDNA3.5, 0x150E) | 25.12.1 (LLPC) | 1.4.349 | **YES**, 64/64 | entry 3 wrong (softExp2) | identical (5/5), 46.3 ms GPU |
| RX 9070 XT (RDNA4, 0x7550) | 26.11.2 (LLPC) | 1.4.359 | **YES**, 64/64 | entry 3 wrong (softExp2) | identical (5/5), 12.2 ms GPU |

- **The fix holds on real LLPC hardware.** Both devices failed entry 3 in
  v1 and v2, which shipped no float controls. With RTE declared, all 64
  entries match.
- **The control still fails, the same way.** In the same run, the module
  without float controls gets softExp2(0.49999997) wrong on both:
  0x3F3504F3 instead of 0x3FB504F3, exponent field 0x7E instead of 0x7F. It
  is the value and the cause found in R7.4. So the declaration is what makes
  the difference, not a driver update.
- **Every other variant.** All float-controls variants, fast-math none,
  inlined estimates and -O0 give 0 differences. The two controls that are
  meant to fail (through slangc's GLSL back end, and contraction allowed)
  fail on both, as on every GPU.
- **Device matrix.** LLPC moves from "rejected" to "passes with RTE".
  Intel UHD (Tiger Lake, driver 30.0.101.1660) stays rejected. It is not
  pursued for now (Intel testers are hard to find); the self-test sends it
  to the CPU path, and a new report would reopen it.

## Open questions after round 9

- **Tighter Borůvka bounds.** The recorded bound follows from N, but the
  rounds needed follow from the number of initial basins (about 14,000 at
  1024²). A bound read from a GPU-side count would remove most empty
  dispatches.
- **A proven bound for components.** Without one, the fallback stays
  necessary.
- **Carried over.** The Borůvka scratch for a 1 GB budget at 4096²; the AMD
  GPU-time increase at 1024²; NVIDIA's wrong values with real calls (R7.3).
- **Set aside.** The Intel UHD fBm mismatch: not pursued until an Intel
  user reports (the self-test rejects the device).

# Report, round 8 (2026-11-30): GPU-driven pipeline, compact buffers, division without hardware division

**Answer.** The erosion pipeline now runs without the host between rounds,
with the same bits.

- **Submissions.** Three 4096² erosion steps take 1 submission instead of
  280 host-waited ones, 8 counting the initial map and the readbacks.
- **NVIDIA (RTX 3080 Ti).** Wall time drops by 9–42%. GPU time drops at
  1024² and rises 11% at 4096².
- **AMD iGPU.** GPU time is up to 19% higher at 1024². At 4096² it is the
  same, or 23% lower with the compact buffers.
- **Memory.** With the compact buffer plan the device needs 76 B per cell,
  1216 MiB at 4096². That fits a 1.5 GB budget, not 1 GB.
- **Division.** A correctly rounded division without hardware division
  (`softDivDet`) gives the same bits as before. Over all 2^32 dividends and
  divisors it never needs the slow path. On NVIDIA under RTE it is 8% faster
  than `softDivFast`; on AMD it is 25% slower. The default stays.

Same machine and drivers as round 7. Every module declares RoundingModeRTE.
The data are in [results](results/2026-11-30-round8-gpu-driven.md).

## R8.1 Convergence on the GPU

Every host-checked loop of the pipeline is now recorded as a fixed number
of batches.

- **How a loop stops.** Each dispatch of a loop is indirect from its control
  words. `bn_loop` (`bxLoop` in slang/bx_basins, library 0.8.0) runs after
  each batch and sets the group count to 0 once a batch changed nothing.
  The remaining batches are then empty dispatches. A nested loop is armed
  only while its enclosing loop still runs.
- **Bounds.**

  | loop | bound |
  |---|---|
  | pointer jumping (receiver roots, Borůvka parents, the affine composition of the implicit solve) | ceil(log2 n) rounds, plus one batch to see no change |
  | Borůvka rounds | ceil(log2 N) + 2 (each round at least halves the basins) |
  | drainage area | already GPU-side (`f_ctl`) |
  | flat distances, active tiles (`bk_*`) | w/8 rounds, at least 64 |

  Flat distances are the only data-dependent loop. They use active tiles
  instead of the BFS frontier: about 160 rounds at 4096², against about
  4000 BFS levels. The distances are unique, so the method does not change
  them.
- **Parity.** Batches of 4 ping-pong passes keep every result in a fixed
  buffer.
- **Overflow.** A loop that is still changing in its last batch sets a
  sticky status word. The host reads it once, at the end. If it is set, the
  run is redone host-driven from a snapshot (fixed points: same bits). It
  never triggered here, including with tighter bounds (176 and 56 active-tile
  rounds).
- **Recording.** `GpuDevice.RunSequence` now shares descriptor sets between
  steps with the same buffers. That allows 65536 steps per command buffer.
  A run records 4151 steps (1024² ×3) or 7442 (4096² ×3).

Median of 3 interleaved repeats:

| map ×3 steps | device | submissions | GPU ms, host-driven → GPU-driven → compact | wall ms, same order |
|---|---|---|---|---|
| 1024² | RTX 3080 Ti | 146 → 8 | 44.4 → 33.7 → 34.6 | 88.8 → 58.4 → 51.3 |
| 4096² | RTX 3080 Ti | 280 → 8 | 327.8 → 363.8 → 368.0 | 517.0 → 468.3 → 443.1 |
| 1024² | AMD iGPU | 146 → 8 | 231.8 → 276.8 → 274.5 | 286.7 → 306.5 → 296.1 |
| 4096² | AMD iGPU | 280 → 8 | 9207 → 9152 → 7057 | 10723 → 9528 → 7357 |

- **Bits.** Heights and drainage area are bit-identical to the host-driven
  run in every row, and to the C# CPU reference at 1024².
- **Where the time goes.** A shorter active-tile bound did not change the
  GPU time measurably, so the empty dispatches are not the cost. The GPU
  time differences come from the method change for the flat distances
  (active tiles instead of BFS) and from scheduling.
- **Noise.** A second run had NVIDIA's host-driven 4096² time at 707 ms
  instead of 328 ms with nothing changed. GPU times here vary by tens of
  percent between runs.
- **One submission can be long.** 4096² ×3 is a single submission of 7–9 s
  on the AMD iGPU. It ran without a device loss here. An application should
  submit one step or one stage per command buffer (back to back, no host
  wait) on slow GPUs, to stay clear of driver timeouts.

## R8.2 Temporary buffers

The GPU-driven run allocates everything up front. Measured device-local
bytes:

| plan | B per cell | 4096² |
|---|---|---|
| one buffer per use | 136 | 2176 MiB |
| compact | 76 | 1216 MiB |
| compact without the snapshot | 72 | 1152 MiB |

- **Compact plan.** The stages of a step run one after another, so the
  later ones borrow the Borůvka scratch (13 N words). After the fill, it
  holds the flat distances, labels and exits, then the accumulation
  buffers, the drainage area and the two triple buffers of the implicit
  solve.
- **What stays live.** Heights, keys, W, receivers and the solve pointers,
  plus the snapshot for the fallback.
- **Speed.** The compact plan was not slower, and on the AMD iGPU at 4096²
  it was 23% faster (fewer pages).
- **Budget.** 4096² fits 1.5 GB but not 1 GB. With 1 GB, the region side is
  2048² (76 B × 4M = 304 MiB). 4096² would need a smaller Borůvka scratch,
  which is not done.
- **Sediment.** The sediment rounds are not in the GPU-driven path yet, so
  this does not cover them.

## R8.3 Division without hardware division

Round 7 found that NVIDIA's hardware division became 2.75× slower under
RoundingModeRTE. The correctly rounded divisions that use it as an estimate
became 17–26% slower.

- **The new estimate.** It uses only add, sub and mul: the detRcp
  reciprocal (a polynomial seed plus two Newton steps), times the
  numerator, plus one residual step q + y·(n − d·q). Then comes the same
  exact integer correction as before (one step), with the slow path when the
  estimate is off.
- **Accuracy.** Over 2^26 significand pairs on the CPU the estimate was
  within 1 ulp (86% exact).
- **New functions.**
  - `softDivDetBits` / `softDivDet`: the full range, like `softDivFast`.
  - `softDivNormalDetBits`: the `divInContract` contract, like
    `softDivNormal`.
- **Exhaustive.** All 2^32 dividends and all 2^32 divisors (other operand
  hashed), on both GPUs: 0 mismatches against `softDivBits`. The "estimate
  too far off" fallback ran 0 times. The path counts are identical on both
  GPUs, because the estimate itself is bit-exact. `softDivFast` on the AMD
  iGPU fell back 1.5 million times per 2^32, with the same results.

64 chained divisions per thread, `bench --rounds 7`, precise with RTE, µs:

| kernel | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| hardware a/b | 342.0 | 1087.3 |
| softDivFast | 1167.4 | 12328.7 |
| softDivDet | 1074.2 | 15377.3 |
| softDivNormal | 987.2 | 10662.7 |
| softDivNormalDet | 999.4 | 13711.9 |
| softDivRcp | 1166.3 | 13237.2 |

- **On NVIDIA.** `softDivDet` is 8% faster than `softDivFast` and recovers
  part of the RTE cost; before RTE, softDivFast was about 920 µs. The
  contract versions are level.
- **On the AMD iGPU.** The det versions are 25–29% slower: its hardware
  division is cheap, and the extra float operations are not.
- **Defaults.** None of them changes. `softDivDet` is there for NVIDIA-heavy
  division code that wants it. Its results are the same bits, so switching
  is safe at any time.

## Open questions after round 8

- **Recording the remaining loops.** Sediment rounds, components and the
  spill tree are not recorded GPU-driven yet. (Done in round 9.)
- **Memory.** Can the Borůvka scratch shrink, so that 4096² fits 1 GB?
- **AMD GPU time.** Why is it higher at 1024² when GPU-driven?
- **Division.** A cheaper estimate without hardware division: one Newton
  step fewer plus two correction steps?
- **Carried over.** The Intel UHD fBm mismatch (waiting for v2/v3 data) and
  NVIDIA's wrong values with real calls (R7.3).

# Report, round 7 (2026-11-30): external devices, self-test v2

**Answer.** Three NVIDIA generations pass. Two AMD GPUs and one Intel GPU
failed the probe, each in one lane.

- **AMD.** Both failures follow the LLPC compiler, not the GPU. Self-test v2
  found the cause on the Radeon 880M (R7.4): with no float-controls
  execution mode, LLPC evaluates `int(floor(x + 0.5))` without rounding
  `x + 0.5` first. Declaring RoundingModeRTE fixes it.
- **Confirmed twice.** The RX 9070 XT (26.11.2, LLPC) fails the same part,
  and RTE fixes it there as well.
- **The fix is now the rule.** Every module declares RoundingModeRTE 32. The
  audit requires it, and the self-test requires device support for it.
- **What the declaration changes on this machine.**
  - AMD and lavapipe: nothing.
  - NVIDIA: the library's results are the same. The driver now keeps
    subnormals and makes hardware `a/b` correctly rounded.
  - The cost (R7.5): division through the hardware estimate gets 17–26%
    slower and softPow 14%. The fBm gets 9–20% faster.
- **Open.** The Intel cause. Self-test v3 ships the RTE modules.
- **Retracted.** The softSin fusion hypothesis of R7.2 was wrong.

## R7.1 External devices

Testers ran `bitexact-selftest-cpp` v1 (round 6). Only the model, the driver
and the result are recorded
([results](results/2026-11-30-round7-external.md)).

| GPU | driver (compiler) | API | probe | depressions 1024² |
|---|---|---|---|---|
| RTX 3080 Ti (Ampere, this machine) | 610.74 | 1.4.341 | YES | identical |
| RTX 3050 Ti Laptop (Ampere) | 576.88 | 1.4.303 | YES | identical |
| RTX 5080 (Blackwell) | 610.88 | 1.4.341 | YES | identical, 22.4 ms |
| Radeon integrated (RDNA2, this machine) | 26.11.2 (proprietary shader compiler) | 1.4.315 | YES | identical |
| Radeon 880M (RDNA3.5) | 25.12.1 (LLPC) | 1.4.349 | **NO: softmath 1/64** | identical |
| RX 9070 XT (RDNA4) | 26.10.1 (LLPC) | 1.4.359 | **NO: softmath 1/64** | identical |
| RX 9070 XT through Dozen (Mesa, Vulkan on D3D12) | Mesa 26.3.0-devel | 1.2.359 | YES | not run (no 64-bit atomics) |
| UHD Graphics (Tiger Lake, 0x9A60) | 0.404.1660 | 1.3.205 | **NO: fbm 3/64** | not run (no shaderInt64) |

- **Update, round 9: LLPC passes with RTE.** Self-test v3 (RoundingModeRTE
  declared, R7.4) gave YES on both LLPC devices; see R9.4.
- **AMD.** The two failing GPUs report "(LLPC)" in their driver info. The
  passing one reports AMD's proprietary shader compiler. Dozen sends the
  same RX 9070 XT through DXIL and AMD's D3D12 compiler, and it passes. So
  the failure goes with LLPC, not with the hardware. The 1024² depression
  pipeline is bit-identical on both LLPC devices. It uses no softSin.
- **Intel.** The loader lists the GPU twice, with the same name, driver and
  result. v2 tells whether this is one driver registered twice.
- v1 reports only a count per lane, not the entry.

## R7.2 What the counts allow (CPU experiments)

`tools/SelfTestCpp/hypotheses` (`build.ps1 -Hypotheses`) reruns the CPU
reference of the probe parts under changed rules.

- **Global flushing.** x86 FTZ, DAZ, and both: 0 parts change.
- **Global fusing.** FMA contraction everywhere changes 22 contraction
  detectors, and both failing devices pass those. So neither cause is
  global.
- **AMD (wrong, see R7.4).** softSin and softExp2 were written out with 19
  numbered multiply-add sites, and each site was fused on its own. Only one site
  gives exactly 1/64: the last add of the sine polynomial,
  `s = r + (r*z)*P`, which changes entry 43 (c = 0x3F05B44D ≈ 0.5223).
  Other sites change 0, 2, 3, 17 or 27 entries. Small-term fusions are
  usually absorbed by the final rounding, so a fusion at one site can
  produce a single mismatch. The device data then showed entry 3 in
  softExp2, not entry 43 in softSin, and no fusion at all. Matching a count
  was not enough. The breakdown by part was needed.
- **Intel.** Fused lerps and fused fade5, in any combination, change 29–43
  of 64 fBm values, not 3. So the Intel failure is neither of these, nor
  flushing.

## R7.3 Self-test v2

v2 (`tools/SelfTestCpp`, package `gbx-tester-v2.zip`, 1,119,118 bytes,
SHA-256 `6553f69d…1d49`) keeps the v1 verdict and adds diagnostics:

- **The probe's own mismatches.** For each one: entry, lane, input bits,
  GPU bits and CPU bits.
- **`detail.slang`.** The probe split into 163 parts: the six softmath
  functions, the integer parts, every fBm octave, and the intermediate
  values of gradNoise3, softSin and softExp2. Each differing part is listed
  by name, with the input and both results.
- **Ten compilations:**
  - as shipped;
  - with DenormPreserve;
  - with FlushToZero;
  - with RoundingModeRTE (SPIR-V patch);
  - with all float controls explicit;
  - with SPV_KHR_float_controls2 (`FPFastMathMode None` in place of every
    NoContraction, plus `FPFastMathDefault None`);
  - with the hardware estimates inlined;
  - with `-O0`;
  - two controls without NoContraction.
- **Fix candidates.** softSin and softExp2 with a barrier between a product
  and the add it feeds, plus the softmath lane recomputed with them. On an
  LLPC device, this answers whether the fix holds.
- **Duplicate devices.** Flagged by comparing device and driver UUIDs. The
  UUIDs are not written.

On this machine the verdicts are unchanged.

- **NVIDIA.** Every variant with NoContraction keeps the probe identical.
- **AMD (proprietary compiler).** Every variant gives 0 parts differing.
- **lavapipe.** Everything is identical, the controls included.

Four findings:

1. **slangc `-emit-spirv-via-glsl` drops NoContraction.** Its SPIR-V has 0
   decorations, against 661 in the direct build. Both GPUs fuse it like
   `-fp-mode default` (contraction 22/64, fbm 40/64). Never ship through it.
2. **NoContraction and `FPFastMathDefault` exclude each other.**
   spirv-val rejects the combination. A first, invalid patch with both was
   fused by NVIDIA. The valid float_controls2 form, `FPFastMathMode None` on
   each operation, is identical to NoContraction on all three devices. It
   adds no protection that these drivers need.
3. **A compare-and-select is a barrier for AMD's proprietary compiler, not
   for NVIDIA.** The barrier is `t = asuint(t) == 0x7FC00001u ? 0.0f : t`,
   which leaves the IEEE result unchanged. In the contraction-allowed
   control it was placed after every product.
   - AMD fused 27 softSin values without it and none with it, in softSin
     and in softExp2.
   - `min(t, +inf)` did not hold: 4 softExp2 values still differ.
   - NVIDIA fuses through the select: 50 softSin values differ.
   - Whether the barrier holds on LLPC is what v2 measures (`fix 3`).
4. **NVIDIA 610.74: wrong values in a kernel with real calls.** This is
   the diagnostic kernel built with `-DBX_AUDIT`, where the two hardware
   estimates stay real function calls. In it, the copied gradNoise3
   intermediates are wrong: 1698 parts, deterministic, and not rounding
   differences.
   - The same SPIR-V is right on AMD and lavapipe and passes spirv-val.
   - The same source is right on NVIDIA when inlined or built at `-O0`.
   - The library's own results in that kernel are right, and the shipped
     probe passes.
   - Not narrowed down yet (open question).

## R7.4 The cause on AMD LLPC: int(floor(x + 0.5))

v2 on the Radeon 880M (25.12.1, LLPC):

- **The probe.** Entry 3 differs in the softmath lane. The input is
  a = 0x3FFFFFFF, so softExp2 gets x = a·0.25 = 0x3EFFFFFF (0.49999997).
  The GPU returns 0x3F3504F3, the CPU 0x3FB504F3. They differ only in the
  exponent field.
- **The breakdown.** Only two of 163 parts differ: the softExp2 result, and
  its exponent field `int(p exponent) + int(n)` (0x7E against 0x7F).
  - `n = floor(x + 0.5)` is the same as on the CPU: 1.0. The exact sum
    1 − 2^-25 lies halfway between 1 − 2^-24 and 1, and RTE rounds it to 1.
  - `f = x − n` and the polynomial `p` are the same too.
  - So the float n is right and its integer conversion is not. The
    conversion was evaluated as if `x + 0.5` had not been rounded:
    floor(0.99999997) = 0.
- **CPU check.** Taking that integer from the exact sum (double) changes
  exactly one of the 64 entries, entry 3, to exactly 0x3F3504F3.
- **The variants.** Every variant that declares a float-controls execution
  mode gives 0 parts differing: RoundingModeRTE, DenormPreserve,
  FlushToZero, all float controls, or float_controls2. The variants without
  one (the shipped kernel, inlined estimates, `-O0`) differ in the same two
  parts. One fix candidate differs as well; the other fix candidates do not.
  The compiler's choice depends on the surrounding code.
- **Duplicates.** None: the 880M is listed once.

**Fix.** Every module declares `RoundingModeRTE 32` (`scripts/Add-SpirvRte.ps1`,
applied by `scripts/build-shaders.ps1` and `tools/SelfTestCpp/build.ps1`;
slangc has no option for it).

- **Why RTE.** It is the one mode that every device seen reports
  (`shaderRoundingModeRTEFloat32`), and it is what the library assumes.
  NVIDIA supports neither DenormPreserve nor FlushToZero, so declaring
  those would be invalid there.
- **Audit.** `SpirvAudit` rejects an entry point without the mode, and a
  fixture without it is rejected.
- **Self-test.** `DeviceProbe` and the C++ self-test reject a device without
  RTE support.
- **Library.** Unchanged. The same pattern in softExp and in the 2^x step of
  softPow is covered by the same declaration. The select-barrier candidates
  of R7.3 are not adopted.
- **Bits and cost.** On this machine, declaring RTE changes no library result
  (R7.5). On NVIDIA it changes some hardware-dependent results toward the
  CPU, and it changes the cost.

v2 on the RX 9070 XT (26.11.2, LLPC; the tester had updated the driver from
26.10.1) gives the same picture.

- **Parts.** Entry 3 fails in the same two parts, with the same bits
  (0x3F3504F3 against 0x3FB504F3; 0x7E against 0x7F).
- **Variants.** Every variant with a float-controls mode gives 0 parts
  differing. The shipped kernel, the inlined estimates and `-O0` fail.
- **Depressions.** The 1024² pipeline is bit-identical, at 16.0 ms GPU time.
- **Compiler choice.** This machine's RDNA2 GPU runs the same driver version,
  26.11.2, with AMD's proprietary compiler. The driver picks the compiler by
  GPU generation.

## R7.5 RoundingModeRTE on this machine: bits and cost

**Bits.**

- **C# harness.** `probe`, `depressions` (1024² and 4096²) and `basinlib`
  are all bit-identical to the CPU with the RTE modules. `compare` and
  `prims` were also run with the RTE modules and with the round-6 modules
  without float controls.
- **AMD 26.11.2:** both runs are identical in every cell.
- **NVIDIA 610.74, precise.** Every library function is unchanged. The cells
  that changed all moved to "=", bit-identical to the CPU:
  - `t_denorm` add/sub/mul on subnormals;
  - plain float `grad2`/`grad3`/`gradNoise3`/fBm at tiny coordinates
    (|x| < 2^-20);
  - hardware `a/b`, alone and in a chain.

  Hardware `atan2` changed slightly (still unreliable). NVIDIA therefore
  stopped flushing subnormals once the module declared a float-controls
  mode, although it reports `shaderDenormPreserveFloat32 = false`. RULES §5
  records this as observed, not guaranteed.
- **C++ self-test v3, diagnostics.** The probe is identical on NVIDIA, AMD
  and lavapipe in every variant with NoContraction.

**Cost.** GPU time per dispatch, median, `bench --api 1.4`, mean of two
interleaved runs of each module set. Only kernels that changed by more than
3% are listed.

| kernel | NVIDIA without → with RTE (µs) | ratio | AMD ratio |
|---|---|---|---|
| hardware `a/b` (64 chained) | 115.7 → 318.5 | 2.75 | 1.00 |
| softDivFast | 920 → 1160 | 1.26 | 1.00 |
| softDivNormal | 839 → 983 | 1.17 | 1.00 |
| softDivRcp | 963 → 1152 | 1.20 | 1.00 |
| Dekker division | 1808 → 2018 | 1.12 | 1.03 |
| softPow | 3982 → 4548 | 1.14 | 1.01 |
| pow, rational variant | 3068 → 3760 | 1.23 | 1.00 |
| softAtan2 | 3675 → 3919 | 1.07 | 1.00 |
| fBm (float) | 559 → 511 | 0.91 | 1.00 |
| fBm (fixed point) | 1077 → 857 | 0.80 | 1.00 |
| hardware atan2 | 824 → 821 | 1.00 | 1.20 |

- **Why NVIDIA's division is slower.** Its hardware division is now
  correctly rounded, and the fast software division uses it as the
  estimate.
- **Other kernels.** Everything else is within ±3% on both GPUs. The
  exceptions are two single-run outliers on NVIDIA: softLog (2204 µs in one
  run, 1924–1959 µs in the other three) and the rational `powv` (3166 µs in
  one run, 2676–2724 µs in the other three). The
  depression pipeline (C++ self-test, 1024²) went from 28.5 to 26.6 ms
  GPU time on NVIDIA and is unchanged on AMD.
- **What to change, if division cost matters.** The estimate could come
  from an operation that RTE does not slow down. Not done; open question.

## Open questions after round 7

- **AMD, LLPC.** Answered and confirmed on two GPUs (R7.4). Worth
  reporting to AMD: a conversion that ignores the rounding of its input
  when no float-controls mode is declared.
- **NVIDIA division under RTE** is 17–26% slower (R7.5). Is there an
  estimate that RTE does not slow down, e.g. a reciprocal seed from integer
  bits plus Newton steps in mul/add?
- **Intel UHD (Tiger Lake).** Which octave and which intermediate differ, and
  is the GPU listed twice because one driver is registered twice?
- **NVIDIA, real calls.** Narrow down the wrong values in the kernel with
  real calls to a minimal shader. Until then, production builds inline the
  estimates, as they already do.

# Report, round 6 (2026-11-30): GPU ↔ CPU communication

**Answer.** Moving data is cheap. Waiting for the GPU costs more than the bytes do.

- **Bandwidth.** Copies between host memory and VRAM reach 24–27 GB/s
  both ways on the RTX 3080 Ti, on any queue. On the AMD iGPU only the copy
  engine (its transfer queue) reaches 24–29 GB/s; copies on its
  graphics and compute queues reach 6.4–7.6 GB/s.
- **Fixed cost.** One submission with a fence wait costs 48–73 µs on both
  GPUs (99th percentile up to 0.8 ms on NVIDIA). So 4 MB moves end to end in
  0.36–0.42 ms on the transfer queue, and 4 KB takes as long as 64 KB.
- **The big cost is host waits.** A 4096² erosion step of this harness makes
  94 host-waited submissions, one for each convergence check. 64 dependent
  dispatches take 0.06–0.33 ms of GPU time in one command buffer, 2.0–3.4 ms
  as 64 submissions chained by a timeline semaphore, and 4.2–5.6 ms with a
  host wait after each.
- **Stay resident.** Reading back heights and drainage area after every
  4096² step adds 17 ms (NVIDIA) or 26 ms (AMD) per step. A 256² window
  quantized on the GPU costs 0.1–0.3 ms. The bits are the same either way.
- **Stitching.** If the region fits on the GPU, do not stitch: fill the
  whole map there. On the RTX 3080 Ti that takes 47 ms, against 944 ms for the
  CPU round trip, of which the transfers are 19 ms. On the AMD iGPU the CPU
  round trip wins (0.79 s against 1.6 s). Both give identical W in every cell.
- **Async compute.** A compute-only queue left the frame time of a 60 Hz
  frame-like compute load unchanged, and did 0.2–0.7 s of background work
  per second. With the GPU saturated it added up to 1 ms per frame on
  NVIDIA and got little work done. A second queue of the graphics family is
  time-sliced with the frame instead, and frames get up to twice as long or
  stall behind the chunk. Queue priority 0 against 1 made no difference.
  Real rendering was not measured; the stand-in load is compute.
- **Memory.** The harness pipeline needs 148–192 bytes per cell in device
  memory (an upper bound). That is 2.3–3.0 GB at 4096² and 0.58–0.75 GB at
  2048².
- **Point queries.** A GPU round trip costs 57–78 µs for 1 to 4096 points. A
  lookup in a host copy costs 2–4 ns.

Same machine and drivers as rounds 1–5 (NVIDIA 610.74, AMD 26.11.2), API
1.4. GPU times come from timestamps. Host-side times are wall clock, median
of repetitions. A series whose 90th percentile was more than twice its median
was measured once more and is marked †. The RTX 3080 Ti copies were measured
twice: in the first run several large-size wall values were out of line,
while the host was busy with other work. The tables use the second run; both
are in the raw output. Harness: `transfer` (`tools/BitExactCheck/Transfer.cs`,
`shaders/transfer.slang`, the `GpuLane` queue wrapper in `src/BitExact/Vulkan/`).
Raw output: `results/2026-11-30-round6-transfer.md`. The validation layer
reported no messages (`round6-validation.md`).

## R6.1 Memory and queues of the two devices

| | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| queue families | graphics+compute+transfer ×16, transfer ×2, compute+transfer ×8, three more transfer families | graphics+compute+transfer ×8, compute+transfer ×4, transfer ×1, two video families |
| VRAM | 11.8 GiB device-local heap | 10.6 GiB device-local heap carved out of system RAM |
| device-local + host-visible | the whole VRAM heap: **resizable BAR on** | the whole device-local heap (integrated GPU) |
| host memory types | uncached (write-combined) and cached | uncached and cached |

Names used below:

- **D**: device-local memory.
- **HV**: host-visible, uncached (write-combined) memory.
- **HVC**: host-visible, cached memory.
- **DV**: device-local, host-visible memory (BAR on NVIDIA).

Buffers are created with concurrent sharing across the queue families used,
so no ownership transfers are needed.

## R6.2 Copies

GPU time of one `vkCmdCopyBuffer`, from timestamps, in µs (median):

| size | NV up (HV→D), any queue | NV down (D→HVC), any queue | AMD up, transfer queue | AMD up, main queue | AMD down, transfer queue | AMD down, main queue |
|---|---|---|---|---|---|---|
| 4 KB | 0.8–2.8 | 0.5–2.3 | 1.3 | 0.8 | 1.3 | 0.7 |
| 64 KB | 3.3–4.8 | 2.0–3.8 | 2.9 | 2.0 | 2.9 | 2.0 |
| 1 MB | 40–42 | 37–41 | 27 | 52 | 28 | 50 |
| 4 MB | 157–160 | 155–161 | 124 | 204 | 158 | 199 |
| 64 MB | 2,496–3,193 | 2,542–2,543 | 2,231 | 3,537 | 2,282 | 9,719 |
| 256 MB | 9,988–11,166 | 10,164–11,118 | 9,360 | 41,709 | 11,263 | 41,703 |
| GB/s at 256 MB | 24.0–26.9 | 24.1–26.4 | 28.7 | 6.4 | 23.8 | 6.4 |

Within VRAM (D→D on the main queue): 398 GB/s on NVIDIA and 11.3 GB/s on AMD.
On NVIDIA the transfer queue copies within VRAM at only 47 GB/s.

Host side, memcpy in µs (wall clock):

| size | NV into HV | NV out of HVC | NV out of HV (uncached) | NV into DV (BAR) | NV out of DV | AMD into DV | AMD out of DV |
|---|---|---|---|---|---|---|---|
| 64 KB | 1.9 | 1.0 | 185 | 2.9 | 1,105 | 2.2 | 214 |
| 4 MB | 134 | 71 † | 15,569 | 184 | 82,684 | 135 | 16,343 |
| 64 MB | 2,607 | 3,097 | – | 2,970 | – | 2,606 | – |

Reading uncached memory runs at about 250 MB/s. Reading the BAR on NVIDIA
runs at 20–50 MB/s. Writing either runs at memcpy speed (21–25 GB/s).

End to end in µs (wall clock). An upload is memcpy into HV, then submit,
copy and fence wait. A readback is submit, copy into HVC and fence wait,
then memcpy out.

| size | NV upload, transfer queue | NV upload, main | NV write into DV | NV readback, transfer queue | AMD upload, transfer queue | AMD upload, main | AMD readback, transfer queue | AMD readback, main |
|---|---|---|---|---|---|---|---|---|
| 4 KB | 48 | 76 † | 0.7 | 53 | 63 † | 75 † | 64 | 61 |
| 256 KB | 77 | 82 | 12 | 72 | 71 | 91 | 85 | 82 |
| 4 MB | 364 | 641 | 184 | 423 | 370 | 919 | 413 | 1,000 |
| 64 MB | 5,216 | 5,644 | 3,026 | 5,449 | 6,424 | 12,867 | 6,563 | 14,695 |

## R6.3 Fixed costs

Wall clock per submission, µs, median / p99 over 500:

| | RTX 3080 Ti | AMD iGPU |
|---|---|---|
| empty command buffer, submit + fence wait (main / transfer) | 59 / 442; 48 / 121 | 64 / 126; 55 / 84 |
| one tiny dispatch, submit + fence wait | 71 / 750 | 60 / 114 |
| the same with a timeline-semaphore host wait | 73 / 611 | 63 / 106 |
| the harness `RunSequence` (descriptor set, submit, `vkQueueWaitIdle`) | 95 / 802 | 59 / 99 |

64 dependent tiny dispatches, µs (median of 21):

| how | NV wall | NV GPU span | AMD wall | AMD GPU span |
|---|---|---|---|---|
| one command buffer, a barrier between dispatches | 538 | 328 | 143 | 61 |
| 64 submissions chained by a timeline semaphore, one host wait | 2,042 | 1,934 | 3,350 | 3,284 |
| 64 submissions, a host wait after each | 5,640 | – | 4,242 | – |

Hand-over: B starts after A ends. The gap is B's first timestamp minus A's
last, µs. Comparing timestamps across queues assumes one time base; no gap
was negative.

| B on | NV, GPU wait | NV, host wait | AMD, GPU wait | AMD, host wait |
|---|---|---|---|---|
| same queue | 9 | 65 | 73 | 93 |
| async compute | 53 | 65 | 65 | 81 |
| transfer | 44 | 57 | 64 | 82 |
| second graphics-family queue | 218 | 234 | 73 | 91 |

A semaphore wait on the GPU saves the host round trip, but crossing queues
costs 44–65 µs even then. Only work that stays on one queue and in one
command buffer avoids the fixed cost.

## R6.4 Copies at the same time as compute

A 256 MB upload on another queue, while the main queue runs about 20 ms of
ALU-bound (`x_spin`) or memory-bound (`x_touch`) compute. Times in ms; span
is the last end minus the first start over both queues.

| device | load | copy on | load alone | copy alone | span together | serial on one queue | saved |
|---|---|---|---|---|---|---|---|
| NV | ALU | transfer | 14.0 | 10.0 | 13.5 | 23.8 | 43% |
| NV | memory | transfer | 12.7 | 10.0 | 12.3 | 22.9 | 46% |
| NV | ALU / memory | async compute | 13.2 / 11.5 | 10.9 / 11.0 | 23.1 / 22.1 | 23.3 / 23.0 | 1–4% |
| NV | ALU / memory | second graphics-family queue | 12.9 / 11.9 | 10.9 / 11.4 | 27.6 / 27.5 | 24.8 / 22.7 | −11 / −21% |
| AMD | ALU | transfer | 19.9 | 8.6 | 19.9 | 61.0 | 67% |
| AMD | memory | transfer | 18.0 | 8.3 | 23.9 | 60.3 | 60% |
| AMD | ALU / memory | async compute | 19.9 / 18.2 | 40.9 / 40.0 | 50.0 / 53.4 | 60.1 / 56.5 | 17 / 6% |

Only the transfer queue (the copy engine) overlaps copies with compute.
Copies on a compute queue run on the shader cores and take turns with the
kernel. Copies on a second graphics-family queue are slower than doing both
on one queue.

## R6.5 A frame-like load with background compute

Each frame is about 4 ms of compute on the main queue (3 ms ALU, 1 ms
memory), one submission, two frames in flight, 150 frames. Frames go back to
back (the GPU is never idle) or one every 16.7 ms (60 Hz). Background
chunks are memory-bound, about 2 ms or 10 ms each, three in flight, on
another queue. As an alternative, one chunk is recorded into every frame's
submission. Frame time is from the frame's first to its last timestamp, ms.
Background work is chunks completed × chunk time alone, ms per second.

| device | pacing | background | frame median / p95 | background work |
|---|---|---|---|---|
| NV | 60 Hz | none | 4.9 / 7.3 | – |
| NV | 60 Hz | 2 ms chunks, async compute | 4.7 / 5.9 | 360 |
| NV | 60 Hz | 10 ms chunks, async compute | 4.6 / 6.1 | 683 |
| NV | 60 Hz | 2 / 10 ms chunks, second graphics-family queue | 8.3 / 12.0; 10.2 / 11.2 | 354; 584 |
| NV | 60 Hz | 2 ms chunk in every frame | 8.5 / 11.3 | 119 |
| NV | back to back | none | 4.2 / 5.3 | – |
| NV | back to back | 2 / 10 ms chunks, async compute | 5.1 / 5.9; 5.3 / 6.1 | 23; 38 |
| NV | back to back | 2 / 10 ms chunks, second graphics-family queue | 9.4 / 10.6; 9.7 / 10.9 | 322; 362 |
| AMD | 60 Hz | none | 8.4 / 8.7 | – |
| AMD | 60 Hz | 2 / 10 ms chunks, async compute | 8.3 / 8.6; 8.4 / 8.7 | 217; 572 |
| AMD | 60 Hz | 2 / 10 ms chunks, second graphics-family queue | 7.9 / 23.0; 7.8 / 26.8 (max 36) | 213; 648 |
| AMD | 60 Hz | 2 ms chunk in every frame | 15.9 / 18.9 | 119 |
| AMD | back to back | 2 / 10 ms chunks, async compute | 8.2 / 8.8; 8.3 / 8.5 | 16; 48 |

The same cases with the background queue at priority 0 (main queue 1) gave
the same numbers within noise (raw output).

Reading:

- **Async compute.** A compute-only queue fills the GPU's idle time. At
  60 Hz the frame time did not change. When the frame load keeps the GPU
  busy, the main queue wins: the background gets 16–48 ms of work per s,
  and NVIDIA frames grow by up to 1 ms.
- **Second graphics-family queue.** It shares the hardware queue with the
  frame. On NVIDIA frames get twice as long. On AMD the median is unchanged,
  but frames wait behind whole chunks (p95 equal to the chunk length).
- **Chunk in the frame.** Recording the chunk into the frame adds its time
  to the frame. On AMD the 2 ms chunk added 5–7.5 ms; this was not
  investigated.
- **Not measured.** Rasterization, the render pipeline's own async work,
  and contention for display. The frame here is compute; the game has to
  measure its own frames.

## R6.6 Resident pipeline or readback after every step

The run is 3 erosion steps on 4096²: basin-merging fill, BFS flat distances,
receivers, drainage area and the implicit solve. Heights and area stay on the
GPU.

| mode | NV wall ms | NV GPU ms | NV readback ms | AMD wall ms | AMD GPU ms | AMD readback ms |
|---|---|---|---|---|---|---|
| resident, a 256² 16-bit window read once at the end | 671 | 327 | 0.2 | 8,850 | 8,265 | 0.3 |
| resident, the window read after every step | 659 | 328 | 0.6 | 9,358 | 8,534 | 0.8 |
| heights and area (2 × 64 MB) read after every step | 678 | 329 | 51 | 10,014 | 8,740 | 79 |

Final heights are identical in all modes. Every step made 93–94 host-waited
submissions: the convergence checks of the fill, the flat distances, the
pointer jumping and the erosion solve read a flag on the host. On NVIDIA the
wall time is twice the GPU time. That gap is mostly those waits, plus building
the map and two full reads at the end.

## R6.7 Stitching: on the GPU or a CPU round trip

The 4096² fill (W) was computed two ways:

- **(a)** Basin merging on the whole map on the GPU.
- **(b)** A CPU round trip: read the height keys back, run the R5b.3
  perimeter-graph fill on the CPU (256² tiles, 16 threads, 261,120 labels),
  then upload W.

| | (a) GPU ms | (b) readback | (b) CPU: tiles / graph / apply | (b) upload | (b) end to end | W equal |
|---|---|---|---|---|---|---|
| RTX 3080 Ti | 47 | 13 | 432 / 441 / 32 | 5 | 944 | all cells |
| AMD iGPU | 1,594 | 10 | 309 / 483 / 22 | 6 | 787 | all cells |

The transfers are 2% of the round trip. A perimeter-only hybrid, with
per-tile fills on the GPU and the graph on the CPU, would move 1 MB down and
1 MB up, about 0.3 ms (R6.2). It was not built: the whole-map GPU fill is
already 20× faster than the CPU round trip on the RTX 3080 Ti, and needs no
stitching while the region is resident.

## R6.8 Device memory per cell

Peak device-local bytes the harness allocates for one run, divided by the
number of cells. The harness keeps every temporary of a run alive, so these
are upper bounds for the same algorithms:

| run | B/cell | 2048² | 4096² |
|---|---|---|---|
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 160 | 640 MB | 2.5 GB |
| erosion step (routing + implicit solve) | 148 | 592 MB | 2.3 GB |
| erosion step with sediment (8 Jacobi rounds) | 192 | 768 MB | 3.0 GB |

Largest power-of-two side that fits (the kernels need a power of two):

| budget | 148–192 B/cell |
|---|---|
| 1 GB | 2048 |
| 1.5 GB | 2048 |
| 2 GB | 2048 |
| 3 GB | 4096 only without sediment (4096² with sediment needs exactly 3.0 GB) |
| 4, 6, 8 GB | 4096 |

## R6.9 Point queries

Heights at K random cells of the 4096² map, µs (wall clock, median of 200).
The GPU path writes K indices into mapped memory, runs one dispatch, waits on
the fence and reads K results.

| K | NV GPU round trip | AMD GPU round trip | GPU result = host copy |
|---|---|---|---|
| 1 | 57 | 63 | yes |
| 64 | 57 | 63 | yes |
| 4096 | 71 | 78 | yes |

A lookup in a host copy, from one thread at random cells:

| host copy | NV | AMD |
|---|---|---|
| 16-bit (32 MB) | 3.5 ns | 2.3 ns |
| 32-bit (64 MB) | 4.2 ns | 3.8 ns |

That is four orders of magnitude cheaper than one GPU round trip. The GPU
path pays off only for large batches, or for data that is not on the host.

## R6.10 The self-test without .NET

`tools/SelfTestCpp` is the self-test as one static C++ executable (1.8 MB,
SPIR-V embedded), for testers who do not have .NET. It has:

- **Probe:** the `DeviceProbe` table and its pinned digest (`fixtures.h`,
  written by `cppfixture`), with the CPU reference generated by slangc.
- **Bench:** the eight ratios of `SelfTest --bench`, each the median of three
  rounds, plus the fBm time.
- **Depressions:** the 1024² pipeline (basin merging, BFS flats, receivers,
  area), checked against digests of the C# CPU reference.

On both GPUs every device field of the two JSON summaries is identical. The
ratios differ by at most 1.9% (`round6-selftest-cpp-vs-cs.md`), and the five
depression outputs equal the CPU reference. One run takes 12 s on this
machine.

## R6.11 Library module `bx_basins`

These algorithms moved from the harness into `slang/`:

- basin merging (rounds 4–5);
- the spill-tree edges;
- equal-W components;
- BFS flat distances;
- the single-thread spill-tree steps: orientation from the ocean and the
  Kruskal tree, which only existed in C# before.

The design:

- **Storage.** The per-element operators are generic over a storage
  interface `IWords`. GPU code passes a byte-address-buffer view and the CPU
  passes a pointer view.
- **CPU path.** Serial drivers run the same operators in the same phase
  order on one thread, compiled by `slangc -target cpp`.
- **GPU path.** `bx_basins_kernels.slang` holds the kernels. The harness's
  `shaders/basins.slang` now includes it, so every GPU number of this
  repository since this change runs the library code.

Three-way check (`basinlib`, `round6-basinlib.md`): the GPU kernels, the
Slang CPU library, and the C# references, which are different algorithms:
priority-flood, BFS, and a Kruskal over all cross-basin cell pairs.

| map | GPU (both) | CPU library | W, flat distance, labels | spill-tree edges | per-basin downstream, saddle, level, depth, nested parent; the whole nested tree |
|---|---|---|---|---|---|
| 1024² | = | = | = | 13,967 = | = |
| 4096² | = | = | = | 225,013 = | = |

Speed at 4096²:

| | fill | MST | derive |
|---|---|---|---|
| CPU library, one thread | 6.9 s | 6.2 s | 0.19 s |
| RTX 3080 Ti, GPU timestamps | 54 ms | 51 ms | – |
| AMD iGPU, GPU timestamps | 1.0 s | 1.4 s | – |

The derive step (sort, orientation, nested tree) of the GPU's edges takes
0.2 s on the CPU library. `slang/VERSION` is 0.6.0.

## Recommendations for an application

1. **Keep intermediates resident.** Read back only final quantities, once.
   Read into host-visible cached memory, through the transfer queue where
   there is one. Never read device-local host-visible (BAR) or uncached
   memory from the CPU.
2. **Avoid host waits inside a pipeline.** Replace host-read convergence
   flags with GPU-side decisions: fixed iteration counts, or indirect
   dispatches whose group count a kernel sets to zero when nothing is left.
   Record a whole step into one command buffer. The bits do not change,
   because the result is the fixed point, not the schedule.
3. **Use async compute for large background jobs.** A compute-only queue
   fills idle GPU time without stretching frames, if the device has one.
   Never use a second queue of the graphics family for that. Recording into
   the frame's own submission costs exactly the chunk's time, so keep chunks
   small (≤ 1–2 ms).
4. **Uploads and readbacks bigger than about 1 MB go on the transfer
   queue.** It overlaps with compute. On the AMD iGPU it is also 4× faster.
5. **Do not stitch a region that fits on the GPU.** Fill it whole. Stitching
   by perimeter graphs is for regions that are not resident at once. Its
   transfers are small, and its cost is the per-tile work.
6. **Point queries: use a host copy.** Read the final 16-bit or 32-bit
   heights back once, 32–64 MB at 4096². Use GPU queries only in batches of
   thousands.
7. **Budget 150–190 B/cell** with this harness. A 1–1.5 GB terrain budget
   then holds a 2048² region, not 4096², unless temporaries are reused.

---


# Report, round 5, second half (2026-11-30)

**Answer.** Three terrain additions, all bit-identical across devices and to
an independent CPU reference. (1) The lake spill tree: a second Borůvka pass
on raw saddle keys records the minimum spanning tree of the basin graph; one
host thread orients it from the ocean and builds the tree of nested
depressions. Edge set, downstream basin, spill saddle, level, depth and
nested parent agree with a CPU Kruskal for every basin, and the levels equal
the basin-merging fill levels for every basin. (2) Sediment deposition in the
implicit erosion step by synchronous Jacobi rounds with exact 64-bit
fixed-point sediment sums: heights and drainage area identical on both GPUs
and the CPU mirror; converges for G < 1 (contraction ≤ G per round, proof
below). (3) Region stitching: per-tile fill and per-tile flow accumulation
joined through perimeter graphs give exactly the whole-map results, and a
layered generator with a fixed neighbourhood gives the same bits in any load
order. Ideas came partly from an outside review; what held is listed at the
end.

Same machine and tools, API 1.4. Raw output: `results/2026-11-30-round5b-*`.

## R5b.1 Spill tree and nested depressions

Basins: every cell descends to its lowest strictly lower neighbour (smallest
index on ties) down to a pit or a map-edge cell; basins rooted on the map
edge form one node, the ocean O. The review pointed out that the keys of the
fill (max(a(u), h(u), h(v), a(v)), R4.4) are right for the water level but
the edge they select is not always a real saddle. So a second Borůvka pass
(`pc.mode` 1 in `shaders/basins.slang`) uses the raw keys
max(h(u), h(v)) · 2^32 + (4u + direction): unique and symmetric, so the
spanning tree is unique, and among saddles of equal height the smallest edge
index wins. Every node that hooks appends its edge once (a mutual pair's edge
by the larger id). Each Borůvka edge is the lightest edge leaving its
component, so all of them belong to the minimum spanning tree (cut
property), and there are M − 1 of them.

From the sorted edge list, one host thread (`SpillTree.Derive`):

- orients the tree from O (breadth-first; the orientation of a tree from a
  given root is unique, so any traversal gives the same result): for every
  basin the downstream basin (or the ocean), the saddle it spills over, its
  depth, and its level L = the highest saddle on the way to the ocean;
- builds the Kruskal tree of nested depressions: edges in increasing key
  order, each creates one parent node over the two current components (a
  union-find run in that fixed order, as the review recommends instead of
  concurrent atomic hooking, which would make the shape depend on
  scheduling).

The edge list has M − 1 entries (13,967 at 1024²), so this is milliseconds.
The GPU Euler-tour orientation the review describes would also work; it was
not needed at this size.

CPU reference (`SpillTree.RunCpu`): its own D8 basins, every cross-basin cell
pair, sort, Kruskal with union-find: a different algorithm.

[measured] (`round5b-spilltree.md`; CPU reference 389 ms at 1024², 3.2 s at 4096²):

| map | device | basins | tree edges | edge set vs CPU | downstream / saddle / level / depth / nested parent vs CPU | level = fill level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |
|---|---|---|---|---|---|---|---|---|---|---|
| 1024² | 3080 Ti | 13,967 | 13,967 | = | = | every basin | 2.4 | 16 | 364 | 6,195 |
| 1024² | AMD iGPU | 13,967 | 13,967 | = | = | every basin | 31.0 | 10 | 364 | 6,195 |
| 4096² | 3080 Ti | 225,013 | 225,013 | = | = | every basin | 45.7 | 245 | 1,722 | 83,604 |
| 4096² | AMD iGPU | 225,013 | 225,013 | = | = | every basin | 1,127 | 258 | 1,722 | 83,604 |

(Basins are D8 pits; one lake of R4.4, a component of equal water level, can
contain many of them. The nested tree is very deep because most merges add
one small basin to a large one.)

"level = a(B)": the level from the spill tree equals the basin-merging level
of R4.4 for every basin, as it must (the bottleneck path to the ocean runs
along the minimum spanning tree).

## R5b.2 Sediment deposition

Model (Davy & Lague 2009, in the form of Yuan et al. 2019, n = 1, unit cell
area): with h~ = h + dt U and α = dt K sqrt(A) / L,

  (1 + α_i) h'_i = h~_i + dep_i + α_i h'_r(i),  dep_i = G / A_i · Σ_{k strictly upstream of i} (h~_k − h'_k).

Lakes and the map edge are terminal (no erosion, no deposition), as in the
plain step. Solved by synchronous Jacobi rounds (`s_*` in `basins.slang`,
`Erosion.cs`): round 0 is the plain step (dep = 0); round k computes
q = trunc((h~ − h^(k)) · 2^32) as a 64-bit integer per cell, sums q over the
upstream of every cell exactly (pointer jumping with 64-bit integer atomics,
same doubling as the drainage area), forms dep with one correctly rounded
division, and solves the same affine system as the plain step with h + dep in
place of h. A fixed number of rounds is a fixed sequence of exact or
deterministic operations, so the bits do not depend on the device.

Convergence. Let e be the error of h^(k) against the solution h*. The
deposition error at i is G / A_i times a sum of at most A_i − 1 entries of e,
so |δdep_i| < G ‖e‖∞; the plain solve maps a source perturbation d to
δh_i = (δd_i + α δh_r) / (1 + α), which by induction from the terminal cells
is at most max |δd| in size. So ‖e^(k+1)‖∞ ≤ G ‖e^(k)‖∞: the rounds converge
for every G < 1, geometrically, independent of dt. (For G ≥ 1 this bound says
nothing; the review's exact tree elimination, below, has no such limit.)

[measured] G = 0.5, 8 rounds per step (`round5b-erosion-sediment.md`): heights and drainage area identical on NVIDIA, AMD and the C# mirror.

| map, steps | device | fill and flats | ms per step | routing share |
|---|---|---|---|---|
| 1024² × 10 | 3080 Ti | Borůvka + BFS | 21.8 | 53% |
| 1024² × 10 | AMD iGPU | Borůvka + BFS | 209.4 | 30% |
| 4096² × 3 | 3080 Ti | Borůvka + BFS | 235.7 | 40% |
| 4096² × 3 | AMD iGPU | Borůvka + BFS | 8,908 | 26% |

Largest change per Jacobi round in the last step (CPU mirror, identical on
the GPUs): 1024²: 7.6e-5, 2.1e-5, 4.7e-6, 8.1e-7, 1.1e-7, 6.0e-8, 3.0e-8,
3.0e-8; 4096²: 8.5e-5, 2.3e-5, 5.9e-6, 1.2e-6, 1.8e-7, 6.0e-8, 6.0e-8,
6.0e-8. The error drops about 4× per round (faster than the bound G = 0.5)
and stops at one or two ulp of the heights after 6 rounds.

The review's exact alternative: for n = 1 the system can be eliminated on
the tree from the leaves (each subtree's sediment output is affine in the
height downstream of it: S_i = p_i − q_i h'_r(i)). We checked the algebra:
with D_i = 1 + α_i + (G / A_i) Σ_c q_c over the donors c,
a_i = (h~_i + (G / A_i) Σ_c p_c) / D_i, b_i = α_i / D_i,
p_i = h~_i − a_i + Σ_c p_c − a_i Σ_c q_c, q_i = b_i (1 + Σ_c q_c) ≥ 0, so
D_i ≥ 1 + α_i never vanishes, and back-substitution is the existing e_jump.
It solves the same linear system the Jacobi rounds converge to. On a GPU the
upward pass needs tree contraction with pairings fixed by static indices (the
sums at branches are float); it was not implemented this round.

Where the sediment goes (`round5b-sedmap.md`,
`round5b-sediment-1024.png`: final heights with deposition minus without,
1024² × 10 steps): 60% of the cells end higher (largest +2.9e-3, mean
+5.5e-5), 0.2% lower (slightly steeper beds just downstream of deposits);
lakes are unchanged because they are terminal. The map shows the deposit
spread along the whole channel network rather than distinct alluvial fans:
on this fBm map with these small steps there is no sharp mountain front where
the transport capacity drops. A fan needs a relief contrast (or more steps
and a larger G); the solver does not limit that, but this round did not
produce one.

## R5b.3 Region stitching

`Stitching.cs` (CPU, C#; heights as order-preserving integer keys, areas as
integers):

| map, tiles | (a) fill, tiles + perimeter graph vs whole map | (b) drainage area, tiles + exit graph vs whole map | (c) layered, 4 load orders |
|---|---|---|---|
| 1024², 128² tiles | 1,048,576 / 1,048,576 identical (32,512 labels, 224 ms) | 1,048,576 / 1,048,576 identical (9,378 exit cells, 47 ms) | same digest; equals the whole-map W in 65% of cells |
| 4096², 256² tiles | 16,777,216 / 16,777,216 identical (261,120 labels, 519 ms) | 16,777,216 / 16,777,216 identical (80,118 exit cells, 583 ms) | same digest (4,096 chunks); equals the whole-map W in 56% of cells |

(`round5b-stitch.md`; whole-map CPU reference 1.1 s and 7.2 s.)

- (a) Barnes (2016): each tile is priority-flooded from its own edge, with one
  label per tile-edge cell; minimum spill keys between labels inside tiles,
  between touching tile-edge cells across borders, and from map-edge cells to
  the ocean form a graph of a few labels per tile; one priority-flood on that
  graph gives each label's level; W = max(tile W, label level). Tiles are
  processed in parallel in a scrambled order.
- (b) In the spirit of Barnes (2017): per tile, local drainage areas and, for
  every cell, the exit cell its path leaves the tile from; the global area of
  each exit cell is its local area plus the global areas of the exits that
  drain into its tile and reach it; those inflows are then added along each
  entry's path inside the tile. The receivers are the whole map's.
- (c) Layered generation with a fixed neighbourhood (the LayerProcGen rule):
  a layer-1 chunk is the depression fill of its 64² core with a 32-cell
  margin, read from the pointwise layer-0 chunks around it, which are cached
  as they are requested. Any order of requests gives the same bits; the
  result is not the whole-map fill, because a bounded margin cannot see every
  spill point (round 3, RULES §11). Cutting a world into hydrologically closed
  regions (coasts, divides) and coarse valley corridors are design decisions
  of a terrain generator, not of this library; the checks above are what the
  library can guarantee once such a region exists: tiles inside it can be
  processed independently and joined exactly.

## R5b.4 The outside review, item by item

| idea | verdict |
|---|---|
| fill keys max(a, h, h, a) pick edges that are not real saddles; use raw max(h(u), h(v)) + edge index for the spill tree | **holds**; implemented as a second Borůvka pass, M − 1 edges |
| same-height spill points decided by the edge index | **holds** (part of the unique key) |
| orientation by Euler tour + list ranking, order-independent | **would hold**; not needed: the tree has M − 1 edges and one host thread orients it uniquely |
| nested-depression tree = Kruskal tree; build it by a sequential union-find over sorted edges; concurrent atomic hooking would make it scheduling-dependent | **holds**; built that way |
| exact tree elimination for sediment with n = 1 | **derivation checked, correct**; not implemented (needs deterministic tree contraction) |
| synchronous Jacobi with fixed-point sediment sums, fixed rounds | **holds**; implemented, identical bits; convergence proved for G < 1 |
| Barnes 2016 perimeter-graph fill equals the whole map | **holds** (all cells) |
| Barnes 2017 perimeter flow accumulation equals the whole map | **holds** (all cells, our implementation of the idea) |
| layered fixed neighbourhood: any load order gives the same bits | **holds**; but not the whole-map answer with a bounded margin |
| flat distance: Block-FIM, aggregated appends, perimeter shortcut, no JFA | see R5a.4 |

## Open questions after round 5

- Deterministic tree contraction on the GPU for the exact sediment solve
  (G ≥ 1).
- A GPU orientation of the spill tree for maps with many more basins.
- Perimeter-graph stitching on the GPU (the tiles map to workgroups).

---

# Report, round 5, first half (2026-11-30)

**Answer.** Flat distances by a level-synchronous breadth-first search
replace the last tile relaxation of the depression pipeline with the same
bits: on the 4096² map 50 ms instead of 113 on the RTX 3080 Ti and
361 ms instead of 4,103 on the AMD iGPU; the whole pipeline (fill
by basin merging, flats, labels, receivers, outlets, area) is now 139 ms /
3.5 s (round 3: 587 ms / 17.3 s), every output still identical to the
CPU's priority-flood + BFS. The table log no longer goes through per-thread
memory on NVIDIA: 16-entry tables written as select trees bring `softLog` to
×16.4 there, as fast as the round-2 rational version (×16.9), at ≤ 1 ulp over
all inputs. On AMD the select trees are slower (×31 vs ×25); the same tables
as arrays (`-DBX_LOG_ARRAY`, identical bits) give ×16.6. `softPow` (≤ 1 ulp instead of
up to 84) stays 12–23% slower than the round-2 version on NVIDIA, and on AMD
it is 3% slower with arrays and 50% slower with select trees (varying base),
so a single form that is never slower than round 2 on both GPUs was not
found. The Slang library now lives in its own
directory (`slang/`) without host code, there is a C++ example whose CPU
reference is generated by slangc from the same Slang, and a template for
hardware reports.

Same machine and tools as rounds 1–4, API 1.4. Raw output:
`results/2026-11-30-round5a-*.md`.

## R5a.1 Flat distances by breadth-first search

`fd_init`, `fd_args`, `fd_expand` in `shaders/basins.slang`,
`Depressions.DistFrontier`. The distance is the one used since round 3: 0 on
the map edge and where a neighbour has a lower W, else the length of the
shortest 8-connected path over cells of equal W to such a cell (there is no
"away from higher ground" term; adding one would change the receivers).
Level L: every frontier cell tries an atomic compare-exchange +inf → L + 1 on
each equal-W neighbour and appends the neighbours it won to the next frontier;
a one-thread kernel turns the frontier length into the indirect dispatch size
of the next level. The first level that reaches a cell is its distance, so
the order inside a level does not change any value. 64 levels per submission;
the host stops when a frontier is empty.

[measured] 4096² (`round5a-depressions-4096.md`), all 9 outputs identical to
the CPU in every row:

| fill / dist / label | 3080 Ti ms total (fill / dist / label) | AMD iGPU ms total (fill / dist / label) |
|---|---|---|
| relaxation / relaxation / relaxation (round 3) | 575.8 (159.8 / 120.3 / 262.0) | 17,384 (4,683 / 4,100 / 7,375) |
| Borůvka / relaxation / hooking (round 4) | 216.5 (50.4 / 113.1 / 19.9) | 7,240 (1,491 / 4,103 / 409) |
| **Borůvka / BFS / hooking** | **139.1 (44.4 / 50.4 / 14.1)** | **3,518 (1,506 / 361 / 407)** |

The flat distance is now 36% of the pipeline on NVIDIA (was 52%) and 10% on
AMD (was 57%).

lavapipe, 1024² (`round5a-depressions-1024-lavapipe.md`): identical with all three methods; 1,930 → 773 → 509 ms.

The search runs about 4,000 levels at 4096² (largest flat distance), each a
small indirect dispatch: on NVIDIA the cost is mostly the fixed cost per
level (≈ 12 µs), on AMD the work saved by not re-relaxing whole tiles. Fill
(basin merging) is now the largest part on AMD.

Erosion, 4096², 3 steps, heights and drainage area identical to the C#
mirror (`round5a-erosion-4096.md`):

| device | fill and flats | ms per step | routing share |
|---|---|---|---|
| 3080 Ti | relaxation | 284.1 | 97% |
| 3080 Ti | Borůvka + BFS | 127.2 | 93% |
| AMD iGPU | relaxation | 9,145.5 | 96% |
| AMD iGPU | Borůvka + BFS | 2,434.2 | 83% |

## R5a.2 log tables on NVIDIA

Round 4's tables (6 × 64 words) were dynamically indexed arrays; Slang emits
them as function-local arrays, NVIDIA keeps those in local memory, and
`softLog` cost ×104. Tried, `softLog` on NVIDIA, 2^22 threads, precise:

| tables as | `softLog` µs | vs hardware `log` |
|---|---|---|
| 64-entry function-local arrays (round 4) | 12,348 | ×104 |
| 64-entry module-level `static` arrays (Private, filled in each entry point) | 12,168 | ×102 |
| the same with a constant initializer on the Private variable (SPIR-V patched by a script; Slang does not emit this) | 10,260 | ×86 |
| 16-entry function-local arrays (`-DBX_LOG_ARRAY`) | 5,021 | ×42 |
| 16 entries as a vector select + dynamic component | 2,197 | ×19 |
| **16 entries as select trees (15 selects per table)** | **1,915** | **×16.4** |
| round-2 rational log (`softLogRational`, uses `softDivFast`) | 1,973 | ×16.9 |

A uniform or storage buffer would also keep the tables out of local memory,
but it needs a binding the library would impose on every user; it was not
pursued. Fewer cells means |r| ≤ 1/16, so the polynomial is degree 8 and
log2 is now computed as a double-float (Fast2Sum, TwoSum, Dekker product with
log2 e), which also fixed a range problem in pow (the low part fed to 2^x was
too large; 116 ulp before the fix).

Accuracy, Slang CPU build vs double precision rounded to float
(`round5a-logulp.md`, `round5a-cpu.md`): `softLog` ≤ 1 ulp over all
2,130,706,432 positive normals (99.94% exact), `softLog2` ≤ 1 ulp (99.97%),
`softPow` ≤ 1 ulp on x ∈ [0.5, 2] × y ∈ [−8, 8], [1e-3, 1e3] × [−4, 4] and
[e^-80, e^80] × [−1, 1]. Bits: all 2^32 inputs of `softLog` and all 2^32
pairs of `softPow` identical to the CPU on both GPUs, with select trees and
with arrays (`round5a-exhaustive-select.md`, `-array.md`).

Cost relative to the hardware instruction, 64-step chains, precise
(`round5a-logpow-bench.md`; "pow, varying x" feeds the result back into x, so
the log cannot be hoisted out of the loop as in the plain pow bench):

| function | NVIDIA, select trees | NVIDIA, arrays | AMD, select trees | AMD, arrays |
|---|---|---|---|---|
| `softLog` | ×16.4 | ×42.6 | ×31.2 | ×16.6 |
| `softLogRational` | ×16.9 | | ×25.4 | |
| `softPow`, varying x | ×16.7 | ×21.9 | ×23.6 | ×16.2 |
| `softPowRational`, varying x | ×14.9 | | ×15.7 | |
| `softPow`, fixed x | ×34.7 | ×45.8 | ×19.2 | ×26.4 |
| `softPowRational`, fixed x | ×28.2 | | ×16.7 | |

So: on NVIDIA the select trees make the accurate log as fast as the old one;
on AMD the arrays do. pow pays for its double-float arithmetic (≤ 1 ulp
instead of up to 84) with 12–23% on NVIDIA. Both forms give the same bits, so
a program may pick the form per vendor (two SPIR-V builds of one source)
without losing cross-device identity; the default is the select trees.

## R5a.3 Library directory, C++ example, report template

- `slang/`: `bx_hash`, `bx_noise`, `bx_softmath`, `bx_detmath`, `bx_terrain`
  and the new `bx_probe` (the self-test kernel body), with a README (modules,
  compile flags, the `BX_AUDIT` and `BX_LOG_ARRAY` defines) and the licence.
  No bindings, entry points or host code; copy it or use the repository as a
  submodule with `-I slang`. Harness-only kernel bodies stay in
  `shaders/lib/bx_kernels.slang`.
- `examples/MinimalCpp`: `shaders.slang` (probe + 256² height map),
  `reference.slang` (the same library calls, exported with C linkage),
  `main.cpp` (plain Vulkan C API, loader opened at run time), `build.ps1`
  (slangc → SPIR-V and C++, clang++ `-ffp-contract=off`). [measured] RTX 3080
  Ti and AMD iGPU: 256/256 probe words and 65,536/65,536 heights identical to
  the generated C++ reference.
- `docs/hardware-report.md`: what to run, what the self-test summary contains
  (no user names, paths or serial numbers), and the template for a report
  under `results/hardware/`.

`tools/SelfTest -- --bench` on this machine (2^20 threads; `round5a-selftest.md`):
`softLog` ×15.4 on NVIDIA and ×31.2 on AMD (default select-tree build),
`softPow` ×25.6 / ×19.2; both devices pass.

## R5a.4 Flat distances, second pass (after an outside review)

Checked against the review's suggestions (`round5b-depressions-4096.md`, all
outputs identical to the CPU in every row):

- **Definition.** Barnes, Lehman & Mulla (2014), as cited by the review,
  combine two breadth-first distances on each flat, towards lower ground and
  away from higher ground, as 2·d_low + (M_high − d_high). Ours is d_low
  alone (since round 3). It is a different number: adopting it would change
  the receivers on flats and therefore the outputs, so it was not adopted. We
  did not fetch the paper; the formula is taken from the review.
- **Workgroup-aggregated appends** (one global atomic per workgroup instead of
  one per new cell, Merrill et al. 2012): AMD 361 → 335 ms, NVIDIA 50 → 54 ms
  (within run-to-run noise). Kept.
- **Active tiles** (block fast iterative method, Jeong & Whitaker 2008; `bk_*`
  in `terrain.slang`): the 32 × 32 shared-memory relaxation, but each round
  only on tiles in a list read by indirect dispatch; a tile that lowers a
  border value queues its 8 neighbours, one that is not stable after 96 local
  steps queues itself; reads and writes of the global array are atomic.
  Same bits. 1024²: NVIDIA 5.2 ms (BFS 11.8), AMD 31.9 ms (BFS 15.9). 4096²:
  NVIDIA 60.6 ms, AMD 562 ms in 128–160 rounds, slower than the BFS on both.
  Kept as an option (`UseBlocks`), not the default.
- **Perimeter shortcut** for tiles that are entirely one flat with no source
  (Chebyshev distance across them): not done. With the BFS the flat distance
  is 35% of the pipeline on NVIDIA and 10% on AMD, where the fill is now the
  largest step; the shortcut would need a separate exact treatment of every
  tile with a shore or an island.
- **Jump flooding**: not used. It can jump across shores and islands and
  give values below the true distance, which a decreasing relaxation can never
  repair (the review reached the same conclusion).

| 4096², ms total (fill / dist / label) | 3080 Ti | AMD iGPU |
|---|---|---|
| Borůvka / relaxation / hooking | 226.2 (49.7 / 123.6 / 17.7) | 6,940 (1,522 / 3,959 / 335) |
| Borůvka / BFS (aggregated) / hooking | 155.7 (51.3 / 53.7 / 17.0) | 3,402 (1,534 / 335 / 358) |
| Borůvka / active tiles / hooking | 160.2 (49.9 / 60.6 / 17.5) | 3,689 (1,559 / 562 / 422) |

## Open questions after round 5a

- The fixed cost per BFS level on NVIDIA (≈ 12 µs × 4,000 levels); active
  tiles (R5a.4) did not beat it at 4096².
- Fill by basin merging is now the largest step on AMD (1.5 s at 4096²).
- pow at the speed of the round-2 version with the round-4 accuracy.
- Lake spill graph, sediment transport and multi-region stitching (second
  half of round 5).

---

# Report, round 4 (2026-11-30)

**Answer.** Basin merging (Borůvka on the basin graph, 64-bit integer
atomics) replaces the iterative depression fill and gives the same bits as
Planchon–Darboux and priority-flood: on the 4096² map 9 rounds instead of 224
relaxation passes; with min-hooking for the lake labels, the whole depression
pipeline drops from 587 to 224 ms on the RTX 3080 Ti and from 17.3 to 7.1 s on
the AMD iGPU, and a 4096² erosion step from 277 to 163 ms and
from 8,974 to 5,681 ms, with every output identical. The flat distances (still
a relaxation) are now most of the time. A second, "det" tier of division,
reciprocal and square roots from + − × only is deterministic across devices
(all 2^32 inputs) but not correctly rounded (≤ 3 ulp), and it is barely
cheaper than the correctly rounded tier (×6.5 vs ×7.0 for division on NVIDIA,
×9.6 vs ×9.8 on AMD), so the cr tier stays the recommendation. A float-only
Dekker division is now exact (proof in RULES.md §4, all 2^32 dividends and
divisors checked) but costs ×17.8 / ×23.8. `VK_KHR_shader_fma` exists on the
RTX 3080 Ti only; there `OpFmaKHR` matches the CPU's fused multiply-add bit for
bit and an exact FMA division costs ×2.0: a second-generation baseline for
devices that have it, kept apart from the library. The SPIR-V check is now a
whitelist audit that catches every deliberately broken shader we wrote. log,
log2 and pow by table reduction without division are much more accurate
(log ≤ 1 ulp with 99.98% exact over all normal inputs; pow ≤ 1 ulp where the
round-2 version had 84); log is 1.8× faster than before on AMD (pow 1.2×
slower), but log and pow are 4–5× slower on NVIDIA (2^22 threads), where the
tables end up in per-thread local memory.

Ideas for this round came partly from an outside review; each one was
measured or checked against the specification before it went in (summary of
what held at the end of this section). Same machine and tools as rounds 1–3,
API 1.4. Raw output: `results/2026-11-30-round4-*.md`.

## R4.1 Two tiers: `cr` (correctly rounded) and `det` (deterministic)

`slang/bx_detmath.slang` (C# mirror `src/BitExact/Cpu/DetMath.cs`).
`detRcp`, `detDiv`, `detSqrt`, `detRsqrt` use only + − ×, comparisons and
integer bit operations: the significand is mapped to [1, 2) (or [1, 4) for
square roots), a degree-2 minimax seed is refined by two Newton steps with
fixed bracketing (every float op NoContraction), and the exponent is assembled
with integer arithmetic. Contract, for every input: subnormal inputs count as
zero, results below 2^-126 become ±0, NaN → 0x7FC00000, ±0 and ±inf as in
IEEE. Within that contract the output is a function of the input bits alone,
so every device gives the same bits; it is not the correctly rounded value.

[measured] All 2^32 inputs (divisions: every bit pattern as one operand, the
other hashed), GPU vs CPU mirror: 0 mismatches on NVIDIA and AMD
(`round4-exhaustive.md`). Error against the correctly rounded result, all
2^32 inputs (`round4-detulp.md`):

| function | inputs counted | exact | 1 ulp | 2 ulp | 3 ulp | max |
|---|---|---|---|---|---|---|
| `detRcp(x)` | 4,227,858,434 | 57.6% | 41.4% | 0.97% | 0 | 2 |
| `detSqrt(x)` | 2,130,706,432 | 55.1% | 42.4% | 2.53% | 0.012% | 3 |
| `detRsqrt(x)` | 2,130,706,432 | 61.9% | 37.8% | 0.33% | 0 | 2 |
| `detDiv(x, h)` | 3,171,028,677 | 51.6% | 45.0% | 3.45% | 0.015% | 3 |

Cost, 64-step dependent chains, precise, API 1.4, relative to the hardware
instruction (`round4-bench.md`; `detRcp` is timed as `a · detRcp(b)` against
`a / b`):

| function | tier | NVIDIA 3080 Ti | AMD iGPU |
|---|---|---|---|
| `detDiv` | det, ≤ 3 ulp | ×6.50 | ×9.62 |
| `detRcp` (·a) | det, ≤ 2 ulp | ×4.90 | ×6.25 |
| `detSqrt` | det, ≤ 3 ulp | ×6.65 | ×9.70 |
| `detRsqrt` | det, ≤ 2 ulp | ×7.16 | ×10.17 |
| `softDivNormal` | cr, normal operands and quotient | ×7.00 | ×9.81 |
| `softDivFast` | cr, all inputs | ×7.88 | ×11.34 |
| `softSqrtFast` | cr, all inputs | ×6.08 | ×9.93 |
| `crDivDekker` | cr, all inputs (R4.2) | ×17.85 | ×23.84 |
| `softDiv` | cr, integer only | ×36.0 | ×40.1 |

The det tier was expected at ×2.5–3.5. It is not: two Newton steps, the
range reduction and the integer exponent work cost about as much as the cr
tier's hardware estimate plus exact integer correction, and `detSqrt` is even
slower than `softSqrtFast` on NVIDIA. Only `detRcp` is clearly cheaper, where
a reciprocal is enough. Naming: `soft*` and `cr*` are correctly rounded
(0.5 ulp; the cr tier is unchanged), `det*` are deterministic only; RULES.md
§4 lists the domains.

## R4.2 Dekker division: safe band, fallback, proof

`crDivDekker` (`bx_softmath.slang`): hardware estimate q, Veltkamp split with
4097, Dekker's exact product q·b = p + e, Sterbenz-exact a − p (guarded by
|a − p| ≤ |a|/4), residual r = (a − p) − e with one rounding, at most three
one-ulp steps, and a strict acceptance test with a margin of 2^-18 of half an
ulp; outside the band (|a|, |b|, |a/b| in 2^±60), at powers of two, if the
binade changes or the test fails: the exact integer division. The argument is
in RULES.md §4: in the band every partial product is a normal float (≥ 2^-107)
and below 2^62, so the product is exact; the computed residual is within
2^-20 of half an ulp of the true one, below the margin, so an accepted
quotient is the correctly rounded one whatever the hardware estimate was.
[measured] All 2^32 dividends and all 2^32 divisors (other operand hashed):
0 mismatches against the integer division on NVIDIA and AMD; 16.8% of the
inputs are in the band, and in the band 0.0004% need the fallback. It is
exact but costs ×17.8 / ×23.8, more than `softDivFast` (×7.9 / ×11.3); the
×4.8 measured in round 3 was the float residual without the checks that make
it exact. Not enabled by default; `softDivFast` stays the division to use.

## R4.3 `VK_KHR_shader_fma`

Queried with this repository's own Vulkan bindings
(`vkEnumerateDeviceExtensionProperties`, `vkGetPhysicalDeviceFeatures2`;
`round4-features.md`):

| device | VK_KHR_shader_fma | shaderFmaFloat32 | shaderInt64 | shaderBufferInt64Atomics |
|---|---|---|---|---|
| RTX 3080 Ti, 610.74 | yes | yes | yes | yes |
| AMD iGPU, 26.11.2 | no | no | yes | yes |
| lavapipe 26.3.1 | no | no | yes | yes |

On NVIDIA (`shaders/fma.slang`, `OpFmaKHR` through `spirv_asm`;
`round4-fma.md`): `fma(x, h1, h2)` and `fma(h1, h2, x)` for all 2^32 x are
bit-identical to the CPU's `MathF.FusedMultiplyAdd`, where operands and result
are normal (NVIDIA flushes subnormals). A Markstein division (reciprocal
estimate, two FMA refinements, then an exact choice among q − 1, q, q + 1 by
the smallest FMA residual) is correctly rounded for all 2^32 dividends and
divisors whose exponents stay within ±100, at ×2.0 the hardware division
(`softDivNormal` ×5.3 in the same run). That is the second-generation
baseline: worth having where the extension exists, not usable as a common
denominator today, so it is not part of the library.

## R4.4 Depressions by basin merging

`shaders/basins.slang`, host side `Depressions.FillBasins` /
`ComponentsBasins`. D8 descent to pits and edge cells by pointer jumping;
basins rooted on the map edge form the ocean node; Borůvka rounds with
64-bit keys (spill level in the high word, a unique edge index in the low
word) chosen by 64-bit atomic min, mutual pairs broken by the smaller id,
pointer jumping with path maxima; W = max(h, basin level). Lake labels by
min-hooking with double buffers (no plain load races an atomic). Correctness
argument in RULES.md §10. Flats keep the breadth-first distance to the nearest
draining cell (unchanged tile relaxation), so receivers, outlets and drainage
area are the same as before; a hashed tie-break would also be deterministic
but would route water differently.

[measured] (`round4-depressions-4096.md`, `-1024.md`):

| map | device | fill / label | all 9 outputs vs CPU | total ms | fill ms | dist ms | label ms | fill / dist / label rounds |
|---|---|---|---|---|---|---|---|---|
| 4096² | 3080 Ti | relaxation | = | 587.4 | 167.5 | 131.4 | 254.1 | 224 / 168 / 160 |
| 4096² | 3080 Ti | Borůvka / hooking | = | 223.5 | 50.9 | 124.7 | 15.4 | 9 / 168 / 16 |
| 4096² | AMD iGPU | relaxation | = | 17,317 | 4,682 | 4,075 | 7,347 | 224 / 168 / 160 |
| 4096² | AMD iGPU | Borůvka / hooking | = | 7,137 | 1,398 | 4,086 | 424 | 9 / 168 / 16 |
| 1024² | 3080 Ti | Borůvka / hooking | = | 15.6 | 2.4 | 9.7 | 1.0 | 6 / 48 / 14 |
| 1024² | AMD iGPU | Borůvka / hooking | = | 165.3 | 31.6 | 73.2 | 14.6 | 6 / 48 / 14 |

The 9 outputs are heights, W, flat distance, labels, receivers, outlets, D8
roots, drainage area and per-lake statistics, against priority-flood +
breadth-first search on the CPU (83,532 lakes; largest 1,597,243 cells).
lavapipe, 1024²: all 9 outputs identical with both methods, 1,859 → 680 ms
(`round4-depressions-1024-lavapipe.md`). The erosion step uses `softDivFast`;
the erosion numbers below are from the shipping build with the estimates
inlined (R4.5).

Erosion, 4096², 3 implicit steps, heights and drainage area identical to the
C# mirror after every step (`round4-erosion-4096.md`):

| device | fill | ms per step | routing share |
|---|---|---|---|
| 3080 Ti | relaxation | 277 | 97% |
| 3080 Ti | Borůvka | 163 | 95% |
| AMD iGPU | relaxation | 8,974 | 95% |
| AMD iGPU | Borůvka | 5,681 | 92% |

## R4.5 SPIR-V whitelist audit

`src/BitExact/SpirvAudit.cs` replaces the five-instruction check: every
float-producing instruction reachable from the entry points must be on a
whitelist (exact by the Vulkan specification; add/sub/mul only with
NoContraction); everything else that can change float bits or depend on
scheduling is reported (list in RULES.md §2), as are `RelaxedPrecision`,
`FPFastMathMode` with flags (decoration 40) and `FPFastMathDefault` (execution
mode 6028; the review's "4028" is a different number). The library's two
hardware estimates are exempt per function, which needs them out of line:
`-DBX_AUDIT` marks them `[noinline]`. Shipping builds leave that out, because
drivers honour SPIR-V `DontInline`: a real call made `softDivFast` ×3.7
slower on NVIDIA (3351 vs 920 µs; AMD unchanged). [measured]
(`round4-audit.md`): 8 broken fixtures (dot, `/`, `%` on floats, `lerp`,
`min`/`max` on floats, `smoothstep`, `sqrt`, subgroup sum), the clean fixture
compiled without precise, a clean module with injected `RelaxedPrecision` or
`FPFastMathMode` AllowContract, the hardware-math test kernels and the
inlined production build are rejected; every module of the repository built
with `-DBX_AUDIT` and the clean fixture with `FPFastMathMode` None pass. The
audit found one real problem: a signed `%` (OpSRem) in the tile index of
`terrain.slang`, now unsigned. The device probe now runs the audit
(`round4-probe.md`: audit build passes on both GPUs; inlined and `default`
builds are refused before dispatch).

## R4.6 log, log2, pow by table reduction

x = 2^k·m; the top 6 bits of m pick m_i (cell midpoints, exactly 1 and 2 at
the ends); d = m − m_i is exact, r = d·RN(1/m_i), |r| ≤ 1/64 after folding
m ≥ 1.42 to m/2; log(m_i) and log2(m_i) as (hi, lo) float pairs; log1p(r) by a
degree-5 polynomial; Fast2Sum on the large terms. pow: log2|x| as a
double-float, Dekker's exact product with y, and 2^(hi + lo). No division
anywhere. The round-2 versions stay as `softLogRational`, `softLog2Rational`,
`softPowRational`.

Accuracy against double precision rounded to float (Slang CPU build, which
is bit-identical to both GPUs for all 2^32 inputs of softLog and softPow;
`round4-logulp.md`, `round4-cpu.md`):

| function | inputs | max ulp | exact |
|---|---|---|---|
| `softLog` (table) | all 2,130,706,432 positive normals | 1 | 99.983% |
| `softLogRational` | all positive normals | 1 | 99.369% |
| `softLog2` (table) | all positive normals | 1 | 99.977% |
| `softLog2Rational` | all positive normals | 2 | 99.318% |
| `softPow` (table) | x ∈ [0.5, 2], y ∈ [−8, 8] / x ∈ [1e-3, 1e3], y ∈ [−4, 4] / x ∈ [e^-80, e^80], y ∈ [−1, 1] | 1 / 1 / 1 | |
| `softPowRational` | the same three | 9 / 42 / 84 | |

Cost relative to the hardware instruction (`round4-bench.md`):

| function | NVIDIA 3080 Ti | AMD iGPU |
|---|---|---|
| `softLog` (table) | ×104 | ×14.3 |
| `softLogRational` | ×19.8 | ×25.4 |
| `softPow` (table) | ×108 | ×20.3 |
| `softPowRational` | ×26.2 | ×16.7 |

On AMD the table removes the division and is 1.8× faster. On NVIDIA it is
5× slower: Slang lowers a dynamically indexed `static const` array to a
function-local array that is filled in each invocation, and NVIDIA keeps it in
local memory (up to 1.5 KB per thread for the six tables); moving the tables to
module-level `static` did not help. Which variant to use is a choice between
accuracy and NVIDIA speed; both are deterministic, but every machine must use
the same one. A way to get the tables into constant memory without a buffer
binding is an open question.

## R4.7 Self-test summary, scope

`tools/SelfTest -- --json f --md f [--bench]` writes a per-device summary:
model, vendor and device id, driver, API version, the float-controls
properties, `VK_KHR_shader_fma` and 64-bit atomics, the audit and probe
results and, with `--bench`, the software/hardware cost ratios
(`round4-selftest.md`, `round4-selftest.json`). README and RULES now state the
scope: Vulkan SPIR-V with NoContraction; not WebGPU/WGSL.

[measured] `--bench` on this machine (2^20 threads × 64 calls; the
bench of R4.1 uses 2^22 threads on NVIDIA):

| device | softDivFast | softDiv | detDiv | softSqrtFast | softSin | softExp | softLog | softPow |
|---|---|---|---|---|---|---|---|---|
| RTX 3080 Ti | ×7.43 | ×27.3 | ×6.03 | ×5.89 | ×5.23 | ×5.69 | ×9.24 | ×105 |
| AMD iGPU | ×11.3 | ×40.1 | ×9.62 | ×9.93 | ×9.37 | ×8.58 | ×14.3 | ×20.3 |

The table `softLog` costs ×9.2 on NVIDIA with 2^20 threads but ×104 with
2^22: the per-thread tables are local memory, so the cost depends on how much
of it stays in cache; `softPow` (more tables, more registers) is ×105 either
way. Both GPUs pass the probe with the audit build.

## R4.8 The outside review, item by item

| idea | verdict |
|---|---|
| det tier from + − × at ×2.5–3.5 | **partly**: deterministic across devices (all 2^32 inputs), ≤ 3 ulp; but ×6.5–10, barely cheaper than the cr tier |
| Dekker division at ×4.78 as an exact method | **no**: the ×4.8 version is not exact; the exact one (proved, checked) is ×17.8 / ×23.8 |
| `VK_KHR_shader_fma` on NVIDIA, FMA division ~×2 | **yes** on the RTX 3080 Ti (bit-identical FMA, exact division ×2.0); not on AMD or lavapipe, so only as a second-generation baseline |
| the 5-instruction SPIR-V check has gaps | **yes**; replaced by the whitelist audit; it found an OpSRem in our own code |
| subgroup ops, FMix, SmoothStep, RelaxedPrecision must be refused | **yes**, all caught now |
| FPFastMathMode as "4028" | **wrong number**: decoration 40; the execution mode FPFastMathDefault is 6028; both are checked |
| basin merging (Borůvka, 64-bit atomic min) for depressions | **yes**: identical outputs, 9 rounds, 2.6× (NVIDIA) and 2.4× (AMD) faster pipeline |
| table log/log2, (hi, lo) tables for pow | **yes for accuracy** (pow 84 → 1 ulp), **mixed for speed** (AMD: log 1.8× faster, pow 1.2× slower; NVIDIA: 4–5× slower) |
| self-test summary in a standard format | **done** (JSON and Markdown) |
| rules hold for Vulkan SPIR-V + NoContraction only, not WGSL | **yes**, stated in README and RULES |

## Open questions after round 4

- Flat distances are now the largest part of the depression pipeline (56% on
  NVIDIA, 57% on AMD at 4096²); an exact breadth-first distance with fewer
  passes (larger tiles, a coarse-to-fine start, or a frontier list).
- Constant tables in SPIR-V that drivers keep in constant memory (a Private
  variable with a constant initializer, or a specialization), to make the
  table log fast on NVIDIA.
- On devices with `VK_KHR_shader_fma`: an FMA tier for division, sqrt and the
  polynomials, checked by the probe, with the current tier as the fallback.

---

# Report, round 3 (2026-11-30)

**Answer.** Depression handling (filled surface, lakes, outlets, catchments),
chunked computation in any chunk size and order, and implicit stream-power
erosion are bit-identical on the RTX 3080 Ti, the AMD iGPU, lavapipe and the
CPU, on 1024² and 4096² maps. They work because every iterative step is
either the unique fixed point of an exact monotone operator (so the update
schedule does not matter) or a computation whose schedule is fixed by the data
(the erosion solve). The AMD/NVIDIA gap in flow accumulation is the hardware
(about 64× less shader throughput and 11–28× less memory bandwidth), not
atomics or submission; skipping rounds that have nothing left to do cut the
4096² time by 19% on AMD and 40% on NVIDIA, same bits. Exact division stays
above the 5× target: the best exact variant reaches ×6.6 (NVIDIA) and ×9.8
(AMD), and the exact integer residual alone, before the check that makes the
result exact, already costs ×4.9 / ×7.7. For servers without a GPU, the same Slang compiled for
the CPU and run on 16 threads is about 5× faster than lavapipe; for the global
steps a sequential algorithm such as priority-flood is faster still and gives
the same bits.

Same machine and tools as rounds 1–2 (NVIDIA 610.74, AMD 26.11.2, Mesa
lavapipe 26.3.1, slangc 2026.17, .NET 10.0.14), API 1.4. Raw output:
`results/2026-11-30-round3-*.md`.

## R3.1 Depressions: fill, flats, lakes, outlets, catchments

`shaders/terrain.slang`, per-cell operators in `slang/bx_terrain.slang`,
host and CPU reference in `tools/BitExactCheck/Depressions.cs`. Steps:

1. **Fill**: W(c) = max(h(c), min over the 8 neighbours W(n)), W = h on the
   map edge, W = +inf elsewhere at the start (Planchon–Darboux without ε).
   Heights are compared as order-preserving integer keys.
2. **Flats**: distance to the nearest cell that can drain (a lower neighbour,
   or the edge) over cells of equal W; components of equal W labelled by
   their smallest index.
3. **Receivers** on W: steepest drop, else one step down the flat distance.
   **Exit** of every cell's flat (the outlet a lake spills through) by
   pointer jumping. **Roots** of the original D8 receivers by pointer jumping.
4. **Lakes**: a component with at least one cell where W > h. Per lake:
   level (W), outlet (the exit of its label cell), submerged cells, flat
   cells, and catchment (cells whose original D8 path ends in a pit of that
   lake), all by integer atomics.
5. **Drainage area** over the new receivers (pointer jumping, GPU-side early
   exit).

The iterations run in 32 × 32 tiles in shared memory (Jacobi until the tile
is stable, at most 96 local steps) and repeat until a whole pass changes
nothing.

**Why the result does not depend on the schedule.** Let F be the minimal
depression-free surface (what priority-flood computes). Every update keeps
W ≥ F, because F itself satisfies F(c) = max(h(c), min F(n)) and the update is
monotone, and W only decreases. At a fixed point with some cell above F, take
such a cell c: W(c) > F(c) ≥ h(c), so W(c) = min W(n) ≤ W(n1) for the
neighbour n1 on c's non-increasing path to the edge in F; then W(n1) ≥ W(c) >
F(c) ≥ F(n1), so n1 is above F too, and so on to the edge, where W = h = F: a
contradiction. So the fixed point is F, whatever the order of updates. The
flat distance, the labels and the drainage area are fixed points of the same
kind (§10 of RULES.md); everything else is integer pointer jumping.

The CPU reference shares none of the GPU's algorithms: priority-flood for W,
breadth-first search for distances and components, a sequential walk for
roots, topological order for area. Identical bits mean both found the same
mathematical object.

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 1068 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 30.7 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 374.4 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 1935.6 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 4096² 7903 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 4096² | = / = / = / = / = / = / = / = / = | 615.6 | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 4096² | = / = / = / = / = / = / = / = / = | 17458.3 | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

Columns: `=` means all cells identical. Lakes here are numerous and large
because raw fBm has no drainage network; the erosion example (R3.3) is what
carves one.

## R3.2 Chunks in any size and order

`tools/BitExactCheck/Chunks.cs`: every dispatch covers one chunk window and
reads at most one cell beyond it. Pointwise steps (heights, initial values)
run once per chunk; receivers once per chunk with a one-cell margin; the four
fixed-point steps run per chunk until the chunk is stable with its current
halo, and sweep over all chunks until no chunk changes.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 289 | 750 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 303 | 618 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 132 | 244 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 123 | 239 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 77 | 120 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 36 | 50 |

### AMD Radeon(TM) Graphics, API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 555 | 964 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 576 | 844 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 483 | 564 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 475 | 559 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 539 | 575 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 504 | 516 |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 3982 | 4581 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 4381 | 5003 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 3245 | 3416 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 2908 | 3076 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 2768 | 2835 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 2480 | 2507 |

Margins: heights need 0 (they are a function of the global integer cell);
receivers need 1 cell of W and dist; the global steps cannot be done one-shot
with any finite margin (the largest lake of the 4096² map has
1,597,243 cells, its largest drainage area is 4,753,706
cells), but a 1-cell halo plus repetition is enough, by the fixed-point
argument. For an unbounded world this means hydrology must be bounded by
definition (fixed regions whose borders are outlets); see RULES.md §11.

## R3.3 Stream-power erosion

Implicit step of Braun & Willett (2013) with uplift: h' = h + dt·U −
dt·K·sqrt(A)/L·(h' − h'(receiver)), i.e. h' = a + b·h'(receiver) with
a = (h + dt·U)/(1 + F), b = F/(1 + F), F = dt·K·sqrt(A)/L. Receivers and A
come from R3.1 (depression-routed); lake cells and the map edge are terminal.
The affine maps are composed by pointer jumping in synchronous rounds
(a, b) ← (a + b·a(p), b·b(p)), so the rounding sequence of every cell is set
by the receiver tree; the C# mirror runs the same rounds. sqrt and the two
divisions are `softSqrtFast` / `softDivFast`. Only the Braun–Willett step
is implemented; the Tzathas (2024) formulation suggested in the brief was
not tried.

dt·K = 0.002, dt·U = 5E-05, m = 1/2, n = 1; receivers over the depression-filled surface; lakes and the map edge are terminal.

CPU reference (C#, parallel where the GPU is): 1024² ×10 3774 ms (84% routing)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|
| 1024² | 10 | = / = | 181 (97% routing) | 18.1 | 12,12,12,12,12,12,12,12,12,12 | mean 8.38E-005, max 9.16E-002 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|
| 1024² | 10 | = / = | 2043 (95% routing) | 204.3 | 12,12,12,12,12,12,12,12,12,12 | mean 8.38E-005, max 9.16E-002 |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| map | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|
| 1024² | 10 | = / = | 10543 (98% routing) | 1054.3 | 12,12,12,12,12,12,12,12,12,12 | mean 8.38E-005, max 9.16E-002 |

dt·K = 0.002, dt·U = 5E-05, m = 1/2, n = 1; receivers over the depression-filled surface; lakes and the map edge are terminal.

CPU reference (C#, parallel where the GPU is): 4096² ×3 20402 ms (86% routing)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|
| 4096² | 3 | = / = | 848 (97% routing) | 282.5 | 12,12,12 | mean 4.63E-005, max 7.42E-002 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|
| 4096² | 3 | = / = | 27867 (96% routing) | 9289.1 | 12,12,12 | mean 4.63E-005, max 7.42E-002 |

Nearly all the time is the routing (fill and flats are recomputed every
step); the implicit solve itself takes 12 composition rounds.

## R3.4 Why flow accumulation is about 37× slower on the AMD iGPU

Per-pass GPU timestamps and micro-probes (`flowprof`; the per-round tables
are in the raw output):

#### 1024² on NVIDIA GeForce RTX 3080 Ti

- memory heaps: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]; device-only buffers in type 1
- whole sequence, one submit: 1.06 ms GPU (62 dispatches; wall clock incl. submit and wait 1.23 ms)
- height map (8-octave fixed-point fBm): 0.28 ms; receivers: 0.02 ms
- 20 rounds: copy 0.27 ms, accumulate (atomics) 0.27 ms, pointer jump 0.22 ms

| probe | µs | effective |
|---|---|---|
| copy 1048576 words (read + write) | 12 | 682.7 GB/s |
| pointer jump, P = sequential (j+1) | 13 | 945.2 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 74 | 170.7 GB/s; ×5.5 the sequential |
| accumulate (atomic add), P = sequential | 23 | |
| accumulate (atomic add), P = random permutation | 75 | ×3.3 the sequential |
| same, plain store instead of atomic, random | 75 | atomics cost ×1.00 |

- one submit + wait per dispatch: GPU sum 0.99 ms, wall clock 7.83 ms (vs 1.23 ms in one submit)

#### 4096² on NVIDIA GeForce RTX 3080 Ti

- memory heaps: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]; device-only buffers in type 1
- whole sequence, one submit: 15.82 ms GPU (74 dispatches; wall clock incl. submit and wait 16.02 ms)
- height map (8-octave fixed-point fBm): 4.28 ms; receivers: 0.25 ms
- 24 rounds: copy 3.97 ms, accumulate (atomics) 3.42 ms, pointer jump 3.91 ms

| probe | µs | effective |
|---|---|---|
| copy 16777216 words (read + write) | 308 | 435.2 GB/s |
| pointer jump, P = sequential (j+1) | 309 | 651.0 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 2517 | 80.0 GB/s; ×8.1 the sequential |
| accumulate (atomic add), P = sequential | 599 | |
| accumulate (atomic add), P = random permutation | 5521 | ×9.2 the sequential |
| same, plain store instead of atomic, random | 3365 | atomics cost ×1.64 |

- one submit + wait per dispatch: GPU sum 27.33 ms, wall clock 38.49 ms (vs 16.02 ms in one submit)

#### 1024² on AMD Radeon(TM) Graphics

- memory heaps: heap 0 5402 MiB [types 1:V 3:VC 5:V 7:VC 9:V 11:VC 13:V 15:VC]; heap 1 10805 MiB device-local [types 0:D 2:DV 4:D 6:DV 8:D 10:DV 12:D 14:DV]; device-only buffers in type 0
- whole sequence, one submit: 30.15 ms GPU (62 dispatches; wall clock incl. submit and wait 30.36 ms)
- height map (8-octave fixed-point fBm): 17.17 ms; receivers: 0.78 ms
- 20 rounds: copy 2.68 ms, accumulate (atomics) 4.72 ms, pointer jump 4.80 ms

| probe | µs | effective |
|---|---|---|
| copy 1048576 words (read + write) | 127 | 65.9 GB/s |
| pointer jump, P = sequential (j+1) | 262 | 48.1 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 2228 | 5.6 GB/s; ×8.5 the sequential |
| accumulate (atomic add), P = sequential | 430 | |
| accumulate (atomic add), P = random permutation | 3195 | ×7.4 the sequential |
| same, plain store instead of atomic, random | 1992 | atomics cost ×1.60 |

- one submit + wait per dispatch: GPU sum 30.08 ms, wall clock 34.56 ms (vs 30.36 ms in one submit)

#### 4096² on AMD Radeon(TM) Graphics

- memory heaps: heap 0 5402 MiB [types 1:V 3:VC 5:V 7:VC 9:V 11:VC 13:V 15:VC]; heap 1 10805 MiB device-local [types 0:D 2:DV 4:D 6:DV 8:D 10:DV 12:D 14:DV]; device-only buffers in type 0
- whole sequence, one submit: 582.88 ms GPU (74 dispatches; wall clock incl. submit and wait 583.22 ms)
- height map (8-octave fixed-point fBm): 274.80 ms; receivers: 13.57 ms
- 24 rounds: copy 104.83 ms, accumulate (atomics) 100.79 ms, pointer jump 88.90 ms

| probe | µs | effective |
|---|---|---|
| copy 16777216 words (read + write) | 3324 | 40.4 GB/s |
| pointer jump, P = sequential (j+1) | 5375 | 37.5 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 38912 | 5.2 GB/s; ×7.2 the sequential |
| accumulate (atomic add), P = sequential | 8325 | |
| accumulate (atomic add), P = random permutation | 58219 | ×7.0 the sequential |
| same, plain store instead of atomic, random | 36804 | atomics cost ×1.58 |

- one submit + wait per dispatch: GPU sum 589.53 ms, wall clock 599.32 ms (vs 583.22 ms in one submit)

Reading: the height map (8-octave fixed-point fBm) is compute-bound and
takes 64× longer on the iGPU, which matches the ratio of shader throughput (2
compute units against 80 SMs). The accumulation rounds are bandwidth- and
latency-bound: on 64 MiB buffers, sequential copies reach 30–40 GB/s on the
iGPU (shared DDR5) against 435–830 GB/s on the 3080 Ti (two runs), random
gathers 5 against 80–96 GB/s. Integer atomics cost ×1.6 over a plain store on
both (in the earlier run ×1.8 on NVIDIA), and submitting every dispatch
separately changes the AMD GPU time by about 1%. So the gap is the hardware.
One real waste was found: after 6 rounds every pointer has reached the
outlet, yet all 20–24 rounds ran. The rounds now arm the next round on the
GPU (indirect dispatch with zero groups once nothing is left); same bits:

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0
| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 0.83 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 1.06 ms, same bits) | CPU C# 341 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 10.34 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 17.24 ms, same bits) | CPU C# 1914 ms; largest basin 1637 cells |
### AMD Radeon(TM) Graphics, API 1.4.0
| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 22.86 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 30.05 ms, same bits) | CPU C# 125 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 453.86 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 562.48 ms, same bits) | CPU C# 1883 ms; largest basin 1637 cells |
### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0
| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 32.46 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 228.57 ms, same bits) | CPU C# 116 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 260.99 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 578.14 ms, same bits) | CPU C# 1913 ms; largest basin 1637 cells |

## R3.5 Exact division, second attempt

Two exact variants for callers that know their operands are normal:
`softDivNormal` (no range tests) and `softDivRcp` (hardware reciprocal, two
correction steps). Both exhaustive on both GPUs:

- x_divn on NVIDIA GeForce RTX 3080 Ti: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 66s; reference: hand-written C#
- x_divn on AMD Radeon(TM) Graphics: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 69s; reference: hand-written C#

and identical to the CPU in the 64-step chains on every device (precise):

### NVIDIA GeForce RTX 3080 Ti
| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | n/a |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | n/a |
### AMD Radeon(TM) Graphics
| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | = |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | = |
### llvmpipe (LLVM 23.1.5, 256 bits)
| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | n/a |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | n/a |

Cost, relative to hardware `a / (q + b)` (64-step chains, precise, API 1.4),
including stripped-down variants that only measure parts of the work:

| variant | NVIDIA | AMD |
|---|---|---|
| hardware `a / b`, then unpack + repack the bits (not exact) | ×2.6 | ×3.2 |
| estimate on the significands, repack (no residual; not exact) | ×3.5 | ×4.1 |
| + exact integer residual and one correction, no check (not exact) | ×4.9 | ×7.7 |
| the same with the candidate clamped to 24 bits (not exact) | ×5.1 | ×7.9 |
| float-only residual (Dekker, no FMA), one correction (not exact) | ×4.8 | ×8.3 |
| `softDivNormal`: + check and exact fallback (exact within its contract) | ×6.6 | ×9.8 |
| `softDivRcp`: reciprocal estimate, two corrections (exact within its contract) | ×7.6 | ×12.2 |
| `softDivFast`: + range tests (exact for all inputs) | ×7.2 | ×11.3 |
| `softDiv`: integer long division (exact for all inputs) | ×28.0 | ×40.1 |

**Target missed again.** The bottleneck is neither the fallback nor the range tests:
only unpacking and repacking the bits around one hardware division already
costs ×2.6 on NVIDIA and ×3.2 on AMD, and adding the exact integer residual gives
×4.9 on NVIDIA and ×7.7 on AMD, before any check (on NVIDIA that is right at the target). On RDNA the 32-bit integer multiply runs at
quarter rate. A float-only residual (Dekker, no FMA) measured ×4.8 on NVIDIA and ×8.3 on AMD, but
it is not exact as written and would need more correction steps and a proof.
The check that makes the result exact (and its rarely taken fallback) adds
the rest: `softDivNormal` is 35% above that floor on NVIDIA and
27% on AMD. Run-to-run variation of these ratios is about ±10%.

## R3.6 No GPU: Slang on the CPU, lavapipe, or C#

The depression pipeline through `bx_terrain` in the Slang CPU build (clang,
`-ffp-contract=off`), multithreaded by row bands (red-black, in-place
sweeps), against lavapipe running the GPU kernels and the hand-written C#
reference:

Slang CPU build: `bx_cpu.clang.dll`; machine: 16 hardware threads.

| map | implementation | threads | W / dist / label / receivers / area vs C# reference | sweeps (fill / dist / label / area) | ms (of which heights) |
|---|---|---|---|---|---|
| 1024² | hand C# (priority-flood, BFS) | 1–16 | (reference) | | 1254 |
| 1024² | Slang CPU (in-place sweeps) | 1 | = / = / = / = / = | 17 / 13 / 10 / 82 | 2400 (606) |
| 1024² | Slang CPU (in-place sweeps) | 8 | = / = / = / = / = | 27 / 21 / 22 / 94 | 529 (87) |
| 1024² | Slang CPU (in-place sweeps) | 16 | = / = / = / = / = | 45 / 31 / 37 / 114 | 678 (67) |
| 1024² | lavapipe running the GPU kernels | 16 (llvmpipe) | = / = / = / = / = | (GPU passes 64 / 48 / 48) | 1921 wall (1871 device) |
| 4096² | hand C# (priority-flood, BFS) | 1–16 | (reference) | | 7043 |
| 4096² | Slang CPU (in-place sweeps) | 1 | = / = / = / = / = | 44 / 44 / 40 / 221 | 94705 (9650) |
| 4096² | Slang CPU (in-place sweeps) | 8 | = / = / = / = / = | 60 / 52 / 50 / 231 | 21367 (1450) |
| 4096² | Slang CPU (in-place sweeps) | 16 | = / = / = / = / = | 78 / 64 / 64 / 247 | 16628 (894) |
| 4096² | lavapipe running the GPU kernels | 16 (llvmpipe) | = / = / = / = / = | (GPU passes 224 / 168 / 160) | 79148 wall (78936 device) |

All identical, although the sweep counts differ with the thread count: the
schedule changes, the fixed point does not. Advice for a headless server:
use the Slang CPU build (or the C# mirror) for pointwise and stencil work and
anything float-heavy whose rounding must match (noise, erosion), spread over
all cores; for the global fixed points use the best sequential algorithm
(priority-flood, BFS, topological accumulation), which gives the same bits
because the result is defined independently of the algorithm. Keep lavapipe
for CI and as a reference: it runs the identical SPIR-V but was the slowest
of the three here.

## R3.7 For users

- README.md is now a one-page guide: check the machine, five steps to use
  the library, a minimal example.
- `tools/SelfTest` (`bitexact-selftest`): one verdict per Vulkan device:

```
CPU reference: OK
SPIR-V: selftest.precise.spv, every float op NoContraction

#  device                               type       driver                 api      denormals  verdict
0  NVIDIA GeForce RTX 3080 Ti           discrete   610.74                 1.4.341  may flush  YES: bit-identical to the CPU reference
1  AMD Radeon(TM) Graphics              integrated 26.11.2 (AMD propriet… 1.4.315  can keep   YES: bit-identical to the CPU reference
2  llvmpipe (LLVM 23.1.5, 256 bits)     cpu        Mesa 26.3.1 (git-f367… 1.4.363  may flush  PASS, software implementation: a third reference, not evidence for GPUs

2 device(s) can be used for bit-exact results; use the CPU path elsewhere.
```

- `examples/Minimal`: one Slang file and about 40 lines of C#: self-test, a
  256² fixed-point fBm height map starting at cell x = 10^6, bit-for-bit comparison with the
  CPU (65,536/65,536 on the 3080 Ti).

## Open questions after round 3

- Faster global steps on weak GPUs: an active-tile list for the relaxations
  (every pass reloads every tile, also the ones that are already stable), and
  a coarse-to-fine start for the fill; on the AMD iGPU the 4096² pipeline
  takes 17 s.
- Lakes with several outlets at exactly the same height are routed to the
  nearest one; a spill-graph formulation (FastFlow) would also give each
  lake's downstream lake.
- Sediment transport and deposition on top of the incision step.
- A proof, or a counterexample, for an FMA-free float residual in division.

---

# Report, round 2 (2026-11-30)

**Answer.** Everything added this round is bit-exact across the RTX 3080 Ti,
the AMD iGPU and the CPU, at API 1.3 and 1.4, with `-fp-mode precise`:
fast exact division and sqrt, exp, log, atan2, pow, fixed-point noise, tree
reduction, prefix sum, stable radix sort and flow accumulation on 1024² and
4096² height maps. Mesa lavapipe (a CPU Vulkan driver) produces the same
bits on every exact lane too; it does not fuse multiply-add, so it is a third
reference, not cross-vendor evidence. The fast division and sqrt cost
×7.8 / ×6.3 the hardware instruction on NVIDIA and
×11.3 / ×9.9 on AMD: much better than round 1's integer versions
(×30–59), but **the ≤5× target was not met**. The CPU reference can be
generated from the same Slang source (slangc → C++ → DLL) and is
bit-identical to the hand-written C#, provided the C++ compiler does not
contract.

Same machine, drivers and tools as round 1 (NVIDIA 610.74, AMD 26.11.2, slangc
2026.17, .NET 10.0.14), plus lavapipe from Mesa 26.3.1 (R2.6). Raw output:
[`results/2026-11-30-round2-all.md`](results/2026-11-30-round2-all.md) (full
comparison tables for both API versions, probe, costs, primitives),
[`results/2026-11-30-round2-exhaustive.md`](results/2026-11-30-round2-exhaustive.md),
[`results/2026-11-30-round2-slangcpu.md`](results/2026-11-30-round2-slangcpu.md).

## R2.1 Fast exact division and sqrt

Hardware estimate on operands normalized to [1, 2) / [1, 4); the candidate
significand is read from the estimate's bits, an exact integer remainder
decides one one-ulp correction, and anything else (specials, subnormal
operand or result, estimate still off) takes the round-1 integer path
(RULES.md §4).

- Exhaustive, both GPUs, API 1.4 (reference: the round-1 integer versions in
  C#, which equal the CPU's IEEE `divss`/`sqrtss`):

- NVIDIA GeForce RTX 3080 Ti (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3918805101, 1 ulp 359384981, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 21s
- x_fast on NVIDIA GeForce RTX 3080 Ti: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3168178066/1123938619/2850611, softDivFast(pcg(x'), x) 3168208814/1123905597/2852885, softSqrtFast(x) 2130706432/2164260864/0; 86s; reference: hand-written C#
- x_transc on NVIDIA GeForce RTX 3080 Ti: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 44s; reference: bx_cpu.clang.dll
- AMD Radeon(TM) Graphics (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3956187678, 1 ulp 322002404, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 25s
- x_fast on AMD Radeon(TM) Graphics: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3169506120/1123938619/1522557, softDivFast(pcg(x'), x) 3169539764/1123905597/1521935, softSqrtFast(x) 2130706432/2164260864/0; 98s; reference: hand-written C#
- x_transc on AMD Radeon(TM) Graphics: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 54s; reference: bx_cpu.clang.dll

- 65,536-element test sets (typical values and random bit patterns) and the
  64-step chains: identical on both GPUs in every variant, including
  `default`, because the result does not depend on how the estimate was
  computed.

Cost, software / hardware, 64-step dependent chains, precise, API 1.4:

| | NVIDIA | AMD |
|---|---|---|
| `softDivFast` / `/` | ×7.84 | ×11.34 |
| `softSqrtFast` / `sqrt` | ×6.33 | ×9.93 |
| (round 1) `softDiv` / `/` | ×30.2 | ×40.1 |
| (round 1) `softSqrt` / `sqrt` | ×31.6 | ×58.8 |

**Target missed.** The goal was at most 5× the hardware instruction. First
versions were ×17 (NVIDIA) / ×24 (AMD) for division; single unsigned range
tests, branchless corrections, the candidate taken from the estimate's bits,
no tie code (ties cannot occur) and a single correction step brought it to
the numbers above. Replacing the slow fallback by a stub did not change the
time, so what remains is the fast path itself: unpacking, the 32-bit
remainder, the correction and repacking around one hardware instruction.
Two points of comparison: against a hardware division that is itself
correctly rounded (AMD with DenormPreserve, 2.78× the default division)
`softDivFast` costs ×4.09; and in absolute terms the 3080 Ti still does
about 290 of these divisions per nanosecond across the chip (4M threads × 64
chained divisions in 0.93 ms).

How often the slow path runs, all 2^32 inputs (fast / special or subnormal /
estimate too far off): division ≈ 73.8% / 26.2% / 0.066% on NVIDIA and
0.035% on AMD for the last class; sqrt never needs the third class.

## R2.2 Fixed-point noise

`gradNoise3Q`, `valueNoise3Q`, `fbm3Q`: integer cell + 16-bit fraction, every
float result flushed on the bits (`ftz`), octaves doubled in integers.
`gradNoise3Safe` / `fbm3Safe`: float wrappers.

- Random cells over the full int range, and fractions next to the lattice
  (0..8, 65527..65535) with cells -2..1: identical on both GPUs, all variants
  with NoContraction (see the `t_noiseq` rows of the full tables).
- The float wrappers on all coordinate sets, including |x| in [2^-70, 2^-20)
  where the plain float noise loses about 2–3% of samples to subnormal flushing:
  identical. The plain float lanes in the same test still show that loss.
- Independent check: the C# fixed-point implementation agrees with the C#
  float `gradNoise3` on 1,048,576 of 1,048,576 points with |cell| < 100.
- Cost: 8-octave fBm, fixed-point / float, precise, API 1.4:
  ×1.84 on NVIDIA, ×1.38 on AMD (the extra integer
  compare-and-select after every float op).

## R2.3 Single source: CPU reference generated by slangc

Three builds of `shaders/cpu/bx_cpu.slang`: slangc `-target sharedlib -O2`
(MSVC 17.14 picked by slangc), clang 16 `-O2 -ffp-contract=off` on the
slangc-generated C++, and a deliberately wrong clang `-O2 -march=native
-ffp-contract=fast`. Compared with the hand-written C# (or, for Slang-only
kernels marked *, with the clang build); `=` means identical:

- `bx_cpu.clang-fast.dll`
- `bx_cpu.clang.dll`
- `bx_cpu.msvc.dll`

Reference: hand-written C# where it exists; for Slang-only kernels (marked *) it is bx_cpu.clang.dll.

| test | lane | bx_cpu.clang-fast | bx_cpu.clang | bx_cpu.msvc |
|---|---|---|---|---|
| t_hash/random | pcg | = | = | = |
| t_hash/random | pcg3d.x^y | = | = | = |
| t_hash/random | pcg3d.z | = | = | = |
| t_hash/random | pcg4d.w | = | = | = |
| t_value/origin | value2 | 52158/65536 ≤36ulp | = | = |
| t_value/origin | value3 | 48641/65536 ≤32ulp | = | = |
| t_grad/origin | grad2 | 21932/65536 ≤235244ulp | = | = |
| t_grad/origin | grad3 | 14975/65536 ≤1123965ulp | = | = |
| t_fbm/origin | fbm3x8 | 8421/65536 ≤6590464ulp | = | = |
| t_value/far-1e5 | value2 | 52453/65536 ≤51ulp | = | = |
| t_value/far-1e5 | value3 | 48984/65536 ≤64ulp | = | = |
| t_grad/far-1e5 | grad2 | 34128/65536 ≤840957952ulp | = | = |
| t_grad/far-1e5 | grad3 | 27096/65536 ≤115170ulp | = | = |
| t_fbm/far-1e5 | fbm3x8 | 26798/65536 ≤155648ulp | = | = |
| t_value/far-1e6 | value2 | 53782/65536 ≤35ulp | = | = |
| t_value/far-1e6 | value3 | 50796/65536 ≤23ulp | = | = |
| t_grad/far-1e6 | grad2 | 49167/65536 ≤51724ulp | = | = |
| t_grad/far-1e6 | grad3 | 38295/65536 ≤1652555776ulp | = | = |
| t_fbm/far-1e6 | fbm3x8 | 41510/65536 ≤45056ulp | = | = |
| t_value/far-4e6 | value2 | 59412/65536 ≤4ulp | = | = |
| t_value/far-4e6 | value3 | 57399/65536 ≤6ulp | = | = |
| t_grad/far-4e6 | grad2 | = | = | = |
| t_grad/far-4e6 | grad3 | 63547/65536 ≤224ulp | = | = |
| t_fbm/far-4e6 | fbm3x8 | 63929/65536 ≤1024ulp | = | = |
| t_value/far-1.6e7 | value2 | = | = | = |
| t_value/far-1.6e7 | value3 | = | = | = |
| t_grad/far-1.6e7 | grad2 | = | = | = |
| t_grad/far-1.6e7 | grad3 | = | = | = |
| t_fbm/far-1.6e7 | fbm3x8 | = | = | = |
| t_value/small | value2 | 55525/65536 ≤5304ulp | = | = |
| t_value/small | value3 | 51834/65536 ≤5474ulp | = | = |
| t_grad/small | grad2 | 19745/65536 ≤1782579204ulp | = | = |
| t_grad/small | grad3 | 11542/65536 ≤1778898076ulp | = | = |
| t_fbm/small | fbm3x8 | 5387/65536 ≤1759018848ulp | = | = |
| t_value/tiny | value2 | = | = | = |
| t_value/tiny | value3 | = | = | = |
| t_grad/tiny | grad2 | 59858/65536 ≤1783627775ulp | = | = |
| t_grad/tiny | grad3 | 57646/65536 ≤1788870649ulp | = | = |
| t_fbm/tiny | fbm3x8 | 44832/65536 ≤1768734719ulp | = | = |
| t_value/grid-2^-16 | value2 | 51895/65536 ≤1068ulp | = | = |
| t_value/grid-2^-16 | value3 | 47889/65536 ≤25181ulp | = | = |
| t_grad/grid-2^-16 | grad2 | 23124/65536 ≤1772091523ulp | = | = |
| t_grad/grid-2^-16 | grad3 | 14698/65536 ≤1759480831ulp | = | = |
| t_fbm/grid-2^-16 | fbm3x8 | 7208/65536 ≤54644736ulp | = | = |
| t_muladd/typical | a*b+c | = | = | = |
| t_muladd/typical | a*b-c | = | = | = |
| t_muladd/typical | a*b+c*d | 55532/65536 ≤606ulp | = | = |
| t_muladd/typical | c-a*b | = | = | = |
| t_hwmath/typical | a/b | = | = | = |
| t_hwmath/typical | sqrt | = | = | = |
| t_hwmath/typical | sin | 65429/65536 ≤1ulp | 65429/65536 ≤1ulp | = |
| t_hwmath/typical | exp2 | 65533/65536 ≤1ulp | 65533/65536 ≤1ulp | 65485/65536 ≤1ulp |
| t_hwmath/bits | a/b | = | = | = |
| t_hwmath/bits | sqrt | = | = | = |
| t_hwmath/bits | sin | 44280/65536 ≤2130704807ulp | 44280/65536 ≤2130704807ulp | = |
| t_hwmath/bits | exp2 | = | = | 65533/65536 ≤1ulp |
| t_softmath/typical | softDiv | = | = | = |
| t_softmath/typical | softSqrt | = | = | = |
| t_softmath/typical | softSin | 64799/65536 ≤1ulp | = | = |
| t_softmath/typical | softExp2 | 59329/65536 ≤1ulp | = | = |
| t_softmath/bits | softDiv | = | = | = |
| t_softmath/bits | softSqrt | = | = | = |
| t_softmath/bits | softSin | 54977/65536 ≤4278190080ulp | = | = |
| t_softmath/bits | softExp2 | 65265/65536 ≤1ulp | = | = |
| t_int/random | a%b (OpSRem) | = | = | = |
| t_int/random | a/b (OpSDiv) | = | = | = |
| t_int/random | floorMod | = | = | = |
| t_int/random | floorDiv | = | = | = |
| t_convert/random | int->float | = | = | = |
| t_convert/random | uint->float | = | = | = |
| t_convert/random | float->int | = | = | = |
| t_convert/random | floor | = | = | = |
| t_denorm/subnormal | x*y | = | = | = |
| t_denorm/subnormal | x+y | = | = | = |
| t_denorm/subnormal | x-y | = | = | = |
| t_denorm/subnormal | floor(x) | = | = | = |
| t_noiseq/random-cells | gradNoise3Q | = | = | = |
| t_noiseq/random-cells | valueNoise3Q | = | = | = |
| t_noiseq/random-cells | fbm3Q x8 | = | = | = |
| t_noiseq/near-lattice | gradNoise3Q | = | = | = |
| t_noiseq/near-lattice | valueNoise3Q | = | = | = |
| t_noiseq/near-lattice | fbm3Q x8 | = | = | = |
| t_noisesafe/origin | gradNoise3Safe | = | = | = |
| t_noisesafe/origin | fbm3Safe x8 | = | = | = |
| t_noisesafe/origin | gradNoise3 (plain float) | 15168/65536 ≤122756ulp | = | = |
| t_noisesafe/origin | fbm3 x8 (plain float) | 8559/65536 ≤1495040ulp | = | = |
| t_noisesafe/far-1e5 | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1e5 | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1e5 | gradNoise3 (plain float) | 27019/65536 ≤30017ulp | = | = |
| t_noisesafe/far-1e5 | fbm3 x8 (plain float) | 26694/65536 ≤376832ulp | = | = |
| t_noisesafe/far-1e6 | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1e6 | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1e6 | gradNoise3 (plain float) | 38442/65536 ≤848822272ulp | = | = |
| t_noisesafe/far-1e6 | fbm3 x8 (plain float) | 41472/65536 ≤49152ulp | = | = |
| t_noisesafe/far-4e6 | gradNoise3Safe | = | = | = |
| t_noisesafe/far-4e6 | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-4e6 | gradNoise3 (plain float) | 63598/65536 ≤224ulp | = | = |
| t_noisesafe/far-4e6 | fbm3 x8 (plain float) | 64046/65536 ≤2048ulp | = | = |
| t_noisesafe/far-1.6e7 | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1.6e7 | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1.6e7 | gradNoise3 (plain float) | = | = | = |
| t_noisesafe/far-1.6e7 | fbm3 x8 (plain float) | = | = | = |
| t_noisesafe/small | gradNoise3Safe | = | = | = |
| t_noisesafe/small | fbm3Safe x8 | = | = | = |
| t_noisesafe/small | gradNoise3 (plain float) | 11527/65536 ≤1779433438ulp | = | = |
| t_noisesafe/small | fbm3 x8 (plain float) | 5382/65536 ≤1766572608ulp | = | = |
| t_noisesafe/tiny | gradNoise3Safe | = | = | = |
| t_noisesafe/tiny | fbm3Safe x8 | = | = | = |
| t_noisesafe/tiny | gradNoise3 (plain float) | 57495/65536 ≤1792540669ulp | = | = |
| t_noisesafe/tiny | fbm3 x8 (plain float) | 44754/65536 ≤1770651646ulp | = | = |
| t_noisesafe/grid-2^-16 | gradNoise3Safe | = | = | = |
| t_noisesafe/grid-2^-16 | fbm3Safe x8 | = | = | = |
| t_noisesafe/grid-2^-16 | gradNoise3 (plain float) | 14668/65536 ≤1759501753ulp | = | = |
| t_noisesafe/grid-2^-16 | fbm3 x8 (plain float) | 7228/65536 ≤21117568ulp | = | = |
| t_softfast/typical | softDivFast(x,y) | = | = | = |
| t_softfast/typical | softSqrtFast(x) | = | = | = |
| t_softfast/typical | softDivFast(z,w) | = | = | = |
| t_softfast/typical | softSqrtFast(z) | = | = | = |
| t_softfast/bits | softDivFast(x,y) | = | = | = |
| t_softfast/bits | softSqrtFast(x) | = | = | = |
| t_softfast/bits | softDivFast(z,w) | = | = | = |
| t_softfast/bits | softSqrtFast(z) | = | = | = |
| t_transc/typical * | softExp(x) | 59232/65536 ≤1ulp | = | = |
| t_transc/typical * | softLog(y) | 65534/65536 ≤1ulp | = | = |
| t_transc/typical * | softAtan2(z,w) | 65506/65536 ≤1ulp | = | = |
| t_transc/typical * | softPow(y,z) | 61812/65536 ≤168ulp | = | = |
| t_transc/bits * | softExp(x) | 65287/65536 ≤1ulp | = | = |
| t_transc/bits * | softLog(y) | = | = | = |
| t_transc/bits * | softAtan2(z,w) | 65534/65536 ≤1ulp | = | = |
| t_transc/bits * | softPow(y,z) | 65387/65536 ≤71ulp | = | = |
| t_transc_hw/typical * | exp(x) | = | = | 65531/65536 ≤1ulp |
| t_transc_hw/typical * | log(y) | = | = | 65523/65536 ≤1ulp |
| t_transc_hw/typical * | atan2(z,w) | = | = | 65513/65536 ≤1ulp |
| t_transc_hw/typical * | pow(y,z) | = | = | 65493/65536 ≤1ulp |
| b_fbm/chain | fbm3x8 | 8555/65536 ≤2848768ulp | = | = |
| b_div_hw/chain64 | q=a/(q+b) | = | = | = |
| b_div_soft/chain64 | q=softDiv(a,q+b) | = | = | = |
| b_sqrt_hw/chain64 | q=sqrt(q+a) | = | = | = |
| b_sqrt_soft/chain64 | q=softSqrt(q+a) | = | = | = |
| b_sin_hw/chain64 | q=sin(q+a) | 65185/65536 ≤7ulp | 65185/65536 ≤7ulp | = |
| b_sin_soft/chain64 | q=softSin(q+a) | 63744/65536 ≤7ulp | = | = |
| b_exp2_hw/chain64 | q=exp2(-q)+a | 65534/65536 ≤1ulp | 65534/65536 ≤1ulp | 65529/65536 ≤1ulp |
| b_exp2_soft/chain64 | q=softExp2(-q)+a | 64412/65536 ≤1ulp | = | = |
| b_fbmq/chain | fbm3Q x8 | = | = | = |
| b_div_fast/chain64 | q=softDivFast(a,q+b) | = | = | = |
| b_sqrt_fast/chain64 | q=softSqrtFast(q+a) | = | = | = |
| b_exp_hw/chain64 * | q=exp(-q)+a | = | = | 65535/65536 ≤1ulp |
| b_exp_soft/chain64 * | q=soft exp(-q)+a | 64944/65536 ≤1ulp | = | = |
| b_log_hw/chain64 * | q=log(q+a) | = | = | 65406/65536 ≤15ulp |
| b_log_soft/chain64 * | q=soft log(q+a) | 65507/65536 ≤7ulp | = | = |
| b_atan2_hw/chain64 * | q=atan2(a,q+b) | = | = | = |
| b_atan2_soft/chain64 * | q=soft atan2(a,q+b) | 64905/65536 ≤3ulp | = | = |
| b_pow_hw/chain64 * | q=pow(a,q/4+1/2) | = | = | 65529/65536 ≤1ulp |
| b_pow_soft/chain64 * | q=soft pow(a,q/4+1/2) | 55529/65536 ≤3ulp | = | = |
| probe | digest | bx_cpu.clang-fast: 0x494C8C0702EA28E3 (pinned 0x9B78E390FE58B358) | |
| probe | digest | bx_cpu.clang: 0x9B78E390FE58B358 (pinned 0x9B78E390FE58B358) | |
| probe | digest | bx_cpu.msvc: 0x9B78E390FE58B358 (pinned 0x9B78E390FE58B358) | |

| workload (65,536 elements, 1 thread) | hand C# ms | bx_cpu.clang-fast ms | bx_cpu.clang ms | bx_cpu.msvc ms |
|---|---|---|---|---|
| t_fbm ×8 | 60.0 | 8.0 | 42.5 | 157.5 |
| b_div_soft ×64 | 88.5 | 119.9 | 115.9 | 108.7 |
| b_sqrt_soft ×64 | 82.6 | 104.4 | 118.1 | 86.3 |
| b_sin_soft ×64 | 39.7 | 33.3 | 72.4 | 38.7 |

All 2^32 inputs of x_unary (softSqrt, sqrt, softSin, softExp2) through each
DLL against the hand-written C#:

- bx_cpu.clang-fast.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 712204434 mismatching inputs, 17s; first E0000002: dll (7FC00000,FFC00000,FF800000,00000000) C# (7FC00000,FFC00000,7F800000,00000000)
- bx_cpu.clang.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 0 mismatching inputs, 18s
- bx_cpu.msvc.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 0 mismatching inputs, 22s

Notes:
- FMA instructions in the binaries (llvm-objdump): MSVC 28 (all in the CRT's
  `sinf`/`expf`), clang `-ffp-contract=off` 0, clang `-ffp-contract=fast
  -march=native` 116.
- slangc's MSVC build without `-O` ran fBm 12× slower than C#; with `-O2`
  2.6× slower. The clang build is faster than C#.
- Two C++-only undefined behaviours had to be removed from the shared source
  (signed overflow in cell + 1, left shift of a negative int); SPIR-V and C#
  define both.
- Calling from .NET: `NativeLibrary.Load` + one unmanaged function pointer
  (`bx_run`), ~40 lines (`tools/BitExactCheck/SlangCpu.cs`).

## R2.4 Deterministic parallel building blocks and flow accumulation

Tree reduction, Hillis–Steele scan, stable LSD radix sort, and a flow
accumulation example: D8 receivers on an fBm height map (fixed-point noise,
64 cells per noise unit, 8 octaves), then drainage area by pointer jumping
(⌈log2 N⌉ rounds of copy / scatter-add with integer atomics / pointer jump,
with a virtual outlet so each path is counted once). No depression routing:
water stops in local pits, which is why basins stay small. GPU times are the
whole sequence in one submit (height map, receivers, all rounds); CPU time is
C# with a parallel height map and a sequential topological accumulation.

#### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 23 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 34 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 1419 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 798 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 0.91 ms GPU (20 doubling steps) | CPU C# 112 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 14.96 ms GPU (24 doubling steps) | CPU C# 1963 ms; largest basin 1637 cells |


#### AMD Radeon(TM) Graphics, API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 511 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 718 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 17648 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 17903 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 29.87 ms GPU (20 doubling steps) | CPU C# 107 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 588.55 ms GPU (24 doubling steps) | CPU C# 2331 ms; largest basin 1637 cells |


#### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 27028 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 29676 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 200416 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 163163 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 83.37 ms GPU (20 doubling steps) | CPU C# 156 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 741.14 ms GPU (24 doubling steps) | CPU C# 2267 ms; largest basin 1637 cells |

## R2.5 Transcendentals

All built from float add/sub/mul/floor, integer bit work and `softDivFast`.
Exhaustive, both GPUs, API 1.4, reference = Slang CPU build (clang): see the
x_transc lines in R2.1's list (0 mismatches for exp and log on all 2^32
inputs; atan2 and pow on 2^32 pairs with every bit pattern as the first
operand). 65,536-element sets with typical values and random bits: identical
on both GPUs with NoContraction; without it, both GPUs drift (exp: 35,878 /
59,232 of 65,536 identical on NVIDIA / AMD; pow: up to 168 ulp).

Accuracy against a double-precision reference (CPU, 2^20 samples):

| function | inputs | max ulp | mean ulp | worst input |
|---|---|---|---|---|
| softExp | x in [-87, 88] | 1 | 0.101 | (62.4121094, 1, 1, 1) |
| softLog | x = random normal, exponent [-126, 127] | 1 | 0.006 | (0, 0.565864563, 1, 1) |
| softAtan2 | y, x random normals, exponent [-20, 20] | 3 | 0.278 | (0, 1, 1846.6665, 4132.24463) |
| softPow | x in [0.5, 2], y in [-8, 8] | 9 | 0.591 | (0, 0.643587112, -7.84798527, 1) |
| softPow | x in [1e-3, 1e3], y in [-4, 4] | 42 | 2.490 | (0, 0.00281680422, 3.89717388, 1) |

Cost, software / hardware (precise, API 1.4):

| | NVIDIA | AMD |
|---|---|---|
| `softExp` / `exp` | ×6.2 | ×8.6 |
| `softLog` / `log` | ×16.1 | ×25.4 |
| `softAtan2` / `atan2` | ×3.7 | ×3.5 |
| `softPow` / `pow` | ×21.9 | ×16.7 |

The hardware versions of these four (`t_transc_hw`) differ from the CPU libm
on 34–67% of typical inputs, by up to 2^30 ulp for log and pow near edge cases.

## R2.6 Software Vulkan: lavapipe as a third reference

The Vulkan SDK 1.4.363.0 contains no software ICD (no SwiftShader, no
lavapipe) and none was registered on this machine. After approval, one
package was downloaded:

| | |
|---|---|
| project | pal1000/mesa-dist-win, GitHub Releases |
| release | 26.3.1 (published 2026-11-23) |
| file | `mesa3d-26.3.1-release-mingw.7z` |
| size | 56,002,765 bytes |
| SHA256 | `c7d8c39f43a248a06debb5523d39facb58d0e029e0334ed49bfd23273e4809cf` (matches the digest GitHub lists for the asset) |
| device | llvmpipe (LLVM 23.1.5, 256 bits), Mesa 26.3.1 (git-f367ac0da2), Vulkan 1.4.363, conformance 1.3.1.1, subgroup size 8, no DenormPreserve |

Handling: unpacked into its own empty directory outside the repository; no
installer or deploy script run, no registry entry, no system environment
variable. The harness adds it for its own process only:
`--add-icd <dir>/x64/lvp_icd.x86_64.json` sets `VK_ADD_DRIVER_FILES` inside
the process (`--only-icd` sets `VK_DRIVER_FILES`). The MinGW build of
`vulkan_lvp.dll` also needs `libz-1.dll` and `libzstd.dll`, which the archive
does not contain; copies of zlib (`zlib1.dll`, renamed) and zstd that were
already on the machine (MSYS2 UCRT64) were placed next to it, no further
download: `libz-1.dll` 100,279 bytes, SHA256
`1dc85208162ee57fe97e892bb5160fe9588903992995f90adc3a3a358dac6fc6`;
`libzstd.dll` 1,196,420 bytes, SHA256
`a25427164f8775046eb8ce488d7d08842c3b33224c5817d4c0c3628b5b588129`.

Results (precise variant, API 1.3 and 1.4):

- Self-test probe: PASS (all outputs bit-identical to the CPU).
- Every exact lane that is identical between NVIDIA, AMD and the CPU is
  identical on lavapipe too: fast div/sqrt, exp/log/atan2/pow, fixed-point
  noise and its float wrappers, all chains. The GPU-vs-GPU list of differing
  lanes is the same with or without lavapipe (only hardware math, `OpSRem`,
  floor of subnormals, subgroup operations).
- Lavapipe flushes subnormals like NVIDIA: on the [2^-70, 2^-20) set the plain
  float noise loses exactly the same samples as on NVIDIA (e.g. gradient
  noise 3D 63,406 / 65,536 on both); the fixed-point and `Safe` versions are
  identical.
- Primitives and flow accumulation (1024² and 4096²): identical.
- Without NoContraction (`default`, lint disabled) the probe still passes and
  `a*b+c`, `a*b-c`, `c-a*b` stay identical to the CPU: **lavapipe did not
  fuse multiply-add**, where both GPUs do. It still rewrites some float
  expressions without NoContraction (value noise drifts on about 5–9% of samples).

Because it is a CPU implementation that does not fuse, agreement with
lavapipe is a third reference, **not cross-vendor evidence**: it cannot
expose the failure that NoContraction is there to prevent. Its timings
(table below) are dominated by per-dispatch overhead at 65,536 threads and
say nothing about GPU cost.

## R2.7 Full cost tables (API 1.4)

### NVIDIA GeForce RTX 3080 Ti

| kernel | default µs | precise µs | precise / default |
|---|---|---|---|
| b_fbm | 592.9 | 591.9 | 0.998 |
| b_fbmq | 1100.8 | 1091.6 | 0.992 |
| b_div_hw | 121.9 | 118.8 | 0.975 |
| b_div_soft | 3587.1 | 3588.3 | 1.000 |
| b_sqrt_hw | 126.0 | 126.0 | 1.000 |
| b_sqrt_soft | 3982.3 | 3982.3 | 1.000 |
| b_sin_hw | 123.9 | 123.9 | 1.000 |
| b_sin_soft | 584.7 | 720.9 | 1.233 |
| b_exp2_hw | 127.0 | 127.0 | 1.000 |
| b_exp2_soft | 603.1 | 690.2 | 1.144 |
| b_div_fast | 948.2 | 930.8 | 0.982 |
| b_sqrt_fast | 798.0 | 797.7 | 1.000 |
| b_exp_hw | 119.8 | 119.8 | 1.000 |
| b_exp_soft | 626.7 | 745.5 | 1.190 |
| b_log_hw | 124.3 | 124.9 | 1.005 |
| b_log_soft | 1986.6 | 2011.1 | 1.012 |
| b_atan2_hw | 829.8 | 837.5 | 1.009 |
| b_atan2_soft | 3153.9 | 3133.8 | 0.994 |
| b_pow_hw | 124.9 | 123.9 | 0.992 |
| b_pow_soft | 2647.0 | 2712.6 | 1.025 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 118.8 | 3588.3 | 30.21 | 0.0134 |
| div_fast | 118.8 | 930.8 | 7.84 | 0.0035 |
| sqrt_soft | 126.0 | 3982.3 | 31.62 | 0.0148 |
| sqrt_fast | 126.0 | 797.7 | 6.33 | 0.0030 |
| sin_soft | 123.9 | 720.9 | 5.82 | 0.0027 |
| exp2_soft | 127.0 | 690.2 | 5.44 | 0.0026 |
| exp_soft | 119.8 | 745.5 | 6.22 | 0.0028 |
| log_soft | 124.9 | 2011.1 | 16.10 | 0.0075 |
| atan2_soft | 837.5 | 3133.8 | 3.74 | 0.0117 |
| pow_soft | 123.9 | 2712.6 | 21.89 | 0.0101 |

### AMD Radeon(TM) Graphics

| kernel | default µs | precise µs | precise-dp µs | precise / default | precise-dp / default |
|---|---|---|---|---|---|
| b_fbm | 12396.8 | 12819.0 | 12819.1 | 1.034 | 1.034 |
| b_fbmq | 17654.2 | 17653.1 | 17653.4 | 1.000 | 1.000 |
| b_div_hw | 1081.3 | 1082.9 | 3002.3 | 1.002 | 2.777 |
| b_div_soft | 43380.9 | 43389.2 | 43386.8 | 1.000 | 1.000 |
| b_sqrt_hw | 1030.6 | 1029.8 | 1029.8 | 0.999 | 0.999 |
| b_sqrt_soft | 60589.2 | 60592.1 | 60591.1 | 1.000 | 1.000 |
| b_sin_hw | 1065.3 | 1066.2 | 1066.1 | 1.001 | 1.001 |
| b_sin_soft | 7393.7 | 9986.3 | 9985.5 | 1.351 | 1.351 |
| b_exp2_hw | 992.3 | 989.3 | 989.3 | 0.997 | 0.997 |
| b_exp2_soft | 6306.9 | 7886.9 | 7887.2 | 1.251 | 1.251 |
| b_div_fast | 12271.4 | 12278.6 | 14367.4 | 1.001 | 1.171 |
| b_sqrt_fast | 10219.0 | 10223.9 | 10223.9 | 1.000 | 1.000 |
| b_exp_hw | 1027.3 | 1027.8 | 1027.8 | 1.001 | 1.001 |
| b_exp_soft | 6522.2 | 8822.3 | 8822.6 | 1.353 | 1.353 |
| b_log_hw | 1028.6 | 1028.9 | 1029.0 | 1.000 | 1.000 |
| b_log_soft | 24203.4 | 26092.4 | 27879.7 | 1.078 | 1.152 |
| b_atan2_hw | 9376.3 | 9384.0 | 11274.1 | 1.001 | 1.202 |
| b_atan2_soft | 32457.8 | 33343.8 | 37329.6 | 1.027 | 1.150 |
| b_pow_hw | 1082.8 | 1163.0 | 1163.2 | 1.074 | 1.074 |
| b_pow_soft | 17800.6 | 19436.0 | 19557.9 | 1.092 | 1.099 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 1082.9 | 43389.2 | 40.07 | 0.6466 |
| div_fast | 1082.9 | 12278.6 | 11.34 | 0.1830 |
| sqrt_soft | 1029.8 | 60592.1 | 58.84 | 0.9029 |
| sqrt_fast | 1029.8 | 10223.9 | 9.93 | 0.1523 |
| sin_soft | 1066.2 | 9986.3 | 9.37 | 0.1488 |
| exp2_soft | 989.3 | 7886.9 | 7.97 | 0.1175 |
| exp_soft | 1027.8 | 8822.3 | 8.58 | 0.1315 |
| log_soft | 1028.9 | 26092.4 | 25.36 | 0.3888 |
| atan2_soft | 9384.0 | 33343.8 | 3.55 | 0.4969 |
| pow_soft | 1163.0 | 19436.0 | 16.71 | 0.2896 |

### llvmpipe (lavapipe, CPU; not comparable)

| kernel | default µs | precise µs | precise / default |
|---|---|---|---|
| b_fbm | 681.5 | 675.4 | 0.991 |
| b_fbmq | 677.7 | 668.6 | 0.987 |
| b_div_hw | 716.3 | 712.8 | 0.995 |
| b_div_soft | 2382.3 | 2373.2 | 0.996 |
| b_sqrt_hw | 720.6 | 716.1 | 0.994 |
| b_sqrt_soft | 3346.0 | 3381.0 | 1.010 |
| b_sin_hw | 975.9 | 970.1 | 0.994 |
| b_sin_soft | 1640.8 | 1670.7 | 1.018 |
| b_exp2_hw | 725.0 | 729.0 | 1.006 |
| b_exp2_soft | 1580.6 | 1584.3 | 1.002 |
| b_div_fast | 888.9 | 897.9 | 1.010 |
| b_sqrt_fast | 935.4 | 936.5 | 1.001 |
| b_exp_hw | 748.6 | 741.6 | 0.991 |
| b_exp_soft | 1709.8 | 1726.2 | 1.010 |
| b_log_hw | 811.0 | 814.8 | 1.005 |
| b_log_soft | 1866.4 | 1894.0 | 1.015 |
| b_atan2_hw | 1204.2 | 1202.8 | 0.999 |
| b_atan2_soft | 3230.3 | 3230.7 | 1.000 |
| b_pow_hw | 768.8 | 762.8 | 0.992 |
| b_pow_soft | 3571.6 | 3641.1 | 1.019 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 712.8 | 2373.2 | 3.33 | 0.5658 |
| div_fast | 712.8 | 897.9 | 1.26 | 0.2141 |
| sqrt_soft | 716.1 | 3381.0 | 4.72 | 0.8061 |
| sqrt_fast | 716.1 | 936.5 | 1.31 | 0.2233 |
| sin_soft | 970.1 | 1670.7 | 1.72 | 0.3983 |
| exp2_soft | 729.0 | 1584.3 | 2.17 | 0.3777 |
| exp_soft | 741.6 | 1726.2 | 2.33 | 0.4116 |
| log_soft | 814.8 | 1894.0 | 2.32 | 0.4516 |
| atan2_soft | 1202.8 | 3230.7 | 2.69 | 0.7703 |
| pow_soft | 762.8 | 3641.1 | 4.77 | 0.8681 |

## Open questions after round 2

- A third hardware vendor (Intel, Qualcomm, Apple via MoltenVK); SwiftShader
  as a second software implementation.
- The ≤5× target for division: a version without the general unpack (inputs
  known to be normal) or a reciprocal-based estimate.
- Depression routing for the flow example (priority-flood or FastFlow's
  approach), and multi-GPU-chunk stitching.
- A double-float log2 for a more accurate `softPow`.
- Whether to make the Slang CPU build the shipped CPU path (needs per-platform
  native builds) or keep it as a CI oracle next to the C# port.

---

# Report, round 1 (2026-11-30)

**Question.** Can Slang compute shaders written to a fixed set of rules give
the same bits as a CPU reference on GPUs from two vendors, and what does it
cost?

**Answer.** Yes, for everything built from integer ops and float add, sub,
mul and floor, when compiled with `slangc -fp-mode precise`: hashes, value
noise, gradient noise and 8-octave fBm were bit-identical to the CPU on both
GPUs, at both API versions, near and far from the origin. Hardware division,
sqrt, sin and exp2 are not bit-exact; software replacements are (verified on
all 2^32 inputs for sqrt, sin, exp2). Subnormal numbers are the one remaining
hazard: both GPUs flush them, the CPU does not, and NVIDIA offers no way to
turn flushing off. Cost: NoContraction adds 0–3.4% to fBm; software div/sqrt
are 34–59× the hardware instruction, software sin/exp2 5.4–9.4×.

## Setup

| | |
|---|---|
| date | 2026-11-30 |
| GPU 0 | NVIDIA GeForce RTX 3080 Ti, discrete, driver 610.74, Vulkan 1.4.341, conformance 1.4.3.3, subgroup 32 |
| GPU 1 | AMD Radeon(TM) Graphics (Ryzen 7 7800X3D iGPU), driver 26.11.2 (Vulkan driver version 2.0.353), Vulkan 1.4.315, conformance 1.4.0.0, subgroup 64 |
| CPU reference | .NET 10.0.14, x64 RyuJIT, Windows 11 (10.0.26100) |
| compiler | slangc 2026.17 (Vulkan SDK 1.4.363.0), SPIR-V 1.5 |
| float controls | NVIDIA: denorm preserve f32 **no**, denorm flush f32 no, RTE yes. AMD: denorm preserve f32 yes, flush yes, RTE yes |
| validation | Khronos validation layer enabled for the comparison runs: no messages |

Variants of the same `shaders/kernels.slang`:

| variant | slangc options | contractible float ops / with NoContraction |
|---|---|---|
| default | `-fp-mode default` | 570 / 0 |
| fast | `-fp-mode fast` | byte-identical to default |
| precise | `-fp-mode precise` | 564 / 564 |
| precise-dp | `-fp-mode precise -denorm-mode-fp32 preserve` | 564 / 564, plus `DenormPreserve 32` (AMD only; NVIDIA lacks support) |

Every variant ran with VkApplicationInfo.apiVersion = 1.3 and = 1.4. Each test
set has 65,536 elements; inputs come from a fixed PCG stream.

Raw output: [`results/2026-11-30-all.md`](results/2026-11-30-all.md) (all
tables, mismatch examples, per-lane CSV next to it) and
[`results/2026-11-30-exhaustive.md`](results/2026-11-30-exhaustive.md).

## 1. Bit-exactness vs the CPU

Elements bit-identical to the CPU, out of 65,536. "=" means all. API 1.3 and
1.4 gave identical numbers in every cell, so they are merged.

| test | NVIDIA default | NVIDIA precise | AMD default | AMD precise | AMD precise-dp |
|---|---|---|---|---|---|
| PCG hashes (4 kinds) | = | = | = | = | = |
| value noise 2D / 3D, origin ±256 | 52,158 / 48,641 | = | 52,158 / 48,641 | = | = |
| gradient noise 2D / 3D, origin | 21,932 / 14,975 | = | 21,932 / 14,975 | = | = |
| fBm 3D × 8 octaves, origin | 8,421 | = | 8,421 | = | = |
| fBm, around ±1e5 | 26,798 | = | 26,798 | = | = |
| fBm, around ±1e6 | 41,510 | = | 41,510 | = | = |
| fBm, around ±4e6 | 63,929 | = | 63,929 | = | = |
| fBm, around ±1.6e7 | = | = | = | = | = |
| fBm, \|x\| in [2^-20, 2) | 5,387 | = | 5,387 | = | = |
| fBm, fixed-point grid 2^-16 | 7,208 | = | 7,208 | = | = |
| fBm, \|x\| in [2^-70, 2^-20) (subnormal territory) | 43,686 | 64,234 | 8,224 | 64,234 | = |
| `a*b+c` / `a*b-c` / `a*b+c*d` / `c-a*b` | = / = / 55,532 / = | = | 54,794 / 54,487 / 55,532 / 54,487 | = | = |
| hardware `a/b` (typical values) | 45,821 (≤2 ulp) | 45,821 | 46,528 (≤2 ulp) | 46,528 | **=** |
| hardware `sqrt` | 54,402 (≤1 ulp) | 54,402 | 55,582 (≤1 ulp) | 55,582 | 55,582 |
| hardware `sin` (\|x\| ≤ 8192) | 5,833 | 5,833 | 8,119 | 8,119 | 8,119 |
| hardware `exp2` | 31,931 | 31,931 | 62,166 | 62,166 | 62,166 |
| softDiv / softSqrt (random bits and typical) | = | = | = | = | = |
| softSin / softExp2, typical | 16,163 / 59,329 | = | 64,799 / 59,329 | = | = |
| softSin / softExp2, random bits | 48,939 / 65,265 | = | 54,977 / 65,265 | = | = |
| signed `%` (OpSRem), negative operands | 21,626 | 21,626 | = | = | = |
| signed `/`, `floorMod`, `floorDiv` | = | = | = | = | = |
| int→float, uint→float, float→int | = | = | = | = | = |
| `floor` on random bit patterns | = | = | 65,421 | 65,421 | = |
| subnormal `x*y`, `x+y`, `x-y` | 50,002 / 58,683 / 58,739 | same | same as NVIDIA | same | = |
| 256-element fixed tree sum (256 groups) | = | = | = | = | = |
| subgroup sum (256 groups) | 65 | 65 | 50 | 50 | 50 |
| 64-step chains of softDiv / softSqrt | = | = | = | = | = |
| 64-step chains of softSin / softExp2 | 23,482 / 64,412 | = | 63,744 / 64,412 | = | = |
| 64-step chains of hardware div / sqrt / sin / exp2 | 44,120 / 49,864 / 18,371 / 59,721 | 49,923 / 49,864 / 18,371 / 59,721 | 50,519 / 54,738 / 21,383 / 64,952 | same | = / 54,738 / 21,383 / 64,952 |

**GPU vs GPU.** With `precise`, NVIDIA and AMD produced identical bits for
every lane of every test except the ones the rules call unreliable (hardware
div/sqrt/sin/exp2, negative `%`, subgroup sums) and `floor` of subnormals.
That includes the subnormal-territory fBm: both GPUs flushed the same way and
agreed with each other, though not with the CPU. With `default` they also
differed from each other on the muladd forms, softSin and the tiny-coordinate
noise.

**API 1.3 vs 1.4.** No difference on either driver, with or without
NoContraction. The reported NVIDIA ≥ 595.71 change (vidiko/vmafx #3311) did not
show up on driver 610.74 / RTX 3080 Ti for these kernels.

## 2. Exhaustive (all 2^32 inputs, precise, API 1.4)

| | NVIDIA | AMD |
|---|---|---|
| softSqrt GPU vs CPU | 0 mismatches | 0 mismatches |
| softSin GPU vs CPU | 0 | 0 |
| softExp2 GPU vs CPU | 0 | 0 |
| CPU softSqrt vs CPU `sqrtss` | 0 (correctly rounded everywhere) | |
| hardware sqrt vs `sqrtss`: 0 ulp / 1 ulp / >1 ulp | 3,918,805,101 / 359,384,981 / 16,777,214 | 3,956,187,678 / 322,002,404 / 16,777,214 |
| time | 23 s | 43 s |

The 16,777,214 hardware-sqrt outliers on both GPUs are exactly the nonzero
subnormal inputs (2 × (2^23 − 1)): flushed to 0.

CPU side: softDiv matches `divss` on 33,555,008 pairs (2^24 random bit
patterns, 2^24 typical values, all pairs of 24 edge values).

## 3. Does RyuJIT fuse multiply-add?

No. `a*b + c`, `c - a*b`, `a*b + c*d` with inputs that expose fusion return the
unfused result at Tier 0 and after tier-up; disassembly at Tier 0, Tier 1 and
FullOpts (`DOTNET_TieredCompilation=0`) is `vmulss` + `vaddss`/`vsubss`, on a
CPU with FMA3. The JIT output of the reference noise and software math has no
`vfmadd*` instruction. Listings: `results/jit-tier1.txt`,
`results/jit-fullopt.txt`. Not checked: ARM64, NativeAOT.

## 4. Device self-test

`DeviceProbe`: 64 inputs, one dispatch, compared with the CPU (CPU side pinned
by digest 0x90584F34E516E83E).

| | NVIDIA | AMD |
|---|---|---|
| precise | PASS | PASS |
| default | refused by the SPIR-V lint | refused |
| default, lint off | FAIL: 22/64 contraction detectors, 40/64 fBm, 58/64 soft math | FAIL: 22/64, 40/64, 32/64 |
| wall time incl. module load and pipeline creation | 71–75 ms | 2–130 ms (first run slow) |

## 5. Cost

Median GPU time per dispatch from timestamps; variants interleaved over 7
rounds × 15 dispatches so clock changes hit them equally. NVIDIA: 4,194,304
threads; AMD: 1,048,576 threads. Chain kernels do 64 dependent operations per
thread; for division the divisor changes every step so `1/b` cannot be hoisted.
Numbers from the recorded run (`results/2026-11-30-all.md`); a separate earlier
run gave the same ratios within ±0.03 except NVIDIA softDiv/softSqrt, whose
absolute times varied by up to 15% between runs (clocks).

NoContraction, precise / default:

| kernel | NVIDIA API 1.3 | NVIDIA API 1.4 | AMD API 1.3 | AMD API 1.4 |
|---|---|---|---|---|
| fBm 3D, 8 octaves | 1.024 (569 → 583 µs) | 1.000 (558 µs) | 1.034 (12.42 → 12.85 ms) | 1.034 |
| softSin chain | 1.23 | 1.23 | 1.35 | 1.35 |
| softExp2 chain | 1.14 | 1.15 | 1.25 | 1.25 |
| hardware op chains, softDiv, softSqrt | 0.97–1.03 | 0.97–1.03 | 1.00 | 1.00 |

DenormPreserve on AMD, precise-dp / default: fBm 1.034 (same as precise);
hardware division 2.79 (it becomes correctly rounded); everything else 1.00.

Software vs hardware, precise variant:

| op | NVIDIA hw → soft | ratio | AMD hw → soft | ratio |
|---|---|---|---|---|
| div | 120–125 µs → 4.20–4.23 ms | ×34–35 | 1.08 ms → 43.5 ms | ×40 |
| sqrt | 125–126 µs → 4.69–4.70 ms | ×37–38 | 1.03 ms → 60.7 ms | ×59 |
| sin | 123–124 µs → 0.70 ms | ×5.7 | 1.07 ms → 10.0 ms | ×9.4 |
| exp2 | 127 µs → 0.69 ms | ×5.4 | 0.99 ms → 7.9 ms | ×8.0 |

Throughput view: NVIDIA runs ≈ 64 software divisions per nanosecond across the
whole chip (4M × 64 in 4.2 ms), the AMD iGPU ≈ 1.5 per nanosecond.

## 6. Conclusions for a world generator

1. Write world-affecting kernels with integer hashes and float add/sub/mul/floor
   only; compile with `-fp-mode precise`; lint the SPIR-V; run the probe at
   start-up; keep the C# implementation as the truth.
2. Keep subnormals out: integer or fixed-point world coordinates, no
   coordinates in (0, 2^-20).
3. Avoid division, sqrt and transcendentals in hot paths; where needed, use
   `softDiv`/`softSqrt` (exact, slow) or `softSin`/`softExp2` (exact, 6–9×).
4. No subgroup ops, float atomics, or negative signed `%`.
5. NoContraction is close to free for noise (≤3.4%).

## Open questions (next rounds)

- Intel, Apple (MoltenVK), mobile and Linux (RADV/NVK/ANV) drivers.
- A faster exact division: hardware approximation plus integer correction.
- Fixed-point coordinate APIs for the noise functions (cell + fraction).
- More functions: `log2`, `atan2`, `pow`; noise derivatives.
- ARM64 .NET contraction behaviour.
