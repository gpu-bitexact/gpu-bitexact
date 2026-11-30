# bitexact-check transfer

- date: 2026-11-30 13:18
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## GPU <-> CPU communication

GPU times from timestamps; host-side times are wall clock (median; a series whose 90th percentile exceeds twice its median was measured once more and is marked †).

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

- queues: family 0: GCT x16, timestamp bits 64; family 1: T x2, timestamp bits 64; family 2: CT x8, timestamp bits 64; family 3: T x1, timestamp bits 32; family 4: T x1, timestamp bits 32; family 5: T x1, timestamp bits 64; opened: main, main-2, async-compute, transfer
- memory: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]
- resizable BAR on: device-local host-visible heap 11 GB (VRAM heap 11 GB)
- D = type 1 (device-local, heap 0); HV = type 3 (host-visible, uncached (write-combined), heap 1); HVC = type 4 (host-visible, cached, heap 1); DV = type 5 (device-local, host-visible, heap 0)

#### Copies

GPU copy time by queue (µs, timestamps; median). up = HV → D (staging upload), down = D → HVC (readback into cached memory), down-uc = D → HV (uncached), D→D = within VRAM:

| size | up main | down main | down-uc main | up from DV main | up async-compute | down async-compute | down-uc async-compute | up from DV async-compute | up transfer | down transfer | down-uc transfer | up from DV transfer | D→D main |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 4 KB | 2.75 | 2.25 | 2.00 | 2.25 | 2.25 | 1.75 | 1.75 | 1.75 | 1.00 | 0.50 | 0.50 | 0.25 | 2.00 |
| 16 KB | 3.00 | 2.50 | 2.50 | 2.25 | 2.75 | 2.00 | 2.00 | 2.00 | 1.25 | 0.75 | 0.75 | 1.00 | 2.75 |
| 64 KB | 5.00 | 4.00 | 4.00 | 3.75 | 4.75 | 3.50 | 3.50 | 3.50 | 3.25 | 2.25 | 2.00 | 1.75 | 4.00 |
| 256 KB | 13.2 | 8.25 | 9.00 | 3.00 | 11.8 | 6.75 | 7.50 | 2.00 | 10.5 | 6.75 | 6.75 | 6.50 | 3.00 |
| 1 MB | 42.0 | 39.8 | 38.8 | 5.25 | 41.0 | 38.5 | 37.5 | 3.75 | 40.0 | 35.0 | 34.8 | 25.5 | 5.00 |
| 4 MB | 160 | 159 | 160 | 14.5 | 158 | 157 | 158 | 13.0 | 157 | 155 | 156 | 102 | 14.2 |
| 16 MB | 627 | 637 | 636 | 48.2 | 626 | 922 | 634 | 46.8 | 625 | 630 | 632 | 402 | 48.2 |
| 64 MB | 2500 | 2542 | 2542 | 182 | 2496 | 3582 | 2541 | 181 | 2497 | 2538 | 2538 | 1606 | 182 |
| 256 MB | 10335 | 10761 | 10844 | 673 | 10926 | 10166 | 10581 | 672 | 9993 | 10170 | 10166 | 5820 | 683 |

Bandwidth at the largest size (GB/s): up main 26.0; down main 24.9; down-uc main 24.8; up from DV main 399.0; up async-compute 24.6; down async-compute 26.4; down-uc async-compute 25.4; up from DV async-compute 399.6; up transfer 26.9; down transfer 26.4; down-uc transfer 26.4; up from DV transfer 46.1; D→D main 393.0

Host side (µs, wall clock, median): memcpy into / out of mapped memory.

| size | into HV (write-combined) | out of HVC (cached) | out of HV (uncached) | into DV (BAR) | out of DV (BAR, ≤ 16 MB) | pageable → pageable (reference) |
|---|---|---|---|---|---|---|
| 4 KB | 0.20 | 0.10 | 11.6 | 0.60 | 65.8 | 0.10 † |
| 16 KB | 0.30 | 0.30 | 47.6 | 0.90 | 269 | 0.30 † |
| 64 KB | 2.00 | 1.20 | 189 | 2.90 | 1123 | 1.20 |
| 256 KB | 8.20 | 4.50 | 812 | 11.5 | 4527 | 3.90 |
| 1 MB | 33.9 | 21.4 | 3340 | 46.7 † | 19670 | 21.2 |
| 4 MB | 132 | 83.6 | 17645 | 184 † | 108997 | 133 |
| 16 MB | 533 | 289 † | 63998 | 812 | 814624 | 622 |
| 64 MB | 2274 | 2642 | – | 11822 | – | 2726 |
| 256 MB | 9646 | 9906 | – | 50116 | – | 10036 |

End to end (µs, wall clock, median): upload = memcpy into HV + record + submit + copy to D + fence wait; readback = record + submit + copy D → HVC + fence wait + memcpy out; direct = memcpy into DV only (the GPU can read it in place).

| size | upload via transfer | upload via main | upload direct to DV | readback via transfer | readback via main |
|---|---|---|---|---|---|
| 4 KB | 71.8 † | 78.3 | 1.50 | 64.1 | 77.9 |
| 16 KB | 58.2 | 86.4 | 1.70 | 61.3 † | 81.2 |
| 64 KB | 81.7 | 86.4 | 9.90 | 118 † | 89.8 † |
| 256 KB | 110 | 125 † | 43.7 | 114 † | 123 |
| 1 MB | 258 † | 277 † | 180 | 257 | 1052 † |
| 4 MB | 851 | 1214 † | 736 | 1178 | 2745 † |
| 16 MB | 3145 | 6360 | 2921 | 3419 | 11235 |
| 64 MB | 13248 | 35405 | 12963 | 40328 | 6262 † |
| 256 MB | 21135 | 21989 | 14722 | 20558 | 22227 |


#### Fixed costs

Wall clock per submission (µs; median / 90th / 99th percentile over 500):

| what | median | p90 | p99 |
|---|---|---|---|
| empty command buffer, submit + fence wait (main) | 59.4 | 73.9 | 442 |
| empty command buffer, submit + fence wait (main-2) | 58.8 | 74.4 | 490 |
| empty command buffer, submit + fence wait (async-compute) | 57.9 | 70.2 | 505 |
| empty command buffer, submit + fence wait (transfer) | 48.1 | 60.9 | 121 |
| one tiny dispatch, submit + fence wait (main) | 70.8 | 88.6 | 750 |
| one tiny dispatch, submit + timeline semaphore host wait (main) | 73.3 | 91.8 | 611 |
| one tiny dispatch through the harness RunSequence (descriptor set, submit, vkQueueWaitIdle) | 95.4 | 128 | 802 |

64 dependent tiny dispatches (µs, median of 21; wall clock and GPU span from timestamps):

| how | wall | GPU span |
|---|---|---|
| one command buffer, barriers between dispatches, one submit | 538 | 328 |
| 64 submissions chained by a timeline semaphore (GPU waits), one host wait | 2042 | 1934 |
| 64 submissions, host waits for each | 5640 | – |

Hand-over: A (a short kernel) on the main queue, then B (a timestamp and a 4-byte copy) once A is done; gap = B's first timestamp − A's last (µs, median of 51). Comparing timestamps of two queues assumes they share one time base; a negative gap would show they do not.

| B on | B waits on the GPU (timeline semaphore) | host waits for A's fence, then submits B |
|---|---|---|
| main | 9.25 | 64.5 |
| main-2 | 218 | 234 |
| async-compute | 52.5 | 65.0 |
| transfer | 44.2 | 57.0 |


#### Copy and compute at the same time

A 256 MB upload (HV → D) on another queue while the main queue runs about 20 ms of compute: an ALU-bound kernel (x_spin, 44407 iterations on 2^20 threads) or a memory-bound one (x_touch, 301 passes over 64 MB). Times in ms from timestamps, median of 5; span = last end − first start over both queues.

| load | copy on | load alone | copy alone | load while copying | copy while loading | span together | serial on main (load then copy) | saved |
|---|---|---|---|---|---|---|---|---|
| ALU | main-2 | 12.9 | 10.9 | 19.8 | 25.8 | 27.6 | 24.8 | -2.79 ms (-11%) |
| ALU | async-compute | 13.2 | 10.9 | 12.9 | 23.1 | 23.1 | 23.3 | 0.23 ms (1%) |
| ALU | transfer | 14.0 | 9.99 | 13.3 | 9.99 | 13.5 | 23.8 | 10.4 ms (43%) |
| memory | main-2 | 11.9 | 11.4 | 27.4 | 26.6 | 27.5 | 22.7 | -4.86 ms (-21%) |
| memory | async-compute | 11.5 | 11.0 | 11.6 | 22.1 | 22.1 | 23.0 | 0.96 ms (4%) |
| memory | transfer | 12.7 | 9.99 | 12.0 | 9.99 | 12.3 | 22.9 | 10.5 ms (46%) |


#### Resident pipeline vs per-step readback

3 erosion steps on the 4096² map (basin-merging fill, BFS flat distances, receivers, drainage area, implicit erosion), heights resident on the GPU. Per-step readback copies heights and drainage area (2 × 64 MB) on the transfer queue into cached host memory and out to arrays. Region = a 256² window of heights quantized to 16 bits on the GPU (128 KB).

| mode | wall ms total | GPU ms (pipeline) | readback ms (wall) | host-waited submissions per step | final heights |
|---|---|---|---|---|---|
| resident, region read once at the end | 671 | 327 | 0.2 | 94 | identical |
| resident, region read after every step | 659 | 328 | 0.6 | 94 | identical |
| full readback after every step | 678 | 329 | 51.1 | 93 | identical |

Wall ms includes building the map, two full reads by the harness at the end (heights and area, the same in every mode) and the host waits of the convergence checks.


#### Stitching: GPU vs CPU round trip

Fill of the 4096² map (W, height keys): (a) basin merging on the whole map on the GPU; (b) read the keys back, per-tile priority-flood (256² tiles, 16 threads) and perimeter graph (261120 labels) on the CPU, upload W. ms, median of 3; GPU ms from timestamps, the rest wall clock. W of (a) and (b): **identical** in all 16777216 cells.

| path | GPU ms | readback | CPU: tiles / graph / apply | upload | end to end (wall) |
|---|---|---|---|---|---|
| (a) whole map on the GPU | 47.0 | – | – | – | 52.3 |
| (b) CPU round trip | – | 13.4 | 432 / 441 / 31.7 | 5.29 | 944 |

Data a perimeter-only hybrid would move (per-tile fill on the GPU, graph on the CPU): 261120 tile-edge cells × (W, label) = 1 MB down, one level per label = 1020 KB up.


#### Device memory per cell

Peak bytes of buffers the harness allocates for one run (it keeps every temporary alive, so this is an upper bound for the same algorithms), per cell of the map:

| run | map | peak | bytes per cell |
|---|---|---|---|
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 2048² | 640 MB | 160.0 |
| erosion step (same routing + implicit solve) | 2048² | 592 MB | 148.0 |
| erosion step with sediment (8 Jacobi rounds) | 2048² | 768 MB | 192.0 |
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 4096² | 2 GB | 160.0 |
| erosion step (same routing + implicit solve) | 4096² | 2 GB | 148.0 |
| erosion step with sediment (8 Jacobi rounds) | 4096² | 3 GB | 192.0 |

Largest square map whose buffers fit a budget (side = √(budget / bytes per cell); in brackets the largest power of two, which the kernels need):

| run | bytes per cell | 4 GB | 6 GB | 8 GB | half of 4 GB | half of 6 GB | half of 8 GB |
|---|---|---|---|---|---|---|---|
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 160.0 | 5181 (4096) | 6345 (4096) | 7327 (4096) | 3664 (2048) | 4487 (4096) | 5181 (4096) |
| erosion step (same routing + implicit solve) | 148.0 | 5387 (4096) | 6598 (4096) | 7618 (4096) | 3809 (2048) | 4665 (4096) | 5387 (4096) |
| erosion step with sediment (8 Jacobi rounds) | 192.0 | 4730 (4096) | 5793 (4096) | 6689 (4096) | 3344 (2048) | 4096 (2048) | 4730 (4096) |


#### Point queries

Heights at K random cells of the 4096² map. GPU: write K indices into mapped memory, one dispatch, fence wait, read K results (wall clock, median of 200). CPU: look up a host copy (wall clock per query over 10^7 queries).

| K | GPU round trip µs | per query µs | GPU results = host copy |
|---|---|---|---|
| 1 | 57.2 | 57.2 | yes |
| 64 | 57.1 | 0.89 | yes |
| 4096 | 70.5 | 0.02 | yes |

CPU lookup (random cells, one thread): 16-bit copy (32 MB) 3.5 ns per query; 32-bit copy (64 MB) 4.2 ns per query (checksum 6330).


#### Frame-like load with background compute

A frame-like load on the main queue (about 4 ms of compute per frame: 3 ms ALU + 1 ms memory, one submission per frame, two frames in flight, 150 frames), submitted back to back (the GPU is never idle) or paced at 60 Hz (a submission every 16.7 ms), while background compute chunks (memory-bound x_touch, about 2 ms or 10 ms each, three in flight) run on another queue, or one chunk is recorded into every frame. Frame = GPU time from its first to its last timestamp; interval = start to start. ms, from timestamps; background work = chunks completed × chunk time alone, per second of wall clock.

| pacing | background | queue priority | frame median | frame p95 | frame max | interval median | interval p95 | background ms of work per s |
|---|---|---|---|---|---|---|---|---|
| back to back | none | – | 4.21 | 5.32 | 6.31 | 4.21 | 5.31 | – |
| back to back | 2 ms chunk recorded into every frame's submission (main) | – | 6.67 | 8.66 | 11.0 | 6.68 | 8.80 | 277 |
| back to back | 2 ms chunks on main-2 | 1 (main queue 1) | 9.39 | 10.6 | 12.5 | 9.41 | 10.6 | 322 |
| back to back | 10 ms chunks on main-2 | 1 (main queue 1) | 9.71 | 10.9 | 11.8 | 9.72 | 10.7 | 362 |
| back to back | 2 ms chunks on async-compute | 1 (main queue 1) | 5.12 | 5.94 | 7.17 | 5.13 | 5.95 | 23.1 |
| back to back | 10 ms chunks on async-compute | 1 (main queue 1) | 5.25 | 6.10 | 7.64 | 5.26 | 6.11 | 37.5 |
| 60 Hz | none | – | 4.92 | 7.34 | 9.71 | 16.7 | 16.9 | – |
| 60 Hz | 2 ms chunk recorded into every frame's submission (main) | – | 8.48 | 11.3 | 12.9 | 16.7 | 16.8 | 119 |
| 60 Hz | 2 ms chunks on main-2 | 1 (main queue 1) | 8.32 | 12.0 | 13.6 | 16.7 | 17.0 | 354 |
| 60 Hz | 10 ms chunks on main-2 | 1 (main queue 1) | 10.2 | 11.2 | 12.2 | 16.6 | 17.0 | 584 |
| 60 Hz | 2 ms chunks on async-compute | 1 (main queue 1) | 4.71 | 5.93 | 6.57 | 16.7 | 16.8 | 360 |
| 60 Hz | 10 ms chunks on async-compute | 1 (main queue 1) | 4.58 | 6.05 | 8.29 | 16.7 | 16.7 | 683 |
| back to back | 2 ms chunks on main-2 | 0 (main queue 1) | 9.19 | 10.3 | 11.7 | 9.20 | 10.4 | 336 |
| back to back | 10 ms chunks on main-2 | 0 (main queue 1) | 9.58 | 11.0 | 12.1 | 9.58 | 11.0 | 366 |
| back to back | 2 ms chunks on async-compute | 0 (main queue 1) | 4.49 | 5.63 | 7.47 | 4.50 | 5.63 | 25.8 |
| back to back | 10 ms chunks on async-compute | 0 (main queue 1) | 4.55 | 5.66 | 6.57 | 4.56 | 5.60 | 42.6 |
| 60 Hz | 2 ms chunks on main-2 | 0 (main queue 1) | 8.26 | 10.0 | 11.1 | 16.7 | 17.1 | 356 |
| 60 Hz | 10 ms chunks on main-2 | 0 (main queue 1) | 9.59 | 11.4 | 12.3 | 16.6 | 17.2 | 604 |
| 60 Hz | 2 ms chunks on async-compute | 0 (main queue 1) | 4.06 | 5.24 | 6.76 | 16.7 | 16.8 | 358 |
| 60 Hz | 10 ms chunks on async-compute | 0 (main queue 1) | 4.49 | 6.31 | 7.81 | 16.7 | 17.0 | 683 |


### AMD Radeon(TM) Graphics, API 1.4.0

- queues: family 0: GCT x8, timestamp bits 64; family 1: CT x4, timestamp bits 64; family 2: T x1, timestamp bits 64; family 3:  x1, timestamp bits 0; family 4:  x1, timestamp bits 0; opened: main, main-2, async-compute, transfer
- memory: heap 0 5402 MiB [types 1:V 3:VC 5:V 7:VC 9:V 11:VC 13:V 15:VC]; heap 1 10805 MiB device-local [types 0:D 2:DV 4:D 6:DV 8:D 10:DV 12:D 14:DV]
- integrated GPU: device-local memory is carved out of system RAM; device-local host-visible heap 10 GB
- D = type 0 (device-local, heap 1); HV = type 1 (host-visible, uncached (write-combined), heap 0); HVC = type 3 (host-visible, cached, heap 0); DV = type 2 (device-local, host-visible, heap 1)

#### Copies

GPU copy time by queue (µs, timestamps; median). up = HV → D (staging upload), down = D → HVC (readback into cached memory), down-uc = D → HV (uncached), D→D = within VRAM:

| size | up main | down main | down-uc main | up from DV main | up async-compute | down async-compute | down-uc async-compute | up from DV async-compute | up transfer | down transfer | down-uc transfer | up from DV transfer | D→D main |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 4 KB | 0.76 | 0.72 | 0.72 | 2.48 | 13.0 | 4.16 | 4.12 | 4.16 | 1.32 | 1.32 | 1.32 | 1.32 | 0.72 |
| 16 KB | 0.96 | 0.92 | 0.96 | 0.96 | 4.16 | 4.12 | 4.12 | 4.16 | 1.56 | 1.56 | 1.56 | 1.56 | 0.96 |
| 64 KB | 1.96 | 2.00 | 1.96 | 2.00 | 5.20 | 5.12 | 5.00 | 5.08 | 2.92 | 2.88 | 2.84 | 2.84 | 1.96 |
| 256 KB | 13.0 | 12.4 | 12.8 | 6.72 | 14.1 | 14.3 | 14.1 | 7.76 | 7.84 | 7.96 | 8.32 | 7.76 | 7.44 |
| 1 MB | 52.0 | 49.6 | 52.0 | 28.5 | 53.6 | 50.6 | 51.7 | 29.2 | 27.1 | 27.7 | 28.6 | 27.8 | 29.2 |
| 4 MB | 204 | 199 | 205 | 116 | 203 | 205 | 205 | 119 | 124 | 158 | 136 | 109 | 117 |
| 16 MB | 792 | 870 | 1071 | 482 | 875 | 901 | 885 | 463 | 477 | 577 | 496 | 473 | 494 |
| 64 MB | 3537 | 9719 | 10170 | 2235 | 10731 | 10598 | 3613 | 1966 | 2231 | 2282 | 2340 | 2242 | 2055 |
| 256 MB | 41709 | 41703 | 41201 | 23129 | 41246 | 36725 | 35271 | 22996 | 9360 | 11263 | 11023 | 9540 | 23856 |

Bandwidth at the largest size (GB/s): up main 6.4; down main 6.4; down-uc main 6.5; up from DV main 11.6; up async-compute 6.5; down async-compute 7.3; down-uc async-compute 7.6; up from DV async-compute 11.7; up transfer 28.7; down transfer 23.8; down-uc transfer 24.4; up from DV transfer 28.1; D→D main 11.3

Host side (µs, wall clock, median): memcpy into / out of mapped memory.

| size | into HV (write-combined) | out of HVC (cached) | out of HV (uncached) | into DV (BAR) | out of DV (BAR, ≤ 16 MB) | pageable → pageable (reference) |
|---|---|---|---|---|---|---|
| 4 KB | 0.20 | 0.10 | 13.3 | 0.20 | 13.2 | 0.10 |
| 16 KB | 0.30 | 0.30 | 54.0 | 0.40 † | 58.4 | 0.30 |
| 64 KB | 2.00 | 1.00 | 214 | 2.20 | 214 | 1.00 |
| 256 KB | 8.50 | 3.90 | 790 | 8.80 | 800 | 3.80 |
| 1 MB | 34.6 | 18.8 † | 3344 | 33.4 | 3294 | 18.9 |
| 4 MB | 142 | 72.1 † | 16573 | 135 | 16343 | 142 |
| 16 MB | 558 | 462 | 67149 | 705 | 66686 | 786 |
| 64 MB | 2517 | 3159 | – | 2606 | – | 2845 |
| 256 MB | 11079 | 11275 | – | 11819 | – | 11937 |

End to end (µs, wall clock, median): upload = memcpy into HV + record + submit + copy to D + fence wait; readback = record + submit + copy D → HVC + fence wait + memcpy out; direct = memcpy into DV only (the GPU can read it in place).

| size | upload via transfer | upload via main | upload direct to DV | readback via transfer | readback via main |
|---|---|---|---|---|---|
| 4 KB | 63.2 † | 75.2 † | 0.30 | 63.9 | 60.8 |
| 16 KB | 63.3 | 70.4 | 0.70 | 61.7 | 70.2 |
| 64 KB | 61.5 | 65.1 | 2.20 | 59.2 | 66.5 † |
| 256 KB | 70.9 | 90.9 | 8.60 | 85.4 | 81.9 |
| 1 MB | 147 | 170 | 35.7 | 130 | 147 |
| 4 MB | 370 | 919 | 138 | 413 | 1000 |
| 16 MB | 1223 | 3450 | 646 | 2383 | 3536 |
| 64 MB | 6424 | 12867 | 2927 | 6563 | 14695 |
| 256 MB | 20390 | 50877 | 11411 | 21062 | 52886 |


#### Fixed costs

Wall clock per submission (µs; median / 90th / 99th percentile over 500):

| what | median | p90 | p99 |
|---|---|---|---|
| empty command buffer, submit + fence wait (main) | 63.9 | 86.4 | 126 |
| empty command buffer, submit + fence wait (main-2) | 60.1 | 83.0 | 105 |
| empty command buffer, submit + fence wait (async-compute) | 55.3 | 76.0 | 93.1 |
| empty command buffer, submit + fence wait (transfer) | 54.6 | 69.4 | 83.9 |
| one tiny dispatch, submit + fence wait (main) | 59.5 | 83.0 | 114 |
| one tiny dispatch, submit + timeline semaphore host wait (main) | 62.6 | 84.9 | 106 |
| one tiny dispatch through the harness RunSequence (descriptor set, submit, vkQueueWaitIdle) | 59.3 | 77.5 | 99.4 |

64 dependent tiny dispatches (µs, median of 21; wall clock and GPU span from timestamps):

| how | wall | GPU span |
|---|---|---|
| one command buffer, barriers between dispatches, one submit | 143 | 61.2 |
| 64 submissions chained by a timeline semaphore (GPU waits), one host wait | 3350 | 3284 |
| 64 submissions, host waits for each | 4242 | – |

Hand-over: A (a short kernel) on the main queue, then B (a timestamp and a 4-byte copy) once A is done; gap = B's first timestamp − A's last (µs, median of 51). Comparing timestamps of two queues assumes they share one time base; a negative gap would show they do not.

| B on | B waits on the GPU (timeline semaphore) | host waits for A's fence, then submits B |
|---|---|---|
| main | 73.1 | 92.9 |
| main-2 | 73.1 | 91.0 |
| async-compute | 64.5 | 81.3 |
| transfer | 63.7 | 82.2 |


#### Copy and compute at the same time

A 256 MB upload (HV → D) on another queue while the main queue runs about 20 ms of compute: an ALU-bound kernel (x_spin, 770 iterations on 2^20 threads) or a memory-bound one (x_touch, 11 passes over 64 MB). Times in ms from timestamps, median of 5; span = last end − first start over both queues.

| load | copy on | load alone | copy alone | load while copying | copy while loading | span together | serial on main (load then copy) | saved |
|---|---|---|---|---|---|---|---|---|
| ALU | main-2 | 19.9 | 34.1 | 19.9 | 34.3 | 54.3 | 54.1 | -0.25 ms (-0%) |
| ALU | async-compute | 19.9 | 40.9 | 50.0 | 37.7 | 50.0 | 60.1 | 10.1 ms (17%) |
| ALU | transfer | 19.9 | 8.59 | 19.9 | 9.05 | 19.9 | 61.0 | 41.0 ms (67%) |
| memory | main-2 | 18.1 | 34.4 | 18.4 | 33.8 | 52.2 | 52.6 | 0.38 ms (1%) |
| memory | async-compute | 18.2 | 40.0 | 53.4 | 35.8 | 53.4 | 56.5 | 3.12 ms (6%) |
| memory | transfer | 18.0 | 8.34 | 23.9 | 9.25 | 23.9 | 60.3 | 36.5 ms (60%) |


#### Resident pipeline vs per-step readback

3 erosion steps on the 4096² map (basin-merging fill, BFS flat distances, receivers, drainage area, implicit erosion), heights resident on the GPU. Per-step readback copies heights and drainage area (2 × 64 MB) on the transfer queue into cached host memory and out to arrays. Region = a 256² window of heights quantized to 16 bits on the GPU (128 KB).

| mode | wall ms total | GPU ms (pipeline) | readback ms (wall) | host-waited submissions per step | final heights |
|---|---|---|---|---|---|
| resident, region read once at the end | 8850 | 8265 | 0.3 | 94 | identical |
| resident, region read after every step | 9358 | 8534 | 0.8 | 94 | identical |
| full readback after every step | 10014 | 8740 | 79.4 | 93 | identical |

Wall ms includes building the map, two full reads by the harness at the end (heights and area, the same in every mode) and the host waits of the convergence checks.


#### Stitching: GPU vs CPU round trip

Fill of the 4096² map (W, height keys): (a) basin merging on the whole map on the GPU; (b) read the keys back, per-tile priority-flood (256² tiles, 16 threads) and perimeter graph (261120 labels) on the CPU, upload W. ms, median of 3; GPU ms from timestamps, the rest wall clock. W of (a) and (b): **identical** in all 16777216 cells.

| path | GPU ms | readback | CPU: tiles / graph / apply | upload | end to end (wall) |
|---|---|---|---|---|---|
| (a) whole map on the GPU | 1594 | – | – | – | 1636 |
| (b) CPU round trip | – | 10.2 | 309 / 483 / 22.0 | 6.41 | 787 |

Data a perimeter-only hybrid would move (per-tile fill on the GPU, graph on the CPU): 261120 tile-edge cells × (W, label) = 1 MB down, one level per label = 1020 KB up.


#### Device memory per cell

Peak bytes of buffers the harness allocates for one run (it keeps every temporary alive, so this is an upper bound for the same algorithms), per cell of the map:

| run | map | peak | bytes per cell |
|---|---|---|---|
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 2048² | 640 MB | 160.0 |
| erosion step (same routing + implicit solve) | 2048² | 592 MB | 148.0 |
| erosion step with sediment (8 Jacobi rounds) | 2048² | 768 MB | 192.0 |
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 4096² | 2 GB | 160.0 |
| erosion step (same routing + implicit solve) | 4096² | 2 GB | 148.0 |
| erosion step with sediment (8 Jacobi rounds) | 4096² | 3 GB | 192.0 |

Largest square map whose buffers fit a budget (side = √(budget / bytes per cell); in brackets the largest power of two, which the kernels need):

| run | bytes per cell | 4 GB | 6 GB | 8 GB | half of 4 GB | half of 6 GB | half of 8 GB |
|---|---|---|---|---|---|---|---|
| depression pipeline (basin merging, BFS flats, labels, receivers, outlets, catchments, area) | 160.0 | 5181 (4096) | 6345 (4096) | 7327 (4096) | 3664 (2048) | 4487 (4096) | 5181 (4096) |
| erosion step (same routing + implicit solve) | 148.0 | 5387 (4096) | 6598 (4096) | 7618 (4096) | 3809 (2048) | 4665 (4096) | 5387 (4096) |
| erosion step with sediment (8 Jacobi rounds) | 192.0 | 4730 (4096) | 5793 (4096) | 6689 (4096) | 3344 (2048) | 4096 (2048) | 4730 (4096) |


#### Point queries

Heights at K random cells of the 4096² map. GPU: write K indices into mapped memory, one dispatch, fence wait, read K results (wall clock, median of 200). CPU: look up a host copy (wall clock per query over 10^7 queries).

| K | GPU round trip µs | per query µs | GPU results = host copy |
|---|---|---|---|
| 1 | 63.1 | 63.1 | yes |
| 64 | 63.2 | 0.99 | yes |
| 4096 | 78.3 | 0.02 | yes |

CPU lookup (random cells, one thread): 16-bit copy (32 MB) 2.3 ns per query; 32-bit copy (64 MB) 3.8 ns per query (checksum 6330).


#### Frame-like load with background compute

A frame-like load on the main queue (about 4 ms of compute per frame: 3 ms ALU + 1 ms memory, one submission per frame, two frames in flight, 150 frames), submitted back to back (the GPU is never idle) or paced at 60 Hz (a submission every 16.7 ms), while background compute chunks (memory-bound x_touch, about 2 ms or 10 ms each, three in flight) run on another queue, or one chunk is recorded into every frame. Frame = GPU time from its first to its last timestamp; interval = start to start. ms, from timestamps; background work = chunks completed × chunk time alone, per second of wall clock.

| pacing | background | queue priority | frame median | frame p95 | frame max | interval median | interval p95 | background ms of work per s |
|---|---|---|---|---|---|---|---|---|
| back to back | none | – | 7.73 | 8.00 | 8.15 | 7.73 | 8.00 | – |
| back to back | 2 ms chunk recorded into every frame's submission (main) | – | 12.7 | 13.7 | 18.5 | 12.7 | 13.7 | 156 |
| back to back | 2 ms chunks on main-2 | 1 (main queue 1) | 7.82 | 22.6 | 25.8 | 17.6 | 22.7 | 191 |
| back to back | 10 ms chunks on main-2 | 1 (main queue 1) | 7.78 | 35.3 | 36.0 | 26.0 | 35.4 | 668 |
| back to back | 2 ms chunks on async-compute | 1 (main queue 1) | 8.20 | 8.78 | 9.02 | 8.21 | 8.78 | 16.1 |
| back to back | 10 ms chunks on async-compute | 1 (main queue 1) | 8.25 | 8.48 | 10.8 | 8.26 | 8.50 | 48.2 |
| 60 Hz | none | – | 8.40 | 8.74 | 9.18 | 16.7 | 16.8 | – |
| 60 Hz | 2 ms chunk recorded into every frame's submission (main) | – | 15.9 | 18.9 | 19.5 | 17.0 | 18.9 | 119 |
| 60 Hz | 2 ms chunks on main-2 | 1 (main queue 1) | 7.85 | 23.0 | 23.5 | 18.0 | 23.5 | 213 |
| 60 Hz | 10 ms chunks on main-2 | 1 (main queue 1) | 7.84 | 26.8 | 35.9 | 26.3 | 27.2 | 648 |
| 60 Hz | 2 ms chunks on async-compute | 1 (main queue 1) | 8.30 | 8.63 | 8.94 | 16.7 | 16.7 | 217 |
| 60 Hz | 10 ms chunks on async-compute | 1 (main queue 1) | 8.37 | 8.70 | 8.91 | 16.7 | 16.7 | 572 |
| back to back | 2 ms chunks on main-2 | 0 (main queue 1) | 7.83 | 19.6 | 24.2 | 19.0 | 20.0 | 172 |
| back to back | 10 ms chunks on main-2 | 0 (main queue 1) | 7.80 | 37.1 | 38.6 | 18.6 | 37.2 | 628 |
| back to back | 2 ms chunks on async-compute | 0 (main queue 1) | 8.21 | 8.84 | 9.59 | 8.22 | 8.87 | 16.0 |
| back to back | 10 ms chunks on async-compute | 0 (main queue 1) | 8.23 | 8.42 | 8.52 | 8.25 | 8.42 | 48.4 |
| 60 Hz | 2 ms chunks on main-2 | 0 (main queue 1) | 7.77 | 24.0 | 25.7 | 19.0 | 24.1 | 198 |
| 60 Hz | 10 ms chunks on main-2 | 0 (main queue 1) | 7.70 | 36.7 | 37.4 | 18.5 | 36.7 | 635 |
| 60 Hz | 2 ms chunks on async-compute | 0 (main queue 1) | 8.19 | 8.43 | 8.52 | 16.7 | 16.7 | 224 |
| 60 Hz | 10 ms chunks on async-compute | 0 (main queue 1) | 8.23 | 8.38 | 8.55 | 16.7 | 16.7 | 592 |



## Re-measurement: copies on the RTX 3080 Ti

In the run above, several wall-clock values of the RTX 3080 Ti at 64 MB and 256 MB were far out of line with their neighbours (for example an upload of 64 MB through the main queue slower than one of 256 MB) and the host was busy with other work. The copies part was measured once more on that device; REPORT.md uses this second run for the RTX 3080 Ti copies.

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

- queues: family 0: GCT x16, timestamp bits 64; family 1: T x2, timestamp bits 64; family 2: CT x8, timestamp bits 64; family 3: T x1, timestamp bits 32; family 4: T x1, timestamp bits 32; family 5: T x1, timestamp bits 64; opened: main, main-2, async-compute, transfer
- memory: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]
- resizable BAR on: device-local host-visible heap 11 GB (VRAM heap 11 GB)
- D = type 1 (device-local, heap 0); HV = type 3 (host-visible, uncached (write-combined), heap 1); HVC = type 4 (host-visible, cached, heap 1); DV = type 5 (device-local, host-visible, heap 0)

#### Copies

GPU copy time by queue (µs, timestamps; median). up = HV → D (staging upload), down = D → HVC (readback into cached memory), down-uc = D → HV (uncached), D→D = within VRAM:

| size | up main | down main | down-uc main | up from DV main | up async-compute | down async-compute | down-uc async-compute | up from DV async-compute | up transfer | down transfer | down-uc transfer | up from DV transfer | D→D main |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 4 KB | 2.75 | 2.25 | 2.50 | 2.00 | 2.25 | 1.75 | 1.50 | 1.75 | 0.75 | 0.50 | 0.50 | 0.25 | 2.25 |
| 16 KB | 3.00 | 2.50 | 2.50 | 2.75 | 2.75 | 2.25 | 2.00 | 2.25 | 1.50 | 0.75 | 0.75 | 0.75 | 2.25 |
| 64 KB | 4.75 | 3.75 | 4.00 | 3.50 | 4.50 | 3.25 | 3.25 | 3.25 | 3.25 | 2.00 | 2.50 | 2.50 | 4.00 |
| 256 KB | 13.0 | 10.2 | 10.8 | 3.00 | 11.8 | 8.50 | 9.25 | 1.75 | 10.5 | 6.75 | 6.75 | 6.50 | 3.00 |
| 1 MB | 42.0 | 41.0 | 41.0 | 5.25 | 41.0 | 39.8 | 39.8 | 4.00 | 40.0 | 37.0 | 36.2 | 25.5 | 5.25 |
| 4 MB | 160 | 161 | 161 | 14.5 | 158 | 160 | 159 | 13.0 | 157 | 155 | 157 | 102 | 14.5 |
| 16 MB | 627 | 637 | 636 | 48.0 | 626 | 1062 | 635 | 46.8 | 626 | 634 | 633 | 402 | 48.0 |
| 64 MB | 2496 | 2543 | 2540 | 183 | 3193 | 2542 | 2538 | 181 | 2500 | 2542 | 2538 | 1607 | 183 |
| 256 MB | 11166 | 10494 | 10164 | 718 | 10696 | 11118 | 10464 | 684 | 9988 | 10164 | 10160 | 5726 | 674 |

Bandwidth at the largest size (GB/s): up main 24.0; down main 25.6; down-uc main 26.4; up from DV main 374.0; up async-compute 25.1; down async-compute 24.1; down-uc async-compute 25.7; up from DV async-compute 392.7; up transfer 26.9; down transfer 26.4; down-uc transfer 26.4; up from DV transfer 46.9; D→D main 398.4

Host side (µs, wall clock, median): memcpy into / out of mapped memory.

| size | into HV (write-combined) | out of HVC (cached) | out of HV (uncached) | into DV (BAR) | out of DV (BAR, ≤ 16 MB) | pageable → pageable (reference) |
|---|---|---|---|---|---|---|
| 4 KB | 0.20 | 0.10 | 11.7 | 0.60 | 65.9 | 0.10 † |
| 16 KB | 0.40 | 0.30 | 46.0 | 0.80 | 268 | 0.30 |
| 64 KB | 1.90 | 1.00 | 185 | 2.90 | 1105 | 1.00 |
| 256 KB | 8.30 | 5.40 | 792 | 11.5 | 4623 | 5.80 |
| 1 MB | 33.2 | 19.3 | 3047 | 46.6 | 19543 | 19.0 |
| 4 MB | 134 | 70.9 † | 15569 | 184 | 82684 | 145 |
| 16 MB | 536 | 682 | 65116 | 825 | 412160 | 728 |
| 64 MB | 2607 | 3097 | – | 2970 | – | 3190 |
| 256 MB | 11609 | 11246 | – | 12033 | – | 12414 |

End to end (µs, wall clock, median): upload = memcpy into HV + record + submit + copy to D + fence wait; readback = record + submit + copy D → HVC + fence wait + memcpy out; direct = memcpy into DV only (the GPU can read it in place).

| size | upload via transfer | upload via main | upload direct to DV | readback via transfer | readback via main |
|---|---|---|---|---|---|
| 4 KB | 48.2 | 76.1 † | 0.70 | 53.0 | 66.9 |
| 16 KB | 60.1 | 67.4 † | 0.90 | 63.8 | 61.7 |
| 64 KB | 59.4 | 59.6 | 3.00 | 61.5 | 68.1 † |
| 256 KB | 76.5 | 82.3 | 11.6 | 71.6 | 101 |
| 1 MB | 138 | 159 † | 46.4 | 115 | 130 |
| 4 MB | 364 | 641 | 184 | 423 | 699 |
| 16 MB | 1326 | 1512 | 781 | 1485 | 1723 |
| 64 MB | 5216 | 5644 | 3026 | 5449 | 6553 |
| 256 MB | 22107 | 25124 | 12248 | 21618 | 22677 |


