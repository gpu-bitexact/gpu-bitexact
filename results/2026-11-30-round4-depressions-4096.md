# bitexact-check depressions

- date: 2026-11-30 11:40
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 4096² 8102 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | tile relaxation / tile relaxation | = / = / = / = / = / = / = / = / = | 587.4 (167.5 / 131.4 / 254.1) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka basins / min-hooking | = / = / = / = / = / = / = / = / = | 223.5 (50.9 / 124.7 / 15.4) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | tile relaxation / tile relaxation | = / = / = / = / = / = / = / = / = | 17317.0 (4681.8 / 4075.0 / 7347.1) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka basins / min-hooking | = / = / = / = / = / = / = / = / = | 7136.9 (1397.5 / 4086.1 / 423.5) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

