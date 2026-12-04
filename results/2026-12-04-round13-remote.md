# Round 13: a second machine, RTX 5070 Ti (Blackwell) and an Intel iGPU (2026-12-04)

A second machine (Core Ultra 7 270K Plus, Windows 11 26200) adds two GPUs:
an NVIDIA RTX 5070 Ti, a newer NVIDIA generation than the RTX 3080 Ti, and the
CPU's integrated Intel GPU, a third GPU vendor. It also has its own copy of
lavapipe 26.3.1. The harness and the SPIR-V were built on the first machine
from commit 3a236bc and copied, so all three machines run the same bytes.

| # | device | driver | Vulkan | conformance | subgroup | RTE f32 | DenormPreserve f32 | shaderSharedInt64Atomics |
|---|---|---|---|---|---|---|---|---|
| 0 | Intel(R) Graphics (0x7D67) | 101.8331 | 1.4.328 | 1.4.0.0 | 32 | yes | yes | no |
| 1 | NVIDIA GeForce RTX 5070 Ti | 616.64 | 1.4.351 | 1.4.3.3 | 32 | yes | no | yes |
| – | llvmpipe (LLVM 23.1.5, 256 bits) | Mesa 26.3.1 | 1.4.363 | 1.3.1.1 | 8 | yes | no | yes |

Order: device creation alone first, then every check on lavapipe, then the
two GPUs. Every run had a hard timeout that kills the whole process tree.

## Device creation (`bitexact-check devopen`)

Create the device and destroy it once, with no shader:

| device | create ms | destroy ms |
|---|---|---|
| lavapipe | 36.2 | 3.1 |
| Intel | 27.5 | 7.5 |
| RTX 5070 Ti | 86.9 | 40.3 |

## Bits

"=" means every output is bit-identical to the CPU reference. NVIDIA rows
marked (audit) use the audit build. Its division estimate is a real call,
not inlined; see the compiler crash below.

| check | lavapipe | Intel | RTX 5070 Ti |
|---|---|---|---|
| `probe`, precise + `-DBX_AUDIT` (API 1.3 and 1.4) | PASS | PASS | PASS |
| `exhaustive --set unary`: softSqrt, softSin, softExp2, all 2^32 inputs | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| `exhaustive --set fast`: softDivFast ×2, softSqrtFast, all 2^32 | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 (audit) |
| `exhaustive --set divn`: softDivNormal ×2, softDivRcp ×2, all 2^32 | 0 | 0 | 0 (audit) |
| `exhaustive --set noiseq`: gradNoise3Q, fbm3Q, all 2^32 | 0 / 0 | 0 / 0 | 0 / 0 |
| `depressions --sizes 10 --basins`: 5 methods, GPU-driven included, 1024² | = | = | = |
| `spilltree --sizes 10`: host- and GPU-driven | = | = | = |
| `basinlib --sizes 10`: bx_basins GPU kernels and CPU library | CPU library = (GPU path skips CPU devices) | = | = |
| `erosion --sizes 10:10 --basins` | = | = | = (audit) |
| `gpudriven --sizes 10:3`: host-driven, GPU-driven, compact | skipped (CPU device) | = | = (audit) |
| `field --samples-log2 30`: 8 outputs of the R12 integer fields | 0 | 0 | 0 |

The Intel GPU has no 64-bit atomics on shared memory. Nothing in the
library needs them: none of the 48 SPIR-V modules declares a 64-bit
Workgroup pointer. The 64-bit atomics are all on storage buffers, which the
Intel GPU supports.

## Hardware results the library does not use

From `exhaustive --set unary` and `--set fast` (counts of 2^32 inputs):

| | lavapipe | Intel | RTX 5070 Ti |
|---|---|---|---|
| hardware sqrt vs the CPU's `sqrtss`: 0 ulp / 1 ulp | 4278190082 / 0 | 4104010725 / 174179357 | 3918805101 / 359384981 |
| softDivFast: hardware estimate too far off, exact fallback taken | 0 | 1689817 and 1689052 | 0 |

Intel's hardware division estimate is off by more than one step for 1.7
million inputs, where lavapipe and NVIDIA never are. softDivFast then takes
its exact slow path, and the result is still exact. The slow path is
therefore exercised on real hardware for the first time. Before this, only
the CPU tests had reached it.

## RTX 5070 Ti: the driver's compiler crashes on division with RTE

`probe`, `erosion` and `gpudriven` stopped the process with exit code
0x80000003 (a breakpoint), always at the same point. No TDR followed, and
nothing was logged in the System or Application event logs. The card kept
working: runs started in the same minute passed. Compile-only tests located
the crash in pipeline creation, before any invocation runs. `spvstats
--compile` creates the pipeline and dispatches zero work groups, one process
per entry point.

Minimal reproduction (slangc 2026.17, `-fp-mode precise`, then
`SpirvPatch.AddRoundingModeRte`):

```slang
[[vk::binding(0, 0)]] RWStructuredBuffer<float> gA;
[[vk::binding(1, 0)]] RWStructuredBuffer<float> gB;
[noinline] float divCall(float a, float b) { return a / b; }

[shader("compute")] [numthreads(64, 1, 1)]
void m_div(uint3 id : SV_DispatchThreadID) { gB[id.x] = gA[id.x] / gA[id.x + 1]; }
[shader("compute")] [numthreads(64, 1, 1)]
void m_div_call(uint3 id : SV_DispatchThreadID) { gB[id.x] = divCall(gA[id.x], gA[id.x + 1]); }
```

| entry point | without RoundingModeRTE | with RoundingModeRTE 32 |
|---|---|---|
| `m_div`: `a / b` in the entry point | builds | **crashes** |
| `m_div_call`: `a / b` in a DontInline function | builds | builds |
| `sqrt(a)`, inline or called | builds | builds |
| `a * b + c` | builds | builds |

The same holds for the library's modules:

| module | RTE | NoContraction | division estimate | `e_coef` (erosion) |
|---|---|---|---|---|
| terrain.precise | yes | yes | inlined | crashes |
| terrain.precise, RTE removed | no | yes | inlined | builds |
| terrain.default, RTE added | yes | no | hardware `a/b` inline | crashes |
| terrain.default / terrain.fast | no | no | inlined | builds |
| terrain.audit | yes | yes | DontInline call | builds |

Across all 173 entry points of the nine precise modules, 28 crash, and each
of them divides. Built from the audit modules, 18 of those 28 build. The 10
that still crash divide in hardware on purpose: `t_hwmath`, `b_div_hw`
(×2), `d_div0`–`d_div4`, `x_fma` and `b_div_mark`. They measure hardware
division and are not library code. With RTE declared, NVIDIA makes `a / b`
correctly rounded (R7). Inlining that division is what crashes this
compiler. The same precise modules have built and run on the RTX 3080 Ti
(610.74) in every earlier round (`compare`, `exhaustive`, `erosion`).
Whether this is the Blackwell compiler or driver 616 was not separated: the
3080 Ti was not run with 616, and no Blackwell GPU was run with 610.

Workaround: build modules for this driver with `-DBX_AUDIT`, which keeps
`hwDivEstimate` and `hwSqrtEstimate` out of line. The audit build gives the
same bits on every device (all rows above). On NVIDIA a real call makes
softDivFast about 3.7 times slower (comment in `bx_softmath.slang`).

## Cost on this machine

Timings depend on the machine and are not comparable with the first machine.
`field` (ms for one evaluation per pixel of 1920 × 1080):

| example | lavapipe | Intel | RTX 5070 Ti |
|---|---|---|---|
| weak planes | 0.617 | 0.449 | 0.019 |
| nodules | 1.772 | 1.541 | 0.075 |
| pebbles | 4.006 | 2.461 | 0.108 |
| vein | 0.846 | 0.669 | 0.028 |
| lenses | 0.302 | 0.180 | 0.006 |
| log | 1.739 | 0.441 | 0.019 |

Depression pipeline at 1024² (Borůvka / BFS frontier / hooking, GPU ms):
lavapipe 695, Intel 53.3, RTX 5070 Ti 11.7. Erosion, 10 steps at 1024²
(Borůvka + BFS frontier): lavapipe 2322 ms, Intel 360 ms, RTX 5070 Ti 102 ms
(audit build).
