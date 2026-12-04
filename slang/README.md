# gpu-bitexact Slang library

Pure Slang modules for compute shaders that must give **the same bits on
every Vulkan device and on the CPU**. No resources, bindings, entry points or
host code, except in one ready-to-compile kernel file, `bx_basins_kernels.slang`.
Copy this directory into your shader tree (or reference the repository as a
git submodule) and add it to the include path.

```
slangc my.slang -I path/to/slang -target spirv -fvk-use-entrypoint-name -fp-mode precise -o my.spv
```

`-fp-mode precise` is required: it puts `NoContraction` on every float add,
sub and mul (RULES.md §2 in the repository explains why and what happens
without it). So is the execution mode `RoundingModeRTE 32` on every entry
point. slangc has no option for it: patch the SPIR-V after compiling, with
`scripts/Add-SpirvRte.ps1 my.spv` or `SpirvPatch.AddRoundingModeRte` (C#).
Without it, AMD's LLPC compiler evaluated `int(floor(x + 0.5))` without
rounding `x + 0.5`, which changed `softExp2` (round 7). The device must
report `shaderRoundingModeRTEFloat32`. The rules hold for Vulkan SPIR-V built this way only, not for
WebGPU/WGSL, GLSL, Metal or D3D.

| module | contents |
|---|---|
| `bx_hash` | PCG hashes (`pcg`, `pcg3d`, `pcg4d`), lattice hashes, `unitFloat`, `floorDiv` / `floorMod` |
| `bx_noise` | value and gradient noise, fBm; fixed-point `gradNoise3Q` / `valueNoise3Q` / `fbm3Q` (integer cell + 16-bit fraction, no subnormals); `ftz` |
| `bx_field` | integer-only 3D fields for material per cell: lattice hash `bxHash3`, value noise `bxValueNoise3` / `bxValueFbm3`, anisotropic Worley `bxWorley3`, `bxPlaneCoord` / `bxBand` (dipping beds, joint sets), `bxFold`, `bxIsqrt`; six examples (weak planes, nodules, pebbles, a folded vein, lenses, a log) |
| `bx_softmath` | `cr` tier, correctly rounded: `softDiv`, `softDivFast`, `softDivNormal` (estimate from add/sub/mul since 0.13.0), `softDivDet`, `softDivNormalDet`, `softDivFastHw`, `softDivNormalHw`, `softDivRcp` (hardware division as the estimate), `crDivDekker`, `softSqrt`, `softSqrtFast`; transcendentals `softSin`, `softCos`, `softExp2`, `softExp`, `softLog`, `softLog2`, `softPow`, `softAtan`, `softAtan2` (and the round-2 `softLogRational`, `softLog2Rational`, `softPowRational`) |
| `bx_detmath` | `det` tier, deterministic but not correctly rounded (≤ 3 ulp): `detRcp`, `detDiv`, `detSqrt`, `detRsqrt` |
| `bx_terrain` | per-cell operators of the depression / flat / drainage pipeline, order-preserving height keys `hkey` / `unkey` |
| `bx_probe` | `kProbe`, the body of the device self-test kernel |
| `bx_basins` | depression filling by basin merging (Borůvka), lake spill tree (minimum spanning tree of the basin graph, its orientation from the ocean, the Kruskal tree of nested depressions), equal-W components, flat distances by breadth-first search; per-element operators generic over a storage interface `IWords`, plus serial drivers for one thread (the CPU path) |
| `bx_basins_cpu` | `CpuWords`, the pointer view of `IWords`, for `slangc -target cpp` / `sharedlib` builds only |
| `bx_basins_kernels` | ready-to-compile GPU kernels for `bx_basins` (the one file here that declares bindings, see below) |

`VERSION` holds the version of this directory (0.13.1: output bit-identical to 0.13.0; `softDivFast` calls the slow path from one place instead of three, so each use inlines the long division once; `softDivNormal` has no slow path any more (EST 2 with one correction step, `BX_DIVN_EST`); 0.13.0: output bit-identical to 0.12.0; `softDivFast` and `softDivNormal` estimate the quotient without hardware division (`BX_DIV_EST`, default 3: seed + one Newton step + one residual step), because NVIDIA 616.64 on Blackwell crashes compiling an inlined fp32 `a / b` under RoundingModeRTE; the previous versions are `softDivFastHw` / `softDivNormalHw`; 0.12.0: new module `bx_field`, the rest unchanged; 0.11.0: output bit-identical to 0.10.0; basin merging on dense basin numbers and a list of the edges between basins (`bxDense*`, kernels `bc_*`), `softSqrtBits` without an early return for zero; 0.10.0: output bit-identical to 0.9.0; `gradNoise3Q` flushes only at the last lerp level, the first BFS frontier holds only sources with an equal neighbour, 24-bit factors in `softDivNormal`; 0.9.0: no code change; modules also declare DenormPreserve 32 where the device reports it, RULES §2; 0.8.0: `bxLoop` / `bn_loop` for GPU-driven loops, `softDivDet` and `softDivNormalDet` without hardware division; 0.7.0: RoundingModeRTE required; 0.6.0: `bx_basins` added).
Replace the directory as a whole.

Defines (all optional):

| define | effect |
|---|---|
| `BX_AUDIT` | keeps the two hardware estimates (`hwDivEstimate`, `hwSqrtEstimate`) out of line, so the SPIR-V whitelist audit can exempt exactly them. Use it for the module you audit and probe; ship the build without it (drivers honour `DontInline`, and a real call is slow). Both builds compute the same bits. |
| `BX_DIV_EST` | the quotient estimate of `softDivFast` and `softDivNormal`: 3 (default since 0.13.0; degree-2 seed, one Newton step, one residual step), 2 (the `softDivDet` estimate, two Newton steps: never off by more than 1 ulp in the tests, about 5% slower), 0 (hardware division, the estimate before 0.13.0; crashes NVIDIA 616.64 on Blackwell, see REPORT round 13). Same bits in every case. Since 0.13.0 these two functions call no hardware estimate, so `BX_AUDIT` changes nothing in them. |
| `BX_DIVN_EST` | `softDivNormal`'s estimate and correction steps (0.13.1): 2 (default; the `softDivDet` estimate, one step) or 3 (one Newton step, two correction steps). Neither has a slow path: over 2^32 significand pairs the estimate was never further off than its steps correct. Same bits. |
| `BX_LOG_ARRAY` | looks up the 16-entry log tables in arrays instead of select trees. Same bits; faster on the AMD driver measured, slower on NVIDIA. |

Self-test: wrap `kProbe` in an entry point named `probe` (copy
`shaders/selftest.slang` from the repository), build it with `-DBX_AUDIT`,
and run it at start-up with `DeviceProbe.Run` (C#, `src/BitExact`) or the code
of `examples/MinimalCpp` (C++). A device that fails must not be used for
results that have to match other machines.

The CPU reference for any kernel written with these modules can be generated
from the same source: `slangc -target cpp` (or `sharedlib`) with
`-fp-mode precise`, compiled without floating-point contraction
(`-ffp-contract=off` for clang/gcc; MSVC without `/fp:fast` / `/fp:contract`).

License: MIT (`LICENSE` in this directory). Coefficients and methods borrowed from fdlibm and Cephes, no code
copied: `THIRD-PARTY-NOTICES.md` in this directory (keep it when copying the directory).

## bx_basins

Integer-only, so every device and the CPU give the same bits. Every
operator computes a unique fixed point or a unique tree, so the result does
not depend on the schedule. One GPU thread per element and a serial loop on
one CPU thread give the same bits.

**Storage.** Every operator takes its arrays as `IWords` views: 32-bit words
by index, atomics, `at(offset)`. GPU code passes `GpuWords(buffer)`, a
`RWByteAddressBuffer` view. CPU code passes `CpuWords(pointer)` from
`bx_basins_cpu`. `BxGrid(log2W)` describes the 2^log2W square map.
`count` = 4^log2W cells and N = count + 1 node ids, where id `count` is the
ocean O.

**Caller edge keys and outlets.** By default an edge's key is max(h(u), h(v))
and the map edge is the sea. Two flags change that. They are `mode` bits 1
and 2 on the GPU and the `flags` of `bxFillBasinsSerialEx`; bit 0 is raw
mode, as before.

- `BX_EDGE_KEYS` (2): the caller gives the keys. `ek` holds 4 words per cell,
  and `ek[4u + d]` is the key of forward edge d (E, S, SE, SW) of cell u.
  Keys are any order-preserving 32-bit integers. Entries for edges off the
  map are not read. There is no D8 merging: every cell starts as its own
  node, so the round count grows (log2 of the cell count at most).
- `BX_OUTLETS` (4): the map edge is no longer the sea. `ol` holds one word
  per cell: the outlet's water level, or INF (0xFFFFFFFF) where the cell is
  not an outlet. An outlet is a virtual edge from u to O, with edge index
  4 count + u (log2W ≤ 14) and key level << 32 | index.
  - Without `BX_EDGE_KEYS` the key is max(h(u), level), like a grid edge
    into u. D8 basins need it, and W does not change.
- W(c) = max(h(c), L(c)), where L(c) is the minimax, over paths from c to O,
  of the edge keys. It is INF where no path reaches an outlet.
- In raw mode the spanning tree can contain outlet edges. `bxEdgeEnds` and
  `bxSpillTreeSerial` map them to O, and O is always a leaf of the nested
  tree.
- Both flags off gives the results without them, bit for bit.

**CPU path.** The serial drivers run everything on one thread, in the same
phase order as the GPU:

- `bxFillBasinsSerial`: W keys; or, in raw mode, the spill-tree edges.
  `bxFillBasinsSerialEx` takes the flags, the edge keys and the outlets.
- `bxComponentsSerial`: equal-W labels.
- `bxFlatDistSerial`: flat distances.
- `bxSpillTreeSerial`: orientation from O and the nested-depression tree,
  from the edge list.

Scratch sizes come from `bx...ScratchWords`; the output layout is described
above `bxSpillTreeSerial`. Compile with `slangc -target cpp -fp-mode precise`
and `import bx_basins_cpu` (example in `bx_basins_cpu.slang`).

**GPU path.** Compile `bx_basins_kernels.slang` with `-fp-mode precise`.

- Bindings: set 0, bindings 0–3 are byte-address buffers b0–b3.
- Push constants: `count, mode, seed, log2W` (16 bytes).
- Workgroups have 256 threads.
- The device needs `shaderInt64` and `shaderBufferInt64Atomics`.
- `ctl` is a small host-visible buffer. A kernel sets its word 3 to 1 when
  something changed; the host clears it before each batch.
- `[n]` dispatches count threads and `[N]` dispatches count + 1.

Put a full compute barrier between dispatches. The host loop is the one of
`bxFillBasinsSerial`. Below, *repeat* means: clear ctl, dispatch one or more
passes (swapping the two buffers each pass), and stop when ctl[3] stays 0.

1. **Receivers:** `bn_rcv` [n] (b0 = h keys, b1 = rA). Then repeat
   `bn_jump_self` [n] (rA → rB, b3 = ctl) to get the roots. Skip this step
   with `BX_EDGE_KEYS`.
2. **Labels:** `bn_label` [N] (b0 = roots, not read with `BX_EDGE_KEYS`;
   b1 = basin (n words), b2 = state (2N)). Raw mode only: set the edge-list
   count (mst word 0) to 0.
3. **Round loop:** clear ctl, then:
   - `bn_cache` [N] (basin, state → b2 = cache (2n), b3 = slots (2N));
   - `bn_edges` [n] (b0 = h keys, or the edge keys with `BX_EDGE_KEYS`;
     b1 = cache; b2 = outlet levels, read with `BX_OUTLETS` only → b3 =
     slots; `mode` bit 0 selects the raw saddle keys);
   - `bn_hook` [N] (slots, cache → b2 = hook (3N), b3 = ctl).

   If ctl[3] = 0, stop: there is no round left. Otherwise:
   - `bn_mutual` [N] (hook → b1 = parent (2N); in raw mode b2 = edge list:
     count at word 0, (edge index, key) pairs from word 4, 4 + 2N words);
   - repeat `bn_jump` [N] (parent ↔ a second 2N buffer, b3 = ctl);
   - `bn_update` [N] (b0 = the last jump output, b1 = state);
   - start the next round.
4. **Final, fill mode:** `bn_final` [n] (h keys, basin, state → b3 = W keys,
   INF where no outlet was reached).
5. **Components:** `cc_init` [n] (b1 = P). Then repeat this round:
   - `bn_copy` [n] (P → Q);
   - `cc_hook` [n] (W, P, Q, ctl);
   - `cc_jump` [n] (Q → P, ctl).
6. **Flat distances:** set frontier A's word 0 to 0 (`bn_fill` with count 1,
   seed 0), then `fd_init` [n] (W → dist, frontier A). Per level L:
   - `fd_args` [1] (b1 = next frontier, b2 = current frontier, b3 = indirect
     args);
   - `fd_expand`, indirect, seed = L (W, dist, current → next);
   - swap the frontiers.

   Record many levels per submission, end it with one more `fd_args`, and
   stop when args word 0 is 0. Frontiers are count + 4 words.
7. **Spill tree:** run steps 1–3 in raw mode (the M − 1 edges, unordered).
   Read the basin buffer and the edge list back. Run `bxSpillTreeSerial` on
   one CPU thread (the CPU build of this module). It sorts the edges, orients
   them from O and builds the nested tree. The edge set is unique, so the
   result is too.

**Without the host between rounds (GPU-driven).** Steps 1–6, and steps 1–3
in raw mode for the spill tree, can be recorded into one command buffer, so
they can run inside a frame or on an async queue:

- **Loops.** Record every loop as a fixed number of batches, and make every
  dispatch of it indirect from its control words (`ctl`: words 0–2 the
  indirect arguments, 3 the change flag, 4 batches run). Around the batches,
  `bn_loop` (one thread; `bxLoop`) does the work the host check did:
  - mode 1 arms the loop. Its groups are set only if the enclosing loop's
    control words (b2) still have groups, when `seed` bit 0 says there is
    one.
  - mode 0 after each batch sets the groups to 0 once a batch changed
    nothing. `seed` bit 0 marks the last batch.
  - mode 2 checks that a loop stopped (for `fd_args`-style loops).

  Once a loop stops, the remaining batches are empty dispatches.
- **Bounds.**
  - Pointer jumping (`bn_jump_self`, `bn_jump`): ceil(log2 n) rounds, plus
    one batch that sees no change.
  - Borůvka: ceil(log2 N) + 2 rounds, because each round at least halves
    the basins. The same in raw mode.
  - Components (`cc_hook`, `cc_jump`): batches of two rounds. The number of
    rounds depends on the map, and no bound is proven. The harness records
    2 ceil(log2 n) rounds; 14 (1024²) and 16 (4096²) were needed.
  - The flat distances depend on the map too. The harness uses the active
    tiles of `shaders/terrain.slang` with w/8 rounds (at least 64), because
    BFS would need about 4000 levels at 4096².
- **Parity.** Batches of 4 ping-pong passes keep each result in the same
  buffer, whatever the number of batches that ran.
- **Overflow.** A loop still changing in its last batch, or not stopped at
  a check, sets status word 0 (b1, sticky). Read it once, after the whole
  run. If it is set, restore the inputs from a snapshot and redo the work
  host-driven. The results are fixed points, so they are the same bits
  either way.

`tools/BitExactCheck/DepressionsGpuDriven.cs` records it this way.
`results/2026-11-30-round8-gpu-driven.md` has the measurements:
- a 4096² run of three erosion steps goes from 280 submissions with host
  waits to one, with the same bits;
- with the compact buffer plan, the device needs 76 B per cell.

The repository checks all of this three ways: GPU kernels, this module
compiled for the CPU, and independent C# algorithms (priority-flood, BFS,
and a Kruskal over all cross-basin cell pairs). That check is
`tools/BitExactCheck basinlib`; its results are in
`results/2026-11-30-round6-basinlib.md`.
