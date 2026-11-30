# bitexact-check features

- date: 2026-11-30 11:02
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Device features relevant to bit-exactness

| device | API | VK_KHR_shader_fma | shaderFmaFloat32 | shaderInt64 | shaderBufferInt64Atomics | VK_KHR_shader_float_controls2 | DenormPreserve32 | DenormFlushToZero32 | RTE32 | SignedZeroInfNanPreserve32 |
|---|---|---|---|---|---|---|---|---|---|---|
| NVIDIA GeForce RTX 3080 Ti | 1.4.341 | True | True | True | True | True | False | False | True | True |
| AMD Radeon(TM) Graphics | 1.4.315 | False | False | True | True | True | True | True | True | True |
| llvmpipe (LLVM 23.1.5, 256 bits) | 1.4.363 | False | False | True | True | True | False | False | True | True |

