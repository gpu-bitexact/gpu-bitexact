# External runs of bitexact-selftest-cpp v3 (2026-11-30)

v3 ships the probe and every module with RoundingModeRTE 32 declared
(REPORT R7.4). Two testers ran it on AMD GPUs with the LLPC compiler. Only
the model, the driver and the results are recorded. Both ran Windows
(build 26300).

## Devices

| GPU | device id | driver (compiler) | driver version | API | conformance | denorm preserve / flush | RTE f32 | VK_KHR_shader_fma | int64 atomics | verdict |
|---|---|---|---|---|---|---|---|---|---|---|
| AMD Radeon 880M (RDNA3.5, integrated) | 0x150E | 25.12.1 (LLPC) | 2.0.395 | 1.4.349 | 1.4.3.3 | yes / yes | yes | yes | yes | YES: bit-identical to the CPU reference |
| AMD Radeon RX 9070 XT (RDNA4, discrete) | 0x7550 | 26.11.2 (LLPC) | 2.0.416 | 1.4.359 | 1.4.3.3 | yes / yes | yes | yes | yes | YES: bit-identical to the CPU reference |

## Probe and depressions

| GPU | probe lanes differing (contraction / fbm / softmath / integer) | probe ms | depressions 1024² (heights, filled, flat distance, receiver, area) | GPU ms | wall ms | Borůvka rounds | submissions |
|---|---|---|---|---|---|---|---|
| Radeon 880M | 0 / 0 / 0 / 0 | 448.0 | all identical | 46.3 | 66.1 | 6 | 40 |
| RX 9070 XT | 0 / 0 / 0 / 0 | 133.4 | all identical | 12.2 | 29.8 | 6 | 40 |

## Compile variants (diagnostic kernels)

Probe lanes differing (contraction / fbm / softmath / integer) and
diagnostic parts differing. The same on both devices except where noted.

| variant | meant to fail | Radeon 880M | RX 9070 XT |
|---|---|---|---|
| precise (as shipped: NoContraction + RTE) | no | 0/0/0/0, 0 parts | 0/0/0/0, 0 parts |
| no-float-controls (as shipped up to v2) | no | 0/0/1/0, 2 parts | 0/0/1/0, 2 parts |
| denorm-preserve-only | no | 0, 0 parts | 0, 0 parts |
| denorm-preserve | no | 0, 0 parts | 0, 0 parts |
| denorm-ftz | no | 0, 0 parts | 0, 0 parts |
| all-float-controls | no | 0, 0 parts | 0, 0 parts |
| fastmath-none | no | 0, 0 parts | 0, 0 parts |
| inline-estimates | no | 0, 0 parts | 0, 0 parts |
| O0 | no | 0, 0 parts | 0, 0 parts |
| via-glsl (slangc GLSL back end, no NoContraction) | yes | 22/40/55/37, 1047 parts | 22/40/55/0, 1010 parts |
| contraction-allowed | yes | 22/40/55/37, 1047 parts | 22/40/55/0, 1010 parts |

The no-float-controls mismatches, identical on both devices:

| entry | part | input | GPU | CPU |
|---|---|---|---|---|
| 3 | softExp2(a·0.25) | 3FFFFFFF 3FFFFFFF C0800000 00000004 | 3F3504F3 | 3FB504F3 |
| 3 | softExp2 exponent field | same | 0000007E | 0000007F |

That is the value and the cause found in round 7 (`int(floor(x + 0.5))`
without the rounding of `x + 0.5`). With any float-controls mode declared,
it is gone.

## Software function time / hardware instruction time

| ratio | Radeon 880M | RX 9070 XT |
|---|---|---|
| softDivFast / a÷b | 9.89 | 9.78 |
| softDiv / a÷b | 30.65 | 41.91 |
| detDiv / a÷b | 6.46 | 7.23 |
| softSqrtFast / sqrt | 9.16 | 11.65 |
| softSin / sin | 7.31 | 7.94 |
| softExp / exp | 8.27 | 8.28 |
| softLog / log | 13.62 | 17.75 |
| softPow / pow | 22.58 | 11.55 |
| fBm µs | 1378.1 | 409.2 |
