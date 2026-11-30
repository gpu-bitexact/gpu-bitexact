# bitexact-check exhaustive

- date: 2026-11-30 11:49
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Exhaustive checks (all 2^32 inputs, precise variant)

- x_fast on NVIDIA GeForce RTX 3080 Ti: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3168178066/1123938619/2850611, softDivFast(pcg(x'), x) 3168208814/1123905597/2852885, softSqrtFast(x) 2130706432/2164260864/0; 110s; reference: hand-written C#
- x_divn on NVIDIA GeForce RTX 3080 Ti: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 73s; reference: hand-written C#
- x_det on NVIDIA GeForce RTX 3080 Ti: detRcp(x): 0 mismatches; detSqrt(x): 0 mismatches; detRsqrt(x): 0 mismatches; detDiv(x, h): 0 mismatches; 28s; reference: hand-written C#
- x_det2 on NVIDIA GeForce RTX 3080 Ti: detDiv(h, x): 0 mismatches; crDivDekker(x, h): 0 mismatches; crDivDekker(h, x): 0 mismatches; Dekker paths (decided in floats / outside the band / exact fallback in the band): crDivDekker(x, h) 719604031/3575360332/2933, crDivDekker(h, x) 719594409/3575370154/2733; 97s; reference: hand-written C#
- x_transc on NVIDIA GeForce RTX 3080 Ti: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 47s; reference: bx_cpu.clang.dll
- x_fast on AMD Radeon(TM) Graphics: softDivFast(x, pcg(x)): 0 mismatches; softDivFast(pcg(x'), x): 0 mismatches; softSqrtFast(x): 0 mismatches; paths (fast / special-or-subnormal / estimate too far off): softDivFast(x, pcg(x)) 3169506120/1123938619/1522557, softDivFast(pcg(x'), x) 3169539764/1123905597/1521935, softSqrtFast(x) 2130706432/2164260864/0; 103s; reference: hand-written C#
- x_divn on AMD Radeon(TM) Graphics: softDivNormal(x, pcg(x)): 0 mismatches; softDivNormal(pcg(x'), x): 0 mismatches; softDivRcp(x, pcg(x)): 0 mismatches; softDivRcp(pcg(x'), x): 0 mismatches; 76s; reference: hand-written C#
- x_det on AMD Radeon(TM) Graphics: detRcp(x): 0 mismatches; detSqrt(x): 0 mismatches; detRsqrt(x): 0 mismatches; detDiv(x, h): 0 mismatches; 30s; reference: hand-written C#
- x_det2 on AMD Radeon(TM) Graphics: detDiv(h, x): 0 mismatches; crDivDekker(x, h): 0 mismatches; crDivDekker(h, x): 0 mismatches; Dekker paths (decided in floats / outside the band / exact fallback in the band): crDivDekker(x, h) 719604027/3575360332/2937, crDivDekker(h, x) 719594407/3575370154/2735; 98s; reference: hand-written C#
- x_transc on AMD Radeon(TM) Graphics: softExp(x): 0 mismatches; softLog(x): 0 mismatches; softAtan2(x, h): 0 mismatches; softPow(x, h): 0 mismatches; 53s; reference: bx_cpu.clang.dll

