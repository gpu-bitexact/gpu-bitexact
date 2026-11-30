# bitexact-check depressions

- date: 2026-11-30 12:26
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 4096² 7969 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | relaxation / relaxation / relaxation | = / = / = / = / = / = / = / = / = | 575.8 (159.8 / 120.3 / 262.0) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / relaxation / hooking | = / = / = / = / = / = / = / = / = | 216.5 (50.4 / 113.1 / 19.9) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / BFS frontier / hooking | = / = / = / = / = / = / = / = / = | 139.1 (44.4 / 50.4 / 14.1) | 9 / 4032 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | relaxation / relaxation / relaxation | = / = / = / = / = / = / = / = / = | 17384.1 (4683.4 / 4100.0 / 7375.3) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / relaxation / hooking | = / = / = / = / = / = / = / = / = | 7239.6 (1491.0 / 4103.2 / 409.0) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / BFS frontier / hooking | = / = / = / = / = / = / = / = / = | 3518.0 (1506.4 / 360.6 / 406.9) | 9 / 4032 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

