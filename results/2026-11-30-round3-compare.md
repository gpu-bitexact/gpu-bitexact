# bitexact-check compare

- date: 2026-11-30 10:39
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Bit-exact comparison against the CPU reference

Each cell: `=` means all elements bit-identical to the CPU; otherwise identical/total and the largest ulp difference. 65536 elements per input set unless noted (t_reduce: 256 groups).

### NVIDIA GeForce RTX 3080 Ti

| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
|---|---|---|---|---|---|
| t_hash/random | exact | pcg | = | = | n/a |
| t_hash/random | exact | pcg3d.x^y | = | = | n/a |
| t_hash/random | exact | pcg3d.z | = | = | n/a |
| t_hash/random | exact | pcg4d.w | = | = | n/a |
| t_value/origin | exact | value2 | 52158/65536 ≤36ulp | = | n/a |
| t_value/origin | exact | value3 | 48641/65536 ≤32ulp | = | n/a |
| t_grad/origin | exact | grad2 | 21932/65536 ≤235244ulp | = | n/a |
| t_grad/origin | exact | grad3 | 14975/65536 ≤1123965ulp | = | n/a |
| t_fbm/origin | exact | fbm3x8 | 8421/65536 ≤6590464ulp | = | n/a |
| t_value/far-1e5 | exact | value2 | 52453/65536 ≤51ulp | = | n/a |
| t_value/far-1e5 | exact | value3 | 48984/65536 ≤64ulp | = | n/a |
| t_grad/far-1e5 | exact | grad2 | 34128/65536 ≤840957952ulp | = | n/a |
| t_grad/far-1e5 | exact | grad3 | 27096/65536 ≤115170ulp | = | n/a |
| t_fbm/far-1e5 | exact | fbm3x8 | 26798/65536 ≤155648ulp | = | n/a |
| t_value/far-1e6 | exact | value2 | 53782/65536 ≤35ulp | = | n/a |
| t_value/far-1e6 | exact | value3 | 50796/65536 ≤23ulp | = | n/a |
| t_grad/far-1e6 | exact | grad2 | 49167/65536 ≤51724ulp | = | n/a |
| t_grad/far-1e6 | exact | grad3 | 38295/65536 ≤1652555776ulp | = | n/a |
| t_fbm/far-1e6 | exact | fbm3x8 | 41510/65536 ≤45056ulp | = | n/a |
| t_value/far-4e6 | exact | value2 | 59412/65536 ≤4ulp | = | n/a |
| t_value/far-4e6 | exact | value3 | 57399/65536 ≤6ulp | = | n/a |
| t_grad/far-4e6 | exact | grad2 | = | = | n/a |
| t_grad/far-4e6 | exact | grad3 | 63547/65536 ≤224ulp | = | n/a |
| t_fbm/far-4e6 | exact | fbm3x8 | 63929/65536 ≤1024ulp | = | n/a |
| t_value/far-1.6e7 | exact | value2 | = | = | n/a |
| t_value/far-1.6e7 | exact | value3 | = | = | n/a |
| t_grad/far-1.6e7 | exact | grad2 | = | = | n/a |
| t_grad/far-1.6e7 | exact | grad3 | = | = | n/a |
| t_fbm/far-1.6e7 | exact | fbm3x8 | = | = | n/a |
| t_value/small | exact | value2 | 55525/65536 ≤5304ulp | = | n/a |
| t_value/small | exact | value3 | 51834/65536 ≤5474ulp | = | n/a |
| t_grad/small | exact | grad2 | 19745/65536 ≤1782579204ulp | = | n/a |
| t_grad/small | exact | grad3 | 11542/65536 ≤1778898076ulp | = | n/a |
| t_fbm/small | exact | fbm3x8 | 5387/65536 ≤1759018848ulp | = | n/a |
| t_value/tiny | exact | value2 | = | = | n/a |
| t_value/tiny | exact | value3 | = | = | n/a |
| t_grad/tiny | exact | grad2 | 58438/65536 ≤1783627775ulp | 64111/65536 ≤35584955ulp | n/a |
| t_grad/tiny | exact | grad3 | 55603/65536 ≤1788870649ulp | 63406/65536 ≤35607280ulp | n/a |
| t_fbm/tiny | exact | fbm3x8 | 43686/65536 ≤1768734719ulp | 64234/65536 ≤17087363ulp | n/a |
| t_value/grid-2^-16 | exact | value2 | 51895/65536 ≤1068ulp | = | n/a |
| t_value/grid-2^-16 | exact | value3 | 47889/65536 ≤25181ulp | = | n/a |
| t_grad/grid-2^-16 | exact | grad2 | 23124/65536 ≤1772091523ulp | = | n/a |
| t_grad/grid-2^-16 | exact | grad3 | 14698/65536 ≤1759480831ulp | = | n/a |
| t_fbm/grid-2^-16 | exact | fbm3x8 | 7208/65536 ≤54644736ulp | = | n/a |
| t_muladd/typical | exact | a*b+c | = | = | n/a |
| t_muladd/typical | exact | a*b-c | = | = | n/a |
| t_muladd/typical | exact | a*b+c*d | 55532/65536 ≤606ulp | = | n/a |
| t_muladd/typical | exact | c-a*b | = | = | n/a |
| t_hwmath/typical | unreliable | a/b | 45821/65536 ≤2ulp | 45821/65536 ≤2ulp | n/a |
| t_hwmath/typical | unreliable | sqrt | 54402/65536 ≤1ulp | 54402/65536 ≤1ulp | n/a |
| t_hwmath/typical | unreliable | sin | 5833/65536 ≤1919871472ulp | 5833/65536 ≤1919871472ulp | n/a |
| t_hwmath/typical | unreliable | exp2 | 31931/65536 ≤8279835ulp | 31931/65536 ≤8279835ulp | n/a |
| t_hwmath/bits | unreliable | a/b | 48017/65536 | 48017/65536 | n/a |
| t_hwmath/bits | unreliable | sqrt | 59690/65536 | 59690/65536 | n/a |
| t_hwmath/bits | unreliable | sin | 703/65536 ≤2127287235ulp | 703/65536 ≤2127287235ulp | n/a |
| t_hwmath/bits | unreliable | exp2 | 62566/65536 ≤7978134ulp | 62566/65536 ≤7978134ulp | n/a |
| t_softmath/typical | exact | softDiv | = | = | n/a |
| t_softmath/typical | exact | softSqrt | = | = | n/a |
| t_softmath/typical | exact | softSin | 16163/65536 ≤1901716656ulp | = | n/a |
| t_softmath/typical | exact | softExp2 | 59329/65536 ≤1ulp | = | n/a |
| t_softmath/bits | exact | softDiv | = | = | n/a |
| t_softmath/bits | exact | softSqrt | = | = | n/a |
| t_softmath/bits | exact | softSin | 48939/65536 ≤4278190080ulp | = | n/a |
| t_softmath/bits | exact | softExp2 | 65265/65536 ≤1ulp | = | n/a |
| t_int/random | mixed | a%b (OpSRem) | 21626/65536 | 21626/65536 | n/a |
| t_int/random | mixed | a/b (OpSDiv) | = | = | n/a |
| t_int/random | mixed | floorMod | = | = | n/a |
| t_int/random | mixed | floorDiv | = | = | n/a |
| t_convert/random | exact | int->float | = | = | n/a |
| t_convert/random | exact | uint->float | = | = | n/a |
| t_convert/random | exact | float->int | = | = | n/a |
| t_convert/random | exact | floor | = | = | n/a |
| t_denorm/subnormal | device | x*y | 50002/65536 ≤92256874ulp | 50002/65536 ≤92256874ulp | n/a |
| t_denorm/subnormal | device | x+y | 58683/65536 ≤8387998ulp | 58683/65536 ≤8387998ulp | n/a |
| t_denorm/subnormal | device | x-y | 58739/65536 ≤8387723ulp | 58739/65536 ≤8387723ulp | n/a |
| t_denorm/subnormal | device | floor(x) | = | = | n/a |
| t_reduce/256/group | mixed | tree sum | = | = | n/a |
| t_reduce/256/group | mixed | subgroup sum | 65/256 ≤128ulp | 65/256 ≤128ulp | n/a |
| t_reduce/256/group | mixed | lanes | = | = | n/a |
| t_noiseq/random-cells | exact | gradNoise3Q | = | = | n/a |
| t_noiseq/random-cells | exact | valueNoise3Q | = | = | n/a |
| t_noiseq/random-cells | exact | fbm3Q x8 | = | = | n/a |
| t_noiseq/near-lattice | exact | gradNoise3Q | = | = | n/a |
| t_noiseq/near-lattice | exact | valueNoise3Q | = | = | n/a |
| t_noiseq/near-lattice | exact | fbm3Q x8 | = | = | n/a |
| t_noisesafe/origin | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/origin | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/origin | exact | gradNoise3 (plain float) | 15168/65536 ≤122756ulp | = | n/a |
| t_noisesafe/origin | exact | fbm3 x8 (plain float) | 8559/65536 ≤1495040ulp | = | n/a |
| t_noisesafe/far-1e5 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1e5 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1e5 | exact | gradNoise3 (plain float) | 27019/65536 ≤30017ulp | = | n/a |
| t_noisesafe/far-1e5 | exact | fbm3 x8 (plain float) | 26694/65536 ≤376832ulp | = | n/a |
| t_noisesafe/far-1e6 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1e6 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1e6 | exact | gradNoise3 (plain float) | 38442/65536 ≤848822272ulp | = | n/a |
| t_noisesafe/far-1e6 | exact | fbm3 x8 (plain float) | 41472/65536 ≤49152ulp | = | n/a |
| t_noisesafe/far-4e6 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-4e6 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-4e6 | exact | gradNoise3 (plain float) | 63598/65536 ≤224ulp | = | n/a |
| t_noisesafe/far-4e6 | exact | fbm3 x8 (plain float) | 64046/65536 ≤2048ulp | = | n/a |
| t_noisesafe/far-1.6e7 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/small | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/small | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/small | exact | gradNoise3 (plain float) | 11527/65536 ≤1779433438ulp | = | n/a |
| t_noisesafe/small | exact | fbm3 x8 (plain float) | 5382/65536 ≤1766572608ulp | = | n/a |
| t_noisesafe/tiny | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/tiny | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/tiny | exact | gradNoise3 (plain float) | 55423/65536 ≤1792540669ulp | 63356/65536 ≤35630856ulp | n/a |
| t_noisesafe/tiny | exact | fbm3 x8 (plain float) | 43588/65536 ≤1770651646ulp | 64254/65536 ≤25373717ulp | n/a |
| t_noisesafe/grid-2^-16 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/grid-2^-16 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/grid-2^-16 | exact | gradNoise3 (plain float) | 14668/65536 ≤1759501753ulp | = | n/a |
| t_noisesafe/grid-2^-16 | exact | fbm3 x8 (plain float) | 7228/65536 ≤21117568ulp | = | n/a |
| t_softfast/typical | exact | softDivFast(x,y) | = | = | n/a |
| t_softfast/typical | exact | softSqrtFast(x) | = | = | n/a |
| t_softfast/typical | exact | softDivFast(z,w) | = | = | n/a |
| t_softfast/typical | exact | softSqrtFast(z) | = | = | n/a |
| t_softfast/bits | exact | softDivFast(x,y) | = | = | n/a |
| t_softfast/bits | exact | softSqrtFast(x) | = | = | n/a |
| t_softfast/bits | exact | softDivFast(z,w) | = | = | n/a |
| t_softfast/bits | exact | softSqrtFast(z) | = | = | n/a |
| t_transc/typical | exact | softExp(x) | 35878/65536 ≤4ulp | = | n/a |
| t_transc/typical | exact | softLog(y) | 64780/65536 ≤2ulp | = | n/a |
| t_transc/typical | exact | softAtan2(z,w) | 65506/65536 ≤1ulp | = | n/a |
| t_transc/typical | exact | softPow(y,z) | 61812/65536 ≤168ulp | = | n/a |
| t_transc/bits | exact | softExp(x) | 64654/65536 ≤4ulp | = | n/a |
| t_transc/bits | exact | softLog(y) | 65412/65536 ≤2ulp | = | n/a |
| t_transc/bits | exact | softAtan2(z,w) | 65534/65536 ≤1ulp | = | n/a |
| t_transc/bits | exact | softPow(y,z) | 65387/65536 ≤71ulp | = | n/a |
| t_transc_hw/typical | unreliable | exp(x) | 21693/65536 ≤8387814ulp | 21693/65536 ≤8387814ulp | n/a |
| t_transc_hw/typical | unreliable | log(y) | 29990/65536 ≤1020351396ulp | 29990/65536 ≤1020351396ulp | n/a |
| t_transc_hw/typical | unreliable | atan2(z,w) | 42937/65536 ≤2ulp | 42937/65536 ≤2ulp | n/a |
| t_transc_hw/typical | unreliable | pow(y,z) | 31771/65536 ≤1073741101ulp | 31771/65536 ≤1073741101ulp | n/a |
| b_fbm/chain | exact | fbm3x8 | 8555/65536 ≤2848768ulp | = | n/a |
| b_div_hw/chain64 | unreliable | q=a/(q+b) | 44120/65536 ≤3ulp | 49923/65536 ≤2ulp | n/a |
| b_div_soft/chain64 | exact | q=softDiv(a,q+b) | = | = | n/a |
| b_sqrt_hw/chain64 | unreliable | q=sqrt(q+a) | 49864/65536 ≤2ulp | 49864/65536 ≤2ulp | n/a |
| b_sqrt_soft/chain64 | exact | q=softSqrt(q+a) | = | = | n/a |
| b_sin_hw/chain64 | unreliable | q=sin(q+a) | 18371/65536 ≤16ulp | 18371/65536 ≤16ulp | n/a |
| b_sin_soft/chain64 | exact | q=softSin(q+a) | 23482/65536 ≤8ulp | = | n/a |
| b_exp2_hw/chain64 | unreliable | q=exp2(-q)+a | 59721/65536 ≤1ulp | 59721/65536 ≤1ulp | n/a |
| b_exp2_soft/chain64 | exact | q=softExp2(-q)+a | 64412/65536 ≤1ulp | = | n/a |
| b_fbmq/chain | exact | fbm3Q x8 | = | = | n/a |
| b_div_fast/chain64 | exact | q=softDivFast(a,q+b) | = | = | n/a |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | n/a |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | n/a |
| b_sqrt_fast/chain64 | exact | q=softSqrtFast(q+a) | = | = | n/a |
| b_exp_hw/chain64 | unreliable | q=exp(-q)+a | 61795/65536 ≤1ulp | 61795/65536 ≤1ulp | n/a |
| b_exp_soft/chain64 | exact | q=soft exp(-q)+a | 64787/65536 ≤1ulp | = | n/a |
| b_log_hw/chain64 | unreliable | q=log(q+a) | 28293/65536 ≤793ulp | 31932/65536 ≤855ulp | n/a |
| b_log_soft/chain64 | exact | q=soft log(q+a) | 58552/65536 ≤62ulp | = | n/a |
| b_atan2_hw/chain64 | unreliable | q=atan2(a,q+b) | 47633/65536 ≤3ulp | 47633/65536 ≤3ulp | n/a |
| b_atan2_soft/chain64 | exact | q=soft atan2(a,q+b) | 64905/65536 ≤3ulp | = | n/a |
| b_pow_hw/chain64 | unreliable | q=pow(a,q/4+1/2) | 33700/65536 ≤3ulp | 33700/65536 ≤3ulp | n/a |
| b_pow_soft/chain64 | exact | q=soft pow(a,q/4+1/2) | 55529/65536 ≤3ulp | = | n/a |

### AMD Radeon(TM) Graphics

| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
|---|---|---|---|---|---|
| t_hash/random | exact | pcg | = | = | = |
| t_hash/random | exact | pcg3d.x^y | = | = | = |
| t_hash/random | exact | pcg3d.z | = | = | = |
| t_hash/random | exact | pcg4d.w | = | = | = |
| t_value/origin | exact | value2 | 52158/65536 ≤36ulp | = | = |
| t_value/origin | exact | value3 | 48641/65536 ≤32ulp | = | = |
| t_grad/origin | exact | grad2 | 21932/65536 ≤235244ulp | = | = |
| t_grad/origin | exact | grad3 | 14975/65536 ≤1123965ulp | = | = |
| t_fbm/origin | exact | fbm3x8 | 8421/65536 ≤6590464ulp | = | = |
| t_value/far-1e5 | exact | value2 | 52453/65536 ≤51ulp | = | = |
| t_value/far-1e5 | exact | value3 | 48984/65536 ≤64ulp | = | = |
| t_grad/far-1e5 | exact | grad2 | 34128/65536 ≤840957952ulp | = | = |
| t_grad/far-1e5 | exact | grad3 | 27096/65536 ≤115170ulp | = | = |
| t_fbm/far-1e5 | exact | fbm3x8 | 26798/65536 ≤155648ulp | = | = |
| t_value/far-1e6 | exact | value2 | 53782/65536 ≤35ulp | = | = |
| t_value/far-1e6 | exact | value3 | 50796/65536 ≤23ulp | = | = |
| t_grad/far-1e6 | exact | grad2 | 49167/65536 ≤51724ulp | = | = |
| t_grad/far-1e6 | exact | grad3 | 38295/65536 ≤1652555776ulp | = | = |
| t_fbm/far-1e6 | exact | fbm3x8 | 41510/65536 ≤45056ulp | = | = |
| t_value/far-4e6 | exact | value2 | 59412/65536 ≤4ulp | = | = |
| t_value/far-4e6 | exact | value3 | 57399/65536 ≤6ulp | = | = |
| t_grad/far-4e6 | exact | grad2 | = | = | = |
| t_grad/far-4e6 | exact | grad3 | 63547/65536 ≤224ulp | = | = |
| t_fbm/far-4e6 | exact | fbm3x8 | 63929/65536 ≤1024ulp | = | = |
| t_value/far-1.6e7 | exact | value2 | = | = | = |
| t_value/far-1.6e7 | exact | value3 | = | = | = |
| t_grad/far-1.6e7 | exact | grad2 | = | = | = |
| t_grad/far-1.6e7 | exact | grad3 | = | = | = |
| t_fbm/far-1.6e7 | exact | fbm3x8 | = | = | = |
| t_value/small | exact | value2 | 55525/65536 ≤5304ulp | = | = |
| t_value/small | exact | value3 | 51834/65536 ≤5474ulp | = | = |
| t_grad/small | exact | grad2 | 19745/65536 ≤1782579204ulp | = | = |
| t_grad/small | exact | grad3 | 11542/65536 ≤1778898076ulp | = | = |
| t_fbm/small | exact | fbm3x8 | 5387/65536 ≤1759018848ulp | = | = |
| t_value/tiny | exact | value2 | = | = | = |
| t_value/tiny | exact | value3 | = | = | = |
| t_grad/tiny | exact | grad2 | 17749/65536 ≤1784676354ulp | 64111/65536 ≤35584955ulp | = |
| t_grad/tiny | exact | grad3 | 9976/65536 ≤1793064955ulp | 63406/65536 ≤35607280ulp | = |
| t_fbm/tiny | exact | fbm3x8 | 8224/65536 ≤1777651716ulp | 64234/65536 ≤17087363ulp | = |
| t_value/grid-2^-16 | exact | value2 | 51895/65536 ≤1068ulp | = | = |
| t_value/grid-2^-16 | exact | value3 | 47889/65536 ≤25181ulp | = | = |
| t_grad/grid-2^-16 | exact | grad2 | 23124/65536 ≤1772091523ulp | = | = |
| t_grad/grid-2^-16 | exact | grad3 | 14698/65536 ≤1759480831ulp | = | = |
| t_fbm/grid-2^-16 | exact | fbm3x8 | 7208/65536 ≤54644736ulp | = | = |
| t_muladd/typical | exact | a*b+c | 54794/65536 ≤750ulp | = | = |
| t_muladd/typical | exact | a*b-c | 54487/65536 ≤5624ulp | = | = |
| t_muladd/typical | exact | a*b+c*d | 55532/65536 ≤606ulp | = | = |
| t_muladd/typical | exact | c-a*b | 54487/65536 ≤5624ulp | = | = |
| t_hwmath/typical | unreliable | a/b | 46528/65536 ≤2ulp | 46528/65536 ≤2ulp | = |
| t_hwmath/typical | unreliable | sqrt | 55582/65536 ≤1ulp | 55582/65536 ≤1ulp | 55582/65536 ≤1ulp |
| t_hwmath/typical | unreliable | sin | 8119/65536 ≤975753995ulp | 8119/65536 ≤975753995ulp | 8119/65536 ≤975753995ulp |
| t_hwmath/typical | unreliable | exp2 | 62166/65536 ≤8279835ulp | 62166/65536 ≤8279835ulp | 62166/65536 ≤8279835ulp |
| t_hwmath/bits | unreliable | a/b | 48302/65536 | 48302/65536 | = |
| t_hwmath/bits | unreliable | sqrt | 60292/65536 | 60292/65536 | 60292/65536 |
| t_hwmath/bits | unreliable | sin | 1048/65536 ≤2106916143ulp | 1048/65536 ≤2106916143ulp | 1071/65536 ≤2106916143ulp |
| t_hwmath/bits | unreliable | exp2 | 64945/65536 ≤7978134ulp | 64945/65536 ≤7978134ulp | 64945/65536 ≤7978134ulp |
| t_softmath/typical | exact | softDiv | = | = | = |
| t_softmath/typical | exact | softSqrt | = | = | = |
| t_softmath/typical | exact | softSin | 64799/65536 ≤1ulp | = | = |
| t_softmath/typical | exact | softExp2 | 59329/65536 ≤1ulp | = | = |
| t_softmath/bits | exact | softDiv | = | = | = |
| t_softmath/bits | exact | softSqrt | = | = | = |
| t_softmath/bits | exact | softSin | 54977/65536 ≤4278190080ulp | = | = |
| t_softmath/bits | exact | softExp2 | 65265/65536 ≤1ulp | = | = |
| t_int/random | mixed | a%b (OpSRem) | = | = | = |
| t_int/random | mixed | a/b (OpSDiv) | = | = | = |
| t_int/random | mixed | floorMod | = | = | = |
| t_int/random | mixed | floorDiv | = | = | = |
| t_convert/random | exact | int->float | = | = | = |
| t_convert/random | exact | uint->float | = | = | = |
| t_convert/random | exact | float->int | = | = | = |
| t_convert/random | exact | floor | 65421/65536 ≤1065353216ulp | 65421/65536 ≤1065353216ulp | = |
| t_denorm/subnormal | device | x*y | 50002/65536 ≤92256874ulp | 50002/65536 ≤92256874ulp | = |
| t_denorm/subnormal | device | x+y | 58683/65536 ≤8387998ulp | 58683/65536 ≤8387998ulp | = |
| t_denorm/subnormal | device | x-y | 58739/65536 ≤8387723ulp | 58739/65536 ≤8387723ulp | = |
| t_denorm/subnormal | device | floor(x) | 57434/65536 ≤1065353216ulp | 57434/65536 ≤1065353216ulp | = |
| t_reduce/256/group | mixed | tree sum | = | = | = |
| t_reduce/256/group | mixed | subgroup sum | 50/256 ≤192ulp | 50/256 ≤192ulp | 50/256 ≤192ulp |
| t_reduce/256/group | mixed | lanes | = | = | = |
| t_noiseq/random-cells | exact | gradNoise3Q | = | = | = |
| t_noiseq/random-cells | exact | valueNoise3Q | = | = | = |
| t_noiseq/random-cells | exact | fbm3Q x8 | = | = | = |
| t_noiseq/near-lattice | exact | gradNoise3Q | = | = | = |
| t_noiseq/near-lattice | exact | valueNoise3Q | = | = | = |
| t_noiseq/near-lattice | exact | fbm3Q x8 | = | = | = |
| t_noisesafe/origin | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/origin | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/origin | exact | gradNoise3 (plain float) | 15168/65536 ≤122756ulp | = | = |
| t_noisesafe/origin | exact | fbm3 x8 (plain float) | 8559/65536 ≤1495040ulp | = | = |
| t_noisesafe/far-1e5 | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1e5 | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1e5 | exact | gradNoise3 (plain float) | 27019/65536 ≤30017ulp | = | = |
| t_noisesafe/far-1e5 | exact | fbm3 x8 (plain float) | 26694/65536 ≤376832ulp | = | = |
| t_noisesafe/far-1e6 | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1e6 | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1e6 | exact | gradNoise3 (plain float) | 38442/65536 ≤848822272ulp | = | = |
| t_noisesafe/far-1e6 | exact | fbm3 x8 (plain float) | 41472/65536 ≤49152ulp | = | = |
| t_noisesafe/far-4e6 | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/far-4e6 | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-4e6 | exact | gradNoise3 (plain float) | 63598/65536 ≤224ulp | = | = |
| t_noisesafe/far-4e6 | exact | fbm3 x8 (plain float) | 64046/65536 ≤2048ulp | = | = |
| t_noisesafe/far-1.6e7 | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/far-1.6e7 | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/far-1.6e7 | exact | gradNoise3 (plain float) | = | = | = |
| t_noisesafe/far-1.6e7 | exact | fbm3 x8 (plain float) | = | = | = |
| t_noisesafe/small | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/small | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/small | exact | gradNoise3 (plain float) | 11527/65536 ≤1779433438ulp | = | = |
| t_noisesafe/small | exact | fbm3 x8 (plain float) | 5382/65536 ≤1766572608ulp | = | = |
| t_noisesafe/tiny | exact | gradNoise3Safe | 26082/65536 ≤1879048192ulp | = | = |
| t_noisesafe/tiny | exact | fbm3Safe x8 | 10975/65536 ≤1895824832ulp | = | = |
| t_noisesafe/tiny | exact | gradNoise3 (plain float) | 9901/65536 ≤1792540669ulp | 63356/65536 ≤35630856ulp | = |
| t_noisesafe/tiny | exact | fbm3 x8 (plain float) | 8176/65536 ≤1774391298ulp | 64254/65536 ≤25373717ulp | = |
| t_noisesafe/grid-2^-16 | exact | gradNoise3Safe | = | = | = |
| t_noisesafe/grid-2^-16 | exact | fbm3Safe x8 | = | = | = |
| t_noisesafe/grid-2^-16 | exact | gradNoise3 (plain float) | 14668/65536 ≤1759501753ulp | = | = |
| t_noisesafe/grid-2^-16 | exact | fbm3 x8 (plain float) | 7228/65536 ≤21117568ulp | = | = |
| t_softfast/typical | exact | softDivFast(x,y) | = | = | = |
| t_softfast/typical | exact | softSqrtFast(x) | = | = | = |
| t_softfast/typical | exact | softDivFast(z,w) | = | = | = |
| t_softfast/typical | exact | softSqrtFast(z) | = | = | = |
| t_softfast/bits | exact | softDivFast(x,y) | = | = | = |
| t_softfast/bits | exact | softSqrtFast(x) | = | = | = |
| t_softfast/bits | exact | softDivFast(z,w) | = | = | = |
| t_softfast/bits | exact | softSqrtFast(z) | = | = | = |
| t_transc/typical | exact | softExp(x) | 59232/65536 ≤1ulp | = | = |
| t_transc/typical | exact | softLog(y) | 65448/65536 ≤1ulp | = | = |
| t_transc/typical | exact | softAtan2(z,w) | 65506/65536 ≤1ulp | = | = |
| t_transc/typical | exact | softPow(y,z) | 38855/65536 ≤145ulp | = | = |
| t_transc/bits | exact | softExp(x) | 65287/65536 ≤1ulp | = | = |
| t_transc/bits | exact | softLog(y) | 65525/65536 ≤1ulp | = | = |
| t_transc/bits | exact | softAtan2(z,w) | 65534/65536 ≤1ulp | = | = |
| t_transc/bits | exact | softPow(y,z) | 64737/65536 ≤74ulp | = | = |
| t_transc_hw/typical | unreliable | exp(x) | 25518/65536 ≤8387814ulp | 25518/65536 ≤8387814ulp | 25518/65536 ≤8387814ulp |
| t_transc_hw/typical | unreliable | log(y) | 30613/65536 ≤1020351396ulp | 30613/65536 ≤1020351396ulp | 30613/65536 ≤1020351396ulp |
| t_transc_hw/typical | unreliable | atan2(z,w) | 30485/65536 ≤3ulp | 30485/65536 ≤3ulp | 30504/65536 ≤3ulp |
| t_transc_hw/typical | unreliable | pow(y,z) | 34618/65536 ≤1073741101ulp | 34618/65536 ≤1073741101ulp | 34618/65536 ≤1073741101ulp |
| b_fbm/chain | exact | fbm3x8 | 8555/65536 ≤2848768ulp | = | = |
| b_div_hw/chain64 | unreliable | q=a/(q+b) | 50519/65536 ≤2ulp | 50519/65536 ≤2ulp | = |
| b_div_soft/chain64 | exact | q=softDiv(a,q+b) | = | = | = |
| b_sqrt_hw/chain64 | unreliable | q=sqrt(q+a) | 54738/65536 ≤1ulp | 54738/65536 ≤1ulp | 54738/65536 ≤1ulp |
| b_sqrt_soft/chain64 | exact | q=softSqrt(q+a) | = | = | = |
| b_sin_hw/chain64 | unreliable | q=sin(q+a) | 21383/65536 ≤10ulp | 21383/65536 ≤10ulp | 21383/65536 ≤10ulp |
| b_sin_soft/chain64 | exact | q=softSin(q+a) | 63744/65536 ≤7ulp | = | = |
| b_exp2_hw/chain64 | unreliable | q=exp2(-q)+a | 64952/65536 ≤1ulp | 64952/65536 ≤1ulp | 64952/65536 ≤1ulp |
| b_exp2_soft/chain64 | exact | q=softExp2(-q)+a | 64412/65536 ≤1ulp | = | = |
| b_fbmq/chain | exact | fbm3Q x8 | = | = | = |
| b_div_fast/chain64 | exact | q=softDivFast(a,q+b) | = | = | = |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | = |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | = |
| b_sqrt_fast/chain64 | exact | q=softSqrtFast(q+a) | = | = | = |
| b_exp_hw/chain64 | unreliable | q=exp(-q)+a | 62200/65536 ≤1ulp | 62200/65536 ≤1ulp | 62200/65536 ≤1ulp |
| b_exp_soft/chain64 | exact | q=soft exp(-q)+a | 64944/65536 ≤1ulp | = | = |
| b_log_hw/chain64 | unreliable | q=log(q+a) | 36829/65536 ≤31ulp | 36829/65536 ≤31ulp | 36829/65536 ≤31ulp |
| b_log_soft/chain64 | exact | q=soft log(q+a) | 64735/65536 ≤15ulp | = | = |
| b_atan2_hw/chain64 | unreliable | q=atan2(a,q+b) | 39193/65536 ≤3ulp | 39193/65536 ≤3ulp | 39142/65536 ≤3ulp |
| b_atan2_soft/chain64 | exact | q=soft atan2(a,q+b) | 64905/65536 ≤3ulp | = | = |
| b_pow_hw/chain64 | unreliable | q=pow(a,q/4+1/2) | 52036/65536 ≤3ulp | 52036/65536 ≤3ulp | 52036/65536 ≤3ulp |
| b_pow_soft/chain64 | exact | q=soft pow(a,q/4+1/2) | 52246/65536 ≤3ulp | = | = |

### llvmpipe (LLVM 23.1.5, 256 bits)

| test | expect | lane | default@1.4.0 | precise@1.4.0 | precise-dp@1.4.0 |
|---|---|---|---|---|---|
| t_hash/random | exact | pcg | = | = | n/a |
| t_hash/random | exact | pcg3d.x^y | = | = | n/a |
| t_hash/random | exact | pcg3d.z | = | = | n/a |
| t_hash/random | exact | pcg4d.w | = | = | n/a |
| t_value/origin | exact | value2 | 59521/65536 ≤16ulp | = | n/a |
| t_value/origin | exact | value3 | 59775/65536 ≤8ulp | = | n/a |
| t_grad/origin | exact | grad2 | = | = | n/a |
| t_grad/origin | exact | grad3 | = | = | n/a |
| t_fbm/origin | exact | fbm3x8 | = | = | n/a |
| t_value/far-1e5 | exact | value2 | 59773/65536 ≤16ulp | = | n/a |
| t_value/far-1e5 | exact | value3 | 59976/65536 ≤16ulp | = | n/a |
| t_grad/far-1e5 | exact | grad2 | = | = | n/a |
| t_grad/far-1e5 | exact | grad3 | = | = | n/a |
| t_fbm/far-1e5 | exact | fbm3x8 | = | = | n/a |
| t_value/far-1e6 | exact | value2 | 60375/65536 ≤16ulp | = | n/a |
| t_value/far-1e6 | exact | value3 | 60550/65536 ≤8ulp | = | n/a |
| t_grad/far-1e6 | exact | grad2 | = | = | n/a |
| t_grad/far-1e6 | exact | grad3 | = | = | n/a |
| t_fbm/far-1e6 | exact | fbm3x8 | = | = | n/a |
| t_value/far-4e6 | exact | value2 | 62271/65536 ≤4ulp | = | n/a |
| t_value/far-4e6 | exact | value3 | 62471/65536 ≤4ulp | = | n/a |
| t_grad/far-4e6 | exact | grad2 | = | = | n/a |
| t_grad/far-4e6 | exact | grad3 | = | = | n/a |
| t_fbm/far-4e6 | exact | fbm3x8 | = | = | n/a |
| t_value/far-1.6e7 | exact | value2 | = | = | n/a |
| t_value/far-1.6e7 | exact | value3 | = | = | n/a |
| t_grad/far-1.6e7 | exact | grad2 | = | = | n/a |
| t_grad/far-1.6e7 | exact | grad3 | = | = | n/a |
| t_fbm/far-1.6e7 | exact | fbm3x8 | = | = | n/a |
| t_value/small | exact | value2 | 62389/65536 ≤192ulp | = | n/a |
| t_value/small | exact | value3 | 62552/65536 ≤64ulp | = | n/a |
| t_grad/small | exact | grad2 | = | = | n/a |
| t_grad/small | exact | grad3 | = | = | n/a |
| t_fbm/small | exact | fbm3x8 | = | = | n/a |
| t_value/tiny | exact | value2 | = | = | n/a |
| t_value/tiny | exact | value3 | = | = | n/a |
| t_grad/tiny | exact | grad2 | 64111/65536 ≤35584955ulp | 64111/65536 ≤35584955ulp | n/a |
| t_grad/tiny | exact | grad3 | 63406/65536 ≤35607280ulp | 63406/65536 ≤35607280ulp | n/a |
| t_fbm/tiny | exact | fbm3x8 | 64234/65536 ≤17087363ulp | 64234/65536 ≤17087363ulp | n/a |
| t_value/grid-2^-16 | exact | value2 | 60496/65536 ≤512ulp | = | n/a |
| t_value/grid-2^-16 | exact | value3 | 60673/65536 ≤2048ulp | = | n/a |
| t_grad/grid-2^-16 | exact | grad2 | = | = | n/a |
| t_grad/grid-2^-16 | exact | grad3 | = | = | n/a |
| t_fbm/grid-2^-16 | exact | fbm3x8 | = | = | n/a |
| t_muladd/typical | exact | a*b+c | = | = | n/a |
| t_muladd/typical | exact | a*b-c | = | = | n/a |
| t_muladd/typical | exact | a*b+c*d | = | = | n/a |
| t_muladd/typical | exact | c-a*b | = | = | n/a |
| t_hwmath/typical | unreliable | a/b | = | = | n/a |
| t_hwmath/typical | unreliable | sqrt | = | = | n/a |
| t_hwmath/typical | unreliable | sin | 55436/65536 ≤2ulp | 55436/65536 ≤2ulp | n/a |
| t_hwmath/typical | unreliable | exp2 | 23348/65536 ≤8279835ulp | 23348/65536 ≤8279835ulp | n/a |
| t_hwmath/bits | unreliable | a/b | 62449/65536 | 62449/65536 | n/a |
| t_hwmath/bits | unreliable | sqrt | 65159/65536 | 65159/65536 | n/a |
| t_hwmath/bits | unreliable | sin | 37506/65536 ≤2130706432ulp | 37506/65536 ≤2130706432ulp | n/a |
| t_hwmath/bits | unreliable | exp2 | 48938/65536 ≤7978134ulp | 48938/65536 ≤7978134ulp | n/a |
| t_softmath/typical | exact | softDiv | = | = | n/a |
| t_softmath/typical | exact | softSqrt | = | = | n/a |
| t_softmath/typical | exact | softSin | = | = | n/a |
| t_softmath/typical | exact | softExp2 | = | = | n/a |
| t_softmath/bits | exact | softDiv | = | = | n/a |
| t_softmath/bits | exact | softSqrt | = | = | n/a |
| t_softmath/bits | exact | softSin | = | = | n/a |
| t_softmath/bits | exact | softExp2 | = | = | n/a |
| t_int/random | mixed | a%b (OpSRem) | = | = | n/a |
| t_int/random | mixed | a/b (OpSDiv) | = | = | n/a |
| t_int/random | mixed | floorMod | = | = | n/a |
| t_int/random | mixed | floorDiv | = | = | n/a |
| t_convert/random | exact | int->float | = | = | n/a |
| t_convert/random | exact | uint->float | = | = | n/a |
| t_convert/random | exact | float->int | = | = | n/a |
| t_convert/random | exact | floor | 65421/65536 ≤1065353216ulp | 65421/65536 ≤1065353216ulp | n/a |
| t_denorm/subnormal | device | x*y | 50002/65536 ≤92256874ulp | 50002/65536 ≤92256874ulp | n/a |
| t_denorm/subnormal | device | x+y | 58683/65536 ≤8387998ulp | 58683/65536 ≤8387998ulp | n/a |
| t_denorm/subnormal | device | x-y | 58739/65536 ≤8387723ulp | 58739/65536 ≤8387723ulp | n/a |
| t_denorm/subnormal | device | floor(x) | 57434/65536 ≤1065353216ulp | 57434/65536 ≤1065353216ulp | n/a |
| t_reduce/256/group | mixed | tree sum | = | = | n/a |
| t_reduce/256/group | mixed | subgroup sum | = | = | n/a |
| t_reduce/256/group | mixed | lanes | = | = | n/a |
| t_noiseq/random-cells | exact | gradNoise3Q | = | = | n/a |
| t_noiseq/random-cells | exact | valueNoise3Q | = | = | n/a |
| t_noiseq/random-cells | exact | fbm3Q x8 | = | = | n/a |
| t_noiseq/near-lattice | exact | gradNoise3Q | = | = | n/a |
| t_noiseq/near-lattice | exact | valueNoise3Q | = | = | n/a |
| t_noiseq/near-lattice | exact | fbm3Q x8 | = | = | n/a |
| t_noisesafe/origin | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/origin | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/origin | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/origin | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/far-1e5 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1e5 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1e5 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/far-1e5 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/far-1e6 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1e6 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1e6 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/far-1e6 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/far-4e6 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-4e6 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-4e6 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/far-4e6 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/far-1.6e7 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/small | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/small | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/small | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/small | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_noisesafe/tiny | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/tiny | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/tiny | exact | gradNoise3 (plain float) | 63356/65536 ≤35630856ulp | 63356/65536 ≤35630856ulp | n/a |
| t_noisesafe/tiny | exact | fbm3 x8 (plain float) | 64254/65536 ≤25373717ulp | 64254/65536 ≤25373717ulp | n/a |
| t_noisesafe/grid-2^-16 | exact | gradNoise3Safe | = | = | n/a |
| t_noisesafe/grid-2^-16 | exact | fbm3Safe x8 | = | = | n/a |
| t_noisesafe/grid-2^-16 | exact | gradNoise3 (plain float) | = | = | n/a |
| t_noisesafe/grid-2^-16 | exact | fbm3 x8 (plain float) | = | = | n/a |
| t_softfast/typical | exact | softDivFast(x,y) | = | = | n/a |
| t_softfast/typical | exact | softSqrtFast(x) | = | = | n/a |
| t_softfast/typical | exact | softDivFast(z,w) | = | = | n/a |
| t_softfast/typical | exact | softSqrtFast(z) | = | = | n/a |
| t_softfast/bits | exact | softDivFast(x,y) | = | = | n/a |
| t_softfast/bits | exact | softSqrtFast(x) | = | = | n/a |
| t_softfast/bits | exact | softDivFast(z,w) | = | = | n/a |
| t_softfast/bits | exact | softSqrtFast(z) | = | = | n/a |
| t_transc/typical | exact | softExp(x) | = | = | n/a |
| t_transc/typical | exact | softLog(y) | = | = | n/a |
| t_transc/typical | exact | softAtan2(z,w) | = | = | n/a |
| t_transc/typical | exact | softPow(y,z) | = | = | n/a |
| t_transc/bits | exact | softExp(x) | = | = | n/a |
| t_transc/bits | exact | softLog(y) | = | = | n/a |
| t_transc/bits | exact | softAtan2(z,w) | = | = | n/a |
| t_transc/bits | exact | softPow(y,z) | = | = | n/a |
| t_transc_hw/typical | unreliable | exp(x) | 12858/65536 ≤8387814ulp | 12858/65536 ≤8387814ulp | n/a |
| t_transc_hw/typical | unreliable | log(y) | 42037/65536 ≤1020351396ulp | 42037/65536 ≤1020351396ulp | n/a |
| t_transc_hw/typical | unreliable | atan2(z,w) | 21253/65536 ≤348ulp | 21253/65536 ≤348ulp | n/a |
| t_transc_hw/typical | unreliable | pow(y,z) | 26785/65536 ≤2139095040ulp | 26785/65536 ≤2139095040ulp | n/a |
| b_fbm/chain | exact | fbm3x8 | = | = | n/a |
| b_div_hw/chain64 | unreliable | q=a/(q+b) | = | = | n/a |
| b_div_soft/chain64 | exact | q=softDiv(a,q+b) | = | = | n/a |
| b_sqrt_hw/chain64 | unreliable | q=sqrt(q+a) | = | = | n/a |
| b_sqrt_soft/chain64 | exact | q=softSqrt(q+a) | = | = | n/a |
| b_sin_hw/chain64 | unreliable | q=sin(q+a) | 46621/65536 ≤7ulp | 46621/65536 ≤7ulp | n/a |
| b_sin_soft/chain64 | exact | q=softSin(q+a) | = | = | n/a |
| b_exp2_hw/chain64 | unreliable | q=exp2(-q)+a | 55970/65536 ≤1ulp | 55970/65536 ≤1ulp | n/a |
| b_exp2_soft/chain64 | exact | q=softExp2(-q)+a | = | = | n/a |
| b_fbmq/chain | exact | fbm3Q x8 | = | = | n/a |
| b_div_fast/chain64 | exact | q=softDivFast(a,q+b) | = | = | n/a |
| b_div_normal/chain64 | exact | q=softDivNormal(a,q+b) | = | = | n/a |
| b_div_rcp/chain64 | exact | q=softDivRcp(a,q+b) | = | = | n/a |
| b_sqrt_fast/chain64 | exact | q=softSqrtFast(q+a) | = | = | n/a |
| b_exp_hw/chain64 | unreliable | q=exp(-q)+a | 57649/65536 ≤1ulp | 57649/65536 ≤1ulp | n/a |
| b_exp_soft/chain64 | exact | q=soft exp(-q)+a | = | = | n/a |
| b_log_hw/chain64 | unreliable | q=log(q+a) | 37965/65536 ≤63ulp | 37965/65536 ≤63ulp | n/a |
| b_log_soft/chain64 | exact | q=soft log(q+a) | = | = | n/a |
| b_atan2_hw/chain64 | unreliable | q=atan2(a,q+b) | 925/65536 ≤45ulp | 925/65536 ≤45ulp | n/a |
| b_atan2_soft/chain64 | exact | q=soft atan2(a,q+b) | = | = | n/a |
| b_pow_hw/chain64 | unreliable | q=pow(a,q/4+1/2) | 20587/65536 ≤6ulp | 20587/65536 ≤6ulp | n/a |
| b_pow_soft/chain64 | exact | q=soft pow(a,q/4+1/2) | = | = | n/a |

### GPU vs GPU (same variant and API, all devices)

Lanes where the devices do not all produce identical bits (precise-dp is compared only where supported):

Hardware GPUs only:

- default@1.4.0 (2 devices): t_grad/tiny[grad2], t_grad/tiny[grad3], t_fbm/tiny[fbm3x8], t_muladd/typical[a*b+c], t_muladd/typical[a*b-c], t_muladd/typical[c-a*b], t_hwmath/typical[a/b], t_hwmath/typical[sqrt], t_hwmath/typical[sin], t_hwmath/typical[exp2], t_hwmath/bits[a/b], t_hwmath/bits[sqrt], t_hwmath/bits[sin], t_hwmath/bits[exp2], t_softmath/typical[softSin], t_softmath/bits[softSin], t_int/random[a%b (OpSRem)], t_convert/random[floor], t_denorm/subnormal[floor(x)], t_reduce/256/group[subgroup sum], t_reduce/256/group[lanes], t_noisesafe/tiny[gradNoise3Safe], t_noisesafe/tiny[fbm3Safe x8], t_noisesafe/tiny[gradNoise3 (plain float)], t_noisesafe/tiny[fbm3 x8 (plain float)], t_transc/typical[softExp(x)], t_transc/typical[softLog(y)], t_transc/typical[softPow(y,z)], t_transc/bits[softExp(x)], t_transc/bits[softLog(y)], t_transc/bits[softPow(y,z)], t_transc_hw/typical[exp(x)], t_transc_hw/typical[log(y)], t_transc_hw/typical[atan2(z,w)], t_transc_hw/typical[pow(y,z)], b_div_hw/chain64[q=a/(q+b)], b_sqrt_hw/chain64[q=sqrt(q+a)], b_sin_hw/chain64[q=sin(q+a)], b_sin_soft/chain64[q=softSin(q+a)], b_exp2_hw/chain64[q=exp2(-q)+a], b_exp_hw/chain64[q=exp(-q)+a], b_exp_soft/chain64[q=soft exp(-q)+a], b_log_hw/chain64[q=log(q+a)], b_log_soft/chain64[q=soft log(q+a)], b_atan2_hw/chain64[q=atan2(a,q+b)], b_pow_hw/chain64[q=pow(a,q/4+1/2)], b_pow_soft/chain64[q=soft pow(a,q/4+1/2)]
- precise@1.4.0 (2 devices): t_hwmath/typical[a/b], t_hwmath/typical[sqrt], t_hwmath/typical[sin], t_hwmath/typical[exp2], t_hwmath/bits[a/b], t_hwmath/bits[sqrt], t_hwmath/bits[sin], t_hwmath/bits[exp2], t_int/random[a%b (OpSRem)], t_convert/random[floor], t_denorm/subnormal[floor(x)], t_reduce/256/group[subgroup sum], t_reduce/256/group[lanes], t_transc_hw/typical[exp(x)], t_transc_hw/typical[log(y)], t_transc_hw/typical[atan2(z,w)], t_transc_hw/typical[pow(y,z)], b_div_hw/chain64[q=a/(q+b)], b_sqrt_hw/chain64[q=sqrt(q+a)], b_sin_hw/chain64[q=sin(q+a)], b_exp2_hw/chain64[q=exp2(-q)+a], b_exp_hw/chain64[q=exp(-q)+a], b_log_hw/chain64[q=log(q+a)], b_atan2_hw/chain64[q=atan2(a,q+b)], b_pow_hw/chain64[q=pow(a,q/4+1/2)]
- precise-dp@1.4.0 (1 devices): single device

Including the software implementation (llvmpipe (LLVM 23.1.5, 256 bits); it does not fuse multiply-add, so agreement with it is a third reference, not cross-vendor evidence):

- default@1.4.0 (3 devices): t_value/origin[value2], t_value/origin[value3], t_grad/origin[grad2], t_grad/origin[grad3], t_fbm/origin[fbm3x8], t_value/far-1e5[value2], t_value/far-1e5[value3], t_grad/far-1e5[grad2], t_grad/far-1e5[grad3], t_fbm/far-1e5[fbm3x8], t_value/far-1e6[value2], t_value/far-1e6[value3], t_grad/far-1e6[grad2], t_grad/far-1e6[grad3], t_fbm/far-1e6[fbm3x8], t_value/far-4e6[value2], t_value/far-4e6[value3], t_grad/far-4e6[grad3], t_fbm/far-4e6[fbm3x8], t_value/small[value2], t_value/small[value3], t_grad/small[grad2], t_grad/small[grad3], t_fbm/small[fbm3x8], t_grad/tiny[grad2], t_grad/tiny[grad3], t_fbm/tiny[fbm3x8], t_value/grid-2^-16[value2], t_value/grid-2^-16[value3], t_grad/grid-2^-16[grad2], t_grad/grid-2^-16[grad3], t_fbm/grid-2^-16[fbm3x8], t_muladd/typical[a*b+c], t_muladd/typical[a*b-c], t_muladd/typical[a*b+c*d], t_muladd/typical[c-a*b], t_hwmath/typical[a/b], t_hwmath/typical[sqrt], t_hwmath/typical[sin], t_hwmath/typical[exp2], t_hwmath/bits[a/b], t_hwmath/bits[sqrt], t_hwmath/bits[sin], t_hwmath/bits[exp2], t_softmath/typical[softSin], t_softmath/typical[softExp2], t_softmath/bits[softSin], t_softmath/bits[softExp2], t_int/random[a%b (OpSRem)], t_convert/random[floor], t_denorm/subnormal[floor(x)], t_reduce/256/group[subgroup sum], t_reduce/256/group[lanes], t_noisesafe/origin[gradNoise3 (plain float)], t_noisesafe/origin[fbm3 x8 (plain float)], t_noisesafe/far-1e5[gradNoise3 (plain float)], t_noisesafe/far-1e5[fbm3 x8 (plain float)], t_noisesafe/far-1e6[gradNoise3 (plain float)], t_noisesafe/far-1e6[fbm3 x8 (plain float)], t_noisesafe/far-4e6[gradNoise3 (plain float)], t_noisesafe/far-4e6[fbm3 x8 (plain float)], t_noisesafe/small[gradNoise3 (plain float)], t_noisesafe/small[fbm3 x8 (plain float)], t_noisesafe/tiny[gradNoise3Safe], t_noisesafe/tiny[fbm3Safe x8], t_noisesafe/tiny[gradNoise3 (plain float)], t_noisesafe/tiny[fbm3 x8 (plain float)], t_noisesafe/grid-2^-16[gradNoise3 (plain float)], t_noisesafe/grid-2^-16[fbm3 x8 (plain float)], t_transc/typical[softExp(x)], t_transc/typical[softLog(y)], t_transc/typical[softAtan2(z,w)], t_transc/typical[softPow(y,z)], t_transc/bits[softExp(x)], t_transc/bits[softLog(y)], t_transc/bits[softAtan2(z,w)], t_transc/bits[softPow(y,z)], t_transc_hw/typical[exp(x)], t_transc_hw/typical[log(y)], t_transc_hw/typical[atan2(z,w)], t_transc_hw/typical[pow(y,z)], b_fbm/chain[fbm3x8], b_div_hw/chain64[q=a/(q+b)], b_sqrt_hw/chain64[q=sqrt(q+a)], b_sin_hw/chain64[q=sin(q+a)], b_sin_soft/chain64[q=softSin(q+a)], b_exp2_hw/chain64[q=exp2(-q)+a], b_exp2_soft/chain64[q=softExp2(-q)+a], b_exp_hw/chain64[q=exp(-q)+a], b_exp_soft/chain64[q=soft exp(-q)+a], b_log_hw/chain64[q=log(q+a)], b_log_soft/chain64[q=soft log(q+a)], b_atan2_hw/chain64[q=atan2(a,q+b)], b_atan2_soft/chain64[q=soft atan2(a,q+b)], b_pow_hw/chain64[q=pow(a,q/4+1/2)], b_pow_soft/chain64[q=soft pow(a,q/4+1/2)]
- precise@1.4.0 (3 devices): t_hwmath/typical[a/b], t_hwmath/typical[sqrt], t_hwmath/typical[sin], t_hwmath/typical[exp2], t_hwmath/bits[a/b], t_hwmath/bits[sqrt], t_hwmath/bits[sin], t_hwmath/bits[exp2], t_int/random[a%b (OpSRem)], t_convert/random[floor], t_denorm/subnormal[floor(x)], t_reduce/256/group[subgroup sum], t_reduce/256/group[lanes], t_transc_hw/typical[exp(x)], t_transc_hw/typical[log(y)], t_transc_hw/typical[atan2(z,w)], t_transc_hw/typical[pow(y,z)], b_div_hw/chain64[q=a/(q+b)], b_sqrt_hw/chain64[q=sqrt(q+a)], b_sin_hw/chain64[q=sin(q+a)], b_exp2_hw/chain64[q=exp2(-q)+a], b_exp_hw/chain64[q=exp(-q)+a], b_log_hw/chain64[q=log(q+a)], b_atan2_hw/chain64[q=atan2(a,q+b)], b_pow_hw/chain64[q=pow(a,q/4+1/2)]
- precise-dp@1.4.0 (1 devices): single device


### Mismatch examples (first differing element per lane, precise variant)

- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_grad/tiny [grad2]: in=(9EBE62C8,274DC4F8,2F783B72,FA6D4562) gpu=00000000 cpu=800000AA
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_grad/tiny [grad3]: in=(2E04F211,AF9CB90A,2D3D8E97,58C68EF6) gpu=00000000 cpu=8000010E
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_fbm/tiny [fbm3x8]: in=(A2B56C8E,A5BEE2EC,23C3E968,F5381444) gpu=00000000 cpu=00000001
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/typical [a/b]: in=(42FE73C3,3F55931B,C00E52A0,3EA49E38) gpu=43187FB4 cpu=43187FB3
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/typical [sqrt]: in=(443051DA,3D059B72,407C31F0,4110B080) gpu=41D474EA cpu=41D474EB
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/typical [sin]: in=(42FE73C3,3F55931B,C00E52A0,3EA49E38) gpu=BF4B5510 cpu=BF4B550F
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/typical [exp2]: in=(3F27E22B,3B9F5764,C017B526,BE907FA0) gpu=3F5283BA cpu=3F5283BB
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/bits [a/b]: in=(00000000,00000001,00000000,00000001) gpu=7FFFFFFF cpu=00000000
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/bits [sqrt]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=1A3504F3
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/bits [sin]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=00000001
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_hwmath/bits [exp2]: in=(00000000,C3000000,00000000,C3000000) gpu=00000000 cpu=00200000
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_int/random [a%b (OpSRem)]: in=(74B94F05,FFFFFFFE,00000324,00000000) gpu=74B94F05 cpu=00000001
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_denorm/subnormal [x*y]: in=(003BFD2D,3F400000,00000000,00000000) gpu=00000000 cpu=002CFDE2
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_denorm/subnormal [x+y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFF
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_denorm/subnormal [x-y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFD
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_reduce/256/group [subgroup sum]: in=(BE860AFE,00000000,00000000,00000000) gpu=47255395 cpu=47255394
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_noisesafe/tiny [gradNoise3 (plain float)]: in=(B241FCC8,2787F61A,262A5AC1,B23EBB26) gpu=00000000 cpu=8000017C
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_noisesafe/tiny [fbm3 x8 (plain float)]: in=(A2C9E5EE,A2C7B27C,2478D1A2,37B2BFA1) gpu=00000000 cpu=80000002
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_transc_hw/typical [exp(x)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=3D302710 cpu=3D30270E
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_transc_hw/typical [log(y)]: in=(428D117C,3D82D541,40F78786,4623881D) gpu=C0300B6B cpu=C0300B6C
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_transc_hw/typical [atan2(z,w)]: in=(BF999B22,4E23E5DD,3969F48A,BB492942) gpu=40446B03 cpu=40446B02
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 t_transc_hw/typical [pow(y,z)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=30890017 cpu=30890021
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_div_hw/chain64 [q=a/(q+b)]: in=(00000004,00000000,00000000,00000000) gpu=3F0D27C5 cpu=3F0D27C4
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_sqrt_hw/chain64 [q=sqrt(q+a)]: in=(00000000,00000000,00000000,00000000) gpu=3FE906A3 cpu=3FE906A4
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_sin_hw/chain64 [q=sin(q+a)]: in=(00000000,00000000,00000000,00000000) gpu=3F4504F9 cpu=3F4504F7
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_exp2_hw/chain64 [q=exp2(-q)+a]: in=(00000013,00000000,00000000,00000000) gpu=3FC3A25D cpu=3FC3A25E
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_exp_hw/chain64 [q=exp(-q)+a]: in=(00000007,00000000,00000000,00000000) gpu=3FA6ACC2 cpu=3FA6ACC3
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_log_hw/chain64 [q=log(q+a)]: in=(00000002,00000000,00000000,00000000) gpu=3F5C2A36 cpu=3F5C2A37
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_atan2_hw/chain64 [q=atan2(a,q+b)]: in=(00000002,00000000,00000000,00000000) gpu=3F02FC68 cpu=3F02FC67
- NVIDIA GeForce RTX 3080 Ti API 1.4.0 b_pow_hw/chain64 [q=pow(a,q/4+1/2)]: in=(00000004,00000000,00000000,00000000) gpu=3FB4799D cpu=3FB4799C
- AMD Radeon(TM) Graphics API 1.4.0 t_grad/tiny [grad2]: in=(9EBE62C8,274DC4F8,2F783B72,FA6D4562) gpu=00000000 cpu=800000AA
- AMD Radeon(TM) Graphics API 1.4.0 t_grad/tiny [grad3]: in=(2E04F211,AF9CB90A,2D3D8E97,58C68EF6) gpu=00000000 cpu=8000010E
- AMD Radeon(TM) Graphics API 1.4.0 t_fbm/tiny [fbm3x8]: in=(A2B56C8E,A5BEE2EC,23C3E968,F5381444) gpu=00000000 cpu=00000001
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/typical [a/b]: in=(4004B189,367073A6,C03FCE5A,BF78AD74) gpu=490D4619 cpu=490D4618
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/typical [sqrt]: in=(443051DA,3D059B72,407C31F0,4110B080) gpu=41D474EA cpu=41D474EB
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/typical [sin]: in=(4004B189,367073A6,C03FCE5A,BF78AD74) gpu=BE13940A cpu=BE139405
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/typical [exp2]: in=(42FE73C3,3F55931B,C00E52A0,3EA49E38) gpu=3F9FF467 cpu=3F9FF468
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/bits [a/b]: in=(00000000,00000001,00000000,00000001) gpu=FFC00000 cpu=00000000
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/bits [sqrt]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=1A3504F3
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/bits [sin]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=00000001
- AMD Radeon(TM) Graphics API 1.4.0 t_hwmath/bits [exp2]: in=(00000000,40490FDB,00000000,40490FDB) gpu=410D331C cpu=410D331D
- AMD Radeon(TM) Graphics API 1.4.0 t_convert/random [floor]: in=(F046133B,15600F2A,CEA07486,8040D250) gpu=80000000 cpu=BF800000
- AMD Radeon(TM) Graphics API 1.4.0 t_denorm/subnormal [x*y]: in=(003BFD2D,3F400000,00000000,00000000) gpu=00000000 cpu=002CFDE2
- AMD Radeon(TM) Graphics API 1.4.0 t_denorm/subnormal [x+y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFF
- AMD Radeon(TM) Graphics API 1.4.0 t_denorm/subnormal [x-y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFD
- AMD Radeon(TM) Graphics API 1.4.0 t_denorm/subnormal [floor(x)]: in=(80676311,BF800000,00000000,00000000) gpu=80000000 cpu=BF800000
- AMD Radeon(TM) Graphics API 1.4.0 t_reduce/256/group [subgroup sum]: in=(BE860AFE,00000000,00000000,00000000) gpu=47255395 cpu=47255394
- AMD Radeon(TM) Graphics API 1.4.0 t_noisesafe/tiny [gradNoise3 (plain float)]: in=(B241FCC8,2787F61A,262A5AC1,B23EBB26) gpu=00000000 cpu=8000017C
- AMD Radeon(TM) Graphics API 1.4.0 t_noisesafe/tiny [fbm3 x8 (plain float)]: in=(A2C9E5EE,A2C7B27C,2478D1A2,37B2BFA1) gpu=00000000 cpu=80000002
- AMD Radeon(TM) Graphics API 1.4.0 t_transc_hw/typical [exp(x)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=3D302710 cpu=3D30270E
- AMD Radeon(TM) Graphics API 1.4.0 t_transc_hw/typical [log(y)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=3ED54122 cpu=3ED54123
- AMD Radeon(TM) Graphics API 1.4.0 t_transc_hw/typical [atan2(z,w)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=BFCB78CF cpu=BFCB78D0
- AMD Radeon(TM) Graphics API 1.4.0 t_transc_hw/typical [pow(y,z)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=3089002F cpu=30890021
- AMD Radeon(TM) Graphics API 1.4.0 b_div_hw/chain64 [q=a/(q+b)]: in=(00000004,00000000,00000000,00000000) gpu=3F0D27C5 cpu=3F0D27C4
- AMD Radeon(TM) Graphics API 1.4.0 b_sqrt_hw/chain64 [q=sqrt(q+a)]: in=(0000000F,00000000,00000000,00000000) gpu=3FD51D1F cpu=3FD51D20
- AMD Radeon(TM) Graphics API 1.4.0 b_sin_hw/chain64 [q=sin(q+a)]: in=(00000001,00000000,00000000,00000000) gpu=3F1481A0 cpu=3F14819E
- AMD Radeon(TM) Graphics API 1.4.0 b_exp2_hw/chain64 [q=exp2(-q)+a]: in=(00000096,00000000,00000000,00000000) gpu=3FB4C6D0 cpu=3FB4C6D1
- AMD Radeon(TM) Graphics API 1.4.0 b_exp_hw/chain64 [q=exp(-q)+a]: in=(00000007,00000000,00000000,00000000) gpu=3FA6ACC2 cpu=3FA6ACC3
- AMD Radeon(TM) Graphics API 1.4.0 b_log_hw/chain64 [q=log(q+a)]: in=(00000002,00000000,00000000,00000000) gpu=3F5C2A36 cpu=3F5C2A37
- AMD Radeon(TM) Graphics API 1.4.0 b_atan2_hw/chain64 [q=atan2(a,q+b)]: in=(00000001,00000000,00000000,00000000) gpu=3F2EC69C cpu=3F2EC69B
- AMD Radeon(TM) Graphics API 1.4.0 b_pow_hw/chain64 [q=pow(a,q/4+1/2)]: in=(00000003,00000000,00000000,00000000) gpu=3F8F881E cpu=3F8F881F
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_grad/tiny [grad2]: in=(9EBE62C8,274DC4F8,2F783B72,FA6D4562) gpu=00000000 cpu=800000AA
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_grad/tiny [grad3]: in=(2E04F211,AF9CB90A,2D3D8E97,58C68EF6) gpu=00000000 cpu=8000010E
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_fbm/tiny [fbm3x8]: in=(A2B56C8E,A5BEE2EC,23C3E968,F5381444) gpu=00000000 cpu=00000001
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/typical [sin]: in=(4004B189,367073A6,C03FCE5A,BF78AD74) gpu=BE139404 cpu=BE139405
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/typical [exp2]: in=(3EF656DE,43BEBFAF,407FF0D6,3F00F7B4) gpu=3FB57E86 cpu=3FB57E84
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/bits [a/b]: in=(00000000,00000001,00000000,00000001) gpu=FFC00000 cpu=00000000
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/bits [sqrt]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=1A3504F3
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/bits [sin]: in=(00000001,00000000,00000001,00000000) gpu=00000000 cpu=00000001
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_hwmath/bits [exp2]: in=(00000000,3F000000,00000000,3F000000) gpu=3FB504F5 cpu=3FB504F3
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_convert/random [floor]: in=(F046133B,15600F2A,CEA07486,8040D250) gpu=80000000 cpu=BF800000
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_denorm/subnormal [x*y]: in=(003BFD2D,3F400000,00000000,00000000) gpu=00000000 cpu=002CFDE2
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_denorm/subnormal [x+y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFF
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_denorm/subnormal [x-y]: in=(02B6EDFE,00000010,00000000,00000000) gpu=02B6EDFE cpu=02B6EDFD
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_denorm/subnormal [floor(x)]: in=(80676311,BF800000,00000000,00000000) gpu=80000000 cpu=BF800000
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_noisesafe/tiny [gradNoise3 (plain float)]: in=(B241FCC8,2787F61A,262A5AC1,B23EBB26) gpu=00000000 cpu=8000017C
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_noisesafe/tiny [fbm3 x8 (plain float)]: in=(A2C9E5EE,A2C7B27C,2478D1A2,37B2BFA1) gpu=00000000 cpu=80000002
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_transc_hw/typical [exp(x)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=3D302712 cpu=3D30270E
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_transc_hw/typical [log(y)]: in=(42A01A9C,00203683,C86649B2,3D96A123) gpu=FF800000 cpu=C2B16EB3
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_transc_hw/typical [atan2(z,w)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=BFCB78CD cpu=BFCB78D0
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 t_transc_hw/typical [pow(y,z)]: in=(C0495EE0,3FC22204,C2470C32,BF6FE143) gpu=30890018 cpu=30890021
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_sin_hw/chain64 [q=sin(q+a)]: in=(00000001,00000000,00000000,00000000) gpu=3F14819F cpu=3F14819E
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_exp2_hw/chain64 [q=exp2(-q)+a]: in=(00000007,00000000,00000000,00000000) gpu=3FB4203E cpu=3FB4203D
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_exp_hw/chain64 [q=exp(-q)+a]: in=(00000005,00000000,00000000,00000000) gpu=3FD568CD cpu=3FD568CC
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_log_hw/chain64 [q=log(q+a)]: in=(00000002,00000000,00000000,00000000) gpu=3F5C2A36 cpu=3F5C2A37
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_atan2_hw/chain64 [q=atan2(a,q+b)]: in=(00000000,00000000,00000000,00000000) gpu=3F04BCDB cpu=3F04BCEE
- llvmpipe (LLVM 23.1.5, 256 bits) API 1.4.0 b_pow_hw/chain64 [q=pow(a,q/4+1/2)]: in=(00000000,00000000,00000000,00000000) gpu=3FB42B16 cpu=3FB42B14

