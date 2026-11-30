# bitexact-check gpudriven

- date: 2026-11-30 15:45
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Erosion steps: host-driven against GPU-driven (one command buffer)

Submissions include the initial height map and the final readbacks (host-driven: heights, area; GPU-driven: status, one control word block per step, heights, area). GPU ms = sum of the timestamped submissions; wall ms = the whole call, readbacks included. Median of interleaved repeats.

Sediment: deposition coefficient G = 0.5, 8 Jacobi rounds per step.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | pipeline | submissions | GPU ms | wall ms | rounds per step, bits |
|---|---|---|---|---|---|
| 1024² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 389 | 70.5 | 142.0 | rounds 12,12,12; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven (Borůvka, active tiles; 7130 steps recorded) | 8 | 69.8 | 97.9 | rounds 12,12,12; vs host-driven: heights =, area =; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven, compact buffers | 8 | 70.8 | 90.6 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 180 MiB / 84 MiB | |
| 4096² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 523 | 732.0 | 1000.7 | rounds 12,12,12 |
| 4096² ×3 | GPU-driven (Borůvka, active tiles; 10877 steps recorded) | 8 | 772.1 | 909.8 | rounds 12,12,12; vs host-driven: heights =, area = |
| 4096² ×3 | GPU-driven, compact buffers | 8 | 777.5 | 865.5 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 2880 MiB / 1344 MiB | |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | pipeline | submissions | GPU ms | wall ms | rounds per step, bits |
|---|---|---|---|---|---|
| 1024² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 389 | 686.7 | 761.0 | rounds 12,12,12; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven (Borůvka, active tiles; 7130 steps recorded) | 8 | 723.5 | 758.6 | rounds 12,12,12; vs host-driven: heights =, area =; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven, compact buffers | 8 | 734.4 | 758.1 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 180 MiB / 84 MiB | |
| 4096² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 523 | 24747.9 | 25827.7 | rounds 12,12,12 |
| 4096² ×3 | GPU-driven (Borůvka, active tiles; 10877 steps recorded) | 8 | 22725.4 | 23339.6 | rounds 12,12,12; vs host-driven: heights =, area = |
| 4096² ×3 | GPU-driven, compact buffers | 8 | 24527.9 | 24878.1 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 2880 MiB / 1344 MiB | |

