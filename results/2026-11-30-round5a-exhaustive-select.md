# bitexact-check exhaustive

- date: 2026-11-30 12:21
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Exhaustive checks (all 2^32 inputs, precise variant)

- x_transc on NVIDIA GeForce RTX 3080 Ti: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 57s; reference: bx_cpu.clang.dll
- x_transc on AMD Radeon(TM) Graphics: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 65s; reference: bx_cpu.clang.dll

