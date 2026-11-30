# bitexact-check depressions

- date: 2026-11-30 10:42
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Depression handling: fill, flats, lakes, drainage (precise variant)

CPU reference (C#: priority-flood, breadth-first search, sequential accumulation): 4096² 7903 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 4096² | = / = / = / = / = / = / = / = / = | 615.6 | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | heights / W / dist / label / receivers / exits / roots / area / lake stats identical | GPU ms | passes (fill / dist / label), jump rounds (exit / root / area) | lakes |
|---|---|---|---|---|
| 4096² | = / = / = / = / = / = / = / = / = | 17458.3 | 224 / 168 / 160, 16 / 12 / 13 | 83532 lakes, 8141865 lake cells, largest 1597243 cells (catchment 2431385); largest drainage area 4753706 |

