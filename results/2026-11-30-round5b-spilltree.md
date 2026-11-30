# bitexact-check spilltree

- date: 2026-11-30 12:43
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Lake spill tree (minimum spanning tree of the basin graph, raw saddle keys)

CPU reference (C#: own D8 basins, all cross-basin cell pairs, sort, Kruskal): 1024² 389 ms; 4096² 3179 ms

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| map | basins | tree edges | edge set vs CPU | downstream / spill saddle / level / depth / nested parent vs CPU | level = basin-merging level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |
|---|---|---|---|---|---|---|---|---|---|
| 1024² | 13967 | 13967 | = | = | = for every basin | 2.4 | 16 | 364 | 6195 |
| 4096² | 225013 | 225013 | = | = | = for every basin | 45.7 | 245 | 1722 | 83604 |

### AMD Radeon(TM) Graphics, API 1.4.0

| map | basins | tree edges | edge set vs CPU | downstream / spill saddle / level / depth / nested parent vs CPU | level = basin-merging level a(B) | GPU Borůvka ms | host derivation ms | deepest basin (edges to the ocean) | nested-tree height |
|---|---|---|---|---|---|---|---|---|---|
| 1024² | 13967 | 13967 | = | = | = for every basin | 31.0 | 10 | 364 | 6195 |
| 4096² | 225013 | 225013 | = | = | = for every basin | 1126.7 | 258 | 1722 | 83604 |

