# Round 15: less inlined code in the soft divisions (2026-12-04)

Library 0.13.1. Output bit-identical to 0.13.0. A review of round 14
pointed out two things:
- `softDivFast` called the exact slow path (`softDivBits`, a long division)
  from three early returns, so each call site inlined three copies of it;
- `softDivNormal`'s slow path may be unreachable once the estimate is
  bit-exact.

Applications had reported that pipeline build time grows faster than
linearly with the amount of code actually inlined, so the build time of the
largest kernels is the number that matters here.

## Changes

- **`softDivFast`.** The special-operand test, the result-range test and
  the "estimate too far off" test now set flags, and the function calls
  `softDivBits` once, at the end. The fast path computes the same bits as
  before. The candidate is clamped to 24 bits and the remainder product
  masked, as in `softDivNormal`, so AMD can use `v_mul_u32_u24`.
- **`softDivNormal`.** No slow path. Two configurations were measured:
  - EST 2 (seed + two Newton steps + residual) with one correction step;
  - EST 3 (seed + one Newton step + residual) with two correction steps.

  The default is EST 2 with one step (`BX_DIVN_EST=2`). The hardware-
  estimate versions (`softDivNormalHw`, `softDivRcp`) keep their slow
  path.

## Is the slow path of softDivNormal reachable?

On the CPU (`bitexact-check divest`), the estimates are bit-exact, so these
counts hold on every device. Every divisor significand (2^23) × 512 hashed
dividend significands gives 2^32 pairs. Distance of the clamped candidate
from the correctly rounded significand:

| estimate | 0 ulp | 1 ulp | 2 ulp | more |
|---|---|---|---|---|
| EST 2 | 3,701,625,394 | 593,341,902 | 0 | 0 |
| EST 3 | 3,213,686,679 | 1,081,279,736 | 881 | 0 |

So neither EST 2 with one step nor EST 3 with two steps ever needed the slow
path in this sample. This is a measurement over 2^32 of the 2^46 significand
pairs, not a proof.

On the GPUs, `x_divn2` runs both configurations without the slow path on
all 2^32 inputs, as dividend and as divisor; any input that needed the slow
path would be a mismatch. The result was 0 mismatches on lavapipe, the
Intel iGPU and the RTX 5070 Ti (621.47).

## The clamp at an estimate of 2.0

The correctly rounded quotient significand is at most 2^24 − 1. The clamp
changes the candidate only when the estimate is 2.0 or more. `divest
--clamp` counts those cases:

| operand pairs | pairs | softDivFast (EST 3, 1 step): estimate ≥ 2.0 | softDivNormal EST 2 + 1 step | softDivNormal EST 3 + 2 steps |
|---|---|---|---|---|
| the exhaustive kernels' pairs that take the fast path | 6,342,090,376 | 0 | 0 | 0 |
| every divisor significand, with the dividends of its 16 largest quotients | 134,217,848 | 0 | 0 | 0 |

So the bit-exact estimates never reach 2.0, even at the top of the binade,
and the clamp changes no result of the default functions. It matters only
for the hardware estimate (`softDivFastHw`, `softDivNormalHw`), which
shares the code. There an estimate of 2.0 is clamped to 2^24 − 1, within
the one correction step.

That case cannot be counted on the CPU, because the hardware estimate is
device-dependent. `x_fasthw`, all 2^32 inputs, gave 0 mismatches on every
device. softDivFast's estimate is further off than one step for 1,283
exhaustive pairs and 199 boundary pairs; those take the slow path, as
before.

## Bits

All 2^32 inputs as dividend and as divisor, the other operand hashed,
against the exact C# division:

| check | lavapipe | Intel iGPU | RTX 5070 Ti (621.47) |
|---|---|---|---|
| `x_fast`: softDivFast ×2, softSqrtFast | 0 | 0 | 0 |
| `x_divn`: softDivNormal ×2, softDivRcp ×2 | 0 | 0 | 0 |
| `x_divn2`: softDivNormal EST 2 + 1 / EST 3 + 2, ×2 each | 0 | 0 | 0 |
| `x_ddet`: softDivDet ×2, softDivNormalDet | 0 | 0 | 0 |
| `x_fasthw`: softDivFastHw ×2, softDivNormalHw | 0 | 0 | 0 |

Also:
- softDivFast's slow-path counts are unchanged at 659 / 624 per 2^32 on
  every device;
- `slangcpu` (clang, MSVC and contracting builds of the CPU library) is `=`
  for every division kernel;
- the SPIR-V audit gives every verdict as expected.

## Cost

`divbench`: 2^20 threads (lavapipe 2^16) × 64 chained divisions, median of
7, µs.

| kernel | lavapipe | Intel iGPU | RTX 5070 Ti |
|---|---|---|---|
| softDivFast 0.13.1 | 1039.0 | 3530.8 | 170.7 |
| softDivFast 0.13.0 (round 14) | – | – | 173.2 |
| softDivNormal EST 2 + 1 step (0.13.1 default) | 826.5 | 2310.8 | 121.4 |
| softDivNormal EST 3 + 2 steps | 1010.5 | 2970.7 | 139.1 |
| softDivNormal 0.13.0 (EST 3 + 1 step + slow path, round 14) | – | – | 156.4 |
| softDivNormalHw (hardware estimate + slow path) | 810.0 | 3260.6 | 162.6 |

## Pipeline build time

An application's two largest hydrology kernels, compiled with the
application's own shader tool (precise, `BX_AUDIT`):
- before: its own copy of the library (0.9.0);
- after: the same sources with 0.13.1's `bx_softmath` and `bx_detmath`.

`spvstats --compile` on the RTX 5070 Ti (621.47): one untimed warm-up build,
then one timed build with pipeline creation and a dispatch of zero work
groups. The driver's shader caches were off. The runs were interleaved
(before, after, before, after) with nothing else running on the card or
the CPU slot.

| kernel | SPIR-V before → after | after full inlining | inlined `softDivBits` | build time before → after |
|---|---|---|---|---|
| A | 3,488,028 → 2,335,152 bytes | 3419.1 → 2280.5 KiB | 476 → 160 | 99.42 → 33.70 s |
| B | 3,483,720 → 2,330,844 bytes | 3414.9 → 2276.4 KiB | 476 → 160 | 101.39 → 33.87 s |

So the build is about 3 times faster with 1.5 times less code, the same
superlinear growth the applications had reported. An earlier run, with a
CPU-heavy job on the same machine, gave 123.9 / 111.4 s before and
37.7 / 36.1 s after.

Round 14 reported "about 200 s". That was the process's wall time, which
includes the warm-up build: 200.3 / 203.1 s before and 68.2 / 68.6 s after
in this run.

In the same build, the application's three valley kernels fell from 4160 to
2705 KiB after full inlining, with `softDivBits` copies going from 546 to
182. They fell below the application's own size limit, so its exemption
for them can go.
