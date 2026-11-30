# bitexact-check cputerrain

- date: 2026-11-30 10:44
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## No-GPU path: the depression pipeline on the CPU

Slang CPU build: `bx_cpu.clang.dll`; machine: 16 hardware threads.

| map | implementation | threads | W / dist / label / receivers / area vs C# reference | sweeps (fill / dist / label / area) | ms (of which heights) |
|---|---|---|---|---|---|
| 1024² | hand C# (priority-flood, BFS) | 1–16 | (reference) | | 1254 |
| 1024² | Slang CPU (in-place sweeps) | 1 | = / = / = / = / = | 17 / 13 / 10 / 82 | 2400 (606) |
| 1024² | Slang CPU (in-place sweeps) | 8 | = / = / = / = / = | 27 / 21 / 22 / 94 | 529 (87) |
| 1024² | Slang CPU (in-place sweeps) | 16 | = / = / = / = / = | 45 / 31 / 37 / 114 | 678 (67) |
| 1024² | lavapipe running the GPU kernels | 16 (llvmpipe) | = / = / = / = / = | (GPU passes 64 / 48 / 48) | 1921 wall (1871 device) |
| 4096² | hand C# (priority-flood, BFS) | 1–16 | (reference) | | 7043 |
| 4096² | Slang CPU (in-place sweeps) | 1 | = / = / = / = / = | 44 / 44 / 40 / 221 | 94705 (9650) |
| 4096² | Slang CPU (in-place sweeps) | 8 | = / = / = / = / = | 60 / 52 / 50 / 231 | 21367 (1450) |
| 4096² | Slang CPU (in-place sweeps) | 16 | = / = / = / = / = | 78 / 64 / 64 / 247 | 16628 (894) |
| 4096² | lavapipe running the GPU kernels | 16 (llvmpipe) | = / = / = / = / = | (GPU passes 224 / 168 / 160) | 79148 wall (78936 device) |

