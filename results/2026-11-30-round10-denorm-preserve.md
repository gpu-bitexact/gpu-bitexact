# Round 10: DenormPreserve 32 on top of RoundingModeRTE (2026-11-30)

Question: what changes if every module also declares `DenormPreserve 32`,
on the devices that report `shaderDenormPreserveFloat32`?

| device | reports shaderDenormPreserveFloat32 | declared |
|---|---|---|
| AMD Radeon integrated (RDNA2), 26.11.2, proprietary shader compiler | yes | RTE + DenormPreserve |
| NVIDIA GeForce RTX 3080 Ti, 610.74 | no | RTE only |
| Mesa lavapipe 26.3.1 | no | RTE only |

The harness variant `precise-dp` is `slangc -fp-mode precise
-denorm-mode-fp32 preserve` plus the RTE patch. `precise` is RTE only, as
shipped up to library 0.8.0.

## Bits

### Suite against the CPU reference

`compare --variants precise,precise-dp`, raw output
[here](2026-11-30-round10-dp-compare.md).

On AMD, every row the rules call exact is identical in both variants. The
rows that differ between the variants are all inputs the library treats as
device-dependent (subnormal operands, hardware math), and every one of them
moves toward the CPU:

| test | lane | precise (RTE) | precise-dp |
|---|---|---|---|
| t_grad/tiny | grad2, grad3 | 64111 and 63406 of 65536 | = |
| t_fbm/tiny | fbm3x8 | 64234/65536 | = |
| t_noisesafe/tiny | plain-float gradient noise, fBm | 63356 and 64254 of 65536 | = |
| t_convert/random | floor | 65421/65536 | = |
| t_denorm/subnormal | x·y, x+y, x−y, floor(x) | 50002–58739 of 65536 | = |
| t_hwmath | hardware a/b | 46528/65536 (≤2 ulp) | = (correctly rounded) |
| b_div_hw | chain of hardware a/b | 50519/65536 | = |
| t_hwmath/bits | hardware sin | 1048/65536 | 1071/65536 |

NVIDIA and lavapipe do not report the feature, so `precise-dp` is not run on
them ("n/a").

### Terrain pipelines on AMD

`depressions --methods 3,4` and `gpudriven --sediment 0.5:8`, with
`--pipeline-variant precise` and `precise-dp`:

| pipeline | 1024² | 4096² |
|---|---|---|
| depressions, host- and GPU-driven, 9 outputs against the CPU | = in both variants | = in both variants |
| erosion with sediment, three steps, host-driven, GPU-driven, compact | = against the CPU and between runs, both variants | = between runs, both variants |

lavapipe, which does not report the feature, also ran the `precise-dp`
depression pipeline at 1024²: identical.

### Self-tests

- C# self-test with `selftest.precise-dp.spv`: YES on AMD and NVIDIA, PASS on
  lavapipe.
- C++ self-test, which now patches DenormPreserve at load time where it is
  reported: YES on AMD (with DenormPreserve) and NVIDIA (without).
- Both minimal examples: bit-identical on both GPUs.

## Speed on AMD

`bench --variants default,precise,precise-dp --rounds 7`, 2^20 threads,
median µs; raw output [here](2026-11-30-round10-dp-bench-amd.md). Only these
kernels changed by more than 1%:

| kernel | precise µs | precise-dp µs | ratio |
|---|---|---|---|
| hardware a/b (64-step chain) | 1086.9 | 3012.8 | 2.77 |
| softDivFast | 12323.8 | 14422.2 | 1.17 |
| softDivNormal | 10658.6 | 12758.3 | 1.20 |
| softDivRcp | 13229.5 | 15592.7 | 1.18 |
| crDivDekker | 26623.6 | 28679.3 | 1.08 |
| rational log | 26184.9 | 27981.2 | 1.07 |
| softAtan2 | 33426.5 | 37431.7 | 1.12 |
| rational pow (vector) | 32295.0 | 34095.3 | 1.06 |

- **Unchanged.** fBm, all noise, softSin, softExp/softExp2, softLog,
  softPow, the det tier and softDivDet: within 0.1%.
- **What gets slower.** The kernels that use the hardware division as an
  estimate. With DenormPreserve the driver expands `a/b` into the IEEE
  division sequence: the ISA gains `v_fma_f32` ×3 and `v_fmac_f32` ×2 per
  division ([ISA scan](2026-11-30-round10-isa-amd.md)).
- **softDivDet.** It needs no hardware division, so it is unaffected (15366
  µs); softDivFast under DenormPreserve takes 14422 µs.
- **Terrain pipelines.** No difference beyond run-to-run noise. Three runs
  of the same erosion configuration varied by up to 20% at 4096².

| erosion ×3, 8 sediment rounds, AMD GPU ms | 1024² GPU-driven | 4096² GPU-driven | 4096² compact |
|---|---|---|---|
| precise, run 1 | 697.5 | 23104 | 23477 |
| precise, run 2 | 725.1 | 20767 | 18654 |
| precise-dp | 744.9 | 19892 | 22486 |

## Multiply-add ties (shaders/madtie.slang)

The kernels were built to reproduce an application's mismatch on AMD:
1–256 terms, straight-line, array or loop, ties in `n − a·b` with
dynamic, literal and push-constant multipliers.

- **Result.** All identical in `precise`, `precise-dp` and with no float
  controls, on all three devices ([raw](2026-11-30-round10-madtie.md)).
- **ISA.** The driver emitted separate `v_mul_f32` and `v_sub_f32` in every
  one of them, and no multiply-add instruction in any `precise` kernel of
  the repository ([ISA scan](2026-11-30-round10-isa-amd.md)).
- **Not reproduced yet.** The kernel shape that makes the driver merge the
  operations is still unknown.

## The application kernel's ISA, and the shapes it suggested

The application's two builds (RTE only, and RTE + DenormPreserve) were
disassembled with `bitexact-check isa --spv`, which now builds the pipeline
layout from the module's own bindings.

**What the ISA shows.** Neither build has any multiply-add instruction.
The RTE-only build differs from the other in three ways:
- `x * 0.5 + 0.5` becomes `(x + 1.0)` with the output modifier `div:2`;
- `|x| + 0` canonicalisations;
- values appended to local arrays at a variable index become a waterfall
  loop of `v_movreld` / `v_movrels` / `v_readfirstlane`.

It also has 26 fewer multiplies by 2^-24 and 49 fewer register-by-register
multiplies.

**The shapes rebuilt here.** `shaders/shapes.slang`, command `shapes`,
[raw](2026-11-30-round10-shapes.md):

| kernel | AMD ISA, RTE only | result, RTE only / + DenormPreserve / no float controls |
|---|---|---|
| `s_remap`: `x*0.5+0.5` (twice), `x*2-1`, `(x+1)*0.25` over all bit patterns below 2^30 and their negatives | `div:2` ×2, gone with DenormPreserve | = on all 2.1·10^9 inputs with normal operands and results, in every variant |
| `s_cells`: 5×5 cell search, candidates appended at `count` | waterfall: `v_movreld` ×48, `v_movrels` ×4, in every variant | = (scattered and close points, two cell sizes) |
| `s_cells_heavy`: five arrays of 28, reads at a variable index in loops that are kept, 32 extra live values | `v_movreld` ×120, `v_movrels` ×10, as in the application kernel | = |

**What this means.**
- The output-modifier rewrite is exact for normal values. A power-of-two
  scaling commutes with rounding.
- The waterfall moves data correctly here, even at the application
  kernel's size.
- Neither shape reproduces the mismatch on its own. The cause is still
  inside the application kernel.
- The rule (DenormPreserve where the device reports it) rests on the
  application kernel's measurement, not on a reproduction.
