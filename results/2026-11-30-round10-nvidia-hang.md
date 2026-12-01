# Round 10: an application kernel that hangs on NVIDIA (TDR), what we could and could not find

Status: **open**. No root cause and no verified workaround. Testing stopped
after one deliberate hang because a TDR resets the whole GPU and took down
other applications on the same desktop.

## The kernel

- An application kernel built with this library's rules: Slang 2026.20,
  `-fp-mode precise`, SPIR-V 1.5, `RoundingModeRTE 32` added, debug
  information stripped. 1.2 MB of SPIR-V, 45 functions, 44 of them
  `DontInline` (inlining all of them gives a 9 MB function that NVIDIA's
  compiler did not finish in 16 GB). 183 calls, 305 structured loops.
- One workgroup of 64, one active thread, one output point. No barriers, no
  atomics, no subgroup operations, no shared memory in the source.
- A control kernel from the same library calls the same per-point function
  for the same point and the same 19 inputs; it has 51 functions and 256
  calls. After canonicalising ids, every function of the hanging kernel
  except its entry point is identical to a function of the control kernel.
  Only the entry point and the arguments it passes differ.

## Results [measured]

| device | driver | hanging kernel | control kernel |
|---|---|---|---|
| RTX 3080 Ti | NVIDIA 610.74 | hangs: Windows TDR after about 2 s, `VK_ERROR_DEVICE_LOST` after 5 s | bit-identical, 34 ms |
| Radeon iGPU (0x164E) | AMD 26.11.2 | bit-identical, 0.2–0.5 ms | bit-identical |
| llvmpipe | Mesa 26.3.1 (lavapipe) | bit-identical; first dispatch 38 s (shader compiled then), next ones 16.6 ms and 0.12 ms | |

- **lavapipe compiles at the first dispatch.** The first dispatch of the
  kernel took 38 s on lavapipe. In the same process the second took
  16.6 ms and the third 0.12 ms, all bit-identical. A recording of every call
  shows all 352 call events at the very end of the 37 s. A short timeout on
  the first dispatch therefore reports a "hang" on lavapipe that is only
  compilation; warm up with one dispatch, or allow minutes
  (`spvrun --repeat`). The kernel hangs on the 3080 Ti only.
- **No out-of-bounds index on the path AMD takes.** Every access chain
  with a dynamic array index (242: 222 into runtime arrays of storage
  buffers, 20 into function-local arrays of 18 and 25 elements) was
  instrumented to count indices at or past the length. On AMD: 0 of them,
  result bit-identical. This covers AMD's control path for this point only,
  and not reads of uninitialised memory. So far nothing points at the
  kernel rather than the NVIDIA driver, and nothing proves the driver wrong
  either.
- **No dependence on uninitialised locals (2026-12-01).** Every
  function-local variable without an initializer (3805) was filled with a
  pattern at function entry: all zero, 0xA5A5A5A5 in every word, or float NaN
  (integers 0x7FFFFFFF). The output stays bit-identical with each pattern on
  AMD (with the loop watchdog, 292 back edges each time) and with the last
  two on lavapipe. The module has one `OpUndef`, in the unused second
  component of a float2. Again this covers the path AMD and lavapipe take.
  The same check is now in the library (`SpirvDebug`, `spvrun --poison`,
  RULES §12); on AMD it gives the same counts
  (`results/2026-12-01-round10-poison-amd.md`).
- **Not a runaway structured loop.** Every back-edge block of all 305 loops
  was instrumented with a counter in a storage buffer. Past a limit the
  back edge branches to the loop's merge block instead, and the first loop
  to trip is recorded. On AMD the correct run takes 292 back edges in total.
  With a limit of 10000 the AMD result stays bit-identical; with a limit
  of 100 the kernel trips in loop 149, finishes, and the output changes, as
  expected. On the 3080 Ti, the limit-10000 build **still hung** (one run).
  The hang is therefore in control flow that does not pass a structured back
  edge: a call or return, a convergence barrier, or a loop the driver made
  itself.
- **Driver statistics** (`VK_KHR_pipeline_executable_properties`, compile
  only, no dispatch): both kernels have 96 registers and a stack size of 0.
  Their shared memory is 9984 bytes and their local memory is 896 bytes
  (hanging) and 2160 bytes (control). The local-memory statistic has bit 36
  set in both, which we read as a flag.
- **Calls under branches do not separate the two kernels.**
  - The hanging kernel has 116 of its 183 calls under a branch or in a loop.
    The control kernel has 181 of 256.
  - The repro package's notes report one hang in the control kernel. It
    happened while threads diverged, at a `DontInline` call inside a
    branch. Calling both sides and selecting afterwards fixed it.
  - The same change in the hanging kernel did not fix it. Neither did
    running only one thread per workgroup (local size 1).
  - A static rule "no `DontInline` call under a branch" would reject the
    control kernel too, so we do not make it an audit rule.
- **Host-visible memory is live during a dispatch.** A one-thread loop on
  the 3080 Ti writes a counter to a `Coherent` storage buffer in host-visible
  system memory. The host reads new values every 5 ms while the dispatch is
  still running (`spvrun --watch`). Plain stores and atomics behave the
  same. So a "flight recorder" can show where a kernel was when the device
  was lost: a ring of block and call events, read from the host mapping
  after `VK_ERROR_DEVICE_LOST`.
  - We built one. Recording every basic block (18350) made AMD's pipeline
    creation fail with `VK_ERROR_OUT_OF_HOST_MEMORY`.
  - Recording calls only works on AMD. The result stays bit-identical, and
    the trace has 352 events in which every call returns. That trace is the
    reference: a trace from the hanging device would show where execution
    left it.
  - It was not run on the 3080 Ti; see below.

## Workaround that passed (2026-12-01)

The application split the kernel into 13 smaller entry points, so that the
last step makes no calls to large non-inlined functions inside branches.
- The 3080 Ti ran the split version one dispatch per submission, in
  stages: the reproducing point, then the 128² window that hung, then a
  1032² window, then all 8 windows of the application's test case with the
  validation layer on. Every output was bit-identical to the CPU reference,
  and no stage caused a TDR.
  - On the reproducing point, the 12 dispatches took 0.1–8.8 ms of GPU time
    each.
  - The 1032² window took 147.6 ms.
- It is also bit-identical on AMD and lavapipe.
- The application's default batching also passes on the 3080 Ti: one run
  of the 1032² window, 146 dispatches in 128 submissions, bit-identical,
  113.8 ms GPU time in total (117.4 ms with one dispatch per submission).
  The GPU finished each dispatch before the next was submitted, so no
  submission held more than 2 dispatches; larger batches are not covered.

It is one configuration on one driver. The split changed several things at once: the size of
each kernel, the number of calls, the entry points, and the calls inside
branches. It does not show which of them matters, so there is no audit
rule. The control kernel has more calls inside branches than the hanging
one, and so do the library's own `-DBX_AUDIT` builds, which run on the
3080 Ti.

## Untested candidate

The two leaf functions behind 79 of the conditional calls are the library's
hardware estimates (`OpFDiv`, `Sqrt`). Inlining them at every call site
leaves 37 conditional calls. That build is bit-identical on AMD. It was
not run on NVIDIA.

## Why we stopped

A TDR resets the whole GPU. Every process using it loses its device, and
desktop applications that render with the GPU can crash. Running a module
known to hang, even a minimal one, needs the agreement of whoever owns the
machine. Raising `TdrDelay` would not help (the hang is not a slow loop), and
it is a system setting.

## Tools

- `bitexact-check spvrun` runs any compute module with its own bindings and
  push constants.
  - `--expect-device` refuses to dispatch on any other device.
  - `--timeout-ms` bounds the fence wait.
  - `--watch b:w` prints a word of host-visible memory while the dispatch
    runs.
  - `--dump` writes buffers out, also after a lost device.
- `isa --spv` on NVIDIA prints the driver statistics above.
- The loop watchdog, the flight recorder and the leaf inliner are small
  SPIR-V word-stream patchers, not part of this repository. Their method is
  described above.
