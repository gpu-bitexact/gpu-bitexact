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

**Scope.** Everything here is about **Vulkan compute with SPIR-V compiled so
that every float add, sub and mul carries `NoContraction`** (slangc
`-fp-mode precise`, §2). It does not carry over to WebGPU/WGSL: WGSL source
has no per-operation control over contraction or reassociation, and a WebGPU
implementation translates the shader again for its own back end (SPIR-V, MSL,
HLSL/DXIL), so none of the guarantees used below can be stated, and nothing
was measured there. The same goes for OpenGL GLSL, Metal and D3D directly.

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
| `OpFmaKHR` (`VK_KHR_shader_fma`, feature `shaderFmaFloat32`) | yes, **where the feature exists**: one rounding | the extension exists to provide a fused multiply-add with a single rounding (we did not find a precision table entry to cite); [measured] NVIDIA 610.74: identical to the CPU's `MathF.FusedMultiplyAdd` for all 2^32 values of one operand (two operand layouts, normal operands and results); not exposed by AMD 26.11.2 or lavapipe 26.3.1. Not used by the library (§4, "second generation") |
| integer atomic min/max/add (32 and 64 bit) | yes: the final value does not depend on the order | min, max, add are commutative and associative on integers; 64-bit needs `shaderInt64` and `shaderBufferInt64Atomics` ([measured] present on NVIDIA, AMD and lavapipe) |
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
- **Declare `RoundingModeRTE 32`** on every entry point
  (`scripts/Add-SpirvRte.ps1`; slangc has no option for it, so
  `scripts/build-shaders.ps1` patches its output). The audit rejects a module
  without it, and the self-test rejects a device without
  `shaderRoundingModeRTEFloat32`. Every device seen so far has it.
  - Why [measured, Radeon 880M, 25.12.1, LLPC]: with no float-controls
    execution mode, the probe gets one softExp2 value wrong, for input
    x = 0.49999997. In the self-test's breakdown of that value, `floor(x + 0.5)`
    is right as a float (1.0, the RTE sum), and so are `f` and the
    polynomial. Only `int(floor(x + 0.5))` comes out as 0: the compiler
    evaluated the conversion without rounding `x + 0.5` first.
  - Reproduced on the CPU by computing that integer from the exact sum: of
    the 64 probe entries, exactly this one changes, to exactly the GPU's
    value.
  - Declaring RoundingModeRTE removed it, and so did DenormPreserve,
    FlushToZero, all float controls, or FPFastMathDefault None, each on its
    own: 0 parts differ, the shipped kernel included.
  - RTE is the mode to declare because it states what the library assumes
    and every device has it. NVIDIA reports neither DenormPreserve nor
    FlushToZero, so declaring those would be invalid there.
  - [measured] What declaring it changed on this machine
    (`results/2026-11-30-round7-external.md`):
    - AMD 26.11.2 and lavapipe: no bit.
    - NVIDIA 610.74, the library's exact functions on normal inputs, the
      probe and the depression pipeline: no bit.
    - NVIDIA otherwise switched to stricter arithmetic. Subnormal operands
      and results were kept, although it reports
      `shaderDenormPreserveFloat32 = false`: the `t_denorm` add/sub/mul
      tests and the plain float noise at tiny coordinates now match the
      CPU. Its hardware division `a/b` also became correctly rounded.
    - Those are changes toward the CPU, in places the library already
      treats as device-dependent (§5). Do not rely on them, because NVIDIA
      documents neither.
    - Cost: on NVIDIA, hardware division became 2.75× slower. The software
      divisions that use it as an estimate became 17–26% slower, and softPow
      14% slower. fBm became 9–20% faster. Everything else, and everything
      on AMD, stayed within ±3% (REPORT R7.5).
  - Confirmed on the RX 9070 XT (RDNA4, 26.11.2, LLPC): the same value
    failed, and every float-controls mode fixed it.
  - Self-test v3, which ships RTE, passes on both LLPC devices (880M
    25.12.1, RX 9070 XT 26.11.2); its no-float-controls control still fails
    the same entry (§12).
  - [measured, RTX 5070 Ti, 616.64] With RTE declared, one fp32 `a / b`
    inlined into the entry point crashes the driver's compiler. The process
    exits with 0x80000003 in `vkCreateComputePipelines`; there is no TDR,
    and the card keeps working. The same division compiles without RTE, or
    inside a DontInline function. sqrt is not affected. [measured, round
    14] Driver 621.47 builds every case: the bug is fixed there. The 616
    series is affected; 610 was not tested on Blackwell.
  - So since 0.13.0, `softDivFast` and `softDivNormal` get their estimate
    from add, sub and mul (`BX_DIV_EST`, round 14). The results are the
    same bits, and on NVIDIA the new estimate is 4–12% faster. Do not write
    `a / b` in kernels for such drivers. The `…Hw` versions, `softDivRcp`
    and `crDivDekker` still divide in hardware.
  - Before shipping a module to a new driver, compile it there first:
    `spvstats --compile` creates each entry point's pipeline and dispatches
    zero work groups (results/2026-12-04-round13-remote.md).
- **Also declare `DenormPreserve 32` where the device reports
  `shaderDenormPreserveFloat32`.** Patch it in at load time:
  `SpirvPatch.ForDevice(spirv, device.Info)` (or `AddDenormPreserve`), as
  `DeviceProbe`, both examples and the C++ self-test do. Never declare it on
  a device that does not report it: NVIDIA and lavapipe do not.
  - Why [measured, application kernel, AMD integrated RDNA2, 26.11.2,
    proprietary shader compiler]: a large per-point kernel of an application
    passed the audit and the self-test, yet differed from the CPU in 43% of
    its points, by a few ulps.
    - Every float add, sub and mul carried NoContraction. Flushing
      subnormals on the CPU changed no bit, and RTE was declared.
    - The values equal "integer minus product" with an exact tie not
      rounded to even.
    - The same expression in a small kernel matched for 20,000 inputs, and
      adding outputs changed which steps failed: it depends on the shape of
      the whole kernel.
    - With DenormPreserve 32 declared as well, every point matched.
  - [measured] What the declaration does to this repository's kernels on the
    same AMD driver (`results/2026-11-30-round10-denorm-preserve.md`):
    - No bit changes in any exact test, nor in the depression and erosion
      pipelines (with sediment, host- and GPU-driven, 1024² and 4096²).
    - Results move toward the CPU where the library already calls them
      device-dependent (§5). Subnormal operands are kept and hardware `a/b`
      becomes correctly rounded.
    - Cost: hardware `a/b` 2.8× slower, and the software divisions that use
      it as an estimate (softDivFast, softDivNormal, softDivRcp) 17–20%
      slower. Everything else is level, softDivDet included. The same
      pattern NVIDIA showed under RTE (above).
  - The mechanism is not yet located; round 10 in REPORT.md tracks it. A
    small kernel built to reproduce it here did not: the driver kept the
    multiply and the subtract separate.
  - The audit does not require DenormPreserve, because whether it may be
    declared depends on the device.
- Do **not** compile through slangc's GLSL back end
  (`-emit-spirv-via-glsl`). Even with `-fp-mode precise` its SPIR-V carries
  no NoContraction at all: 0 decorations, against 661 in the direct build
  of the same kernel. Both GPUs then fuse it exactly as with
  `-fp-mode default`. [measured] (`results/2026-11-30-round7-external.md`)
- SPV_KHR_float_controls2 is no extra layer on top of NoContraction:
  `FPFastMathDefault` and NoContraction may not appear together (spirv-val
  rejects the module). Its form of the same guarantee is
  `FPFastMathMode None` on each operation plus `FPFastMathDefault 32 None`.
  [measured] It gave results identical to NoContraction on NVIDIA 610.74,
  AMD 26.11.2 and lavapipe. An invalid module with both was fused by
  NVIDIA.
- Check the binary, not the source, with the **whitelist audit**
  `SpirvAudit.Run(spv)` (`src/BitExact/SpirvAudit.cs`). Every instruction that
  produces a float in a function reachable from the entry points must be on a
  short list that Vulkan defines exactly (constants, loads, data movement,
  conversions from integers, bit casts, negation, select/phi, and
  `OpFAdd`/`OpFSub`/`OpFMul`/`OpVectorTimesScalar` **with** NoContraction);
  GLSL.std.450 is limited to the exact ones (floor, ceil, trunc, round, fract,
  abs, sign, integer min/max/clamp, find-bit). Reported: anything else that
  makes floats (`OpFDiv`, `OpFRem`/`OpFMod`, matrix and dot products,
  `OpFConvert`, `Fma`/`OpFmaKHR`, `FMix`, `SmoothStep`, `FMin`/`FMax`/`FClamp`,
  `Sqrt`, `InverseSqrt`, all transcendentals, `Length`/`Normalize`/...),
  `OpSRem`/`OpSMod`, subgroup and group operations, float atomics, the
  `RelaxedPrecision` decoration, `FPFastMathMode` (decoration 40) with any flag,
  and the `FPFastMathDefault` execution mode (6028) with flags. Exemptions are
  per function: the library's two hardware estimates (`hwDivEstimate`,
  `hwSqrtEstimate`, corrected exactly by their callers) may use `OpFDiv` and
  `Sqrt`. Compile with `-DBX_AUDIT` to keep those two out of line so the
  exemption has a function to attach to; without it they are inlined, which
  matters: drivers honour SPIR-V `DontInline`, and a real call made
  `softDivFast` 3.7× slower on NVIDIA [measured]. The device self-test runs
  the audit and refuses a module that fails. [measured] 8 deliberately broken
  shaders (dot, `/`, `%` on floats, `lerp`, `min`/`max` on floats,
  `smoothstep`, `sqrt`, a subgroup sum) and a clean module with injected
  `RelaxedPrecision` or `FPFastMathMode` AllowContract are all rejected; the
  clean module, the same with `FPFastMathMode` None, and every module of this
  repository built with `-DBX_AUDIT` pass (`results/2026-11-30-round4-audit.md`).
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
  Slang and C# files (`slang/*.slang` ↔ `src/BitExact/Cpu/*.cs`).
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

`slang/bx_softmath.slang` (mirror: `src/BitExact/Cpu/SoftMath.cs`).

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
| `softDivDetBits`, `softDivNormalDetBits` | as `softDivFastBits` / `softDivNormalBits`, but no hardware division: the estimate is the detRcp reciprocal (seed + two Newton steps) times n, plus one residual step, all add/sub/mul on normal numbers | identical to `softDivBits` | identical for **all 2^32 dividends** and **all 2^32 divisors** on both GPUs, with the slow path never taken because the estimate was off. On NVIDIA under RTE it is 8% faster than `softDivFast`; on the AMD iGPU it is 25% slower (round 8) |
| `softExp` | fdlibm-style x = n·ln2 + r with two-part ln 2, Taylor degree 7, 2^n on the exponent bits; below 2^-126 → +0 | ≤1 ulp on [-87, 88] | identical for **all 2^32 inputs** |
| `softLog`, `softLog2` | table reduction without division: 2^k·m, m_i from the top 4 bits of m, d = m − m_i exact, r = d·RN(1/m_i), log(m_i) as a (hi, lo) pair, degree-8 log1p(r); log2 as a double-float (Fast2Sum, TwoSum, Dekker product with log2 e). The 16-entry tables are select trees, not arrays (round 5: arrays end up in per-thread memory on NVIDIA); `-DBX_LOG_ARRAY` uses arrays, same bits | ≤1 ulp over **all** positive normal inputs; 99.94% (log) and 99.97% (log2) exact | identical for **all 2^32 inputs** (log), both table forms |
| `softLogRational`, `softLog2Rational` | the round-2 version: fdlibm/FreeBSD `logf` polynomial in s = f/(2+f) with `softDivFast` | ≤1 ulp (log), ≤2 ulp (log2) over all positive normals, 99.3% exact | identical for **all 2^32 inputs** (log) |
| `softAtan`, `softAtan2` | Cephes `atanf` reduction (uses `softDivFast`) and polynomial; C99 special cases for zeros and infinities; signs set on the bits | ≤3 ulp (atan2, exponents ±20) | identical for 2^32 pairs (every bit pattern as y, x hashed) |
| `softPow` | log2\|x\| from the table as a double-float (renormalized before the product), Dekker's exact product with y, 2^(hi + lo); C99 special cases (negative x with integer y, zeros, infinities) | ≤1 ulp for x ∈ [0.5, 2], y ∈ [-8, 8], for x ∈ [1e-3, 1e3], y ∈ [-4, 4] and for x ∈ [e^-80, e^80], y ∈ [-1, 1] | identical for 2^32 pairs |
| `softPowRational` | the round-2 version: 2^(y·log2\|x\|) in single floats | ≤9 / 42 / 84 ulp on the same three ranges; error grows with \|y·log2 x\| | identical for 2^32 pairs |

"Identical for all 2^32 inputs" was measured on the two GPUs of this
machine. On AMD's LLPC compiler the probe found one softExp2 value wrong
until the module declared RoundingModeRTE (§2): `int(floor(x + 0.5))` was
evaluated without rounding `x + 0.5`. The same `int(floor(... + 0.5))` is in
softExp and in the 2^x step of softPow. The declaration covers them all, so
the library code is unchanged.

**Tiers.** Every function in this library is deterministic: given the
input bits, every device that passes the self-test returns the same output
bits. They differ in what those bits are.

| tier | names | result | domain |
|---|---|---|---|
| `cr`: correctly rounded | `softDiv*`, `softSqrt*`, `crDivDekker` | the IEEE round-to-nearest-even value (0.5 ulp), identical to the CPU's `divss` / `sqrtss` | all inputs, including subnormals, zeros, infinities, NaN (→ 0x7FC00000); `softDivNormal` / `softDivRcp` only where `divInContract` holds (normal operands and quotient), unspecified but still deterministic elsewhere |
| `det`: deterministic, not correctly rounded | `detRcp`, `detDiv`, `detSqrt`, `detRsqrt` (`bx_detmath.slang`) | within 2 ulp (`detRcp`, `detRsqrt`) or 3 ulp (`detDiv`, `detSqrt`) of the correctly rounded value, measured over all 2^32 inputs | all inputs, with fixed rules: subnormal inputs count as zero, results below 2^-126 become ±0, NaN → 0x7FC00000, zeros and infinities as in IEEE |
| transcendentals | `softSin`, `softExp`, `softLog`, `softPow`, ... | within the ulp bounds in the table above | as in the table |

A det function must never be mixed with its cr counterpart in data that is
compared across machines: both are deterministic, but they give different
bits. [measured] the det tier is built from + − × only (minimax seed, two
Newton steps, integer exponent) and costs ×4.9–7.2 the hardware instruction
on NVIDIA and ×6.3–10.2 on AMD, which is no cheaper than the cr tier
(`softDivNormal` ×7.0 / ×9.8, `softSqrtFast` ×6.1 / ×9.9); prefer the cr tier,
except `detRcp` where a reciprocal is all that is needed.

**Dekker division (`crDivDekker`), and why it is exact.** q = hardware
estimate of a/b. If |a|, |b| and |q| have exponents in [−60, 60] and q is
not a power of two:

1. Veltkamp's split with 4097 = 2^12 + 1 gives q = qh + ql and b = bh + bl
   with 12-bit halves (no overflow: |4097·q| < 2^73). Dekker's product
   p = RN(q·b), e = ((qh·bh − p) + qh·bl + ql·bh) + ql·bl gives p + e = q·b
   exactly, provided no partial product underflows. q ≈ a/b, so the exponents
   of q and b add up to that of a ± 1 ≥ −61; ql and bl are multiples of
   ulp(q) and ulp(b), so every non-zero partial product is ≥ 2^(−61−46) =
   2^-107, a normal float, also where the device flushes subnormals.
2. If |a − p| ≤ |a|/4 (checked; else fallback), p is within a factor 2 of a,
   so d = a − p is exact (Sterbenz). r = d − e = R(1 + δ), |δ| ≤ 2^-24, where
   R = a − q·b is the true residual.
3. q is correctly rounded iff |R| < h = ulp(q)·|b|/2 (exact: a power of two
   times b; a quotient is never exactly halfway). At most three one-ulp steps
   move q and z (= ±r) by ub = 2h; then q is accepted only if |z| < h(1 − 2^-18)
   and the binade did not change. An accepted q had |R| ≤ 3.5·ub before the
   steps, so all roundings together are below 2^-24·(3.5 + 2.5 + 1.5 + 0.5)·ub
   = 2^-20·h < 2^-18·h. Hence |R_final| < h: correct.
4. Anything else (outside the band, a power of two, a moved binade, a
   rejected q, NaN) goes to the integer `softDivBits`.

So the result is correctly rounded whatever estimate the hardware returned.
[measured] all 2^32 dividends and all 2^32 divisors (other operand hashed):
identical to `softDivBits` on NVIDIA and AMD. It is the only float-residual
division here that is exact, but at ×17.8 / ×23.8 it is slower than
`softDivFast` (×7.9 / ×11.3), so it is not the default.

**Second generation: `VK_KHR_shader_fma`.** Where a device exposes the
extension with `shaderFmaFloat32`, `OpFmaKHR` rounds once, and the classic
FMA algorithms (Markstein division, exact residuals) become available: on the
RTX 3080 Ti a Markstein division with an exact final choice among q − 1, q,
q + 1 is correctly rounded within exponents ±100 and costs ×2.0 [measured].
Only one of the three devices measured has the extension, so this is kept
apart from the library (`shaders/fma.slang`) as the baseline for a future
tier, with the current one as the fallback.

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
  inputs. Once the module declares RoundingModeRTE (§2; now the default) it
  kept subnormals in every test, but this is not a documented guarantee.
- AMD 26.11.2 supports DenormPreserve. Without it, it flushes, including the
  input of `floor` (`floor(-1e-40)` returns -0 instead of -1). With
  `-denorm-mode-fp32 preserve` it matched the CPU on every test, and its
  hardware division even became correctly rounded (at 2.8× the cost).

So DenormPreserve cannot be the cross-vendor answer: the most popular desktop
GPU family does not offer it. The rule is: **never let a subnormal reach float
arithmetic.**

- **Fixed-point noise removes the problem by construction.** `gradNoise3Q`,
  `valueNoise3Q` and `fbm3Q` take an integer cell plus a 16-bit fraction, and
  pass every float result that can be subnormal through `ftz()`, a flush to +0 decided on the bits
  (`|x| < 2^-126`). A subnormal can then never be an operand of a float op, so
  it does not matter whether the hardware flushes, preserves, or flushes
  sometimes: CPU and every GPU compute the same bits. Octaves double the
  coordinate in integers, so precision does not decay with distance either.
  [measured] identical on both GPUs for random cells over the whole int range
  and for fractions next to the lattice (0..8 and 65527..65535); it agrees with
  the plain float `gradNoise3` (an independent implementation) on 1,048,576 of
  1,048,576 points where both apply. Cost: see REPORT.md (fBm 1.84× on NVIDIA, 1.38× on AMD the
  float fBm).
- A flush is needed only where a subnormal can occur. Since 0.10.0
  `gradNoise3Q` flushes at the last lerp level only. An interval argument
  shows that levels 1 and 2 give 0 or at least about 2^-108.7, and all 2^32
  inputs agree with the version that flushes after every operation, on the
  CPU (0 subnormal results), on lavapipe (flushes), on AMD and on NVIDIA.
  [measured] fBm 24% (AMD) and 32% (NVIDIA) faster (REPORT.md, round 11). Drop a flush only with such an
  argument and an exhaustive check on a flushing device.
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

- Fields made only of integers need no float rules at all, but they need
  these: do every product and sum that can overflow in `uint` (signed
  overflow is undefined in C++ builds), floor-divide by powers of two
  without a signed shift (`bxFloorShr`), and write products whose operands
  are below 2^24 as `(a & 0xFFFFFF) * (b & 0xFFFFFF)` (`bxMul24`): AMD then
  uses its full-rate 24-bit multiplier. [measured] `bx_field`: 2^30 inputs
  per kernel identical on lavapipe, AMD and NVIDIA and in C#
  (results/2026-12-04-round12-fields.md).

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
- Skipping an atomic min whose key cannot win is safe when the slot only
  decreases during the pass: any stale read is at or above the true value.
  A 64-bit slot read as two 32-bit loads can tear *below* the true value,
  so compare the whole key only after one 64-bit atomic load
  (`Atomic<uint64_t>.load(MemoryOrder.Relaxed)`), or compare the high word
  alone. [measured] both are bit-identical in Borůvka, and neither is
  faster (results/2026-12-04-round11-probes.md).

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
values. `slang/bx_terrain.slang` uses four:

| step | update | why the fixed point is unique |
|---|---|---|
| depression fill | W(c) = max(h(c), min over neighbours W(n)); map edge W = h; start at +inf | W only decreases and stays ≥ the minimal filled surface F; a cell above F would need a path of cells above F to the edge, where W = h ≤ F (proof in REPORT.md R3.1) |
| flat distance | 0 at cells with a lower neighbour or on the edge, else min(d(n) + 1) over equal-height neighbours | breadth-first distance; values are lengths of real paths, so they only decrease towards it |
| flat label | min(label(n)) over equal-height neighbours, start at the own index | the smallest index in the component |
| drainage area | A(c) = 1 + Σ A(d) over donors d | the receiver graph is a forest, so the linear system has one solution; values only increase towards it |
| flat label, by hooking (`shaders/basins.slang`) | for every equal-height edge, atomic min of the larger root onto the smaller; then P := P∘P; repeat until nothing changes | P(i) only decreases and stays inside i's component; at the fixed point neighbours share a root r with P(r) = r ≤ every member, i.e. the smallest index, whatever order the atomics ran in |

Heights are compared as order-preserving integer keys (`hkey`), so `min` and
`max` are exact and −0 < +0 is defined (SPIR-V `FMin`/`FMax` leave signed
zeros to the implementation). [measured] 1024² and 4096² fBm maps: filled
surface, flat distances, labels, receivers, outlets, D8 roots, per-lake
statistics and drainage area identical on NVIDIA, AMD and lavapipe to a CPU
reference that uses **different algorithms** (priority-flood, breadth-first
search, sequential topological accumulation); the Slang CPU build running
in-place sweeps on 1, 8 and 16 threads (different numbers of sweeps each time) gives the same bits.

**Fill by basin merging** (`shaders/basins.slang`, round 4). The filled
surface is a bottleneck distance: W(c) = min over paths from c to the map edge
of the largest height on the path. Every cell descends (to its lowest strictly
lower neighbour) to a root, a pit or an edge cell; a cell reaches its root
without climbing, so W(c) = max(h(c), L(B)) where L(B) is the bottleneck
level of its basin B. All basins rooted on the edge form one node O with
L(O) = −∞. L is computed by Borůvka rounds on the basin graph:

1. Every pair of neighbouring cells (u, v) on different nodes is an edge with
   key max(a(u), h(u), h(v), a(v)) · 2^32 + (4u + direction): unique, and the
   same seen from either side. a(u) is the largest hook weight on the way from
   u's basin to the root of its current node (0 at the start).
2. Every node except O takes its smallest edge (64-bit atomic min) and hooks
   onto the node across it. With unique keys the hook graph has no cycles
   except mutual pairs; the smaller id becomes the root.
3. Pointer jumping gives each node its root and the largest hook weight on the
   way; each basin raises a(B) by that and moves to the root.

Why this gives L. (i) If node N's smallest edge has weight w and leads to M,
then L(N) = max(w, L(M)): Kruskal (adding edges in increasing order) reaches w
while N is still alone, since all N's other edges are heavier, and joins N to
whatever contains M at that moment; N meets O exactly when that set does, or
at w if it already contains O. (ii) After hooking, for a node X in a tree
rooted at R, L(X) = max(pathmax(X→R), L(R)) by (i) along the hook path; and
L(R) = min over the tree's outgoing edges (X, Y) of max(pathmax(X), w(X, Y),
L(Y)), because the best path from R leaves the tree through some first edge,
and pathmax(X) ≤ L(R) on that path (otherwise L(X) > L(R) although X is
reachable from R at cost ≤ L(R)). Writing L(Y) = max(pathmax(Y), L(root of Y))
gives the same problem on the contracted graph with edge weight
min over cell pairs of max(a(u), h(u), h(v), a(v)), which is step 1 again.
(iii) Every round at least halves the number of nodes other than O, so after
at most log2(#basins) rounds all basins are in O and a(B) = L(B). Only
integer min, max and atomics are involved, and the keys make every choice
unique, so the result is the same on every device and in every order; it is
the same W as Planchon–Darboux and priority-flood because all three compute
the bottleneck distance. [measured] 4096²: 9 rounds; W, flat distances,
labels, receivers, outlets, roots, lake statistics and drainage area
identical to priority-flood + BFS on the CPU and to the tile relaxation, on
NVIDIA and AMD (`results/2026-11-30-round4-depressions-4096.md`).

Flats still need receivers: the filled surface is flat over every lake. The
pipeline keeps the breadth-first distance to the nearest draining cell, so
receivers, outlets and drainage area are unchanged. Since round 5 it is also
computed as a breadth-first search (`fd_*` in `shaders/basins.slang`): level
L marks each unvisited equal-W neighbour of the level-L frontier with L + 1
by an atomic compare-exchange from +inf and appends it to the next frontier.
A cell's value is the first level that reaches it, so the order of the
atomics inside a level changes only the order of the frontier, never a
value; the result is the same fixed point as the relaxation. [measured]
identical to the relaxation and to the CPU's breadth-first search, 4096² on
NVIDIA and AMD (about 4,000 levels, one indirect dispatch each) and 1024² on
lavapipe. An active-tile variant (`bk_*` in `shaders/terrain.slang`: the tile
relaxation run only on tiles whose halo changed, global reads and writes by
atomics) reaches the same fixed point; it is slower than the search at 4096².
The distance is towards draining cells only; the two-sided flat gradient of
Garbrecht and Martz (in the linear form of Barnes et al. 2014) is a different
quantity and would route water differently.
A hashed secondary key or any other tie-break would be just as deterministic
but would route water differently and change the results; it is not used.

**Spill tree.** Which lake spills into which needs real saddles, so it is a
minimum spanning tree of the basin graph under the raw keys
max(h(u), h(v)) · 2^32 + edge index (unique, hence one tree; equal saddles
decided by the index). Borůvka finds it in parallel: each edge it takes is
the lightest leaving a component, so it is in the tree whatever the order of
the atomics. Everything built on the tree must also be a function of the edge
set alone: orient it from the ocean (unique), and build the tree of nested
depressions by a union-find over the edges in key order. Do not hook a
dendrogram with concurrent atomics: which component becomes whose parent
would then depend on scheduling. [measured] 1024² and 4096²: edges, downstream
basins, saddles, levels, depths and nested parents identical to a CPU
Kruskal on NVIDIA and AMD; the tree levels equal the fill levels.

Where the algorithm is not a fixed point, fix the schedule instead. The
implicit stream-power step (Braun & Willett 2013; `e_*` in
`shaders/terrain.slang`) gives every cell an affine map h' = a + b·h'(receiver);
the maps are composed in synchronous pointer-jumping rounds, so which values
are multiplied and added, and in which order, is determined by the receiver
tree alone. The CPU mirror runs the same rounds. sqrt(A) and the divisions
use the exact software versions. [measured] 1024² × 10 steps and 4096² × 3 steps: heights and drainage area identical on NVIDIA, AMD, lavapipe (1024²) and the C# mirror after every run; 12 composition rounds per step.

Sediment deposition couples the step both ways (eroded material moves down,
heights downstream set the slope upstream). The schedule is fixed again: a
fixed number of synchronous Jacobi rounds, each taking the eroded amounts of
the previous round, summing them **as 64-bit fixed-point integers** (exact,
so the order of the atomic adds does not matter; float sums would depend on
it) and solving the same composed affine system. The rounds contract by the
deposition coefficient G in the sup norm, so G < 1 converges (REPORT R5b.2).
[measured] 1024² × 10 and 4096² × 3 steps with G = 0.5, 8 rounds: identical
on NVIDIA, AMD and the C# mirror.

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

A one-shot alternative inside a closed region is the perimeter graph (Barnes
2016 for filling, 2017 for accumulation): solve each tile alone, keep only
how its border cells connect, solve the small graph of all borders once, and
push the result back into the tiles. With integer keys and integer areas
this gives exactly the whole-map answer. [measured] 1024² in 128² tiles and
4096² in 256² tiles, CPU: W and drainage area identical in every cell.

For an unbounded world this means the hydrology cannot be finalized from a
bounded neighbourhood. Make the dependency bounded by definition: partition
the world into fixed hydrological regions (a function of the world seed, not
of what is loaded), treat region borders as outlets, and run the chunked
iteration within a region. Every machine then computes the same region from
the same inputs, in whatever order its chunks arrive.

## 12. Trust, but check at run time

Rules can be broken by a driver update. Ship a self-test:

- `DeviceProbe.Run(device, spirv)` audits the module (the whitelist of §2),
  runs one dispatch over a fixed 64-entry table (FMA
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
- **Results must not depend on uninitialised locals.** SPIR-V leaves their
  values undefined. Two drivers, or two builds of one driver, may give
  different values, and an uninitialised loop bound can hang the GPU.
  - Check it with poisoning. `SpirvDebug.PoisonLocals` fills every
    function-local variable without an initializer, and every `OpUndef`,
    with a pattern at function entry. Run the kernel three times (zero,
    0xA5A5A5A5, NaN); the outputs must be byte-identical to an unpoisoned
    run.
  - Add `SpirvDebug.AddLoopWatchdog` to every such build. It ends a runaway
    loop at a limit and records which loop it was, instead of hanging the
    GPU.
  - `bitexact-check spvrun --poison` does all of this for any module, and
    `poison-fixtures` checks that the method reports two broken shaders
    (`shaders/poison`) and passes their control.
  - [measured] A 1.2 MB application kernel (3805 such locals) passes on the
    AMD iGPU with all three patterns, and on lavapipe with 0xA5A5A5A5 and NaN
    (without the watchdog: with it, lavapipe's first-dispatch compile of the
    module took more than 10 minutes).
  - The check covers the paths these inputs take, on the devices it runs on.
- External devices so far [measured, external testers,
  `results/2026-11-30-round7-external.md`, `results/2026-11-30-round9-external-v3.md`]:
  - AMD with the LLPC compiler ("(LLPC)" in the driver info) **passes once
    the module declares RoundingModeRTE** (§2), as every module built here
    does. Self-test v3 (RTE shipped): the Radeon 880M (RDNA3.5, 25.12.1)
    and the RX 9070 XT (RDNA4, 26.11.2) gave YES, all 64 probe entries
    identical, and the 1024² depression pipeline identical in all five
    outputs.
    - The no-float-controls control in the same runs still fails entry 3
      (softExp2, exponent field 0x7E instead of 0x7F) on both. So the
      declaration is what fixes it, on real LLPC hardware.
    - Up to v2, shipped without RTE, both failed that entry (and the RX
      9070 XT on 26.10.1). A module without RoundingModeRTE is still wrong
      there: the audit rejects it.
    - The same RX 9070 XT through Dozen (Vulkan on D3D12), and AMD with the
      proprietary shader compiler (RDNA2, 26.11.2), pass.
  - Rejected, not pursued: Intel UHD Graphics on Tiger Lake (0x9A60) with an old
    driver (Windows 30.0.101.1660, reported to Vulkan as 0.404.1660;
    Vulkan 1.3.205) differs in 3 fBm entries of 64. The cause was not
    investigated, and it is not pursued for now: Intel testers are hard to
    find. The self-test rejects the device, and the application uses the
    CPU path there. Hardware reports from Intel GPUs are welcome; the
    mismatch will be looked at once someone reports it.
  - Passing: NVIDIA Ampere (desktop and laptop, 576.88 and 610.74) and
    Blackwell (610.88). The 1024² depression pipeline was bit-identical on
    every device that could run it, the two LLPC devices included (with and
    without RTE: it uses no softExp2).
  - A device without `shaderRoundingModeRTEFloat32` is rejected outright.
- Integer code is not safe from the driver's compiler either. [measured]
  lavapipe (Mesa 26.3.1, LLVM 23) returned the input of `softSqrtBits` for
  every subnormal input that came from push constants, while the same SPIR-V
  with the input from a buffer or a constant was right, and AMD and NVIDIA
  were right everywhere. The trigger was an early `return a` for ±0 at the top
  of the function; computing the root and selecting ±0 at the end fixed it
  with the same bits (REPORT.md, round 11). Only an exhaustive run over every
  input found it: run the exhaustive sets on every device, software ones too.
- A pass is per driver, not per GPU model. Run the probe again after a
  driver update.
- `tools/SelfTest` prints this verdict for every Vulkan device of a machine
  (hardware devices that pass, software devices, failures with the reason).
  `--json <file>` / `--md <file>` write a summary per device (model, driver,
  API version, float-controls properties, `VK_KHR_shader_fma` and 64-bit
  atomics, probe result, audit result); `--bench` adds the cost of the
  software functions relative to the hardware instruction.

## 13. Talking to the GPU: copies, submissions, queues

None of this changes any bits. It decides whether a bit-exact pipeline is
fast enough to use inside an application. Numbers are from REPORT.md round 6
(RTX 3080 Ti and AMD iGPU).

- **The fixed cost dominates small transfers.** One submission with a fence
  wait costs 48–73 µs, with a 99th percentile up to 0.8 ms on NVIDIA. So a
  4 KB and a 64 KB readback cost the same, and 4 MB takes 0.36–0.42 ms end
  to end. Batch small reads into one submission. [measured]
- **Host waits inside a pipeline cost more than bandwidth does.** 64
  dependent dispatches take 0.06–0.33 ms of GPU time in one command buffer,
  2.0–3.4 ms as 64 submissions chained by a timeline semaphore, and
  4.2–5.6 ms with a host wait after each. The harness's 4096² erosion step
  makes 94 host-waited submissions for its convergence flags. [measured]
  Make the decisions on the GPU instead:
  - run fixed iteration counts;
  - or use indirect dispatches whose group count a kernel sets to zero
    once nothing changes (`fd_args`, `bk_args`, and `bn_loop` for any loop).

  Because every iterative step computes a fixed point (§10), this changes
  the time, not the bits.

  [measured] Done for the erosion pipeline (round 8). Each loop is recorded
  as a fixed number of batches, the bounds come from the algorithm, and a
  sticky overflow flag sends the rare miss back to the host-driven path.
  Three 4096² steps then take one submission instead of 280, with the same
  bits. The details are in `slang/README.md`, "Without the host between
  rounds".
  - Wall time fell 9–42% on NVIDIA.
  - GPU time: NVIDIA −24% at 1024², +11% at 4096²; the AMD iGPU +19% at
    1024², 0 to −23% at 4096².
  - A one-submission run can take seconds on a slow GPU. Submit one step or
    one stage per command buffer there, back to back without host waits.

  [measured, round 9] Every loop of the pipeline is now GPU-driven, with the
  same bits: the components, the spill tree (raw Borůvka) and the sediment
  rounds too.
  - The components have no proven bound. The harness records 2 ceil(log2 n)
    rounds (14–16 were needed) and keeps the fallback.
  - With sediment, three 4096² steps take 8 submissions instead of 523.
    NVIDIA wall time fell 9–36%; the AMD iGPU was level to −10%.
  - A loose bound costs empty dispatches. The Borůvka bound of 23 rounds at
    1024², with 6 used, cost about 4 ms on NVIDIA.
  - On the AMD iGPU, three 4096² steps with sediment were one 23–25 s
    submission: split such runs.
- **Read back into host-visible cached memory, never from VRAM or uncached
  memory.** CPU reads of the NVIDIA BAR ran at 20–55 MB/s, and reads of
  uncached memory at about 250 MB/s. A memcpy out of cached memory runs at
  20–25 GB/s. CPU writes into BAR or uncached memory are fine (21–25 GB/s).
  [measured]
- **Use the transfer queue for large copies.** It is the only queue whose
  copies overlap compute: 43–67% of the serial time saved. On the AMD iGPU
  it is also the only queue that copies at full speed: 24–29 GB/s, against
  6.4–7.6 GB/s on the graphics and compute queues. Buffers shared by several
  queue families need concurrent sharing or ownership transfers. [measured]
- **Async compute: a compute-only family, never a second graphics-family
  queue.** In a 60 Hz frame-like compute load, background chunks on a
  compute-only queue left the frame time unchanged and did 0.2–0.7 s of work
  per second. On a second queue of the graphics family they were time-sliced
  with the frame: up to twice the frame time on NVIDIA, and stalls of a whole
  chunk on AMD. Queue priorities made no measurable difference. [measured,
  with a compute stand-in for rendering]
- **Keep regions resident and do not stitch what fits.** Reading back two
  4096² buffers per step costs 17–26 ms; a quantized 256² window costs
  0.1–0.3 ms. A whole-map fill on the RTX 3080 Ti (47 ms) beats a CPU
  perimeter-graph round trip (944 ms), whose transfers are only 2% of it. On
  the AMD iGPU the CPU is faster (0.79 s against 1.6 s). Both give the same
  bits. [measured]
- **Point queries go to a host copy.** A lookup in host memory costs
  2–4 ns; a GPU round trip costs 57–78 µs, whatever the batch size up to
  4096. [measured]
- **Device memory:** the harness pipeline needs 148–192 B per cell, an upper
  bound since it keeps every temporary. That is 0.58–0.75 GB at 2048² and
  2.3–3.0 GB at 4096². [measured]
  - The GPU-driven erosion run needs 136 B per cell with one buffer per use.
  - Its compact plan (later stages borrow the Borůvka scratch) needs 76 B
    per cell, or 72 B without the fallback snapshot: 1216 MiB at 4096².
    That fits 1.5 GB, not 1 GB.
  - With sediment rounds, 180 B per cell with one buffer per use; compact
    84 B, 1344 MiB at 4096². [measured, round 9]
- **A hang resets the whole GPU.** On Windows a dispatch that runs past
  about 2 s triggers a TDR. Every process on that GPU loses its device, and
  desktop applications that render with it can crash. Test tools should
  bound each dispatch (split long work, as above). Do not dispatch a module
  that is known or suspected to hang without the agreement of whoever owns
  the machine. Raising `TdrDelay` is a system setting and does not help
  against a real hang. [measured] One application kernel built with these
  rules hangs on the RTX 3080 Ti (driver 610.74). It is bit-identical on the
  AMD iGPU and lavapipe. It has 44 `DontInline` functions and 183 real calls.
  A watchdog on every loop back edge did not stop the hang, so the hang is
  not a runaway structured loop. Cause and workaround are open
  (`results/2026-11-30-round10-nvidia-hang.md`). [measured] Split into 13
  smaller kernels and run one dispatch per submission, the same work
  passes on the 3080 Ti, bit-identical to the CPU reference. That covers
  the hanging point, its 128² window, a 1032² window and the application's
  8-window test case, and batches of up to 2 dispatches per submission
  (larger batches not tested). Keep the call graph of one dispatch small.
- **Keep each entry point small after full inlining.** Drivers compile one
  entry point at a time and inline its calls. slangc 2026.17 already inlines
  every function not marked `[noinline]`. So every use of a function adds a
  copy of its body to the entry point's SPIR-V.
  - [measured, application line] On NVIDIA 610.74, `vkCreateComputePipelines`
    crashed the process with an access violation (0xC0000005) inside the
    driver. The entry point was 8.9 MB of SPIR-V, with one large sampling
    function inlined 5 times. Called once from a loop instead, it was
    1.98 MB and built. lavapipe took 40–70 s to compile the 8.9 MB version.
  - [measured] This repository's largest entry point, `madtie` `m_line256`
    (1.2 MB), builds on the RTX 3080 Ti, the AMD iGPU and lavapipe. lavapipe
    compiles it in 15–21 s.
  - Where the limit lies between those sizes is not known. `bitexact-check
    spvstats` fails an entry point above 4 MiB after full inlining and marks
    one above 2 MiB. It lists the functions with the most code: real calls
    by their number of call paths, and, in a `slangc -g` build, inlined code
    by function and source line.
  - To shrink an entry point, call a large function once, from a loop over
    its inputs, instead of once per input. Or split the entry point (above).
  - [measured] Do not ship modules built with `slangc -g`. The AMD driver
    (26.11.2) crashed with 0xC0000005 creating a pipeline from one. Removing
    either the NonSemantic debug information or the OpSource and OpString
    instructions avoided it. `spvstats --write-code-only` writes the module
    without both.
- **A timeout is not a hang, and it is not the end of the work.**
  - lavapipe compiles a shader at its first dispatch, not at pipeline
    creation. For a 1.2 MB module that took 38 s; the next dispatches took
    16.6 ms and 0.12 ms. Warm up with one dispatch, or give the first one
    minutes, before calling anything on lavapipe a hang. [measured]
  - After a fence wait times out, the dispatch can still be running. Do not
    free its buffers, descriptor pools or fences, and do not destroy the
    device: freeing them crashed the process with 0xC0000005 on lavapipe
    and on AMD [measured, application line].
  - `GpuDevice.DispatchInspection` marks the device `Abandoned` on a
    timeout, and from then on leaves everything to process exit.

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
- Vulkan specification, *Synchronization and Cache Control* (timeline semaphores), *Devices and Queues* (queue families, priorities), *Memory Allocation* (memory types and heaps).
- R. Barnes, *Parallel priority-flood depression filling for trillion cell
  digital elevation models on desktops or clusters*, Computers & Geosciences
  96, 2016; *Parallel non-divergent flow accumulation for trillion cell
  digital elevation models on desktops or clusters*, Environmental Modelling
  & Software 92, 2017 (perimeter graphs).
- P. Davy, D. Lague, *Fluvial erosion/transport equation of landscape
  evolution models revisited*, JGR Earth Surface 114, 2009; X. P. Yuan et al.,
  *A new efficient method to solve the stream power law model taking into
  account sediment deposition*, JGR Earth Surface 124, 2019 (deposition).
- W.-K. Jeong, R. T. Whitaker, *A fast iterative method for eikonal
  equations*, SIAM J. Sci. Comput. 30, 2008 (active tiles).
- O. Borůvka, *O jistém problému minimálním*, Práce Moravské přírodovědecké
  společnosti 3, 1926 (minimum spanning trees by parallel hooking).
- Y. Shiloach, U. Vishkin, *An O(log n) parallel connectivity algorithm*,
  J. Algorithms 3, 1982 (hooking and shortcutting).
- T. J. Dekker, *A floating-point technique for extending the available
  precision*, Numer. Math. 18, 1971 (exact product by splitting).
- P. Markstein, *Computation of elementary functions on the IBM RISC
  System/6000 processor*, IBM J. Res. Dev. 34, 1990 (FMA-based division).
- P. T. P. Tang, *Table-driven implementation of the logarithm function in
  IEEE floating-point arithmetic*, ACM TOMS 16, 1990 (table reduction for log).
- Khronos, `VK_KHR_shader_fma` / `SPV_KHR_fma` extension specifications.
