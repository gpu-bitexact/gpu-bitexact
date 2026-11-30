# bitexact-check depressions

- date: 2026-11-30 15:41
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 1124 ms; 4096² 11807 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 11.3 (2.4 / 5.8 / 1.0) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 1567 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 17.1 (NaN / NaN / NaN) | 6 / 128 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 159.7 (48.5 / 65.1 / 15.4) | 9 / 160 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 2697 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 186.4 (NaN / NaN / NaN) | 9 / 512 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 128.2 (34.1 / 29.7 / 17.0) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 1567 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 132.9 (NaN / NaN / NaN) | 6 / 128 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 4488.1 (1454.9 / 553.8 / 749.6) | 9 / 128 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 2697 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 4459.1 (NaN / NaN / NaN) | 9 / 512 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

