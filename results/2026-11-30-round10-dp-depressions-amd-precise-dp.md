# bitexact-check depressions

- date: 2026-11-30 16:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 2249 ms; 4096² 10256 ms

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 133.3 (36.4 / 30.3 / 17.2) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 1567 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 129.8 (NaN / NaN / NaN) | 6 / 128 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 2903.3 (883.6 / 556.6 / 366.9) | 9 / 128 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 2697 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 3310.6 (NaN / NaN / NaN) | 9 / 512 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

