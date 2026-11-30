# bitexact-check depressions

- date: 2026-11-30 12:03
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 838 ms

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| map | fill / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | tile relaxation / tile relaxation | = / = / = / = / = / = / = / = / = | 1859.0 (782.4 / 315.5 / 588.5) | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | Borůvka basins / min-hooking | = / = / = / = / = / = / = / = / = | 680.1 (121.1 / 355.6 / 68.4) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

