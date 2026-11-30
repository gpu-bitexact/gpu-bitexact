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
