# bitexact-check prims

- date: 2026-11-30 10:42
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Deterministic parallel primitives and flow accumulation (precise variant)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 28 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 44 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 1488 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 1574 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 0.83 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 1.06 ms, same bits) | CPU C# 341 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 10.34 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 17.24 ms, same bits) | CPU C# 1914 ms; largest basin 1637 cells |

### AMD Radeon(TM) Graphics, API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 511 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 724 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 17688 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 17861 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 22.86 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 30.05 ms, same bits) | CPU C# 125 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 453.86 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 562.48 ms, same bits) | CPU C# 1883 ms; largest basin 1637 cells |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| workload | GPU vs CPU | GPU time | notes |
|---|---|---|---|
| tree reduction of 1060921 floats | identical | 81658 µs | (a sequential CPU sum gives 0xCA3BA9F2 vs tree 0xCA3BA7E0: the order is part of the definition) |
| inclusive scan of 1060921 floats | 1060921/1060921 identical | 29222 µs | |
| stable radix sort of 1060921 (key, index) pairs, random keys | 1060921/1060921 identical | 197048 µs | |
| stable radix sort of 1060921 (key, index) pairs, keys & 0x00FF00F0 (many ties) | 1060921/1060921 identical | 129702 µs | |
| flow accumulation 1024² (heights / receivers / drainage area) | 1048576/1048576 / 1048576/1048576 / 1048576/1048576 identical | 32.46 ms GPU (6 doubling rounds ran, GPU-side early exit; all 20 rounds: 228.57 ms, same bits) | CPU C# 116 ms; largest basin 1140 cells |
| flow accumulation 4096² (heights / receivers / drainage area) | 16777216/16777216 / 16777216/16777216 / 16777216/16777216 identical | 260.99 ms GPU (6 doubling rounds ran, GPU-side early exit; all 24 rounds: 578.14 ms, same bits) | CPU C# 1913 ms; largest basin 1637 cells |

