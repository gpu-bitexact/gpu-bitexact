# bitexact-check bench

- date: 2026-11-30 11:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Cost

GPU time per dispatch from timestamps. Variants are interleaved over 5 rounds of 15 dispatches; the value is the median of the per-round medians. b_fbm = 8 octaves of 3D gradient noise per thread; the other kernels run a dependent chain of 64 operations per thread (for division the divisor changes every step, so 1/b cannot be hoisted). Inputs are generated in the kernel, output goes to device-local memory.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0, 4194304 threads

| kernel | default µs | precise µs | precise / default |
|---|---|---|---|
| b_fbm | 535.6 | 550.6 | 1.028 |
| b_div_hw | 116.7 | 116.7 | 1.000 |
| b_div_soft | 4058.2 | 4202.0 | 1.035 |
| b_div_fast | 916.5 | 919.6 | 1.003 |
| b_div_normal | 814.1 | 817.2 | 1.004 |
| b_div_rcp | 933.8 | 935.9 | 1.002 |
| b_div_dekker | 1893.8 | 2082.8 | 1.100 |
| b_det_div | 745.5 | 758.8 | 1.018 |
| b_det_rcp | 545.8 | 571.4 | 1.047 |
| b_sqrt_hw | 121.9 | 121.9 | 1.000 |
| b_sqrt_soft | 4740.8 | 4757.5 | 1.004 |
| b_sqrt_fast | 740.4 | 741.4 | 1.001 |
| b_det_sqrt | 784.7 | 811.0 | 1.034 |
| b_rsqrt_hw | 117.8 | 118.8 | 1.009 |
| b_det_rsqrt | 816.1 | 850.1 | 1.042 |
| b_sin_hw | 118.8 | 118.8 | 1.000 |
| b_sin_soft | 550.9 | 677.4 | 1.230 |
| b_exp_hw | 117.8 | 117.8 | 1.000 |
| b_exp_soft | 593.9 | 720.0 | 1.212 |
| b_log_hw | 117.8 | 118.8 | 1.009 |
| b_log_soft | 12387.5 | 12348.1 | 0.997 |
| b_log_rat | 2325.5 | 2352.6 | 1.012 |
| b_atan2_hw | 800.8 | 804.9 | 1.005 |
| b_atan2_soft | 3855.6 | 3968.1 | 1.029 |
| b_pow_hw | 120.8 | 120.8 | 1.000 |
| b_pow_soft | 12987.2 | 13054.3 | 1.005 |
| b_pow_rat | 3115.6 | 3163.0 | 1.015 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 116.7 | 4202.0 | 36.00 | 0.0157 |
| div_fast | 116.7 | 919.6 | 7.88 | 0.0034 |
| div_normal | 116.7 | 817.2 | 7.00 | 0.0030 |
| div_rcp | 116.7 | 935.9 | 8.02 | 0.0035 |
| sqrt_soft | 121.9 | 4757.5 | 39.04 | 0.0177 |
| sqrt_fast | 121.9 | 741.4 | 6.08 | 0.0028 |
| sin_soft | 118.8 | 677.4 | 5.70 | 0.0025 |
| exp_soft | 117.8 | 720.0 | 6.11 | 0.0027 |
| log_soft | 118.8 | 12348.1 | 103.95 | 0.0460 |
| atan2_soft | 804.9 | 3968.1 | 4.93 | 0.0148 |
| pow_soft | 120.8 | 13054.3 | 108.04 | 0.0486 |

### AMD Radeon(TM) Graphics, API 1.4.0, 1048576 threads

| kernel | default µs | precise µs | precise-dp µs | precise / default | precise-dp / default |
|---|---|---|---|---|---|
| b_fbm | 12398.3 | 12819.5 | 12819.9 | 1.034 | 1.034 |
| b_div_hw | 1081.2 | 1082.8 | 3002.3 | 1.001 | 2.777 |
| b_div_soft | 43386.4 | 43391.1 | 43394.6 | 1.000 | 1.000 |
| b_div_fast | 12272.2 | 12279.5 | 14370.6 | 1.001 | 1.171 |
| b_div_normal | 10615.4 | 10622.8 | 12712.4 | 1.001 | 1.198 |
| b_div_rcp | 13176.4 | 13183.2 | 15537.4 | 1.001 | 1.179 |
| b_div_dekker | 24159.9 | 25816.4 | 28588.6 | 1.069 | 1.183 |
| b_det_div | 9478.4 | 10411.8 | 10411.2 | 1.098 | 1.098 |
| b_det_rcp | 5820.6 | 6769.0 | 6768.6 | 1.163 | 1.163 |
| b_sqrt_hw | 1030.4 | 1029.7 | 1029.7 | 0.999 | 0.999 |
| b_sqrt_soft | 60581.6 | 60591.6 | 60588.8 | 1.000 | 1.000 |
| b_sqrt_fast | 10221.3 | 10224.0 | 10224.0 | 1.000 | 1.000 |
| b_det_sqrt | 9042.0 | 9987.0 | 9986.5 | 1.105 | 1.104 |
| b_rsqrt_hw | 1028.4 | 1028.8 | 1028.9 | 1.000 | 1.000 |
| b_det_rsqrt | 9749.6 | 10458.2 | 10459.2 | 1.073 | 1.073 |
| b_sin_hw | 1065.2 | 1066.0 | 1066.0 | 1.001 | 1.001 |
| b_sin_soft | 7393.5 | 9985.1 | 9986.2 | 1.351 | 1.351 |
| b_exp_hw | 1027.4 | 1027.8 | 1028.1 | 1.000 | 1.001 |
| b_exp_soft | 6521.9 | 8820.8 | 8820.8 | 1.352 | 1.352 |
| b_log_hw | 1028.6 | 1028.7 | 1028.8 | 1.000 | 1.000 |
| b_log_soft | 13278.7 | 14695.8 | 14695.4 | 1.107 | 1.107 |
| b_log_rat | 24203.3 | 26089.0 | 27876.0 | 1.078 | 1.152 |
| b_atan2_hw | 9374.4 | 9382.2 | 11269.8 | 1.001 | 1.202 |
| b_atan2_soft | 32433.9 | 33317.0 | 37307.3 | 1.027 | 1.150 |
| b_pow_hw | 1082.0 | 1162.3 | 1162.2 | 1.074 | 1.074 |
| b_pow_soft | 19109.8 | 23565.2 | 23802.0 | 1.233 | 1.246 |
| b_pow_rat | 17790.6 | 19426.1 | 19554.7 | 1.092 | 1.099 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 1082.8 | 43391.1 | 40.07 | 0.6466 |
| div_fast | 1082.8 | 12279.5 | 11.34 | 0.1830 |
| div_normal | 1082.8 | 10622.8 | 9.81 | 0.1583 |
| div_rcp | 1082.8 | 13183.2 | 12.18 | 0.1964 |
| sqrt_soft | 1029.7 | 60591.6 | 58.84 | 0.9029 |
| sqrt_fast | 1029.7 | 10224.0 | 9.93 | 0.1524 |
| sin_soft | 1066.0 | 9985.1 | 9.37 | 0.1488 |
| exp_soft | 1027.8 | 8820.8 | 8.58 | 0.1314 |
| log_soft | 1028.7 | 14695.8 | 14.29 | 0.2190 |
| atan2_soft | 9382.2 | 33317.0 | 3.55 | 0.4965 |
| pow_soft | 1162.3 | 23565.2 | 20.27 | 0.3511 |

