# bitexact-check flowprof

- date: 2026-11-30 10:42
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Where the flow-accumulation time goes (precise variant)

#### 1024² on NVIDIA GeForce RTX 3080 Ti

- memory: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]; device-only buffers in type 1
- whole sequence, one submit: 1.06 ms GPU (62 dispatches; wall clock incl. submit and wait 1.23 ms)
- height map (8-octave fixed-point fBm): 0.28 ms; receivers: 0.02 ms
- 20 rounds: copy 0.27 ms, accumulate (atomics) 0.27 ms, pointer jump 0.22 ms

| round | cells not yet at the outlet | copy µs | accumulate µs | jump µs |
|---|---|---|---|---|
| 0 | 1034386 | 13 | 25 | 13 |
| 1 | 959651 | 13 | 25 | 13 |
| 2 | 748065 | 14 | 24 | 13 |
| 3 | 417420 | 13 | 18 | 13 |
| 4 | 107539 | 13 | 14 | 12 |
| 5 | 1690 | 13 | 11 | 10 |
| 6 | 0 | 13 | 11 | 10 |
| 7 | 0 | 13 | 11 | 10 |
| 8 | 0 | 13 | 11 | 10 |
| 9 | 0 | 13 | 11 | 10 |
| 10 | 0 | 13 | 11 | 10 |
| 11 | 0 | 13 | 11 | 10 |
| 12 | 0 | 13 | 10 | 11 |
| 13 | 0 | 18 | 11 | 10 |
| 14 | 0 | 13 | 11 | 10 |
| 15 | 0 | 13 | 11 | 10 |
| 16 | 0 | 13 | 10 | 11 |
| 17 | 0 | 13 | 10 | 11 |
| 18 | 0 | 13 | 10 | 11 |
| 19 | 0 | 12 | 10 | 11 |

| probe | µs | effective |
|---|---|---|
| copy 1048576 words (read + write) | 12 | 682.7 GB/s |
| pointer jump, P = sequential (j+1) | 13 | 945.2 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 74 | 170.7 GB/s; ×5.5 the sequential |
| accumulate (atomic add), P = sequential | 23 | |
| accumulate (atomic add), P = random permutation | 75 | ×3.3 the sequential |
| same, plain store instead of atomic, random | 75 | atomics cost ×1.00 |

- one submit + wait per dispatch: GPU sum 0.99 ms, wall clock 7.83 ms (vs 1.23 ms in one submit)


#### 4096² on NVIDIA GeForce RTX 3080 Ti

- memory: heap 0 12084 MiB device-local [types 1:D 2:D 5:DV]; heap 1 15952 MiB [types 0: 3:V 4:VC]; device-only buffers in type 1
- whole sequence, one submit: 15.82 ms GPU (74 dispatches; wall clock incl. submit and wait 16.02 ms)
- height map (8-octave fixed-point fBm): 4.28 ms; receivers: 0.25 ms
- 24 rounds: copy 3.97 ms, accumulate (atomics) 3.42 ms, pointer jump 3.91 ms

| round | cells not yet at the outlet | copy µs | accumulate µs | jump µs |
|---|---|---|---|---|
| 0 | 16551273 | 166 | 318 | 175 |
| 1 | 15350800 | 164 | 815 | 167 |
| 2 | 11960139 | 166 | 287 | 168 |
| 3 | 6658690 | 166 | 206 | 169 |
| 4 | 1699769 | 166 | 144 | 166 |
| 5 | 43431 | 164 | 94 | 161 |
| 6 | 0 | 164 | 86 | 164 |
| 7 | 0 | 163 | 86 | 159 |
| 8 | 0 | 162 | 86 | 161 |
| 9 | 0 | 163 | 86 | 159 |
| 10 | 0 | 163 | 87 | 158 |
| 11 | 0 | 167 | 88 | 164 |
| 12 | 0 | 168 | 87 | 165 |
| 13 | 0 | 165 | 86 | 162 |
| 14 | 0 | 166 | 86 | 161 |
| 15 | 0 | 165 | 87 | 162 |
| 16 | 0 | 165 | 86 | 162 |
| 17 | 0 | 167 | 86 | 163 |
| 18 | 0 | 167 | 87 | 163 |
| 19 | 0 | 166 | 86 | 163 |
| 20 | 0 | 167 | 86 | 163 |
| 21 | 0 | 166 | 87 | 159 |
| 22 | 0 | 164 | 86 | 162 |
| 23 | 0 | 169 | 86 | 160 |

| probe | µs | effective |
|---|---|---|
| copy 16777216 words (read + write) | 308 | 435.2 GB/s |
| pointer jump, P = sequential (j+1) | 309 | 651.0 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 2517 | 80.0 GB/s; ×8.1 the sequential |
| accumulate (atomic add), P = sequential | 599 | |
| accumulate (atomic add), P = random permutation | 5521 | ×9.2 the sequential |
| same, plain store instead of atomic, random | 3365 | atomics cost ×1.64 |

- one submit + wait per dispatch: GPU sum 27.33 ms, wall clock 38.49 ms (vs 16.02 ms in one submit)


#### 1024² on AMD Radeon(TM) Graphics

- memory: heap 0 5402 MiB [types 1:V 3:VC 5:V 7:VC 9:V 11:VC 13:V 15:VC]; heap 1 10805 MiB device-local [types 0:D 2:DV 4:D 6:DV 8:D 10:DV 12:D 14:DV]; device-only buffers in type 0
- whole sequence, one submit: 30.15 ms GPU (62 dispatches; wall clock incl. submit and wait 30.36 ms)
- height map (8-octave fixed-point fBm): 17.17 ms; receivers: 0.78 ms
- 20 rounds: copy 2.68 ms, accumulate (atomics) 4.72 ms, pointer jump 4.80 ms

| round | cells not yet at the outlet | copy µs | accumulate µs | jump µs |
|---|---|---|---|---|
| 0 | 1034386 | 139 | 469 | 319 |
| 1 | 959651 | 131 | 522 | 322 |
| 2 | 748065 | 130 | 572 | 329 |
| 3 | 417420 | 131 | 512 | 333 |
| 4 | 107539 | 136 | 312 | 283 |
| 5 | 1690 | 134 | 167 | 221 |
| 6 | 0 | 137 | 153 | 216 |
| 7 | 0 | 136 | 154 | 221 |
| 8 | 0 | 134 | 153 | 213 |
| 9 | 0 | 136 | 156 | 214 |
| 10 | 0 | 133 | 157 | 207 |
| 11 | 0 | 133 | 158 | 218 |
| 12 | 0 | 136 | 159 | 218 |
| 13 | 0 | 139 | 159 | 206 |
| 14 | 0 | 131 | 148 | 211 |
| 15 | 0 | 131 | 148 | 212 |
| 16 | 0 | 132 | 159 | 215 |
| 17 | 0 | 135 | 151 | 215 |
| 18 | 0 | 135 | 153 | 214 |
| 19 | 0 | 136 | 154 | 212 |

| probe | µs | effective |
|---|---|---|
| copy 1048576 words (read + write) | 127 | 65.9 GB/s |
| pointer jump, P = sequential (j+1) | 262 | 48.1 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 2228 | 5.6 GB/s; ×8.5 the sequential |
| accumulate (atomic add), P = sequential | 430 | |
| accumulate (atomic add), P = random permutation | 3195 | ×7.4 the sequential |
| same, plain store instead of atomic, random | 1992 | atomics cost ×1.60 |

- one submit + wait per dispatch: GPU sum 30.08 ms, wall clock 34.56 ms (vs 30.36 ms in one submit)


#### 4096² on AMD Radeon(TM) Graphics

- memory: heap 0 5402 MiB [types 1:V 3:VC 5:V 7:VC 9:V 11:VC 13:V 15:VC]; heap 1 10805 MiB device-local [types 0:D 2:DV 4:D 6:DV 8:D 10:DV 12:D 14:DV]; device-only buffers in type 0
- whole sequence, one submit: 582.88 ms GPU (74 dispatches; wall clock incl. submit and wait 583.22 ms)
- height map (8-octave fixed-point fBm): 274.80 ms; receivers: 13.57 ms
- 24 rounds: copy 104.83 ms, accumulate (atomics) 100.79 ms, pointer jump 88.90 ms

| round | cells not yet at the outlet | copy µs | accumulate µs | jump µs |
|---|---|---|---|---|
| 0 | 16551273 | 4025 | 10150 | 5027 |
| 1 | 15350800 | 4453 | 11632 | 5045 |
| 2 | 11960139 | 4323 | 12756 | 5148 |
| 3 | 6658690 | 4401 | 11413 | 5361 |
| 4 | 1699769 | 4321 | 7317 | 4675 |
| 5 | 43431 | 4317 | 4272 | 3463 |
| 6 | 0 | 4111 | 2339 | 3292 |
| 7 | 0 | 4362 | 2359 | 3270 |
| 8 | 0 | 4456 | 2331 | 3476 |
| 9 | 0 | 4358 | 2375 | 3272 |
| 10 | 0 | 4488 | 2557 | 3560 |
| 11 | 0 | 4405 | 2335 | 3396 |
| 12 | 0 | 4333 | 2368 | 3393 |
| 13 | 0 | 4337 | 2443 | 3253 |
| 14 | 0 | 4382 | 2572 | 3448 |
| 15 | 0 | 4351 | 2346 | 3262 |
| 16 | 0 | 4392 | 2353 | 3240 |
| 17 | 0 | 4394 | 2549 | 3269 |
| 18 | 0 | 4485 | 2357 | 3264 |
| 19 | 0 | 4335 | 2368 | 3270 |
| 20 | 0 | 4322 | 2348 | 3471 |
| 21 | 0 | 4556 | 2420 | 3457 |
| 22 | 0 | 4578 | 2433 | 3332 |
| 23 | 0 | 4346 | 2394 | 3255 |

| probe | µs | effective |
|---|---|---|
| copy 16777216 words (read + write) | 3324 | 40.4 GB/s |
| pointer jump, P = sequential (j+1) | 5375 | 37.5 GB/s (3 words per cell) |
| pointer jump, P = random permutation | 38912 | 5.2 GB/s; ×7.2 the sequential |
| accumulate (atomic add), P = sequential | 8325 | |
| accumulate (atomic add), P = random permutation | 58219 | ×7.0 the sequential |
| same, plain store instead of atomic, random | 36804 | atomics cost ×1.58 |

- one submit + wait per dispatch: GPU sum 589.53 ms, wall clock 599.32 ms (vs 583.22 ms in one submit)


