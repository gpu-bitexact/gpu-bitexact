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
