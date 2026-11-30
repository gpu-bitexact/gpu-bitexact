# bitexact-check basinlib

- date: 2026-11-30 13:45
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Library module bx_basins: GPU, CPU library, C# reference

CPU library: `bx_basins_cpu.clang.dll` (slangc -target cpp of shaders/cpu/bxb_exports.slang, clang++ -O2, one thread).

| map | implementation | W | flat distance | labels | spill-tree edges | per-basin downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / flats / labels / MST / derive) |
|---|---|---|---|---|---|---|---|
| 1024² | C# reference (priority-flood, BFS, labels; Kruskal over all cross-basin cell pairs) | reference | reference | reference | 13967 edges | 13967 basins | 1639 (depressions) / 644 (spill tree) |
| 1024² | CPU library (Slang serial drivers) | = | = | = | 13967 edges | = | 340 / 70 / 95 / 207 / 10 |
| 1024² | GPU kernels, NVIDIA GeForce RTX 3080 Ti; derive by the CPU library (C# derive: =) | = | = | = | 13967 edges | = | 2.4 / 12.5 / 1.0 / 2.3 / 7 (GPU timestamps; derive on the CPU) |
| 1024² | GPU kernels, AMD Radeon(TM) Graphics; derive by the CPU library (C# derive: =) | = | = | = | 13967 edges | = | 34.5 / 16.2 / 18.0 / 33.2 / 7 (GPU timestamps; derive on the CPU) |
| 4096² | C# reference (priority-flood, BFS, labels; Kruskal over all cross-basin cell pairs) | reference | reference | reference | 225013 edges | 225013 basins | 11695 (depressions) / 5033 (spill tree) |
| 4096² | CPU library (Slang serial drivers) | = | = | = | 225013 edges | = | 6909 / 834 / 1524 / 6203 / 193 |
| 4096² | GPU kernels, NVIDIA GeForce RTX 3080 Ti; derive by the CPU library (C# derive: =) | = | = | = | 225013 edges | = | 53.5 / 61.4 / 15.9 / 50.6 / 243 (GPU timestamps; derive on the CPU) |
| 4096² | GPU kernels, AMD Radeon(TM) Graphics; derive by the CPU library (C# derive: =) | = | = | = | 225013 edges | = | 1024.4 / 354.0 / 393.3 / 1375.1 / 210 (GPU timestamps; derive on the CPU) |

