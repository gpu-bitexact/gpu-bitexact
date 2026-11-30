# bitexact-check stitch

- date: 2026-11-30 12:47
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Region stitching vs the whole map (CPU)

Map 1024², tiles 128² (64 tiles); whole-map reference (priority-flood, BFS, sequential accumulation) 1105 ms.

| check | result | ms |
|---|---|---|
| (a) per-tile fill + perimeter graph (32512 labels, tiles in a scrambled order) vs whole-map W | 1048576/1048576 identical | 224 |
| (b) per-tile accumulation + exit graph (9378 exit cells) vs whole-map drainage area | 1048576/1048576 identical | 47 |
| (c) layer 1 = fill of a 64² core with a 32-cell margin from layer-0 chunks; 256 chunks requested row-major / reversed / random / from the middle | digests all equal: DBE1EF4866253FD3; equal to the whole-map W in 678103/1048576 cells (a bounded margin cannot see every spill point) | 6518 |

Map 4096², tiles 256² (256 tiles); whole-map reference (priority-flood, BFS, sequential accumulation) 7229 ms.

| check | result | ms |
|---|---|---|
| (a) per-tile fill + perimeter graph (261120 labels, tiles in a scrambled order) vs whole-map W | 16777216/16777216 identical | 519 |
| (b) per-tile accumulation + exit graph (80118 exit cells) vs whole-map drainage area | 16777216/16777216 identical | 583 |
| (c) layer 1 = fill of a 64² core with a 32-cell margin from layer-0 chunks; 4096 chunks requested row-major / reversed / random / from the middle | digests all equal: 77E6DF6CFD866FA9; equal to the whole-map W in 9391300/16777216 cells (a bounded margin cannot see every spill point) | 93542 |

