# bitexact-check probe

- date: 2026-11-30 11:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Device self-test (probe)

| API | device | SPIR-V variant | result | detail | time ms |
|---|---|---|---|---|---|
| 1.4.0 | NVIDIA GeForce RTX 3080 Ti | precise + -DBX_AUDIT | PASS | all outputs bit-identical to CPU | 448.9 |
| 1.4.0 | NVIDIA GeForce RTX 3080 Ti | precise (estimates inlined) | FAIL | SPIR-V audit: probe: OpFDiv ×1; probe: Sqrt ×1 | 0.0 |
| 1.4.0 | NVIDIA GeForce RTX 3080 Ti | default | FAIL | SPIR-V audit: probe: float op without NoContraction ×165; probe: OpFDiv ×1; probe: Sqrt ×1 | 0.0 |
| 1.4.0 | NVIDIA GeForce RTX 3080 Ti | default (lint off) | FAIL | contraction: 22/64 differ, fbm: 40/64 differ, softmath: 58/64 differ | 296.0 |
| 1.4.0 | AMD Radeon(TM) Graphics | precise + -DBX_AUDIT | PASS | all outputs bit-identical to CPU | 233.7 |
| 1.4.0 | AMD Radeon(TM) Graphics | precise (estimates inlined) | FAIL | SPIR-V audit: probe: OpFDiv ×1; probe: Sqrt ×1 | 0.0 |
| 1.4.0 | AMD Radeon(TM) Graphics | default | FAIL | SPIR-V audit: probe: float op without NoContraction ×165; probe: OpFDiv ×1; probe: Sqrt ×1 | 0.0 |
| 1.4.0 | AMD Radeon(TM) Graphics | default (lint off) | FAIL | contraction: 22/64 differ, fbm: 40/64 differ, softmath: 32/64 differ | 218.5 |

