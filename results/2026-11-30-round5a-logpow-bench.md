# bitexact-check bench

- date: 2026-11-30 12:20
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Cost

GPU time per dispatch from timestamps. Variants are interleaved over 5 rounds of 15 dispatches; the value is the median of the per-round medians. b_fbm = 8 octaves of 3D gradient noise per thread; the other kernels run a dependent chain of 64 operations per thread (for division the divisor changes every step, so 1/b cannot be hoisted). Inputs are generated in the kernel, output goes to device-local memory.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0, 4194304 threads

| kernel | default µs | precise µs | precise-la µs | precise / default |
|---|---|---|---|---|
| b_fbm | 554.0 | 554.0 | 550.9 | 1.000 |
| b_log_hw | 116.7 | 116.7 | 117.8 | 1.000 |
| b_log_soft | 1737.9 | 1914.6 | 5020.9 | 1.102 |
| b_log_rat | 1933.3 | 1972.5 | 1961.0 | 1.020 |
| b_pow_hw | 119.8 | 120.5 | 119.8 | 1.006 |
| b_pow_soft | 2527.4 | 4184.5 | 5489.5 | 1.656 |
| b_pow_rat | 3272.6 | 3394.4 | 3407.6 | 1.037 |
| b_powv_hw | 234.5 | 230.0 | 230.4 | 0.981 |
| b_powv_soft | 2086.0 | 3847.6 | 5043.2 | 1.844 |
| b_powv_rat | 3378.2 | 3434.5 | 3436.5 | 1.017 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| log_soft | 116.7 | 1914.6 | 16.40 | 0.0071 |
| pow_soft | 120.5 | 4184.5 | 34.73 | 0.0156 |

### AMD Radeon(TM) Graphics, API 1.4.0, 1048576 threads

| kernel | default µs | precise µs | precise-la µs | precise / default |
|---|---|---|---|---|
| b_fbm | 12397.8 | 12818.7 | 12819.3 | 1.034 |
| b_log_hw | 1028.6 | 1028.8 | 1028.9 | 1.000 |
| b_log_soft | 29991.0 | 32110.8 | 17053.4 | 1.071 |
| b_log_rat | 24208.1 | 26097.5 | 26097.1 | 1.078 |
| b_pow_hw | 1082.0 | 1162.4 | 1162.3 | 1.074 |
| b_pow_soft | 16716.0 | 22325.6 | 30656.5 | 1.336 |
| b_pow_rat | 17786.7 | 19424.4 | 19424.4 | 1.092 |
| b_powv_hw | 1997.8 | 2054.6 | 2054.8 | 1.028 |
| b_powv_soft | 42153.7 | 48474.5 | 33210.2 | 1.150 |
| b_powv_rat | 28690.2 | 32208.9 | 32208.1 | 1.123 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| log_soft | 1028.8 | 32110.8 | 31.21 | 0.4785 |
| pow_soft | 1162.4 | 22325.6 | 19.21 | 0.3327 |

