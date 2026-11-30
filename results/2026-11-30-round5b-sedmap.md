# bitexact-check sedmap

- date: 2026-11-30 12:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Sediment: where the deposit goes

1024² × 10 steps, G = 0.5, 8 Jacobi rounds per step, against the same run without deposition:

- cells higher with deposition: 626724 (59.8%), total 5.781E+001, largest 2.902E-003
- cells lower with deposition: 2173 (0.2%), total 7.126E-002 (more erosion downstream of the deposits, where the bed is steeper)

| steepest drop of the initial map | cells | raised | mean raise per cell of the class |
|---|---|---|---|
| < 0.0005 (flats, valley floors) | 17081 | 1845 | 9.29E-006 |
| 0.0005 – 0.002 | 11683 | 4179 | 3.72E-005 |
| 0.002 – 0.008 | 102684 | 49055 | 4.25E-005 |
| > 0.008 (slopes) | 917128 | 571645 | 5.76E-005 |

Map: `2026-11-30-round5b-sediment-1024.png` (square-root scale: mid-gray = no difference, white = most deposition, 2.90E-003).

