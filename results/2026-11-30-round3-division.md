# bitexact-check bench

- date: 2026-11-30 10:39
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Cost

GPU time per dispatch from timestamps. Variants are interleaved over 5 rounds of 15 dispatches; the value is the median of the per-round medians. b_fbm = 8 octaves of 3D gradient noise per thread; the other kernels run a dependent chain of 64 operations per thread (for division the divisor changes every step, so 1/b cannot be hoisted). Inputs are generated in the kernel, output goes to device-local memory.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0, 4194304 threads

| kernel | default µs | precise µs | precise / default |
|---|---|---|---|
| b_div_hw | 131.1 | 128.0 | 0.977 |
| b_div_soft | 3586.0 | 3587.1 | 1.000 |
| b_div_fast | 932.1 | 922.6 | 0.990 |
| b_div_normal | 845.8 | 845.8 | 1.000 |
| b_div_rcp | 977.9 | 970.8 | 0.993 |
| d_div3 | 336.9 | 337.9 | 1.003 |
| d_div0 | 451.6 | 452.6 | 1.002 |
| d_div1 | 649.9 | 655.4 | 1.008 |
| d_div2 | 629.8 | 625.7 | 0.993 |
| d_div4 | 293.9 | 611.3 | 2.080 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 128.0 | 3587.1 | 28.02 | 0.0134 |
| div_fast | 128.0 | 922.6 | 7.21 | 0.0034 |
| div_normal | 128.0 | 845.8 | 6.61 | 0.0032 |
| div_rcp | 128.0 | 970.8 | 7.58 | 0.0036 |

### AMD Radeon(TM) Graphics, API 1.4.0, 1048576 threads

| kernel | default µs | precise µs | precise-dp µs | precise / default | precise-dp / default |
|---|---|---|---|---|---|
| b_div_hw | 1081.1 | 1082.8 | 3002.5 | 1.002 | 2.777 |
| b_div_soft | 43381.7 | 43393.0 | 43391.4 | 1.000 | 1.000 |
| b_div_fast | 12272.6 | 12279.0 | 14369.8 | 1.001 | 1.171 |
| b_div_normal | 10615.4 | 10621.6 | 12712.2 | 1.001 | 1.198 |
| b_div_rcp | 13176.0 | 13182.9 | 15537.7 | 1.001 | 1.179 |
| d_div3 | 3471.8 | 3479.2 | 5598.0 | 1.002 | 1.612 |
| d_div0 | 4414.1 | 4421.2 | 7008.4 | 1.002 | 1.588 |
| d_div1 | 8561.3 | 8569.5 | 10779.3 | 1.001 | 1.259 |
| d_div2 | 8326.2 | 8333.6 | 10542.4 | 1.001 | 1.266 |
| d_div4 | 6759.8 | 9003.2 | 11491.3 | 1.332 | 1.700 |

| operation | hardware µs | software µs | software / hardware (precise) | amortized ns per software op |
|---|---|---|---|---|
| div_soft | 1082.8 | 43393.0 | 40.07 | 0.6466 |
| div_fast | 1082.8 | 12279.0 | 11.34 | 0.1830 |
| div_normal | 1082.8 | 10621.6 | 9.81 | 0.1583 |
| div_rcp | 1082.8 | 13182.9 | 12.17 | 0.1964 |

