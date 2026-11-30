# bitexact-check logulp

- date: 2026-11-30 12:28
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Table log vs rational log: all positive normal inputs

All 2130706432 positive normal floats, 33s (Slang CPU build, reference: double log rounded to float).

| function | max ulp | mean ulp | exact | 1 ulp | >1 ulp | worst x |
|---|---|---|---|---|---|---|
| softLog | 1 | 0.0006 | 2129463257 | 1243175 | 0 | 4.5762645E+14 (0x57D01ABB) |
| softLogRational | 1 | 0.0063 | 2117253870 | 13452562 | 0 | 4.57532196E+14 (0x57D00FC2) |
| softLog2 | 1 | 0.0003 | 2130027113 | 679319 | 0 | 4.57655039E+14 (0x57D01E0F) |
| softLog2Rational | 2 | 0.0068 | 2116178664 | 14525289 | 2479 | 0.707189381 (0x3F350A5D) |

