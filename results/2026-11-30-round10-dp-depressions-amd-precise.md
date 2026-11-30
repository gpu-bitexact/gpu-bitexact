# bitexact-check depressions

- date: 2026-11-30 16:46
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 1024² 1156 ms; 4096² 15668 ms

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 1024² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 135.4 (39.0 / 29.8 / 18.6) | 6 / 48 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 1024² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 1567 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 131.9 (NaN / NaN / NaN) | 6 / 128 / 14, 16 / 12 / 11 | 6180 lakes, 431055 lake cells, largest 100970 cells (catchment 156168); largest drainage area 279117 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 2831.9 (912.6 / 553.8 / 358.2) | 9 / 128 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | GPU-driven: Borůvka / active tiles / hooking, 1 submission, 2697 steps; dist = recorded bound | = / = / = / = / = / = / = / = / = | 2835.7 (NaN / NaN / NaN) | 9 / 512 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

