# bitexact-selftest summary

- date: 2026-11-30 12:28
- os: Microsoft Windows 10.0.26100
- runtime: .NET 10.0.14
- scope: Vulkan SPIR-V compiled with NoContraction (slangc -fp-mode precise); not WebGPU/WGSL
- cpuReference: ok
- spirv: selftest.precise.spv
- spirvAudit: ok (3 functions, 2 exempted instructions)
- trustedDevices: 2

| # | device | type | driver | API | denorm preserve / flush | RTE | SZInfNan | FMA ext | int64 atomics | probe | verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | NVIDIA GeForce RTX 3080 Ti | discrete | 610.74 | 1.4.341 | False / False | True | True | True | True | pass (20.33 ms) | YES: bit-identical to the CPU reference |
| 1 | AMD Radeon(TM) Graphics | integrated | 26.11.2 (AMD proprietary shader compiler) | 1.4.315 | True / True | True | True | False | True | pass (2.34 ms) | YES: bit-identical to the CPU reference |

Software function time / hardware instruction time (median, 2^20 threads × 64 calls):

| device | softDivFast / a÷b | softDiv / a÷b | detDiv / a÷b | softSqrtFast / sqrt | softSin / sin | softExp / exp | softLog / log | softPow / pow |
|---|---|---|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | ×7.34 | ×27.37 | ×6.31 | ×6.11 | ×5.23 | ×5.71 | ×15.35 | ×25.63 |
| AMD Radeon(TM) Graphics | ×11.34 | ×40.07 | ×9.62 | ×9.93 | ×9.37 | ×8.58 | ×31.21 | ×19.21 |
