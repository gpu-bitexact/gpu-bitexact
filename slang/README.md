# gpu-bitexact Slang library

Pure Slang modules for compute shaders that must give **the same bits on
every Vulkan device and on the CPU**. No resources, bindings, entry points or
host code: copy this directory into your shader tree (or reference the
repository as a git submodule) and add it to the include path.

```
slangc my.slang -I path/to/slang -target spirv -fvk-use-entrypoint-name -fp-mode precise -o my.spv
```

`-fp-mode precise` is required: it puts `NoContraction` on every float add,
sub and mul (RULES.md §2 in the repository explains why and what happens
without it). The rules hold for Vulkan SPIR-V built this way only, not for
WebGPU/WGSL, GLSL, Metal or D3D.

| module | contents |
|---|---|
| `bx_hash` | PCG hashes (`pcg`, `pcg3d`, `pcg4d`), lattice hashes, `unitFloat`, `floorDiv` / `floorMod` |
| `bx_noise` | value and gradient noise, fBm; fixed-point `gradNoise3Q` / `valueNoise3Q` / `fbm3Q` (integer cell + 16-bit fraction, no subnormals); `ftz` |
| `bx_softmath` | `cr` tier, correctly rounded: `softDiv`, `softDivFast`, `softDivNormal`, `softDivRcp`, `crDivDekker`, `softSqrt`, `softSqrtFast`; transcendentals `softSin`, `softCos`, `softExp2`, `softExp`, `softLog`, `softLog2`, `softPow`, `softAtan`, `softAtan2` (and the round-2 `softLogRational`, `softLog2Rational`, `softPowRational`) |
| `bx_detmath` | `det` tier, deterministic but not correctly rounded (≤ 3 ulp): `detRcp`, `detDiv`, `detSqrt`, `detRsqrt` |
| `bx_terrain` | per-cell operators of the depression / flat / drainage pipeline, order-preserving height keys `hkey` / `unkey` |
| `bx_probe` | `kProbe`, the body of the device self-test kernel |

Defines (all optional):

| define | effect |
|---|---|
| `BX_AUDIT` | keeps the two hardware estimates (`hwDivEstimate`, `hwSqrtEstimate`) out of line, so the SPIR-V whitelist audit can exempt exactly them. Use it for the module you audit and probe; ship the build without it (drivers honour `DontInline`, and a real call is slow). Both builds compute the same bits. |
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
