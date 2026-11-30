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
1.3 and 1.4, slangc 2026.17. Since round 2 also Mesa lavapipe 26.3.1 (CPU,
LLVM 23.1.5) as a third reference. It does not fuse a*b+c even without
NoContraction (it does rewrite some other float expressions there: value
noise drifts in `default`). It is a CPU implementation, not a third GPU
vendor, so agreeing with it is not cross-vendor evidence.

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
| `softDivFastBits` | significands as floats in [1, 2) / [1, 4); hardware `/` gives an estimate whose bits are the candidate; exact remainder `num·2^23 − q·mb` in wrapping 32-bit arithmetic; one one-ulp correction; anything else (specials, subnormal operand or result, estimate still off) falls back to `softDivBits` | identical to `softDivBits`, i.e. correctly rounded | identical for **all 2^32 dividends** and **all 2^32 divisors** (the other operand hashed) on both GPUs |
| `softSqrtFastBits` | same scheme with `sqrt` on a radicand in [1, 4) and the exact test −s < N − s² ≤ s | identical to `softSqrtBits` | identical for **all 2^32 inputs** on both GPUs |
| `softDivNormalBits` | `softDivFast` without the range tests, for callers that guarantee normal operands and a normal quotient (`divInContract`); the rare estimate that is still off keeps the exact slow path | correctly rounded within the contract; outside it unspecified but still device-independent | identical to `softDivBits` wherever the contract holds, for **all 2^32 dividends** and **all 2^32 divisors** on both GPUs |
| `softDivRcpBits` | the same with the estimate `n · (1/d)` from the hardware reciprocal and two correction steps | as above | as above |
| `softExp` | fdlibm-style x = n·ln2 + r with two-part ln 2, Taylor degree 7, 2^n on the exponent bits; below 2^-126 → +0 | ≤1 ulp on [-87, 88] | identical for **all 2^32 inputs** |
| `softLog`, `softLog2` | integer split into 2^k·(1+f), fdlibm/FreeBSD `logf` polynomial in s = f/(2+f) with `softDivFast` | ≤1 ulp over all normal inputs (log) | identical for **all 2^32 inputs** (log) |
| `softAtan`, `softAtan2` | Cephes `atanf` reduction (uses `softDivFast`) and polynomial; C99 special cases for zeros and infinities; signs set on the bits | ≤3 ulp (atan2, exponents ±20) | identical for 2^32 pairs (every bit pattern as y, x hashed) |
| `softPow` | 2^(y·log2\|x\|) with C99 special cases (negative x with integer y, zeros, infinities) | ≤9 ulp for x ∈ [0.5, 2], y ∈ [-8, 8]; ≤42 ulp for x ∈ [1e-3, 1e3], y ∈ [-4, 4]; error grows with \|y·log2 x\| | identical for 2^32 pairs |

**Why integers for div and sqrt.** A correct rounding decision needs the exact
remainder. Computing it in floats needs a guaranteed single-rounding FMA, which
Vulkan does not promise (§1), and an "approximate, then correct" scheme would
still start from a vendor-specific approximation whose error bound we would
have to trust. Integer arithmetic is exact everywhere, so the result is
independent of the device, of NoContraction, of denormal mode: `softDivBits`
and `softSqrtBits` matched even in the `default` variant. The price is speed.

**The fast hybrid.** `softDivFast` and `softSqrtFast` do use the hardware, but
only for an estimate on operands in [1, 2) (or [1, 4)), where every device is
inside the spec's error bound, and then decide the rounding with an exact
integer remainder. The output is the correctly rounded value no matter which
estimate the device produced, so it is bit-exact everywhere. The candidate
significand is read straight from the estimate's bits, one exact one-ulp
correction is applied, and anything still off goes to the slow path. An
estimate up to about 256 ulp off is detected that way; a device worse than
that would be far outside the spec (2.5 ulp for division). [measured] over all
2^32 dividends and all 2^32 divisors: the estimate needed the slow path for
0.07% of divisions on NVIDIA and 0.04% on AMD (sqrt: never). Exact ties need
no handling: a quotient or square root of 24-bit significands is never exactly
halfway between two floats. These are the versions to use; the slow integer
ones remain as the reference and fallback.

The target of round 2 was at most 5× the hardware instruction. Not reached:
division costs 8× on NVIDIA and 11× on AMD, sqrt 6× / 10×. The remaining
cost is the fast path itself (unpacking, the remainder, the correction and
repacking around one hardware instruction), not the fallback: stubbing the
fallback out changed nothing. Against a hardware division that is
itself correctly rounded (AMD with DenormPreserve, 2.8× the default
division), `softDivFast` is about 4×.

**Round 3: where the time goes, and the floor.** [measured] Dependent
64-step chains, precise, API 1.4, cost relative to hardware `a / (q + b)`:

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

- Only rearranging bits around one hardware division (unpack the exponent
  and significand, repack sign, exponent and significand: no remainder at
  all) already costs ×2.6 on NVIDIA and ×3.2 on AMD. The hardware division
  only has to be within 2.5 ulp, so drivers emit a short sequence; anything
  exact needs at least that estimate, an exact residual, a comparison and
  the repacking.
- The exact integer residual (one 32 × 32-bit multiply, a subtraction, one
  correction) brings the floor to ×4.9 on NVIDIA and ×7.7 on AMD without any range
  test or fallback. On AMD RDNA the 32-bit integer multiply is a quarter-rate
  instruction, which is why AMD is further from the target; clamping the
  candidate to 24 bits so a 24-bit multiply could be used did not help.
- Dropping the range tests (`softDivNormal`) saves 8–13%; the reciprocal
  estimate is slower than the division estimate on both GPUs (it needs a
  second correction step).
- A float-only residual (Dekker's error-free product with Veltkamp
  splitting, no FMA, one correction) runs at ×4.8 on NVIDIA and ×8.3 on AMD.
  It is not exact as written (a 2.5-ulp estimate needs up to three
  correction steps, and the exactness of the residual would need a proof for
  every exponent range), so it is only a measurement of the float path.

So ≤5× is out of reach on AMD for any method that computes an exact integer
residual; on NVIDIA the residual alone already sits at the limit, so the
exactness check would have to be free, or the float residual would need a
proof and more correction steps.
Use `softDivNormal` where the operands are known to be normal, `softDivFast`
otherwise, and prefer multiplying by exact constants.

**Why floats for sin and exp2.** Once add, sub, mul and floor are exact (§2),
any function built from them is exact too, so a polynomial is enough. Guards
keep subnormals out: |x| < 2^-12 returns x (sin) or 1 (cos); |x| < 2^-31
returns 1 (exp2); intermediate products stay normal (verified by the
exhaustive run). These functions **need** `-fp-mode precise`: without it
both GPUs fuse the polynomials and the results drift by 1–8 ulp.

Cost per call relative to the hardware instruction, amortized over 64-step
dependent chains, precise variant, API 1.4 [measured]:

| | NVIDIA 3080 Ti | AMD iGPU |
|---|---|---|
| `softDiv` (integer) vs `/` | ×30.2 | ×40.1 |
| **`softDivFast`** vs `/` | ×7.8 | ×11.3 |
| `softSqrt` (integer) vs `sqrt` | ×31.6 | ×58.8 |
| **`softSqrtFast`** vs `sqrt` | ×6.3 | ×9.9 |
| `softSin` vs `sin` | ×5.8 | ×9.4 |
| `softExp2` vs `exp2` | ×5.4 | ×8.0 |
| `softExp` vs `exp` | ×6.2 | ×8.6 |
| `softLog` vs `log` | ×16.1 | ×25.4 |
| `softAtan2` vs `atan2` | ×3.7 | ×3.5 |
| `softPow` vs `pow` | ×21.9 | ×16.7 |

Prefer multiplying by an exact constant (`x * 0.25`) or restructuring the math
so no division is needed; where a division is needed, `softDivFast` is cheap
enough for world generation.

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

- **Fixed-point noise removes the problem by construction.** `gradNoise3Q`,
  `valueNoise3Q` and `fbm3Q` take an integer cell plus a 16-bit fraction, and
  pass every float result through `ftz()`, a flush to +0 decided on the bits
  (`|x| < 2^-126`). A subnormal can then never be an operand of a float op, so
  it does not matter whether the hardware flushes, preserves, or flushes
  sometimes: CPU and every GPU compute the same bits. Octaves double the
  coordinate in integers, so precision does not decay with distance either.
  [measured] identical on both GPUs for random cells over the whole int range
  and for fractions next to the lattice (0..8 and 65527..65535); it agrees with
  the plain float `gradNoise3` (an independent implementation) on 1,048,576 of
  1,048,576 points where both apply. Cost: see REPORT.md (fBm 1.84× on NVIDIA, 1.38× on AMD the
  float fBm).
- `gradNoise3Safe` / `fbm3Safe` are thin float wrappers: they split a float into
  cell + 16-bit fraction. They are exact on every coordinate set we tried,
  including |x| < 2^-20 where the plain float noise is not, but they inherit
  the float input's lost fraction bits far from the origin and truncate the
  fraction to 2^-16. Prefer passing integer world positions directly.
- Plain float noise inputs: keep coordinates either exactly 0 or ≥ 2^-20 in
  magnitude. [measured]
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

## 7. Reductions, scans, sorting

- Sum in a fixed order: a fixed binary tree in shared memory, then a fixed
  order across workgroups, mirrored on the CPU. [measured] 256-element tree
  sums identical on both GPUs. `shaders/primitives.slang` has a multi-level
  version: tree sum of 1,060,921 floats identical to the CPU mirror on both
  GPUs (a plain sequential sum of the same data gives different bits: the
  order is part of the result's definition).
- Prefix sums: a Hillis–Steele scan per 256-element workgroup (fixed steps,
  ping-pong in shared memory), block totals scanned recursively with the same
  kernels, then added. [measured] 1,060,921/1,060,921 elements identical.
  Integer scans are exact in any order.
- Sorting: a stable LSD radix sort (8-bit digits). Counting per tile uses
  integer shared-memory atomics (order-independent), offsets come from an
  integer scan, and the rank of a key inside its tile is **counted** (how
  many earlier keys of the tile have the same digit), never taken from the
  order in which atomics happen to arrive. The output is the unique stable
  order, so it matches any stable CPU sort. [measured] 1,060,921 pairs
  identical, with random keys and with many ties.
- No subgroup arithmetic, no float atomics, no "whichever thread finishes
  first". [measured] `WaveActiveSum` + per-subgroup sums: 65/256 and 50/256
  groups matched a lane-order CPU emulation, and the two GPUs differ (32 vs 64
  lanes).
- Integer atomics are fine when only the final value matters (integer add is
  associative). The flow-accumulation example relies on this: drainage areas
  are integer sums scattered with `InterlockedAdd`, and identical on both GPUs
  and the CPU for every cell of a 4096² map.

## 8. Large coordinates

Far from the origin a float has few fraction bits (at 1e6 the spacing is 1/16,
at 1.6e7 it is 1 or 2). That costs **quality**, not determinism: [measured]
value noise, gradient noise and fBm matched 65,536/65,536 at 1e5, 1e6, 4e6 and
1.6e7 on both GPUs. To keep quality, split coordinates into an integer cell and
a small float offset (e.g. per chunk), and do lattice math in integers.

## 9. Single source: the CPU reference from the same Slang

slangc can compile the Slang library to C++ and to a shared library
(`-target sharedlib`, or `-dump-intermediates` to keep the C++). `shaders/cpu/
bx_cpu.slang` exports the same kernel bodies the GPU runs
(`shaders/lib/bx_kernels.slang`) through one C function; .NET calls it with
`NativeLibrary` and an unmanaged function pointer (`tools/BitExactCheck/
SlangCpu.cs`). Built by `scripts/build-cpu.ps1`. [measured]

- Bit-exact: the slangc → MSVC DLL and a clang `-O2 -ffp-contract=off` build
  match the hand-written C# on every exact test and on the probe digest; for
  functions that exist only in Slang (exp, log, atan2, pow) the DLL matches
  both GPUs on all 2^32 inputs. So one source can serve GPU and CPU.
- The C++ compiler is now part of the trust chain. A clang build with
  `-march=native -ffp-contract=fast` emits 116 FMA instructions and fails
  exactly like the GPU `default` variant (fBm 13% identical, probe digest
  wrong). Required: clang/gcc `-ffp-contract=off`, MSVC without `/fp:fast` or
  `/fp:contract`. The MSVC DLL contains 28 FMA instructions, all inside the C
  runtime's `sinf`/`expf` (so only the hardware-math lanes are affected).
- Undefined behaviour that SPIR-V and C# do not have: signed overflow and left
  shifts of negative numbers are UB in C++. Shared code must do wrapping
  integer math in `uint` (e.g. lattice cell + 1, doubling a fixed-point
  coordinate). Both cases were found and fixed while writing this.
- Speed (one thread, 65,536 fBm evaluations, 8 octaves): hand C# 60.0 ms,
  clang 42.5 ms, slangc/MSVC at `-O2` 157.5 ms. slangc's default MSVC
  build (no `-O`) was 12× slower than C#; always pass `-O2`.
- Costs: a native build per platform, and a C++ toolchain at build time. A
  managed hand port remains useful as an independent second implementation:
  it agrees everywhere so far, and a slangc bug that hit the GPU and CPU
  outputs alike would show up only as a disagreement with it.

Recommendation: generate the CPU path from Slang for new code, keep the C#
mirror for the core noise, and let CI compare GPU, Slang-CPU and C#.

**Headless servers without a GPU.** [measured] The depression pipeline
(fill, flats, labels, receivers, drainage area) on the 4096² map:

| implementation | threads | W / dist / label / receivers / area identical | ms (of which heights) |
|---|---|---|---|
| hand C# (priority-flood, BFS) | 1–16 | (reference) | 7043 |
| Slang CPU (in-place sweeps) | 1 | = / = / = / = / = | 94705 (9650) |
| Slang CPU (in-place sweeps) | 8 | = / = / = / = / = | 21367 (1450) |
| Slang CPU (in-place sweeps) | 16 | = / = / = / = / = | 16628 (894) |
| lavapipe running the GPU kernels | 16 (llvmpipe) | = / = / = / = / = | 79148 wall (78936 device) |

Recommendation: on a server without a GPU, run pointwise and float-heavy work whose rounding must match (noise, erosion) through the Slang CPU build or the C# mirror on all cores. For the global fixed points use the best sequential algorithm (priority-flood, breadth-first search, topological accumulation): the result is defined independently of the algorithm, so it is the same bits, and here it was the fastest. Keep lavapipe for CI and as a reference: it runs the identical SPIR-V, but was about 5× slower than the Slang CPU build.

## 10. Iterative algorithms: compute a fixed point, not a schedule

A parallel iteration is reproducible if its result does not depend on the
order of the updates. That holds whenever the algorithm is the unique fixed
point of a monotone operator built from exact operations, because then every
schedule that runs to convergence (Jacobi, in-place Gauss–Seidel, tiles in
shared memory, chunks in any order, any number of threads) lands on the same
values. `shaders/lib/bx_terrain.slang` uses four:

| step | update | why the fixed point is unique |
|---|---|---|
| depression fill | W(c) = max(h(c), min over neighbours W(n)); map edge W = h; start at +inf | W only decreases and stays ≥ the minimal filled surface F; a cell above F would need a path of cells above F to the edge, where W = h ≤ F (proof in REPORT.md R3.1) |
| flat distance | 0 at cells with a lower neighbour or on the edge, else min(d(n) + 1) over equal-height neighbours | breadth-first distance; values are lengths of real paths, so they only decrease towards it |
| flat label | min(label(n)) over equal-height neighbours, start at the own index | the smallest index in the component |
| drainage area | A(c) = 1 + Σ A(d) over donors d | the receiver graph is a forest, so the linear system has one solution; values only increase towards it |

Heights are compared as order-preserving integer keys (`hkey`), so `min` and
`max` are exact and −0 < +0 is defined (SPIR-V `FMin`/`FMax` leave signed
zeros to the implementation). [measured] 1024² and 4096² fBm maps: filled
surface, flat distances, labels, receivers, outlets, D8 roots, per-lake
statistics and drainage area identical on NVIDIA, AMD and lavapipe to a CPU
reference that uses **different algorithms** (priority-flood, breadth-first
search, sequential topological accumulation); the Slang CPU build running
in-place sweeps on 1, 8 and 16 threads (different numbers of sweeps each time) gives the same bits.

Where the algorithm is not a fixed point, fix the schedule instead. The
implicit stream-power step (Braun & Willett 2013; `e_*` in
`shaders/terrain.slang`) gives every cell an affine map h' = a + b·h'(receiver);
the maps are composed in synchronous pointer-jumping rounds, so which values
are multiplied and added, and in which order, is determined by the receiver
tree alone. The CPU mirror runs the same rounds. sqrt(A) and the divisions
use the exact software versions. [measured] 1024² × 10 steps and 4096² × 3 steps: heights and drainage area identical on NVIDIA, AMD, lavapipe (1024²) and the C# mirror after every run; 12 composition rounds per step.

## 11. Chunks, margins and infinite worlds

Split the work by the reach of each step's dependencies:

- **Pointwise** (fixed-point noise, any function of the global integer cell):
  margin 0. A chunk computes exactly the cells it owns from their global
  coordinates. [measured] the chunked pipeline below computes its heights
  per chunk and matches the whole map.
- **Stencils** (D8 receivers, slopes, an explicit erosion step): margin =
  stencil radius × number of steps; receivers need 1 cell of W and dist.
  Proof: a cell's output reads only inputs within that radius, the operations
  are deterministic, so identical inputs give identical bits.
- **Global fixed points** (fill, flats, labels, drainage area): no finite
  margin is enough for a one-shot chunk computation. A river's area at the
  mouth depends on its source; a lake's level depends on a spill point
  anywhere along its rim. [measured] on the 4096² map the largest lake has
  1,597,243 cells and the largest drainage area 4,753,706 cells.
  What works instead is a halo of **one** cell and repetition: process chunks
  in any order, each until it is stable with its current halo, and sweep until
  no chunk changes. By §10 the result is the whole-map fixed point.
  [measured] 1024² map in chunks of 128², 256², 512² and 1024², in row,
  reverse, column and random order: W, flat distances, labels, receivers and
  drainage area identical to the whole map on every device; 2–8 fill sweeps over the chunks.

For an unbounded world this means the hydrology cannot be finalized from a
bounded neighbourhood. Make the dependency bounded by definition: partition
the world into fixed hydrological regions (a function of the world seed, not
of what is loaded), treat region borders as outlets, and run the chunked
iteration within a region. Every machine then computes the same region from
the same inputs, in whatever order its chunks arrive.

## 12. Trust, but check at run time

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
- `tools/SelfTest` prints this verdict for every Vulkan device of a machine
  (hardware devices that pass, software devices, failures with the reason).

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
- O. Planchon, F. Darboux, *A fast, simple and versatile algorithm to fill the
  depressions of digital elevation models*, Catena 46, 2001 (the iterative fill).
- R. Barnes, C. Lehman, D. Mulla, *Priority-flood: An optimal
  depression-filling and watershed-labeling algorithm for digital elevation
  models*, Computers & Geosciences 62, 2014 (the CPU reference).
- J. Braun, S. D. Willett, *A very efficient O(n), implicit and parallel method
  to solve the stream power equation governing fluvial incision and landscape
  evolution*, Geomorphology 180–181, 2013 (the erosion step).
- FastFlow, Pacific Graphics 2024 (pointer-jumping flow accumulation).
