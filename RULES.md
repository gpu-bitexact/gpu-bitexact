# Rules for bit-exact GPU compute

These rules let a Vulkan compute shader written in Slang produce **the same bits
as a CPU reference and as every other GPU**. Each rule says what to do, why, and
what backs it: **[measured]** means this repository measured it (see
[REPORT.md](REPORT.md) and `results/`), **[spec]** means the Vulkan
specification, appendix "SPIR-V Environment", section *Precision and Operation
of SPIR-V Instructions* (docs.vulkan.org, read 2026-11-30), **[reported]** means
another public project reported it and we have not reproduced it.

Devices measured so far: NVIDIA GeForce RTX 3080 Ti (driver 610.74) and AMD
Radeon integrated graphics of a Ryzen 7 7800X3D (driver 26.11.2), Vulkan API
1.3 and 1.4, slangc 2026.17.

## 1. Which operations are exact

| operation | exact across devices? | evidence |
|---|---|---|
| integer add, sub, mul (wrapping), bitwise ops, shifts by < 32, unsigned div/rem | yes | [spec] integer ops are exact; [measured] PCG hashes 65,536/65,536 on both GPUs |
| float add, sub, mul | yes, **if** decorated `NoContraction` and no subnormals are involved | [spec] "Correctly rounded"; [measured] all noise/fBm tests identical |
| `floor`, `ceil`, `trunc`, `round`, `fract` | yes (except subnormal inputs, see §5) | [spec] "Correctly rounded"; [measured] |
| int ↔ float conversions, in range | yes | [spec] conversions are correctly rounded; [measured] 65,536/65,536 |
| comparisons, `select`/`?:`, `abs`, negation, `asuint`/`asfloat` bit casts | yes | bit operations; [spec] bit casts must not flush |
| `a / b` | **no**: up to 2.5 ulp allowed | [spec] 2.5 ulp; [measured] ≤2 ulp, ~30% of samples differ, NVIDIA and AMD differ from each other |
| `sqrt`, `rsqrt` | **no** | [spec] inherited from 2-ulp `inversesqrt`; [measured] all 2^32 inputs: 359M (NVIDIA) and 322M (AMD) differ by 1 ulp |
| `sin`, `cos`, `exp`, `exp2`, `log`, `pow`, … | **no** | [spec] absolute or ulp error bounds only; [measured] differ on both, by up to 2^30 ulp for large arguments |
| `fma()` (GLSL.std.450 Fma) | **no**: may or may not be fused | [spec] "Inherited from OpFMul followed by OpFAdd" |
| signed `%` (OpSRem/OpSMod) with a negative operand | **no** | [spec] poison unless the `maintenance8` feature is enabled; [measured] NVIDIA returns wrong values for negative divisors (21,626/65,536 correct), AMD happened to be right |
| signed `/` (OpSDiv) | yes on both devices measured | [measured] 65,536/65,536 |
| subgroup reductions (`WaveActiveSum`, …) | **no** | order and subgroup size are implementation-defined; [measured] NVIDIA uses 32 lanes, AMD 64; neither matches a fixed-order sum |
| float atomics | **no** | the order of atomic updates is not defined |
| anything with a subnormal operand or result | **device-defined** unless DenormPreserve is used | §5 |

Everything that is not exact can be rebuilt from exact pieces; see §4.

## 2. Compile with `-fp-mode precise`

Without the SPIR-V `NoContraction` decoration a driver may fuse `a*b + c` into
one fused multiply-add (one rounding instead of two) and may also **reorder**
float expressions using associativity and distributivity. [spec] says that
without NoContraction "a + b - a may be implemented as b", and that with it
"operations may not be rearranged".

- Compile with **`slangc -fp-mode precise`**. It puts `NoContraction` on every
  float add, sub and mul in the module, including functions from imported
  modules. [measured] `kernels.precise.spv`: 564 of 564 contractible ops
  decorated.
- Do **not** rely on the `precise` keyword. With slangc 2026.17 and the default
  fp mode, `precise float r = a*b + c;` emits no NoContraction at all.
  [measured] (`fp-mode precise` was first reported to be required by
  jondgoodwin/cone; we confirm it on 2026.17.)
- `-fp-mode fast` produced byte-identical SPIR-V to `-fp-mode default`.
  [measured]
- Check the binary, not the source: `SpirvInfo.Parse(spv).FullyNoContraction`
  (in `src/BitExact`) counts contractible ops without the decoration, and the
  device self-test refuses a module that has any.
- Never depend on a driver's default. [reported] vidiko/vmafx #3311: with the
  same SPIR-V, NVIDIA drivers from 595.71 changed their default fusing when the
  application's API version went from 1.3 to 1.4. [measured] On driver 610.74
  (3080 Ti) and AMD 26.11.2 we saw **no** difference between API 1.3 and 1.4,
  with or without NoContraction. The rule stands anyway: a default can change
  in the next driver.

What happens without it [measured]: both GPUs fuse. Near the origin, value
noise matches the CPU in 74–80% of samples, gradient noise in 23–33%, 8-octave
fBm in 13%. NVIDIA fused `a*b + c*d` but not
the plain `a*b + c`; AMD fused all four forms tested. The two GPUs then also
differ from each other.

Cost [measured]: 8-octave 3D fBm +2.4% (NVIDIA, API 1.3), +0.0% (NVIDIA,
API 1.4), +3.4% (AMD). Polynomial-heavy code pays more: the software sin and
exp2 below are 14–35% slower with NoContraction because they lose their FMAs.

## 3. Write the CPU reference in the same order

The CPU implementation is the source of truth. It must evaluate the same
expressions in the same order with binary32 floats.

- Use explicit parentheses everywhere; keep each expression identical in the
  Slang and C# files (`shaders/lib/*.slang` ↔ `src/BitExact/Cpu/*.cs`).
- **.NET (RyuJIT, x64) does not contract.** [measured] `a*b + c`, `c - a*b` and
  `a*b + c*d` compile to `vmulss` + `vaddss`/`vsubss` at Tier 0, Tier 1 and
  with `DOTNET_TieredCompilation=0`, on a CPU that supports FMA3; the JIT
  output for the whole reference (fBm, gradient noise, soft sin/exp2) contains
  no `vfmadd*` instruction. Runtime check: `bitexact-check fma`. Disassembly:
  `DOTNET_JitDisasm="MulAdd MulSub MulAddMul"` (listings in `results/`). FMA
  appears only through explicit `MathF.FusedMultiplyAdd` / `Fma.*` calls.
  Not yet checked: ARM64, NativeAOT, Mono.
- C/C++ references: compile with `-ffp-contract=off` (GCC/Clang contract by
  default for some targets) and no `-ffast-math`; MSVC with `/fp:precise` and
  without `/fp:contract`.
- Don't use `System.Random` for test inputs (its algorithm is not promised to
  stay the same across .NET versions); `Rng` here is PCG-based.
- Float constants: give them as bit patterns (`asfloat(0x3F22F983u)` /
  `BitConverter.UInt32BitsToSingle`) when they are not short exact decimals,
  so no two compilers can parse a literal differently.
- Float → int: keep the value in range. Out-of-range conversion is undefined
  in SPIR-V and saturates in .NET 9+.
- Integer shifts: keep the count below 32. SPIR-V leaves larger counts
  undefined, C# masks them to 5 bits.

## 4. Software math

`shaders/lib/bx_softmath.slang` (mirror: `src/BitExact/Cpu/SoftMath.cs`).

| function | method | result | GPU vs CPU [measured] |
|---|---|---|---|
| `softDivBits` | 32-bit integer restoring division, 26 quotient bits + sticky, round-to-nearest-even; handles subnormals, ±0, ±inf; NaN → 0x7FC00000 | correctly rounded: matches the CPU's `divss` on 33,555,008 pairs (random bits, typical values, all edge pairs) | identical on both GPUs, all variants |
| `softSqrtBits` | 32-bit integer bit-by-bit square root (the classic fdlibm `e_sqrtf` scheme) | correctly rounded: matches `sqrtss` on **all 2^32 inputs** | identical on both GPUs for **all 2^32 inputs** |
| `softSin`, `softCos` | Cody–Waite reduction by π/2 (3-part constant) + Cephes minimax polynomials, float add/sub/mul/floor only | ≤1 ulp on [-π, π]; absolute error ~1e-13 up to \|x\| = 8192 (up to 42 ulp next to zeros of sin); inaccurate beyond ~2^13, still deterministic | identical for **all 2^32 inputs** (precise variant) |
| `softExp2` | split x = n + f, degree-7 Taylor polynomial for 2^f, exponent added as an integer; results below 2^-126 flushed to +0 by design | ≤1 ulp on [-126, 128) | identical for **all 2^32 inputs** (precise variant) |

**Why integers for div and sqrt.** A correct rounding decision needs the exact
remainder. Computing it in floats needs a guaranteed single-rounding FMA, which
Vulkan does not promise (§1), and an "approximate, then correct" scheme would
still start from a vendor-specific approximation whose error bound we would
have to trust. Integer arithmetic is exact everywhere, so the result is
independent of the device, of NoContraction, of denormal mode: `softDivBits`
and `softSqrtBits` matched even in the `default` variant. The price is speed
(below); a faster hybrid is future work.

**Why floats for sin and exp2.** Once add, sub, mul and floor are exact (§2),
any function built from them is exact too, so a polynomial is enough. Guards
keep subnormals out: |x| < 2^-12 returns x (sin) or 1 (cos); |x| < 2^-31
returns 1 (exp2); intermediate products stay normal (verified by the
exhaustive run). These functions **need** `-fp-mode precise`: without it
both GPUs fuse the polynomials and the results drift by 1–8 ulp.

Cost per call, amortized over 64-step dependent chains [measured]:

| | NVIDIA 3080 Ti | AMD iGPU |
|---|---|---|
| softDiv vs hardware `/` | ×30–35 | ×40 |
| softSqrt vs hardware `sqrt` | ×32–39 | ×59 |
| softSin vs hardware `sin` | ×5.6–5.9 | ×9.4 |
| softExp2 vs hardware `exp2` | ×5.4–5.7 | ×8.0 |

In absolute terms the 3080 Ti still runs roughly 64–74 software divisions per
nanosecond across the whole GPU (4M threads × 64 chained divisions in
3.6–4.2 ms). Fine for world generation that divides a few times per sample; not for inner
loops. Prefer multiplying by an exact constant (`x * 0.25`) or restructuring
the math so no division is needed.

## 5. Subnormals (denormals)

[spec] Unless the shader declares `DenormPreserve` (SPIR-V float controls),
subnormal operands and results "may be flushed to zero", per operation.

[measured]
- NVIDIA 610.74 reports `shaderDenormPreserveFloat32 = false` and flushes
  subnormal results and operands of add/sub/mul. Its `floor` keeps subnormal
  inputs.
- AMD 26.11.2 supports DenormPreserve. Without it, it flushes, including the
  input of `floor` (`floor(-1e-40)` returns -0 instead of -1). With
  `-denorm-mode-fp32 preserve` it matched the CPU on every test, and its
  hardware division even became correctly rounded (at 2.8× the cost).

So DenormPreserve cannot be the cross-vendor answer: the most popular desktop
GPU family does not offer it. The rule is: **never let a subnormal reach float
arithmetic.**

- Noise inputs: keep coordinates either exactly 0 or ≥ 2^-20 in magnitude, or
  better, use fixed-point coordinates (integer world position / 2^k). [measured]
  coordinates on a 2^-16 grid and coordinates with |x| ∈ [2^-20, 2) matched
  65,536/65,536; coordinates with |x| ∈ [2^-70, 2^-20) did not (≈2–3% of
  gradient-noise samples became 0 on both GPUs, where the CPU had a subnormal).
- Both GPUs flushed the same way in our tests (they agreed with each other on
  those samples), but [spec] does not promise that; don't rely on it.
- Software math handles subnormals in integer code (div, sqrt) or avoids them
  with explicit guards (sin, exp2).
- Bit casts, loads and stores never flush [spec], so raw bits pass through.

## 6. Integers

- Hash with integers: PCG (`pcg`, `pcg3d`, `pcg4d`; Jarzynski & Olano, *Hash
  Functions for GPU Rendering*, JCGT 9(3), 2020). Never a float hash such as
  `fract(sin(x) * 43758.5453)`: it depends on `sin`, which is not exact (§1).
- Map hash bits to floats exactly: `float(h >> 8) * 2^-24` (an integer below
  2^24 converts exactly, the multiply is by a power of two).
- Negative modulo/division: use `floorMod` / `floorDiv` (in `bx_hash.slang`),
  which only apply `%` and `/` to non-negative values via `uint`. [measured]
  exact on both GPUs; plain `%` is wrong on NVIDIA for negative divisors.
  (First reported by jondgoodwin/cone for RTX 4060 with periods 3 and 5.)

## 7. Reductions

- Sum in a fixed order: a fixed binary tree in shared memory, then a fixed
  order across workgroups, mirrored on the CPU. [measured] 256-element tree
  sums identical on both GPUs.
- No subgroup arithmetic, no float atomics, no "whichever thread finishes
  first". [measured] `WaveActiveSum` + per-subgroup sums: 65/256 and 50/256
  groups matched a lane-order CPU emulation, and the two GPUs differ (32 vs 64
  lanes).
- Integer atomics are fine when only the final value matters (integer add is
  associative).

## 8. Large coordinates

Far from the origin a float has few fraction bits (at 1e6 the spacing is 1/16,
at 1.6e7 it is 1 or 2). That costs **quality**, not determinism: [measured]
value noise, gradient noise and fBm matched 65,536/65,536 at 1e5, 1e6, 4e6 and
1.6e7 on both GPUs. To keep quality, split coordinates into an integer cell and
a small float offset (e.g. per chunk), and do lattice math in integers.

## 9. Trust, but check at run time

Rules can be broken by a driver update. Ship a self-test:

- `DeviceProbe.Run(device, spirv)` lints the module (all contractible ops must
  carry NoContraction), runs one dispatch over a fixed 64-entry table (FMA
  detectors, far-away fBm, the software math, integer helpers) and compares
  with the CPU bit for bit. The CPU side is pinned by a digest, so a CPU
  reference that drifted (a contracting JIT, a changed constant) fails too.
- If it fails, use the CPU path for anything that must match other machines.
  [measured] passes on both GPUs with `precise`; fails on both with `default`
  (22/64 contraction detectors, 40/64 fBm values). It takes a few ms after the
  pipeline is built. The idea of a start-up probe that rejects untrusted
  devices was [reported] in VMAFx #3302.
- Keep a CPU-vs-GPU comparison test for every shader whose output affects
  shared state (world data, simulation). Purely visual shaders are exempt.

## Sources

- Vulkan specification, appendix *SPIR-V Environment*, *Precision and Operation
  of SPIR-V Instructions* (Evaluation of Expressions; Precision of Individual
  Operations).
- Slang compiler options `-fp-mode`, `-denorm-mode-fp32` (`slangc -h`).
- M. Jarzynski, M. Olano, *Hash Functions for GPU Rendering*, JCGT 9(3), 2020 (PCG hashes).
- K. Perlin, *Improving Noise*, SIGGRAPH 2002 (quintic fade, 12 gradients).
- Cephes Math Library, `sinf.c` (reduction constants, sin/cos polynomials).
- fdlibm `e_sqrtf.c` (bit-by-bit square root scheme).
- jondgoodwin/cone, PRs #208 and #329 and `packages/noise/README.md`
  (Determinism section) [reported]: earlier cross-vendor evidence (RTX 4060 and
  Intel UHD 770), the `precise` keyword and negative-`%` findings.
- wwoosshh/GeulPUv2 PR #253 [reported]: transcendental functions rewritten as
  integer SPIR-V, matching across NVIDIA and Intel.
- vidiko/vmafx #3311 and #3302 [reported]: API-version-dependent fusing on
  NVIDIA ≥ 595.71; start-up device probe.
