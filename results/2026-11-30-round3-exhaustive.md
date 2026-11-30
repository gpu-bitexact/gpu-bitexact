# bitexact-check exhaustive

- date: 2026-11-30 10:40
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Exhaustive checks (all 2^32 inputs, precise variant)

- x_divn on NVIDIA GeForce RTX 3080 Ti: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 66s; reference: hand-written C#
- x_divn on AMD Radeon(TM) Graphics: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 69s; reference: hand-written C#

