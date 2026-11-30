# bitexact-check depressions

- date: 2026-11-30 12:28
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 839 ms

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | relaxation / relaxation / relaxation | = / = / = / = / = / = / = / = / = | 1930.0 (741.8 / 305.8 / 614.5) | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | Borůvka / relaxation / hooking | = / = / = / = / = / = / = / = / = | 773.2 (205.3 / 359.9 / 70.7) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | Borůvka / BFS frontier / hooking | = / = / = / = / = / = / = / = / = | 509.0 (136.0 / 167.9 / 72.3) | 6 / 896 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

