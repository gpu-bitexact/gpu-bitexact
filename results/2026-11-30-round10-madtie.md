# bitexact-check madtie

- date: 2026-11-30 16:40
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Multiply-add ties in large kernels (shaders/madtie.slang)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

65536 threads per run. Cells: threads whose 4-word hash differs from IEEE / rule that reproduces every thread (if one does).

| module | entry (terms) | all | n - a·b tie | product tie | generic | a·b - n tie | n - a·0.5 | n - a·k (push constant) | a·0.5 - n | n - a·1.5 |
|---|---|---|---|---|---|---|---|---|---|---|
| precise | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise | m_loop64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_loop64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_loop64 (64) | = | = | = | = | = | = | = | = | = |

### AMD Radeon(TM) Graphics, API 1.4.0

65536 threads per run. Cells: threads whose 4-word hash differs from IEEE / rule that reproduces every thread (if one does).

| module | entry (terms) | all | n - a·b tie | product tie | generic | a·b - n tie | n - a·0.5 | n - a·k (push constant) | a·0.5 - n | n - a·1.5 |
|---|---|---|---|---|---|---|---|---|---|---|
| precise | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise | m_loop64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise-dp | m_loop64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line1 (1) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line16 (16) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_line256 (256) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_array16 (16) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_array64 (64) | = | = | = | = | = | = | = | = | = |
| precise-nofc | m_loop64 (64) | = | = | = | = | = | = | = | = | = |

