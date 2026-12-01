# bitexact-check spvrun

- date: 2026-12-01 10:12
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Poison check: application kernel (1.2 MB, from the round-10 hang report) on AMD Radeon(TM) Graphics

Loop watchdog at set 0, binding 4.

| build | locals poisoned | pipeline build | result | back edges (limit) | watchdog | buffers vs. first run |
|---|---|---|---|---|---|---|
| as built | - | 54.6 s | ok | 292 (1000000) | not tripped | (reference) |
| Zero | 3805 | 53.9 s | ok | 292 (10000) | not tripped | identical |
| A5 | 3805 | 52.4 s | ok | 292 (10000) | not tripped | identical |
| NaN | 3805 | 48.9 s | ok | 292 (10000) | not tripped | identical |

No dependence on uninitialised locals, no runaway loop.

