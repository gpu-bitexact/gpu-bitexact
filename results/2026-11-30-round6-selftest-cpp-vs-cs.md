# Self-test: C# (tools/SelfTest) and C++ (tools/SelfTestCpp) on the same machine

Both run with --bench, one after the other. Field by field over the JSON summaries:

- every device field (name, vendor and device ids, type, driver name/info/version, API and conformance versions, float-controls properties, the three feature flags, probe pass and lane mismatches, verdict) is identical;
- different by design: tool, runtime, spirvAudit (not run in the C++ build), probe ms (the C# number includes loading the module through the harness);
- software/hardware ratios: largest relative difference 1.9% (NVIDIA) and 0.2% (AMD);
- only in the C++ summary: fbmUs and depressions1024 (heights, W, flat distances, receivers and area identical to the C# CPU reference on both GPUs).

A first C++ run, before the ratios became the median of three rounds, gave ×3.28 for softExp and ×5.67 for softPow on the RTX 3080 Ti (C#: ×5.68 and ×25.60); the next run gave ×5.82 and ×26.21. A transient on that device, which the median of three rounds now guards against.

## C#

# bitexact-selftest summary

- date: 2026-11-30 13:34
- os: Microsoft Windows 10.0.26100
- runtime: .NET 10.0.14
- scope: Vulkan SPIR-V compiled with NoContraction (slangc -fp-mode precise); not WebGPU/WGSL
- cpuReference: ok
- spirv: selftest.precise.spv
- spirvAudit: ok (3 functions, 2 exempted instructions)
- trustedDevices: 2

| # | device | type | driver | API | denorm preserve / flush | RTE | SZInfNan | FMA ext | int64 atomics | probe | verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | NVIDIA GeForce RTX 3080 Ti | discrete | 610.74 | 1.4.341 | False / False | True | True | True | True | pass (31.17 ms) | YES: bit-identical to the CPU reference |
| 1 | AMD Radeon(TM) Graphics | integrated | 26.11.2 (AMD proprietary shader compiler) | 1.4.315 | True / True | True | True | False | True | pass (2.59 ms) | YES: bit-identical to the CPU reference |

Software function time / hardware instruction time (median, 2^20 threads × 64 calls):

| device | softDivFast / a÷b | softDiv / a÷b | detDiv / a÷b | softSqrtFast / sqrt | softSin / sin | softExp / exp | softLog / log | softPow / pow |
|---|---|---|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | ×7.37 | ×27.43 | ×6.23 | ×6.14 | ×5.23 | ×5.68 | ×15.34 | ×25.60 |
| AMD Radeon(TM) Graphics | ×11.36 | ×40.03 | ×9.63 | ×9.93 | ×9.36 | ×8.58 | ×31.18 | ×19.19 |

## C++

# bitexact-selftest summary

- tool: bitexact-selftest-cpp
- date: 2026-11-30 13:35
- os: Microsoft Windows 10.0.26100
- runtime: C++ (clang 16.0.6), static executable
- scope: Vulkan SPIR-V compiled with NoContraction (slangc -fp-mode precise); not WebGPU/WGSL
- cpuReference: ok
- spirv: selftest.precise.spv
- spirvAudit: not run in the C++ build (the embedded selftest.precise.spv is the module the C# self-test audits)
- trustedDevices: 2

| # | device | type | driver | API | denorm preserve / flush | RTE | SZInfNan | FMA ext | int64 atomics | probe | verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | NVIDIA GeForce RTX 3080 Ti | discrete | 610.74 | 1.4.341 | False / False | True | True | True | True | pass (2.16 ms) | YES: bit-identical to the CPU reference |
| 1 | AMD Radeon(TM) Graphics | integrated | 26.11.2 (AMD proprietary shader compiler) | 1.4.315 | True / True | True | True | False | True | pass (1.28 ms) | YES: bit-identical to the CPU reference |

Software function time / hardware instruction time (median, 2^20 threads × 64 calls):

| device | softDivFast / a÷b | softDiv / a÷b | detDiv / a÷b | softSqrtFast / sqrt | softSin / sin | softExp / exp | softLog / log | softPow / pow |
|---|---|---|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | ×7.43 | ×27.63 | ×6.28 | ×6.15 | ×5.26 | ×5.79 | ×15.54 | ×26.07 |
| AMD Radeon(TM) Graphics | ×11.35 | ×40.04 | ×9.61 | ×9.93 | ×9.37 | ×8.59 | ×31.19 | ×19.20 |

fBm (8 octaves, 2^20 threads) and the depression pipeline on the 1024² map (basin-merging fill, breadth-first flat distances, receivers, drainage area) against the CPU reference:

| device | fBm µs | depressions GPU ms | wall ms | submissions | heights / filled / flat distance / receiver / area |
|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | 148.8 | 25.9 | 37.0 | 40 | = / = / = / = / = |
| AMD Radeon(TM) Graphics | 12837.1 | 81.0 | 96.2 | 40 | = / = / = / = / = |
