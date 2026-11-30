# bitexact-check logulp

- date: 2026-11-30 11:30
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Table log vs rational log: all positive normal inputs

All 2130706432 positive normal floats, 24s (Slang CPU build, reference: double log rounded to float).

| function | max ulp | mean ulp | exact | 1 ulp | >1 ulp | worst x |
|---|---|---|---|---|---|---|
| softLog | 1 | 0.0002 | 2130353723 | 352709 | 0 | 4.42005948E-29 (0x10601FA7) |
| softLogRational | 1 | 0.0063 | 2117253870 | 13452562 | 0 | 4.41823887E-29 (0x10600805) |
| softLog2 | 1 | 0.0002 | 2130219834 | 486598 | 0 | 4.42821368E-29 (0x10608980) |
| softLog2Rational | 2 | 0.0068 | 2116178664 | 14525289 | 2479 | 0.707189381 (0x3F350A5D) |

