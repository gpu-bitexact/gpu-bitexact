# Submitting a hardware report

Results from more GPUs and drivers are the most useful contribution: every
claim in RULES.md marked [measured] is only as general as the devices behind
it. A report is the self-test summary of one machine plus a few lines of
context. It takes a few minutes and needs no changes to the code.

## 1. Run the self-test

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.363.0'      # any recent SDK with slangc
./scripts/build-shaders.ps1
dotnet run --project tools/SelfTest -c Release -- --json report.json --md report.md --bench
```

Without .NET: `tools/SelfTestCpp` builds the same self-test as one static
executable (`./tools/SelfTestCpp/build.ps1`, then
`bitexact-selftest-cpp.exe --json report.json --md report.md --bench`); its
summary has the same fields plus an fBm time and a 1024² depression check.

`--bench` adds about a minute per device and measures the software functions
against the hardware instructions. Leave it out on a battery-powered machine
or if timing is not wanted.

Optional, more evidence (each takes minutes to an hour per device):

```powershell
dotnet run --project tools/BitExactCheck -c Release -- compare --out compare.md
dotnet run --project tools/BitExactCheck -c Release -- exhaustive --set unary,fast,transc --out exhaustive.md
dotnet run --project tools/BitExactCheck -c Release -- features --out features.md
```

## 2. Check what you send

The summary contains the device names, vendor and device ids, driver
versions, the Vulkan API version, the float-controls properties, a few
feature bits, the probe and audit results, timing ratios, the OS name and the
.NET version. It contains no user names, paths, host names or serial
numbers; read `report.md` before sending it anyway.

## 3. Fill in the template

Open an issue or a pull request that adds
`results/hardware/<yyyy-mm-dd>-<vendor>-<model>.md` with this content:

```markdown
# Hardware report: <GPU model>, <driver version>

- Date:
- GPU(s) and driver(s) (from report.md):
- OS:
- Vulkan SDK / slangc version (`slangc -v`):
- Repository commit (`git rev-parse --short HEAD`):
- Anything unusual (laptop power mode, overclocking, a preview driver, a
  translation layer such as MoltenVK or a VM):

## Self-test summary

<paste report.md here; attach report.json>

## Optional

<compare.md / exhaustive.md / features.md, or "not run">

## Notes

<anything that did not match, error messages, crashes>
```

## 4. What a result means

- **YES** for a hardware device: the probe kernel (FMA detectors, fBm far from
  the origin, the software math, integer helpers) gave the CPU's bits, and the
  module passed the SPIR-V audit. It is evidence, not a proof: run your own
  comparison for the kernels you ship.
- **NO**: please send the reason line. A failing device is as useful as a
  passing one; it marks where the rules stop.
- **PASS, software implementation**: a CPU driver such as lavapipe. Useful as a
  third reference, not as evidence about GPUs.
