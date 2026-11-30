# Round 8: GPU-driven erosion steps, compact buffers, division without hardware division (2026-11-30)

Machine, drivers and API as in round 7 (RTX 3080 Ti 610.74, AMD iGPU
26.11.2, API 1.4). Every module declares RoundingModeRTE.

## Host-driven against GPU-driven

`bitexact-check gpudriven --api 1.4 --sizes 10:3,12:3 --repeats 3`: three
erosion steps (Borůvka fill, flat distances, receivers, drainage area,
implicit solve) from the same height map.

- **Submissions** include the initial height map and the final readbacks.
  Host-driven: heights and area. GPU-driven: status, one control block per
  step, heights and area.
- **The GPU-driven pipeline** itself is one submission.
- **GPU ms** is the sum over the timestamped submissions. **Wall ms** is the
  whole call, readbacks included, and in the first repeat also pipeline
  creation.
- **Times** are medians of 3 interleaved repeats.

### NVIDIA GeForce RTX 3080 Ti

| map | pipeline | submissions | GPU ms | wall ms | bits |
|---|---|---|---|---|---|
| 1024² ×3 | host-driven (Borůvka, BFS frontier; host checks every batch) | 146 | 44.4 | 88.8 | vs CPU: heights =, area = |
| 1024² ×3 | GPU-driven (Borůvka, active tiles; 4151 steps recorded) | 8 | 33.7 | 58.4 | vs host-driven =, vs CPU = |
| 1024² ×3 | GPU-driven, compact buffers | 8 | 34.6 | 51.3 | vs host-driven = |
| 4096² ×3 | host-driven | 280 | 327.8 | 517.0 | |
| 4096² ×3 | GPU-driven (7442 steps recorded) | 8 | 363.8 | 468.3 | vs host-driven = |
| 4096² ×3 | GPU-driven, compact buffers | 8 | 368.0 | 443.1 | vs host-driven = |

### AMD Radeon integrated (RDNA2)

| map | pipeline | submissions | GPU ms | wall ms | bits |
|---|---|---|---|---|---|
| 1024² ×3 | host-driven | 146 | 231.8 | 286.7 | vs CPU = |
| 1024² ×3 | GPU-driven | 8 | 276.8 | 306.5 | vs host-driven =, vs CPU = |
| 1024² ×3 | GPU-driven, compact buffers | 8 | 274.5 | 296.1 | vs host-driven = |
| 4096² ×3 | host-driven | 280 | 9206.5 | 10723.4 | |
| 4096² ×3 | GPU-driven | 8 | 9151.8 | 9527.7 | vs host-driven = |
| 4096² ×3 | GPU-driven, compact buffers | 8 | 7056.7 | 7357.3 | vs host-driven = |

Composition rounds per step: 12, 12, 12 in every run. No run fell back.

### Device-local memory

Device-local bytes per cell, all buffers of the GPU-driven run:

| plan | bytes per cell | 1024² | 4096² |
|---|---|---|---|
| one buffer per use | 136 | 136 MiB | 2176 MiB |
| compact (stages share the Borůvka scratch) | 76 | 76 MiB | 1216 MiB |

Compact: h, the snapshot h0, hk, W, receivers and solve pointers take
6 words per cell, and the Borůvka scratch 13 N words (N = n + 1). Without
the snapshot it is 72 B per cell, 1152 MiB at 4096².

### Tight bounds

Second run, `--repeats 2`, active-tile bound 176 at 4096² and 56 at 1024²
instead of w/8 (512 and 128):

| map | device | host-driven GPU / wall ms | GPU-driven GPU / wall ms | compact GPU / wall ms |
|---|---|---|---|---|
| 4096² ×3 | NVIDIA | 707.1 / 1124.9 | 381.7 / 503.7 | 387.9 / 480.1 |
| 4096² ×3 | AMD | 9458.5 / 11407.5 | 9559.2 / 10140.5 | 8602.5 / 8808.6 |
| 1024² ×3 | NVIDIA | 45.1 / 371.3 | 38.7 / 100.8 | 44.3 / 134.6 |
| 1024² ×3 | AMD | 244.5 / 383.2 | 279.7 / 305.2 | 280.7 / 300.8 |

5426 and 3719 steps were recorded, and neither run fell back. The shorter
bound did not change the GPU time measurably: the empty dispatches it
removes are not the cost. This run was noisier than the first. NVIDIA's
host-driven 4096² time doubled with nothing changed, and only two repeats
ran.

After moving the loop control into the library (`bn_loop`, slang/bx_basins),
a check at 1024² ×3, one repeat, gave:

- all bits `=` against the host-driven run and the CPU;
- NVIDIA 40.6 / 35.6 / 36.2 ms GPU;
- AMD 231.1 / 277.2 / 281.2 ms GPU.
