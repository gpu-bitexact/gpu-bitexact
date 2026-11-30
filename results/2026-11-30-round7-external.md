# Round 7: external devices, self-test v2 (2026-11-30)

## External runs of bitexact-selftest-cpp (v1)

Results sent back by testers. Only the model, the driver and the result are
recorded here.

| GPU | architecture | device id | driver | API | VK_KHR_shader_fma | denorm preserve / flush | probe | depressions 1024² |
|---|---|---|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti (this machine) | Ampere | 0x2208 | 610.74 | 1.4.341 | yes | no / no | YES | identical |
| NVIDIA GeForce RTX 3050 Ti Laptop | Ampere | 0x25A0 | 576.88 | 1.4.303 | no | no / no | YES | identical, 53.9 ms |
| NVIDIA GeForce RTX 5080 | Blackwell | 0x2C02 | 610.88 | 1.4.341 | yes | no / no | YES | identical, 22.4 ms |
| AMD Radeon integrated (this machine) | RDNA2 | 0x164E | 26.11.2 (proprietary shader compiler) | 1.4.315 | no | yes / yes | YES | identical |
| AMD Radeon 880M | RDNA3.5 | 0x150E | 25.12.1 (LLPC) | 1.4.349 | yes | yes / yes | **NO: softmath 1/64** | identical, 30.6 ms |
| AMD Radeon RX 9070 XT | RDNA4 | 0x7550 | 26.10.1 (LLPC) | 1.4.359 | yes | yes / yes | **NO: softmath 1/64** | identical, 11.7 ms |
| AMD Radeon RX 9070 XT through Dozen (Mesa 26.3, Vulkan on D3D12) | RDNA4 | 0x7550 | Mesa 26.3.0-devel | 1.2.359 | no | yes / yes | YES | not run (no 64-bit atomics) |
| Intel UHD Graphics (Tiger Lake) | Xe-LP | 0x9A60 | 0.404.1660 | 1.3.205 | no | yes / yes | **NO: fbm 3/64** | not run (no shaderInt64) |
| Microsoft Basic Render Driver through Dozen | software | 0x008C | Mesa 26.3.0-devel | 1.2.359 | no | yes / yes | PASS (software, a reference only) | not run |

The driver info string names the shader compiler. The two failing AMD GPUs
report "(LLPC)". The AMD GPU of this machine, which passes, reports "AMD
proprietary shader compiler". Dozen sends the same RDNA4 GPU through DXIL
and AMD's D3D12 compiler instead, and that passes. So the failure follows
the compiler (LLPC), not the GPU. The two LLPC devices are also the two
with VK_KHR_shader_fma, but that only shows they are newer.

The Intel GPU was listed twice by the Vulkan loader (indices 0 and 2, same
name, same driver version, same result). v1 could not tell whether that is
one driver registered twice or two drivers. v2 reports it (`duplicateOf`,
`sameGpuOtherDriverAs`).

v1 reports only the number of differing entries per lane, so the failing
entries and functions are not known yet. v2 records them.

## CPU hypotheses (tools/SelfTestCpp/hypotheses, `build.ps1 -Hypotheses`)

Global changes, on the CPU reference of the probe parts:

```
FTZ (results flushed): 0 parts differ; probe lanes contraction 0, fbm 0, softmath 0, integer 0 (of 64)
DAZ (inputs flushed): 0 parts differ; probe lanes contraction 0, fbm 0, softmath 0, integer 0 (of 64)
FTZ + DAZ: 0 parts differ; probe lanes contraction 0, fbm 0, softmath 0, integer 0 (of 64)
FMA contraction: 868 parts differ; probe lanes contraction 22, fbm 40, softmath 32, integer 0 (of 64)
```

Neither external failure is global flushing (0 changes) or global fusing,
which would also fail 22 contraction detectors. Both devices pass those.

One multiply-add site of softSin / softExp2 fused at a time (the other sites
unfused):

```
  fuse only sin n=x*2/pi+0.5     softmath lane  0/64:
  fuse only sin r-=n*p1          softmath lane 17/64: 4 5 8 10 11 12 13 16 17 19 20 22 25 27 28 29 31
  fuse only sin r-=n*p2          softmath lane 27/64: 4 5 6 7 8 9 10 11 12 13 14 16 17 18 19 20 21 22 23 24 25 26 27 28 29 30 31
  fuse only sin r-=n*p3          softmath lane  2/64: 4 25
  fuse only sin n mod 4          softmath lane  0/64:
  fuse only sin poly z*c3+c2     softmath lane  0/64:
  fuse only sin poly z*()+c1     softmath lane  0/64:
  fuse only sin s=r+(r*z)*P      softmath lane  1/64: 43
  fuse only cos poly z*c3+c2     softmath lane  0/64:
  fuse only cos poly z*()+c1     softmath lane  0/64:
  fuse only cos 1-0.5z           softmath lane  0/64:
  fuse only cos c=c0+(z*z)*P     softmath lane  0/64:
  fuse only exp2 Horner 6        softmath lane  0/64:
  fuse only exp2 Horner 5        softmath lane  0/64:
  fuse only exp2 Horner 4        softmath lane  0/64:
  fuse only exp2 Horner 3        softmath lane  0/64:
  fuse only exp2 Horner 2        softmath lane  0/64:
  fuse only exp2 Horner 1        softmath lane  0/64:
  fuse only exp2 p=1+f*()        softmath lane  3/64: 47 54 60
```

Only one single fusion gives exactly the 1/64 of both new AMD GPUs: the
last add of the sine polynomial, `s = r + (r*z)*P`. The entry it changes is
43, input c = 0x3F05B44D (0.5223), quadrant 0. `fma(r, z*P, r)` and `s`
rounded once give the same entry 43. `r + r*(z*P)` gives none, and
`r*(1 + z*P)` gives five. This is a hypothesis until v2 shows the GPU value
of the sine polynomial.

The same experiment for the fBm (a Slang copy of gradNoise3 with fused
lerps and/or fused fade5, development only): every fused variant changes
29–43 of 64 fBm values, and fusing the octave sum changes none (the
amplitudes are powers of two). So the Intel 3/64 is not lerp or fade
fusion, and not flushing.

## Self-test v2 on this machine

`bitexact-selftest-cpp` v2 with diagnostics (variants in
`tools/SelfTestCpp/selftest.cpp`, `kVariants`). The verdicts are unchanged
(NVIDIA YES, AMD YES; lavapipe PASS as software).

NVIDIA GeForce RTX 3080 Ti, 610.74:

| variant | probe | parts differing | fix candidates differing (sin1 exp1 sin2 exp2 sin3 exp3 lane1 lane3) |
|---|---|---|---|
| precise | probe identical | 1698 | 0 0 0 0 0 0 0 0 |
| denorm-preserve | not run: not supported by the device | | |
| denorm-ftz | not run: not supported by the device | | |
| rte | probe identical | 1698 | 0 0 0 0 0 0 0 0 |
| all-float-controls | not run: not supported by the device | | |
| fastmath-none | probe identical | 1698 | 0 0 0 0 0 0 0 0 |
| inline-estimates | probe identical | 0 | 0 0 0 0 0 0 0 0 |
| via-glsl (control) | contraction 22/64, fbm 40/64, softmath 58/64 | 1014 | 55 0 55 0 50 0 55 50 |
| O0 | probe identical | 0 | 0 0 0 0 0 0 0 0 |
| contraction-allowed (control) | contraction 22/64, fbm 40/64, softmath 58/64 | 2477 | 55 0 55 0 50 0 55 50 |

AMD Radeon integrated (RDNA2), 26.11.2, proprietary shader compiler (not LLPC):

| variant | probe | parts differing | fix candidates differing (sin1 exp1 sin2 exp2 sin3 exp3 lane1 lane3) |
|---|---|---|---|
| precise, denorm-preserve, denorm-ftz, rte, all-float-controls, fastmath-none, inline-estimates, O0 | probe identical | 0 | 0 0 0 0 0 0 0 0 |
| via-glsl (control) | contraction 22/64, fbm 40/64, softmath 32/64 | 868 | 27 0 28 4 0 0 27 0 |
| contraction-allowed (control) | contraction 22/64, fbm 40/64, softmath 32/64 | 868 | 27 0 28 4 0 0 27 0 |

lavapipe (llvmpipe, Mesa 26.3.1): every variant, the controls included,
identical, 0 parts differing. llvmpipe does not fuse.

Findings:

1. **slangc `-emit-spirv-via-glsl` drops NoContraction.** Its SPIR-V has
   0 NoContraction decorations against 661 in the direct build, and both GPUs
   fuse it exactly like `-fp-mode default`.
2. **NoContraction and FPFastMathDefault cannot be combined.** spirv-val:
   "NoContraction cannot be used by an entry point with the
   FPFastMathDefault execution mode". The float_controls2 variant therefore
   replaces every NoContraction with `FPFastMathMode None` and adds
   `FPFastMathDefault 32 None`. All modules pass `spirv-val --target-env
   vulkan1.4`. A first, invalid version (both at once) was fused by NVIDIA.
3. **Select barrier.** With contraction allowed everywhere (control), AMD's
   proprietary shader compiler (this machine; not LLPC, which fails) fuses 27 softSin values. With a compare-and-select after every
   product (`fix 3`: `t = asuint(t) == 0x7FC00001u ? 0.0f : t`, the IEEE
   result unchanged), it fuses none, in softSin and softExp2 alike. A `min(t, +inf)` barrier
   did not hold for softExp2 (4 differ). NVIDIA fuses through the select
   (50 differ), so it is not a general barrier. With NoContraction, NVIDIA
   needs none. Whether it holds on LLPC is what the v2 runs on the 880M and
   the 9070 XT answer (`fix 3 softmath lane`).
4. **NVIDIA, real calls.** In the diagnostic kernel compiled with
   `-DBX_AUDIT` (the two hardware estimates kept as real function calls),
   NVIDIA 610.74 returns wrong intermediate values of the copied gradNoise3
   (corner gradients and lerps: 1698 parts, deterministic, not rounding
   differences). The same SPIR-V is correct on AMD and lavapipe and passes
   spirv-val. The same source is correct on NVIDIA with the estimates inlined
   or with `-O0`. The library's own outputs in the same kernel (the probe
   parts, every octave, the fBm) are correct. Writing straight to the buffer
   instead of a 176-word local array did not change it. Not yet narrowed
   down.

Package: `gbx-tester-v2.zip`, 1,119,118 bytes, SHA-256
`6553f69d1ec186b273c3bd824b9002ce92fd7eb04b0ff67f5d3dfef1cbc91d49`
(executable 3,533,824 bytes, SHA-256
`18b87c4c4a62761ef4fac73f1cee926f2296f3782c513121da84282fd1a3a666`).
No user names, paths or host names in the package or in the result files
it writes (checked).

## Radeon 880M, self-test v2 (25.12.1, LLPC)

Probe mismatch (shipped kernel, no float-controls mode):

| entry | lane | input | GPU | CPU |
|---|---|---|---|---|
| 3 | softmath | 3FFFFFFF 3FFFFFFF C0800000 00000004 | C0E49977 | C7649977 |

Diagnostics:

| variant | probe | parts differing | parts |
|---|---|---|---|
| precise (no float controls) | softmath 1/64 | 2 | entry 3: softExp2(a*0.25) GPU 3F3504F3, CPU 3FB504F3; softExp2 exponent field GPU 7E, CPU 7F |
| inline-estimates | softmath 1/64 | 2 | the same |
| O0 | softmath 1/64 | 2 | the same |
| rte | identical | 0 | |
| denorm-preserve | identical | 0 | |
| denorm-ftz | identical | 0 | |
| all-float-controls | identical | 0 | |
| fastmath-none | identical | 0 | |
| via-glsl, contraction-allowed (controls) | contraction 22, fbm 40, softmath 55, integer 37 | 1047 | |

Fix candidates (no float controls): only `fix 2 softExp2` (the `min` barrier) differs, at
entry 3. The softSin candidates and the softmath-lane candidates do not differ.
The softSin parts are identical everywhere, so the softSin fusion
hypothesis above is wrong.

The intermediate words of softExp2 at entry 3 (n = floor(x + 0.5), f, p)
are identical to the CPU. Only `int(p exponent) + int(n)` differs.
x = 0x3EFFFFFF (0.49999997), x + 0.5 is exactly halfway between 1 − 2^-24 and
1, RTE gives 1.0, and floor gives n = 1. The GPU's integer is 0: the
conversion behaves as if `x + 0.5` were not rounded. CPU check
(development program): computing that integer as floor of the exact
(double) sum changes exactly one of the 64 entries, entry 3, to exactly
0x3F3504F3.

## RX 9070 XT, self-test v2 (26.11.2, LLPC)

The tester had updated the driver from 26.10.1 to 26.11.2. Same probe
mismatch as the 880M (entry 3, softmath, GPU C0E49977, CPU C7649977). The
same two parts differ (softExp2 3F3504F3 against 3FB504F3, exponent field
7E against 7F) in precise, inline-estimates and O0. rte, denorm-preserve,
denorm-ftz, all-float-controls and fastmath-none: 0 parts differing.
Depressions 1024²: identical, 16.0 ms. Listed once (no duplicate).

## RoundingModeRTE on this machine

C# harness with the RTE modules (`scripts/build-shaders.ps1` now patches
every variant except default and fast):

- `probe`: precise passes on both GPUs at API 1.3 and 1.4. `default` is
  rejected by the audit, which now also reports the missing
  RoundingModeRTE.
- `depressions` (1024² and 4096²) and `basinlib`: every output `=`.
- `audit`: all verdicts as expected. Added rows: good_muladd without RTE is
  rejected. After `SpirvPatch.AddRoundingModeRte` it passes again, and the
  result is byte-identical to the build output.
  `SpirvPatch.AddRoundingModeRte` on the 31 patched modules (from the
  unpatched round-6 build) is byte-identical to `scripts/Add-SpirvRte.ps1`.

`compare` and `prims`, RTE modules against the round-6 modules (no float
controls):

- AMD: identical.
- NVIDIA, precise: cells that became `=` (bit-identical to the CPU):
  - t_grad/tiny grad2 and grad3;
  - t_fbm/tiny;
  - t_noisesafe/tiny, both plain-float lanes;
  - t_denorm/subnormal x*y, x+y and x−y;
  - t_hwmath a/b (typical and bits);
  - b_div_hw chain.

  Hardware atan2 changed slightly (30485 → 30504 and 39193 → 39142
  identical; still unreliable). The `prims` bits are unchanged; only
  timings moved.

Bench, `bench --api 1.4 --variants default,precise --rounds 5`, two
interleaved runs per module set; precise µs (run 1, run 2):

| kernel | NVIDIA without RTE | NVIDIA with RTE | AMD without RTE | AMD with RTE |
|---|---|---|---|---|
| b_div_hw | 115.7, 115.7 | 318.5, 318.5 | 1087.0, 1087.9 | 1087.7, 1087.2 |
| b_div_fast | 923.6, 917.0 | 1155.1, 1164.3 | 12322.3, 12325.8 | 12329.6, 12331.7 |
| b_div_normal | 839.7, 839.1 | 980.0, 985.1 | 10660.0, 10664.0 | 10664.0, 10664.8 |
| b_div_rcp | 962.6, 962.6 | 1156.1, 1147.9 | 13231.1, 13234.5 | 13235.0, 13240.8 |
| b_div_dekker | 1807.4, 1808.3 | 2018.8, 2017.3 | 25906.4, 25916.2 | 26642.6, 26644.0 |
| b_pow_soft | 4073.0, 3891.3 | 4512.4, 4583.4 | 22418.8, 22417.9 | 22658.7, 22657.4 |
| b_pow_rat | 3095.3, 3039.7 | 3669.5, 3849.9 | 19497.2, 19499.3 | 19502.4, 19504.8 |
| b_atan2_soft | 3736.6, 3613.5 | 3884.0, 3954.7 | 33451.6, 33447.8 | 33459.4, 33462.6 |
| b_fbm | 559.1, 559.1 | 513.0, 508.9 | 12866.4, 12874.0 | 12874.4, 12871.8 |
| b_fbmq | 1075.2, 1078.3 | 857.1, 857.1 | 17715.5, 17726.5 | 17729.3, 17724.1 |
| b_atan2_hw | 824.3, 824.3 | 818.2, 824.3 | 9421.1, 9420.6 | 11317.3, 11319.7 |

All other kernels are within ±3%. The exceptions are two single-run
outliers on NVIDIA (b_log_soft 2204.5 in one RTE run, b_powv_rat 3166.2 in
one run without RTE). C++ self-test v2 against v3 (`--bench --no-diag`,
interleaved twice): NVIDIA depressions 1024² 28.4, 28.6 → 26.9, 26.3 ms and
fBm 148.6, 148.0 → 138.7, 138.6 µs. AMD unchanged (80.9, 79.7 → 80.1,
79.4 ms).

Self-test v3 on this machine: NVIDIA YES, AMD YES, lavapipe PASS
(software). Every variant with NoContraction has an identical probe.

Package `gbx-tester-v3.zip`: 1,280,952 bytes, SHA-256
`b6e94952e2b35bac7a2c1e2266837c77fa1e73303ab2f4a2859ffde9db42b6c1`.
The executable is 4,070,400 bytes, SHA-256
`34d7412b6256c7fb56cadd3008ba86d618dea818becc2e65b4e9df94a25467b7`.
No private strings in the package or in its output (checked).
