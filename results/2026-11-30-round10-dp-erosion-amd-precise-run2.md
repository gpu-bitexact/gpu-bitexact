# bitexact-check gpudriven

- date: 2026-11-30 16:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Erosion steps: host-driven against GPU-driven (one command buffer)

Submissions include the initial height map and the final readbacks (host-driven: heights, area; GPU-driven: status, one control word block per step, heights, area). GPU ms = sum of the timestamped submissions; wall ms = the whole call, readbacks included. Median of interleaved repeats.

Sediment: deposition coefficient G = 0.5, 8 Jacobi rounds per step.

### AMD Radeon(TM) Graphics, API 1.4.0

| map | pipeline | submissions | GPU ms | wall ms | rounds per step, bits |
|---|---|---|---|---|---|
| 1024² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 389 | 684.0 | 762.8 | rounds 12,12,12; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven (Borůvka, active tiles; 7130 steps recorded) | 8 | 725.1 | 758.0 | rounds 12,12,12; vs host-driven: heights =, area =; vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven, compact buffers | 8 | 724.4 | 748.6 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 180 MiB / 84 MiB | |
| 4096² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 523 | 21502.1 | 22500.8 | rounds 12,12,12 |
| 4096² ×3 | GPU-driven (Borůvka, active tiles; 10877 steps recorded) | 8 | 20767.2 | 21172.9 | rounds 12,12,12; vs host-driven: heights =, area = |
| 4096² ×3 | GPU-driven, compact buffers | 8 | 18654.0 | 18861.6 | vs host-driven: heights =, area = |
|  | device-local bytes per cell (GPU-driven run, all buffers) | 180.0 | compact: 84.0 | 2880 MiB / 1344 MiB | |

