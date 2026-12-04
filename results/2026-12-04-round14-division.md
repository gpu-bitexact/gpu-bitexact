# Round 14: division without hardware division in the default path (2026-12-04)

Round 13 found that the RTX 5070 Ti's driver 616.64 stops the process while
building a pipeline: it is enough for an fp32 `a / b` to be inlined into an
entry point that declares RoundingModeRTE. This round:
- maps the bug against a second driver;
- checks the application's world-generation shaders;
- removes hardware division from `softDivFast` and `softDivNormal`
  (library 0.13.0).

## The driver bug, 616.64 against 621.47

The second machine's 5070 Ti was updated to 621.47 (WHQL, 2026-12-01). The
crashes measured on 616.64 in round 13 were repeated on the new driver. Each
check creates the pipeline only, plus a dispatch of zero work groups, so no
invocation runs. Each entry point runs in its own process.

| what | 616.64 | 621.47 |
|---|---|---|
| minimal shader, `a / b` in the entry point, RoundingModeRTE declared | **stops the process (0x80000003)** | builds |
| the same without RoundingModeRTE; the division in a DontInline function; sqrt; `a * b + c` | builds | builds |
| library 0.12.0, precise modules, 173 entry points | **28 stop the process**, every one with an inlined division | all build |
| library 0.13.0, precise modules, 176 entry points | not run | all build |
| an application's world-generation shaders (precise + `BX_AUDIT`), 114 entry points | not run | all build |

So the bug is fixed in 621.47, and the 616 series is affected. 610 was not
tested on Blackwell; the RTX 3080 Ti (Ampere) builds everything with 610.74.
The minimal shader (slangc `-fp-mode precise`, then RoundingModeRTE 32
added to the entry point):

```slang
[[vk::binding(0, 0)]] RWStructuredBuffer<float> gA;
[[vk::binding(1, 0)]] RWStructuredBuffer<float> gB;
[shader("compute")] [numthreads(64, 1, 1)]
void m_div(uint3 id : SV_DispatchThreadID) { gB[id.x] = gA[id.x] / gA[id.x + 1]; }
```

With 621.47 a standalone program that only creates the device and this one
pipeline also builds it, with the validation layer reporting nothing. The
device reports `shaderRoundingModeRTEFloat32 = 1` on both drivers.

The world-generation shaders are compiled with `BX_AUDIT`. That build keeps
`hwDivEstimate` in a function of its own, so no entry point there has an
inlined division. That is the form that built on 616.64 as well, but these
shaders were not run on 616.64.

### Two entry points that take 200 s to build (621.47)

Two of the 114 world-generation entry points take far longer than the rest
to build on the 5070 Ti with 621.47. Pipeline creation plus a dispatch of
zero work groups, one process each:

| entry point | SPIR-V file | after full inlining | inlined `softDivBits` | build time |
|---|---|---|---|---|
| A (hydrology module) | 3,488,028 bytes | 3419.1 KiB | 476 | 201 s |
| B (same module) | 3,483,720 bytes | 3414.9 KiB | 476 | 200 s |

Three larger entry points of another module (4160 KiB after inlining) build
in about 2 s each, so the build time does not follow the size alone. A and B
were not timed on 616.64 or on other GPUs.

## The fix: an estimate from add, subtract and multiply

`softDivFast` and `softDivNormal` estimate the quotient of the significands.
An exact integer correction then moves the estimate by at most one ulp, and
the exact slow path handles anything further off. So the results do not
depend on the estimate (RULES §4). Until 0.12.0 the estimate was hardware
division, inlined unless `BX_AUDIT` was set. In 0.13.0 it is
`divEstimate<3>`:
- the degree-2 reciprocal seed of `bx_detmath`;
- one Newton step, `y·(2 − d·y)`;
- `q = n·y`;
- one residual step, `q + y·(n − d·q)`.

These are only add, sub and mul on normal numbers in [2^-26, 4), so the
estimate is itself bit-exact on every device. `softDivDet` (round 8) uses
the same scheme with two Newton steps (`BX_DIV_EST=2`). The previous
functions remain as `softDivFastHw` and `softDivNormalHw`.

Distance of the estimate from the correctly rounded quotient. CPU, every
divisor significand × 256 hashed dividends, 2^31 pairs (`bitexact-check
divest`):

| estimate | 0 ulp | 1 ulp | 2 ulp (slow path) |
|---|---|---|---|
| EST 2: seed + 2 Newton + residual | 1,850,808,010 | 296,675,638 | 0 |
| EST 3: seed + 1 Newton + residual | 1,606,835,622 | 540,647,576 | 450 |

## Bits

All 2^32 inputs as dividend and as divisor, the other operand hashed,
against the exact C# division. 0 mismatches on every device:

| check | lavapipe | AMD iGPU | Intel iGPU | RTX 5070 Ti (621.47) | RTX 3080 Ti |
|---|---|---|---|---|---|
| `x_fast`: softDivFast ×2, softSqrtFast | 0 | 0 | 0 | 0 | 0 |
| `x_divn`: softDivNormal ×2, softDivRcp ×2 | 0 | 0 | 0 | 0 | 0 |
| `x_ddet`: softDivDet ×2, softDivNormalDet | 0 | 0 | 0 | 0 | 0 |
| `x_fasthw`: softDivFastHw ×2, softDivNormalHw | 0 | 0 | 0 | 0 | 0 |
| erosion 1024² × 10 against the CPU | = | = | = | = | = |

Also run:
- `probe` (lavapipe, AMD, Intel): all PASS;
- `depressions --basins` at 1024² (lavapipe, AMD, Intel): all `=`;
- `slangcpu` (clang, MSVC and contracting clang builds of the CPU
  library): `=` for every division kernel;
- the SPIR-V audit: every verdict as expected.

Times the estimate missed by more than one ulp and the exact slow path ran,
per 2^32 inputs (dividend lane / divisor lane):

| estimate | lavapipe | AMD | Intel | RTX 5070 Ti | RTX 3080 Ti |
|---|---|---|---|---|---|
| EST 3 (softDivFast, 0.13.0) | 659 / 624 | 659 / 624 | 659 / 624 | 659 / 624 | 659 / 624 |
| EST 2 (softDivDet) | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| hardware (softDivFastHw, 0.12.0) | 0 / 0 | 1,522,557 / 1,521,935 | 1,689,817 / 1,689,052 | 0 / 0 | 0 / 0 |

The EST 3 counts are the same on every device, because the estimate itself
is bit-exact.

## Cost

`bitexact-check divbench`: 2^20 threads × 64 chained divisions, GPU
timestamps, median of 7, µs. Lower is better.

| kernel | AMD iGPU | RTX 5070 Ti (621.47) | RTX 3080 Ti |
|---|---|---|---|
| hardware `a / b` (not exact) | 1084.8 | 55.1 | 91.4 |
| softDivFastHw (0.12.0 softDivFast, inlined) | 12303.1 | 183.7 | 337.4 |
| softDivFastHw in the audit build (a DontInline call) | 12318.6 | 514.9 | 846.7 |
| **softDivFast (EST 3)** | 14640.6 | 173.2 | 296.8 |
| softDivDet (EST 2) | 15336.9 | 179.8 | 303.3 |
| softDivNormalHw (0.12.0 softDivNormal) | 9940.2 | 162.8 | 285.8 |
| softDivNormalHw in the audit build | 9950.7 | 244.4 | 447.5 |
| **softDivNormal (EST 3)** | 12261.6 | 156.4 | 258.3 |
| softDivNormalDet (EST 2) | 12971.2 | 164.6 | 265.2 |

- **NVIDIA.** EST 3 is faster than the inlined hardware estimate: 4–6% on the 5070 Ti and 10–12% on the 3080 Ti. It
  is 1.6–3.0 times faster than the DontInline call that `BX_AUDIT` builds
  use: those builds paid for a real call in every division.
- **AMD iGPU.** Its hardware division is cheap, so EST 3 is 19–23% slower
  than the inlined hardware estimate. The call costs nothing there.
- **EST 2 against EST 3.** EST 3 is faster on every device measured: 5–6%
  on AMD, 4–5% on the 5070 Ti and 2–3% on the 3080 Ti.
- **Audit builds.** The new default calls no hardware estimate, so it is the
  same code with or without `BX_AUDIT`. Its divisions no longer add real
  calls to an entry point. Real calls are what an application kernel hung
  on, on the RTX 3080 Ti (44 DontInline functions, 183 calls; RULES §13).
