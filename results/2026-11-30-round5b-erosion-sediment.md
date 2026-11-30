# bitexact-check erosion

- date: 2026-11-30 12:45
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Stream-power erosion, implicit steps (precise variant)

dt·K = 0.002, dt·U = 5E-05, m = 1/2, n = 1; receivers over the depression-filled surface; lakes and the map edge are terminal.
Sediment: deposition coefficient G = 0.5, 8 synchronous Jacobi rounds per step (upstream eroded volume in 64-bit fixed point, 2^-32 units).

1024² ×10: largest |h^(k+1) − h^(k)| per Jacobi round in the last step (CPU): 7.59E-005, 2.13E-005, 4.69E-006, 8.05E-007, 1.12E-007, 5.96E-008, 2.98E-008, 2.98E-008
4096² ×3: largest |h^(k+1) − h^(k)| per Jacobi round in the last step (CPU): 8.45E-005, 2.25E-005, 5.93E-006, 1.18E-006, 1.79E-007, 5.96E-008, 5.96E-008, 5.96E-008
CPU reference (C#, parallel where the GPU is): 1024² ×10 8191 ms (38% routing); 4096² ×3 38376 ms (42% routing)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | fill | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|---|
| 1024² | tile relaxation | 10 | = / = | 260 (61% routing) | 26.0 | 12,12,12,12,12,12,12,12,12,12 | mean 1.39E-004, max 9.16E-002 |
| 1024² | Borůvka + BFS frontier | 10 | = / = | 218 (53% routing) | 21.8 | 12,12,12,12,12,12,12,12,12,12 | mean 1.39E-004, max 9.16E-002 |
| 4096² | tile relaxation | 3 | = / = | 1166 (64% routing) | 388.6 | 12,12,12 | mean 6.01E-005, max 7.42E-002 |
| 4096² | Borůvka + BFS frontier | 3 | = / = | 707 (40% routing) | 235.7 | 12,12,12 | mean 6.01E-005, max 7.42E-002 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | fill | steps | heights / last drainage area vs CPU | GPU ms total (routing share) | per step ms | composition rounds per step | relief change |
|---|---|---|---|---|---|---|---|
| 1024² | tile relaxation | 10 | = / = | 3402 (57% routing) | 340.2 | 12,12,12,12,12,12,12,12,12,12 | mean 1.39E-004, max 9.16E-002 |
| 1024² | Borůvka + BFS frontier | 10 | = / = | 2094 (30% routing) | 209.4 | 12,12,12,12,12,12,12,12,12,12 | mean 1.39E-004, max 9.16E-002 |
| 4096² | tile relaxation | 3 | = / = | 45084 (57% routing) | 15028.1 | 12,12,12 | mean 6.01E-005, max 7.42E-002 |
| 4096² | Borůvka + BFS frontier | 3 | = / = | 26723 (26% routing) | 8907.6 | 12,12,12 | mean 6.01E-005, max 7.42E-002 |

