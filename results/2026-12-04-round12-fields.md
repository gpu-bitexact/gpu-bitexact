# Round 12: integer 3D fields for material per cell (2026-12-04)

`slang/bx_field.slang` (library 0.12.0) gives, for an integer cell
coordinate, a seed and integer parameters, an integer answer: which material
slot fills the cell, a distance class to the nearest interface, and an
auxiliary value. It is meant to be evaluated once per cell in a fragment
shader (one texel = one cell) and by the CPU when a block is opened up into
cells, with the same bits. It uses no float arithmetic at all.

Primitives: `bxHash3` (lattice hash), `bxValueNoise3` / `bxValueFbm3`
(trilinear value noise, 16 bits, smoothstep weights in 2^-12), `bxWorley3`
(nearest and second nearest feature point, integer per-axis weights for
flattened shapes), `bxPlaneCoord` and `bxBand` (dipping beds and joint sets:
band index and distance to the band boundary), `bxFold` (triangular folds),
`bxIsqrt`, `bxFloorShr`, `bxMul24`. Six examples combine them, one per kind
of field:

| example | kind | slots | distance class | aux |
|---|---|---|---|---|
| `bxExampleParting` | weak planes: dipping beds, two joint sets | rock type of the bed (0..2) | to the nearest weak plane, 1/16 cell | which family |
| `bxExampleNodules` | clustered nodules: overlapping cores, flattened 3:1 | 0 matrix, 1 nodule, 2 rind | potential | – |
| `bxExamplePebbles` | rounded pebbles in a matrix, flattened along y | 0 matrix, 1..3 pebble rock | to the pebble surface, 1/4 cell | pebble hash |
| `bxExampleVein` | a folded vein, continuous across blocks | 0 host, 1 core, 2 one-cell wall | grade in the core, distance outside | which vein |
| `bxExampleLenses` | segregation lenses (thin horizontal sheets) | 0 host, 1 lens | to the lens middle | layer |
| `bxExampleLog` | bark and core: a square log | 0 heartwood, 1 sapwood, 2 bark | ring | – |

Commands: `bitexact-check field --samples-log2 30 --repeats 5 [--device i]`.

## Bits

Two kernels, four outputs each: `x_field_a` (parting, nodules, pebbles,
vein) and `x_field_b` (lenses, log, value fBm with 3 octaves, Worley with
d1, d2, id and the feature point folded into one word), against the
hand-written C# mirror (`src/BitExact/Cpu/IntField.cs`). Inputs: even
input numbers walk a dense 512 × 512 × 1024 block around the origin, odd
ones are hashed points anywhere in the 32-bit range with hashed seeds.

| device | inputs per kernel | mismatches, all 8 outputs |
|---|---|---|
| lavapipe | 2^30 | 0 |
| AMD Radeon(TM) Graphics | 2^30 | 0 |
| RTX 3080 Ti | 2^30 | 0 |

The Slang CPU build of the module (`slangcpu`) compiles and its existing
checks pass; the SPIR-V audit passes for every new kernel.

## Cost of one evaluation

`b_fld_*`: 2^20 threads, 16 evaluations each down a column (the order a
fragment shader or a block expansion would visit cells), GPU timestamps,
median of 5. "1080p" = time for one evaluation per pixel of 1920 × 1080.
AMD ISA from `VK_AMD_shader_info` (the bench loop and its setup included,
about 80 instructions).

| kernel | AMD ns | AMD ms, 1080p | RTX 3080 Ti ns | RTX 3080 Ti ms, 1080p | AMD ISA: all / VALU | `mul_lo/hi` + `mul_u24` |
|---|---|---|---|---|---|---|
| parting | 1.18 | 2.46 | 0.071 | 0.147 | 354 / 272 | 39 + 17 |
| nodules | 3.11 | 6.44 | 0.312 | 0.647 | 1318 / 1152 | 84 + 81 |
| pebbles | 4.41 | 9.14 | 0.410 | 0.850 | 1167 / 1060 | 60 + 108 |
| vein | 1.60 | 3.32 | 0.111 | 0.229 | 480 / 398 | 49 + 34 |
| lenses | 0.68 | 1.41 | 0.035 | 0.072 | 289 / 205 | 23 + 17 |
| log | 0.84 | 1.73 | 0.086 | 0.179 | 349 / 237 | 25 + 17 |
| value fBm, 1 octave | 0.64 | 1.34 | 0.038 | 0.078 | 263 / 176 | 19 + 17 |
| Worley alone | 3.53 | 7.32 | 0.262 | 0.544 | 953 / 872 | 57 + 81 |

Verdict for a fragment shader: on the RTX 3080 Ti every example costs under
1 ms per 1080p frame. On the AMD iGPU the plane and noise examples cost
1.4 to 3.3 ms, the ones built on 27-cell Worley (nodules, pebbles) 6 to
9 ms; there they fit a frame only if the screen evaluates them for a part
of its pixels (or caches them per cell).

C# mirror, one thread, ns per evaluation (block expansion order, 16 × 16 ×
4096 cells; two runs on a busy machine, so a range): parting 29–116,
nodules 98–119, pebbles 228–314, vein 44–64, lenses 24–46, log 26–42. A
16³ block of 4096 cells therefore takes about 0.1 to 1.3 ms on one core.

Slot shares over 2^21 cells of the dense block (slot 0 / 1 / 2 / 3), as a
sanity view: parting 31.9 / 36.0 / 32.1 %; nodules 95.8 / 2.6 / 1.6 %;
pebbles 43.1 / 19.6 / 18.8 / 18.5 %; vein 95.3 / 2.6 / 2.1 %; lenses
97.4 / 2.6 %; log 31.5 / 45.1 / 23.4 %.

## What it took to make it cheap

The first version hashed each of the 27 Worley cells with `pcg4d` (12
multiplies) and used 32-bit multiplies for the distances. Two changes, with
the bits checked again on every device:

- one `pcg` per cell, its inputs stepped from cell to cell (the axis products
  are added, not multiplied), the feature offset taken from bits 0..29 of
  that hash and the winner's id hashed once more at the end;
- `bxMul24` for every product whose operands are below 2^24 (distances,
  weights, interpolation): AMD then uses `v_mul_u32_u24` (full rate)
  instead of `v_mul_lo_u32` (quarter rate). The masks change no bit.

AMD, ms for one evaluation per pixel of 1920 × 1080, and multiplies in the
ISA (`v_mul_lo_u32` / `v_mul_hi_u32` + `v_mul_u32_u24`):

| kernel | `pcg4d` per cell, 32-bit products | one `pcg` per cell | + `bxMul24` |
|---|---|---|---|
| nodules | 11.8 ms, 303 | 7.13 ms, 165 | 6.44 ms, 84 + 81 |
| pebbles | 15.5 ms, 304 | 11.1 ms, 168 | 9.14 ms, 60 + 108 |
| worley | 12.5 ms, 249 | 8.89 ms, 138 | 7.32 ms, 57 + 81 |
