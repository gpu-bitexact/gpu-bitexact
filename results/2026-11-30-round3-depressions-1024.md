# bitexact-check depressions

- date: 2026-11-30 10:42
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 1068 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 30.7 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 374.4 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 1024² | = / = / = / = / = / = / = / = / = | 1935.6 | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

