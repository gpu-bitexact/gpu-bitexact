# bitexact-check depressions

- date: 2026-11-30 12:33
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 4096² 8075 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | relaxation / relaxation / relaxation | = / = / = / = / = / = / = / = / = | 583.4 (168.1 / 129.8 / 252.7) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / relaxation / hooking | = / = / = / = / = / = / = / = / = | 226.2 (49.7 / 123.6 / 17.7) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / BFS frontier / hooking | = / = / = / = / = / = / = / = / = | 155.7 (51.3 / 53.7 / 17.0) | 9 / 4032 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 160.2 (49.9 / 60.6 / 17.5) | 9 / 160 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill / dist / label | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms total (fill / dist / label) | fill / dist / label passes or rounds, jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|---|
| 4096² | relaxation / relaxation / relaxation | = / = / = / = / = / = / = / = / = | 16942.7 (4652.2 / 3961.2 / 7275.6) | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / relaxation / hooking | = / = / = / = / = / = / = / = / = | 6939.6 (1521.6 / 3958.8 / 334.6) | 9 / 168 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / BFS frontier / hooking | = / = / = / = / = / = / = / = / = | 3401.6 (1533.9 / 334.9 / 358.2) | 9 / 4032 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |
| 4096² | Borůvka / active tiles / hooking | = / = / = / = / = / = / = / = / = | 3689.2 (1559.3 / 561.5 / 421.7) | 9 / 128 / 16, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

