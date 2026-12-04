# Round 11, first batch: five probes (2026-12-04)

Each probe has two sets of numbers:

- bit-exactness against a reference ("=" means the same bits);
- time before and after the change.

Devices:

- AMD Radeon(TM) Graphics (26.11.2);
- NVIDIA GeForce RTX 3080 Ti (610.74);
- lavapipe (llvmpipe, LLVM 23.1.5, 256 bits), which flushes subnormals as
  NVIDIA does.

Every new kernel ran on lavapipe and AMD before it ran on the 3080 Ti.

Summary (all five probes bit-identical everywhere):

| probe | AMD | 3080 Ti | recommendation |
|---|---|---|---|
| (a) `fd_init_f` | init kernel −57%, whole BFS −7% (4096²) | init kernel −47%, whole BFS level | adopt |
| (b) edge pruning | Borůvka +0.7 to +2.1% | Borůvka −1.7 to +1.2% | do not adopt |
| (c) lean noise | fBm −24% | fBm −32% | adopt |
| (d) `softDivDetE` | +20% | +23% | do not adopt; `softDivDet` stays |
| (e) 24-bit masks | `softDivNormal` −7% | level | adopt (free) |

Decision: (a), (c) and (e) replace the original functions in 0.10.0 (output
bit-identical); (b) and (d) were removed again. The probe variants and the
`r11` command below are in commit d01ed5f only.

The tables below are copied from the raw output, which is not kept.

Commands (as of d01ed5f):

- `bitexact-check r11 --probes ab --sizes 10,12 --repeats 5 [--device i]`
  ((a) and (b));
- `bitexact-check r11 --probes cd --device i` (GPU benches for (c) and (d));
- `bitexact-check r11 --probes CD` (CPU-only reproductions of (c) and (d));
- `bitexact-check exhaustive --set noiseq,ddete` (all 2^32 inputs);
- `bitexact-check spilltree --edges plain|pa|pa64` (the raw spill tree with
  each pruned edges kernel, host-driven and GPU-driven);
- `bitexact-check isa --modules kernels --variants precise --disasm <dir>`
  ((e), AMD only).

Times are GPU timestamps, median of 5. They are not a benchmark across
devices.

## (a) `fd_init_f`: filtered first frontier of the flat-distance BFS

`fd_init` puts every cell of a flat (an equal-height region with a lower or
map-edge neighbour somewhere) into the first frontier. `fd_init_f` puts in
only the cells that have a source (a lower neighbour or the map edge) and an
equal neighbour, so the frontier can grow. It aggregates them per
workgroup in groupshared memory and makes one global `InterlockedAdd` per
workgroup.

Only `fd_args` and `fd_expand` read the frontier. The number of serial
levels changes only when no cell qualifies (from 1 to 0).

| device | size | dist = CPU BFS | cells in the first frontier, before → after | init kernel ms, before → after | whole BFS ms, before → after |
|---|---|---|---|---|---|
| lavapipe | 1024² | = (both) | 617521 (58.89%) → 6183 (0.59%) | | |
| AMD | 1024² | = (both) | 617521 (58.89%) → 6183 (0.59%) | 1.593 → 0.694 | 15.21 → 13.96 |
| AMD | 4096² | = (both) | 8635350 (51.47%) → 83571 (0.50%) | 26.43 → 11.24 | 334.1 → 309.9 |
| 3080 Ti | 1024² | = (both) | 617521 (58.89%) → 6183 (0.59%) | 0.030 → 0.020 | 10.61 → 11.17 |
| 3080 Ti | 4096² | = (both) | 8635350 (51.47%) → 83571 (0.50%) | 0.518 → 0.273 | 54.98 → 54.94 |

## (b) Pruning the edge atomics of Borůvka

In `bn_edges` each thread proposes `atomicMin64(slot, key)` for both ends of
each cross-basin edge. Pruning skips the atomic when the key cannot win.

- `BX_PRUNE` (flag 8): skip when the high word of the key is above the
  slot's high word (any load is safe: slots only decrease within a round).
- `bn_edges_pa`: the same with a 32-bit relaxed `OpAtomicLoad`.
- `bn_edges_pa64` (`BX_PRUNE64`, flag 16): skip when the key is at or above
  the whole 64-bit slot, read with one 64-bit relaxed `OpAtomicLoad`
  (Device scope). A plain two-word read could tear below the true value and
  skip wrongly, so `GpuWords.atomicLoad64` returns all ones (never skips);
  only the aliased `Atomic<uint64_t>` binding reads the slot.

All variants: W = CPU priority-flood and the basin state = no pruning, on
every device and size. The raw spill tree (`spilltree --edges`) is "=" for
every basin, host-driven and GPU-driven, with each variant on every device. The SPIR-V audit passes,
including the 64-bit `OpAtomicLoad`.

No variant is faster.

| device | size | Borůvka ms: none / plain / pa / pa64 | first-round edges ms: none / plain / pa / pa64 |
|---|---|---|---|
| AMD | 1024² | 32.51 / 32.92 / 32.96 / 33.19 | 1.402 / 1.342 / 1.555 / 1.585 |
| AMD | 4096² | 1215.2 / 1229.1 / 1230.7 / 1223.9 | 30.85 / 28.85 / 33.33 / 33.00 |
| 3080 Ti | 1024² | 2.401 / 2.405 / 2.422 / 2.429 | 0.039 / 0.038 / 0.045 / 0.046 |
| 3080 Ti | 4096² | 53.40 / 52.51 / 52.86 / 52.94 | 0.615 / 0.391 / 0.647 / 0.647 |

## (c) gradNoise3Q / fbm3Q without the dead flushes (`gradNoise3QLean`, `fbm3QLean`)

`gradNoise3Q` flushes subnormals (`ftz`, `lerpz`) after every operation, so
the result is the same on devices that flush and on those that do not. The
lean version keeps only the three flushes of the last lerp level (and the
flushes of the octave sum in `fbm3QLean`). Levels 1 and 2 use plain `+ − ×`.

Why levels 1 and 2 cannot make a subnormal:

- the fade weight `fade5(t)`, t a multiple of 2^-16 in [0, 1), is 0 or at
  least about 2^-44.7;
- `grad3` values are exact multiples of 2^-16;
- a level-1 lerp result is therefore 0 or at least about 2^-61;
- a level-2 difference is 0 or at least 2^-64, a level-2 product at least
  about 2^-108.7, and a level-2 sum 0 or at least 2^-108.7;
- level 3 can reach about 2^-131, so it keeps `lerpz`.

A difference that is exactly 0 can have the sign −0 instead of +0. That
changes only zeros, and the final `ftz` turns −0 into +0.

Bit-exactness, all 2^32 inputs (fx, fy from the input bits, fz hashed, one
input in 8 at an edge value 0, 1, 2 or 0xFFFF; cells and seed hashed):

| where | gradNoise3QLean = gradNoise3Q | fbm3QLean = fbm3Q (2 octaves) | subnormal results inside the lean versions |
|---|---|---|---|
| CPU (C#, no flushing) | 0 mismatches | 0 mismatches | 0 |
| lavapipe (`x_noiseq`, against the C# reference of the old version) | 0 | 0 | |
| AMD | 0 | 0 | |
| 3080 Ti | 0 | 0 | |

Time, fbm3Q 8 octaves × 2^20 threads:

| device | fbm3Q µs | fbm3QLean µs |
|---|---|---|
| AMD | 17654 | 13505 (−24%) |
| 3080 Ti | 213 | 144 (−32%) |

## (d) `softDivDetE`: deterministic division from `rcpEstEstrin5`

`softDivDet` takes its quotient estimate from `detRcpSignificand` (a
quadratic, two Newton steps and a residual step in float). `softDivDetE`
computes q0 = n0 × `rcpEstEstrin5`(d0) directly:

- `rcpEstEstrin5`: a degree-5 polynomial in t = m − 1.5, evaluated in
  Estrin form, then one Newton step;
- q = min(bits(q0) − 0x3F000000, 0xFFFFFF), so q × mb is a 24 × 24-bit
  product;
- one integer correction of up to 3 ulp: the number of thresholds 2|r| > mb,
  3mb, 5mb that the remainder crosses;
- the `softDivBits` fallback is still there if 2|r| > mb remains. The
  precise build inlines it (spvstats: one function, 0 calls).

Reproduction on the C# mirror:

| test | softDivDetE | softDivDet (now) |
|---|---|---|
| 1/m error over all 2^23 significands, 0 / 1 / 2 ulp | 5137419 / 3220053 / 31136 | 4834304 / 3472997 / 81307 |
| extreme pairs (fa = fb, fb ± 1, 0, 0x7FFFFF for every fb), 41943038 | 0 fallbacks, 0 wrong | 0 fallbacks, 0 wrong |
| random normal pairs (exponents −63..64), 4999936 | 0 fallbacks, 0 wrong | 0 fallbacks, 0 wrong |
| worst divisor 0x7F9F66 × every dividend significand (two exponents), 16777216 | 0 fallbacks, 0 wrong | |
| all 2^32 inputs of the `x_ddet` mapping, both operand orders | 0 fallbacks, 0 wrong | 0 fallbacks, 0 wrong |

Correction steps 0 / 1 / 2 / 3 ulp: worst divisor 0 / 3769962 / 11315504 /
1691750; all 2^32 inputs 3468592142 / 2731481366 / 141698274 / 318594.

GPU, all 2^32 inputs (`x_ddete`): 0 mismatches and 0 "still off after the
step" on lavapipe, AMD and the 3080 Ti.

Time, 64 dependent divisions × 2^20 threads:

| device | softDivDet µs | softDivDetE µs | softDivNormal µs | softDivNormalM µs |
|---|---|---|---|---|
| AMD | 15313 | 18374 (+20%) | 10624 | 9918 (−7%) |
| 3080 Ti | 523 | 644 (+23%) | 479 | 478 (0%) |

`softDivDetE` is slower on both GPUs. The new estimate is more accurate, but the
fast path in the AMD ISA is about 64 instructions against about 45 for
`softDivDet`: the Estrin polynomial and the Newton step cost about as much
as the old quadratic plus two steps, and the three-threshold correction on
|r| (sign handling, three compares, two selects) costs more than the old
±1 step. The old path has two `v_mul_lo_u32` (quarter rate) and the new one
none, which does not make up for it.

`softDivNormalM` is `softDivNormal` with both factors of q × mb masked to 24
bits; see (e).

## (e) AMD: 24-bit multiplies (`v_mul_u32_u24`)

Driver ISA through `VK_AMD_shader_info`, precise build. Counts are for the
whole kernel; four `v_mul_lo_u32` in every kernel are the pcg hash of the
inputs.

| kernel | `v_mul_u32_u24` | `v_mul_lo_u32` | in the division loop |
|---|---|---|---|
| b_div_normal | 0 | 6 | q × mb and d × m: both `v_mul_lo_u32` |
| b_div_normal_m | 1 | 5 | q × mb: `v_mul_u32_u24`; d × m: `v_mul_lo_u32` |
| b_div_det | 0 | 6 | q × mb and d × m: both `v_mul_lo_u32` |
| b_div_det_e | 1 | 4 | q × mb: `v_mul_u32_u24`; correction by shifts and selects |
| b_div_fast | 0 | 6 | both `v_mul_lo_u32` |

In `softDivNormal` the estimate is clamped to 0xFFFFFF and mb = fb | 2^23 <
2^24, but the compiler does not see that mb fits in 24 bits. With `& 0xFFFFFF`
on both factors it uses `v_mul_u32_u24` (full rate), and the loop is 7%
faster. The correction d × m with d in {−1, 0, 1} is still a
`v_mul_lo_u32`; a select would remove it. On the 3080 Ti the mask makes no
difference in time.

## Regressions on the same build (lavapipe)

`basinlib --sizes 10`, `basinext --sizes 6,9`, `slangcpu` and
`depressions --sizes 10 --basins` all exit 0. `audit`: all verdicts as
expected, including the new row for the round 11 kernels.
