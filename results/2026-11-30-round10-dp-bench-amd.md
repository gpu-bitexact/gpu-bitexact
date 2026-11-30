# bitexact-check bench

- date: 2026-11-30 16:43
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Cost

GPU time per dispatch from timestamps. Variants are interleaved over 7 rounds of 15 dispatches; the value is the median of the per-round medians. b_fbm = 8 octaves of 3D gradient noise per thread; the other kernels run a dependent chain of 64 operations per thread (for division the divisor changes every step, so 1/b cannot be hoisted). Inputs are generated in the kernel, output goes to device-local memory.

### AMD Radeon(TM) Graphics, API 1.4.0, 1048576 threads

| kernel | default µs | precise µs | precise-dp µs | precise / default | precise-dp / default |
|---|---|---|---|---|---|
| b_fbm | 12441.8 | 12866.8 | 12866.0 | 1.034 | 1.034 |
| b_fbmq | 17706.2 | 17710.1 | 17707.8 | 1.000 | 1.000 |
| b_div_hw | 1084.9 | 1086.9 | 3012.8 | 1.002 | 2.777 |
| b_div_soft | 43527.2 | 43538.2 | 43535.2 | 1.000 | 1.000 |
| b_sqrt_hw | 1034.2 | 1033.6 | 1033.6 | 0.999 | 0.999 |
| b_sqrt_soft | 60782.9 | 60794.7 | 60797.9 | 1.000 | 1.000 |
| b_sin_hw | 1069.3 | 1070.2 | 1070.3 | 1.001 | 1.001 |
| b_sin_soft | 7423.1 | 10025.2 | 10024.2 | 1.351 | 1.350 |
| b_exp2_hw | 996.2 | 993.3 | 993.3 | 0.997 | 0.997 |
| b_exp2_soft | 6333.2 | 7916.4 | 7918.4 | 1.250 | 1.250 |
| b_div_fast | 12316.7 | 12323.8 | 14422.2 | 1.001 | 1.171 |
| b_div_normal | 10651.8 | 10658.6 | 12758.3 | 1.001 | 1.198 |
| b_div_rcp | 13221.3 | 13229.5 | 15592.7 | 1.001 | 1.179 |
| b_div_det | 13943.1 | 15367.1 | 15366.5 | 1.102 | 1.102 |
| b_div_normal_det | 12277.5 | 13704.3 | 13703.6 | 1.116 | 1.116 |
| b_div_dekker | 24239.4 | 26623.6 | 28679.3 | 1.098 | 1.183 |
| b_det_div | 9514.8 | 10451.8 | 10451.2 | 1.098 | 1.098 |
| b_det_rcp | 5844.1 | 6796.0 | 6796.2 | 1.163 | 1.163 |
| b_det_sqrt | 9076.6 | 10026.5 | 10024.6 | 1.105 | 1.104 |
| b_rsqrt_hw | 1032.6 | 1033.0 | 1032.8 | 1.000 | 1.000 |
| b_det_rsqrt | 9786.6 | 10498.1 | 10499.1 | 1.073 | 1.073 |
| b_log_rat | 24293.9 | 26184.9 | 27981.2 | 1.078 | 1.152 |
| b_pow_rat | 17853.3 | 19495.0 | 19625.1 | 1.092 | 1.099 |
| b_sqrt_fast | 10257.6 | 10261.9 | 10261.2 | 1.000 | 1.000 |
| b_exp_hw | 1031.3 | 1031.9 | 1031.7 | 1.001 | 1.000 |
| b_exp_soft | 6547.1 | 8854.2 | 8854.3 | 1.352 | 1.352 |
| b_log_hw | 1032.6 | 1033.1 | 1033.1 | 1.000 | 1.000 |
| b_log_soft | 30102.0 | 32231.1 | 32228.4 | 1.071 | 1.071 |
| b_atan2_hw | 9412.2 | 11313.5 | 11313.2 | 1.202 | 1.202 |
| b_atan2_soft | 32534.3 | 33426.5 | 37431.7 | 1.027 | 1.151 |
| b_pow_hw | 1086.4 | 1165.8 | 1166.3 | 1.073 | 1.074 |
| b_pow_soft | 16772.0 | 22638.5 | 22635.0 | 1.350 | 1.350 |
| b_powv_hw | 2003.0 | 2062.0 | 2061.2 | 1.029 | 1.029 |
| b_powv_soft | 42283.7 | 48875.0 | 48854.1 | 1.156 | 1.155 |
| b_powv_rat | 28774.1 | 32295.0 | 34095.3 | 1.122 | 1.185 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 1086.9 | 43538.2 | 40.06 | 0.6488 |
| div_fast | 1086.9 | 12323.8 | 11.34 | 0.1836 |
| div_normal | 1086.9 | 10658.6 | 9.81 | 0.1588 |
| div_rcp | 1086.9 | 13229.5 | 12.17 | 0.1971 |
| div_det | 1086.9 | 15367.1 | 14.14 | 0.2290 |
| div_normal_det | 1086.9 | 13704.3 | 12.61 | 0.2042 |
| sqrt_soft | 1033.6 | 60794.7 | 58.82 | 0.9059 |
| sqrt_fast | 1033.6 | 10261.9 | 9.93 | 0.1529 |
| sin_soft | 1070.2 | 10025.2 | 9.37 | 0.1494 |
| exp2_soft | 993.3 | 7916.4 | 7.97 | 0.1180 |
| exp_soft | 1031.9 | 8854.2 | 8.58 | 0.1319 |
| log_soft | 1033.1 | 32231.1 | 31.20 | 0.4803 |
| atan2_soft | 11313.5 | 33426.5 | 2.95 | 0.4981 |
| pow_soft | 1165.8 | 22638.5 | 19.42 | 0.3373 |

