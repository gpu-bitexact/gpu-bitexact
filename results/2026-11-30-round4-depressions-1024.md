# bitexact-check depressions

- date: 2026-11-30 11:40
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 871 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | tile relaxation / tile relaxation | = / = / = / = / = / = / = / = / = | 35.2 (11.3 / 8.6 / 12.8) | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | Borůvka basins / min-hooking | = / = / = / = / = / = / = / = / = | 15.6 (2.4 / 9.7 / 1.0) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | tile relaxation / tile relaxation | = / = / = / = / = / = / = / = / = | 372.5 (105.7 / 73.3 / 147.5) | 64 / 48 / 48, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | Borůvka basins / min-hooking | = / = / = / = / = / = / = / = / = | 165.3 (31.6 / 73.2 / 14.6) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |

