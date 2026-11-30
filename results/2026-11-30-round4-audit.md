# bitexact-check audit

- date: 2026-11-30 11:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## SPIR-V whitelist audit

| module | entry points audited | expected | audit result |
|---|---|---|---|
| selftest.precise (built with -DBX_AUDIT) | all | pass | pass: ok (3 functions, 2 exempted instructions) |
| kernels.audit | probe | pass | pass: ok (3 functions, 2 exempted instructions) |
| kernels.audit | t_softfast, t_transc, t_noiseq, b_div_dekker, x_det, x_det2 | pass | pass: ok (8 functions, 2 exempted instructions) |
| kernels.precise (estimates inlined) | t_softfast | reject | reject: t_softfast: OpFDiv ×2; t_softfast: Sqrt ×2 |
| kernels.audit | t_hwmath | reject | reject: t_hwmath: OpFDiv ×1; t_hwmath: Sqrt ×1; t_hwmath: Sin ×1; t_hwmath: Exp2 ×1 |
| kernels.audit | t_reduce | reject | reject: t_reduce: group/subgroup op 350 ×1; t_reduce: group/subgroup op 333 ×1 |
| kernels.default | probe | reject | reject: probe: float op without NoContraction ×165; probe: OpFDiv ×1; probe: Sqrt ×1 |
| primitives.audit | all | pass | pass: ok (16 functions, 0 exempted instructions) |
| terrain.audit | all | pass | pass: ok (19 functions, 2 exempted instructions) |
| basins.audit | all | pass | pass: ok (12 functions, 0 exempted instructions) |
| fma.precise | x_fma | reject | reject: x_fma: OpFDiv ×2; x_fma: OpFmaKHR ×16; x_fma: FMin ×2 |
| audit/bad_dot.precise | all | reject | reject: main: OpDot ×1 |
| audit/bad_fdiv.precise | all | reject | reject: main: OpFDiv ×1 |
| audit/bad_frem.precise | all | reject | reject: main: OpFRem ×1 |
| audit/bad_lerp.precise | all | reject | reject: main: FMix ×1 |
| audit/bad_minmax.precise | all | reject | reject: main: FMin ×1 |
| audit/bad_smoothstep.precise | all | reject | reject: main: SmoothStep ×1 |
| audit/bad_sqrt.precise | all | reject | reject: main: Sqrt ×1 |
| audit/bad_subgroup.precise | all | reject | reject: main: group/subgroup op 350 ×1 |
| audit/good_muladd.default | all | reject | reject: main: float op without NoContraction ×2 |
| audit/good_muladd.precise | all | pass | pass: ok (1 functions, 0 exempted instructions) |
| good_muladd.precise + RelaxedPrecision | all | reject | reject: (module): RelaxedPrecision ×1 |
| good_muladd.precise + FPFastMathMode AllowContract | all | reject | reject: (module): FPFastMathMode 0x10000 ×1 |
| good_muladd.precise + FPFastMathMode None | all | pass | pass: ok (1 functions, 0 exempted instructions) |

All verdicts as expected.

