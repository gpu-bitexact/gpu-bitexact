# bitexact-check chunks

- date: 2026-11-30 10:43
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Chunked computation of the 1024² depression pipeline (precise variant)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 289 | 750 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 303 | 618 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 132 | 244 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 123 | 239 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 77 | 120 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 36 | 50 |

### AMD Radeon(TM) Graphics, API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 555 | 964 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 576 | 844 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 483 | 564 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 475 | 559 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 539 | 575 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 504 | 516 |

### llvmpipe (LLVM 23.1.5, 256 bits), API 1.4.0

| chunk | order | W / dist / label / receivers / area vs whole map | sweeps (fill / dist / label / area) | dispatches / submits | GPU ms | wall ms |
|---|---|---|---|---|---|---|
| 128² | rows | = / = / = / = / = | 8 / 8 / 9 / 11 | 14508 / 3552 | 3982 | 4581 |
| 128² | random | = / = / = / = / = | 8 / 8 / 8 / 10 | 14324 / 3506 | 4381 | 5003 |
| 256² | reverse | = / = / = / = / = | 5 / 5 / 6 / 6 | 3600 / 885 | 3245 | 3416 |
| 256² | columns | = / = / = / = / = | 6 / 6 / 6 / 8 | 3676 / 904 | 2908 | 3076 |
| 512² | random | = / = / = / = / = | 5 / 5 / 5 / 5 | 1244 / 311 | 2768 | 2835 |
| 1024² | rows | = / = / = / = / = | 2 / 2 / 2 / 2 | 233 / 62 | 2480 | 2507 |

