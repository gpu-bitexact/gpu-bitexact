# bitexact-check exhaustive

- date: 2026-11-30 08:39
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Exhaustive unary check (all 2^32 inputs, precise variant)

- NVIDIA GeForce RTX 3080 Ti (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3918805101, 1 ulp 359384981, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 23s
- AMD Radeon(TM) Graphics (API 1.4.0): softSqrt mismatches: 0; softSin mismatches: 0; softExp2 mismatches: 0; CPU softSqrt vs CPU sqrtss mismatches: 0; GPU hardware sqrt vs CPU sqrtss: 0 ulp 3956187678, 1 ulp 322002404, 2 ulp 0, >2 ulp/NaN-vs-number 16777214; time 43s

