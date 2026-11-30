# bitexact-check spilltree

- date: 2026-11-30 15:42
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Lake spill tree (minimum spanning tree of the basin graph, raw saddle keys)

CPU reference (C#: own D8 basins, all cross-basin cell pairs, sort, Kruskal): 1024² 862 ms; 4096² 4999 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | loops | basins | tree edges | edge set vs CPU | downstream / spill saddle / level / depth / nested parent vs CPU | level = basin-merging level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |
|---|---|---|---|---|---|---|---|---|---|---|
| 1024² | host-driven | 13967 | 13967 | = | = | = for every basin | 2.4 | 20 | 364 | 6195 |
| 1024² | GPU-driven | 13967 | 13967 | = | = | = for every basin | 6.5 | 17 | 364 | 6195 |
| 4096² | host-driven | 225013 | 225013 | = | = | = for every basin | 49.0 | 427 | 1722 | 83604 |
| 4096² | GPU-driven | 225013 | 225013 | = | = | = for every basin | 55.6 | 335 | 1722 | 83604 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | loops | basins | tree edges | edge set vs CPU | downstream / spill saddle / level / depth / nested parent vs CPU | level = basin-merging level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |
|---|---|---|---|---|---|---|---|---|---|---|
| 1024² | host-driven | 13967 | 13967 | = | = | = for every basin | 32.7 | 17 | 364 | 6195 |
| 1024² | GPU-driven | 13967 | 13967 | = | = | = for every basin | 33.0 | 20 | 364 | 6195 |
| 4096² | host-driven | 225013 | 225013 | = | = | = for every basin | 1076.7 | 373 | 1722 | 83604 |
| 4096² | GPU-driven | 225013 | 225013 | = | = | = for every basin | 1055.2 | 360 | 1722 | 83604 |

