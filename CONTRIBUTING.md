# Contributing

## The most useful contribution: a hardware report

Every [measured] claim in [RULES.md](RULES.md) is only as general as the
devices behind it. A self-test result from a GPU or driver that is not in the
device list helps most, whether it passes or fails. It needs no code changes:

1. Run the self-test as [docs/hardware-report.md](docs/hardware-report.md)
   describes.
2. Read `report.md`. It should contain no user names, paths or host names.
3. Open an issue with the **Hardware report** template and paste the summary.

A failing device is welcome. Send the reason line and, if you can, the JSON:
the C++ self-test writes diagnostics that locate the failing operation.

## Code and documentation

### Before you start

Open an issue first for anything bigger than a fix, so that we can agree on
the scope. The repository is a measurement project. A change is worth making
when it comes with the measurement that backs it.

### What a change must keep

- **Bits.** A library or kernel change must leave every result bit-identical
  to the CPU reference, unless it changes the reference too and says why.
  Run the comparison that covers it (`compare`, `exhaustive`, `depressions`,
  `erosion`, ... of `tools/BitExactCheck`; see the README, "Reproduce the
  measurements"). Paste the result or add it to `results/`.
- **The SPIR-V rules.** Shaders are compiled with `slangc -fp-mode precise`,
  and every module declares `RoundingModeRTE` 32 (`scripts/Add-SpirvRte.ps1`,
  `SpirvPatch.AddRoundingModeRte`). `bitexact-check audit` must print
  "All verdicts as expected."
- **Claims are tagged.** In RULES.md and REPORT.md, a statement is
  **[measured]** (this repository measured it, with the data in `results/`),
  **[spec]** (the Vulkan specification says so) or **[reported]** (someone
  else reported it, not reproduced). Name the devices and drivers behind a
  measurement. Do not generalise from one vendor.
- **No new dependencies** in the library (`slang/`, `src/BitExact/`). The
  harness may use the .NET base library, the Vulkan loader and the Vulkan SDK
  tools.
- **No timing claims from one run.** Use medians of interleaved repeats. Say
  how noisy the numbers were.

### Checks

The CI workflow (`.github/workflows/ci.yml`) runs on every push and pull
request:

| job | what it checks |
|---|---|
| C# build | the library, the harness, the C# self-test and the example build |
| shaders | every shader compiles in every variant, `spirv-val` accepts every module, the audit passes the modules and rejects the bad samples |
| CPU reference | the same Slang compiled for the CPU gives the C# reference's bits on every exact test, and the pinned probe digest |
| lavapipe | the self-tests and the 1024² terrain pipelines (fill, flats, lakes, spill tree, erosion, the GPU-driven pipeline) on Mesa's software Vulkan, against the CPU reference |

lavapipe is a CPU implementation. A pass there catches regressions. It is
not evidence about GPUs: only hardware reports are.

`bitexact-check` exits with code 3 when a bit-identity check fails, so the
same commands work locally as a gate.

### Style

- C#: the existing style (file-scoped namespaces, `var`, no new analyzers).
  Slang: as in `slang/`, with a comment on every exported function that says
  what it guarantees.
- Documentation: English, short sentences, one idea per paragraph or bullet.
  Tables for measurements.
- Commit messages: a short subject line in the imperative mood, then what
  changed and what the measurement showed.

### Licence

Contributions are accepted under the [MIT licence](LICENSE) of the
repository. Do not copy code from projects under other licences. Methods and
published constants are fine with a credit in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
