# bitexact-check exhaustive

- date: 2026-11-30 09:52
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Exhaustive checks (all 2^32 inputs, precise variant)

- NVIDIA GeForce RTX 3080 Ti (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3918805101, 1 ulp 359384981, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 21s
- x_fast on NVIDIA GeForce RTX 3080 Ti: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3168178066/1123938619/2850611, softDivFast(pcg(x'), x) 3168208814/1123905597/2852885, softSqrtFast(x) 2130706432/2164260864/0; 86s; reference: hand-written C#
- x_transc on NVIDIA GeForce RTX 3080 Ti: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 44s; reference: bx_cpu.clang.dll
- AMD Radeon(TM) Graphics (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3956187678, 1 ulp 322002404, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 25s
- x_fast on AMD Radeon(TM) Graphics: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3169506120/1123938619/1522557, softDivFast(pcg(x'), x) 3169539764/1123905597/1521935, softSqrtFast(x) 2130706432/2164260864/0; 98s; reference: hand-written C#
- x_transc on AMD Radeon(TM) Graphics: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 54s; reference: bx_cpu.clang.dll

