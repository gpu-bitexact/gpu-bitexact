# bx_basins: caller edge keys and outlets (2026-12-01)

`bitexact-check basinext` checks seven cases per map three ways:

- the GPU kernels;
- the Slang CPU library (`bxb_fill_ex`, clang++ -O2, one thread);
- a C# reference that uses other algorithms. W comes from a minimax
  Dijkstra from the sea over the cell graph, with no basins. The spanning
  tree comes from Kruskal over every cross-node edge and outlet edge, and
  SpillTree.Derive orients it.

"=" means bit-identical to the reference. That covers W of every cell, the
node of every cell and the edge set. Per node it covers the downstream node,
spill saddle, level, depth and nested parent, and also the whole nested
tree.

The times come from one run each and are not a benchmark. The first GPU
fill includes the first use of the pipelines.

In cases 2 and 3 the reference's W equals the default's by construction. So
"=" there also means the same bits as without the flags.

Regression on the same build:

- AMD iGPU and RTX 3080 Ti: `basinlib` (1024², 4096²), `spilltree` (1024²,
  4096²) and `depressions --basins` (1024², 4096², methods 0–4, GPU-driven
  included) all "=".
- lavapipe: `depressions --basins` and `spilltree` at 1024² "=".
- `audit`: all verdicts as expected.

The first run changed one design point.

- With height keys (D8 basins), an outlet whose level was below its cell's
  height drained the cell's whole basin below that height, because movement
  within a basin is free.
- With height keys, the outlet edge's key is now max(h(u), level), as for a
  grid edge into u.
- W is the same as with the level alone. The reference uses the level alone
  and agrees.

## lavapipe (llvmpipe, LLVM 23.1.5; Mesa 26.3.1), 64² and 512²

| map | case | implementation | W | cells reaching the sea | node of cell | spanning-tree edges | per-node downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / tree) |
|---|---|---|---|---|---|---|---|---|
| 64² | no flags (the library's default) | C# reference | reference | 4096 | 53 nodes | 53 | reference | 8 / 22 |
| 64² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 0.4 / 0.3 |
| 64² | no flags (the library's default) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 1819.1 / 2.3 |
| 64² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 4096 | 305 nodes | 305 | reference | 6 / 3 |
| 64² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 0.4 / 0.3 |
| 64² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 106.3 / 2.5 |
| 64² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 4096 | 3844 nodes | 3844 | reference | 6 / 18 |
| 64² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 0.5 / 0.4 |
| 64² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 95.8 / 2.5 |
| 64² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 4096 | 4096 nodes | 4096 | reference | 2 / 13 |
| 64² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 0.7 / 0.7 |
| 64² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 98.3 / 4.0 |
| 64² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 4096 | 305 nodes | 305 | reference | 0 / 1 |
| 64² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 0.6 / 0.6 |
| 64² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 109.7 / 4.3 |
| 64² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 4096 | 3844 nodes | 3844 | reference | 1 / 19 |
| 64² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 4096 | = | = | = | 1.0 / 0.9 |
| 64² | hashed edge keys (ties), the map edge as the sea | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4096 | = | = | = | 105.3 / 5.3 |
| 64² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 305 nodes | 304 | reference | 0 / 1 |
| 64² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 0.5 / 0.5 |
| 64² | height keys; no outlet (W = INF everywhere) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 0 | = | = | = | 116.0 / 4.3 |
| 512² | no flags (the library's default) | C# reference | reference | 262144 | 3475 nodes | 3475 | reference | 42 / 32 |
| 512² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 64.7 / 73.5 |
| 512² | no flags (the library's default) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 366.4 / 63.5 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 34 / 24 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 43.2 / 38.1 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 141.7 / 41.4 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 35 / 246 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 46.7 / 45.1 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 163.0 / 75.6 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 262144 | 262144 nodes | 262144 | reference | 57 / 760 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 136.5 / 129.4 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 275.4 / 51.1 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 34 / 22 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 36.7 / 35.9 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 131.7 / 29.4 |
| 512² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 75 / 250 |
| 512² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 73.3 / 66.8 |
| 512² | hashed edge keys (ties), the map edge as the sea | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 262144 | = | = | = | 139.6 / 52.0 |
| 512² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 5519 nodes | 5518 | reference | 1 / 22 |
| 512² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 45.2 / 46.9 |
| 512² | height keys; no outlet (W = INF everywhere) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 0 | = | = | = | 151.3 / 40.5 |

## lavapipe, 2048² (CPU library not loaded: `--dll none`, as in CI)

| map | case | implementation | W | cells reaching the sea | node of cell | spanning-tree edges | per-node downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / tree) |
|---|---|---|---|---|---|---|---|---|
| 2048² | no flags (the library's default) | C# reference | reference | 4194304 | 56167 nodes | 56167 | reference | 753 / 433 |
| 2048² | no flags (the library's default) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 443.9 / 381.7 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 877 / 674 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 455.9 / 347.1 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 617 / 6324 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 460.7 / 403.0 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 4194304 | 4194304 nodes | 4194304 | reference | 1303 / 6497 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 465.1 / 399.5 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 786 / 401 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 334.7 / 223.5 |
| 2048² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 1618 / 7444 |
| 2048² | hashed edge keys (ties), the map edge as the sea | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 4194304 | = | = | = (C# derive) | 598.3 / 543.0 |
| 2048² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 64355 nodes | 64354 | reference | 12 / 365 |
| 2048² | height keys; no outlet (W = INF everywhere) | GPU kernels, llvmpipe (LLVM 23.1.5, 256 bits) | = | 0 | = | = | = (C# derive) | 486.3 / 392.4 |

## AMD Radeon iGPU (26.11.2), 512² and 2048²

| map | case | implementation | W | cells reaching the sea | node of cell | spanning-tree edges | per-node downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / tree) |
|---|---|---|---|---|---|---|---|---|
| 512² | no flags (the library's default) | C# reference | reference | 262144 | 3475 nodes | 3475 | reference | 118 / 59 |
| 512² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 32.4 / 29.8 |
| 512² | no flags (the library's default) | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 8.9 / 7.1 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 120 / 27 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 42.9 / 31.0 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 7.4 / 7.0 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 124 / 245 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 36.7 / 35.5 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 7.8 / 7.7 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 262144 | 262144 nodes | 262144 | reference | 45 / 214 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 40.8 / 45.1 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 9.3 / 9.1 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 35 / 23 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 29.8 / 30.4 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 6.5 / 6.5 |
| 512² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 70 / 229 |
| 512² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 58.7 / 55.8 |
| 512² | hashed edge keys (ties), the map edge as the sea | GPU kernels, AMD Radeon(TM) Graphics | = | 262144 | = | = | = | 12.1 / 12.1 |
| 512² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 5519 nodes | 5518 | reference | 1 / 17 |
| 512² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 34.5 / 37.1 |
| 512² | height keys; no outlet (W = INF everywhere) | GPU kernels, AMD Radeon(TM) Graphics | = | 0 | = | = | = | 8.1 / 7.9 |
| 2048² | no flags (the library's default) | C# reference | reference | 4194304 | 56167 nodes | 56167 | reference | 547 / 329 |
| 2048² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 778.8 / 722.2 |
| 2048² | no flags (the library's default) | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 156.1 / 148.1 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 627 / 397 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 939.6 / 925.4 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 151.1 / 148.2 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 759 / 6497 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1097.6 / 1049.8 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 218.3 / 200.2 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 4194304 | 4194304 nodes | 4194304 | reference | 1423 / 7275 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1067.3 / 1038.6 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 187.5 / 179.9 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 874 / 444 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 672.9 / 623.7 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 106.6 / 104.2 |
| 2048² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 2191 / 8449 |
| 2048² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1470.3 / 1400.5 |
| 2048² | hashed edge keys (ties), the map edge as the sea | GPU kernels, AMD Radeon(TM) Graphics | = | 4194304 | = | = | = | 282.0 / 277.8 |
| 2048² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 64355 nodes | 64354 | reference | 10 / 393 |
| 2048² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 935.5 / 902.1 |
| 2048² | height keys; no outlet (W = INF everywhere) | GPU kernels, AMD Radeon(TM) Graphics | = | 0 | = | = | = | 171.4 / 168.2 |

## NVIDIA RTX 3080 Ti (610.74), 512² and 2048²

| map | case | implementation | W | cells reaching the sea | node of cell | spanning-tree edges | per-node downstream / saddle / level / depth / nested parent, whole nested tree | ms (fill / tree) |
|---|---|---|---|---|---|---|---|---|
| 512² | no flags (the library's default) | C# reference | reference | 262144 | 3475 nodes | 3475 | reference | 141 / 50 |
| 512² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 28.1 / 26.3 |
| 512² | no flags (the library's default) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.5 / 0.5 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 131 / 27 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 28.9 / 27.7 |
| 512² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.5 / 0.5 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 132 / 204 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 33.2 / 31.6 |
| 512² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.6 / 0.6 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 262144 | 262144 nodes | 262144 | reference | 46 / 197 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 40.5 / 37.6 |
| 512² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.6 / 0.6 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 262144 | 5519 nodes | 5519 | reference | 28 / 17 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 23.7 / 25.0 |
| 512² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.5 / 0.5 |
| 512² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 262144 | 260100 nodes | 260100 | reference | 65 / 196 |
| 512² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 262144 | = | = | = | 52.6 / 53.0 |
| 512² | hashed edge keys (ties), the map edge as the sea | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 262144 | = | = | = | 0.8 / 0.8 |
| 512² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 5519 nodes | 5518 | reference | 0 / 19 |
| 512² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 30.9 / 34.4 |
| 512² | height keys; no outlet (W = INF everywhere) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 0 | = | = | = | 0.6 / 1.7 |
| 2048² | no flags (the library's default) | C# reference | reference | 4194304 | 56167 nodes | 56167 | reference | 503 / 308 |
| 2048² | no flags (the library's default) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 674.9 / 630.5 |
| 2048² | no flags (the library's default) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 177.5 / 9.6 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 486 / 337 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 682.3 / 782.1 |
| 2048² | outlets: every map-edge cell, level 0 (W = the default's) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 20.2 / 18.9 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 704 / 6014 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1026.5 / 987.8 |
| 2048² | edge keys: max(h(u), h(v)) (W = the default's) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 213.9 / 10.2 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | C# reference | reference | 4194304 | 4194304 nodes | 4194304 | reference | 1286 / 5824 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1005.7 / 978.1 |
| 2048² | edge keys raised by < 2^20 and quantised to 2^12 (ties), 1/64 at 0xFFFFFFF0; outlets: half the west edge at height 0, 1/4096 interior cells | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 194.5 / 11.9 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | C# reference | reference | 4194304 | 64355 nodes | 64355 | reference | 757 / 382 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 600.0 / 564.4 |
| 2048² | height keys; outlets: 1/1024 interior cells, at or below their height | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 152.9 / 22.5 |
| 2048² | hashed edge keys (ties), the map edge as the sea | C# reference | reference | 4194304 | 4186116 nodes | 4186116 | reference | 1733 / 6605 |
| 2048² | hashed edge keys (ties), the map edge as the sea | CPU library (Slang serial drivers) | = | 4194304 | = | = | = | 1418.0 / 1348.5 |
| 2048² | hashed edge keys (ties), the map edge as the sea | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 4194304 | = | = | = | 31.8 / 32.5 |
| 2048² | height keys; no outlet (W = INF everywhere) | C# reference | reference | 0 | 64355 nodes | 64354 | reference | 12 / 402 |
| 2048² | height keys; no outlet (W = INF everywhere) | CPU library (Slang serial drivers) | = | 0 | = | = | = | 924.3 / 897.1 |
| 2048² | height keys; no outlet (W = INF everywhere) | GPU kernels, NVIDIA GeForce RTX 3080 Ti | = | 0 | = | = | = | 260.2 / 12.9 |
