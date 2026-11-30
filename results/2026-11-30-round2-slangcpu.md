# bitexact-check slangcpu

- date: 2026-11-30 09:57
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Slang-generated CPU reference vs hand-written C#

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
| t_fbm ×8 | 59.8 | 8.0 | 42.7 | 158.1 |
| b_div_soft ×64 | 88.8 | 120.6 | 116.0 | 109.2 |
| b_sqrt_soft ×64 | 83.7 | 104.8 | 117.3 | 86.3 |
| b_sin_soft ×64 | 39.6 | 33.4 | 72.0 | 39.5 |

- bx_cpu.clang-fast.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 712204434 mismatching inputs, 17s; first E0000002: dll (7FC00000,FFC00000,FF800000,00000000) C# (7FC00000,FFC00000,7F800000,00000000)
- bx_cpu.clang.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 0 mismatching inputs, 18s
- bx_cpu.msvc.dll: x_unary (softSqrt, sqrt, softSin, softExp2) on all 2^32 inputs vs hand C#: 0 mismatching inputs, 22s

