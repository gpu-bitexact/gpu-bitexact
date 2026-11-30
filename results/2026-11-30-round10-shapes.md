# bitexact-check shapes

- date: 2026-11-30 17:08
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Kernel shapes that change AMD's code generation (shaders/shapes.slang)

### NVIDIA GeForce RTX 3080 Ti, API 1.4.0

| module | entry | result against the CPU | ISA shapes (where VK_AMD_shader_info is available) |
|---|---|---|---|
| precise | s_remap | = on 2130706434 inputs with normal operands and results; 0 differ where a subnormal is involved |  |
| precise | s_cells | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = |  |
| precise-dp | | n/a: shaderDenormPreserveFloat32 not reported | |
| precise-nofc | s_remap | = on 2130706434 inputs with normal operands and results; 0 differ where a subnormal is involved |  |
| precise-nofc | s_cells | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = |  |

### AMD Radeon(TM) Graphics, API 1.4.0

| module | entry | result against the CPU | ISA shapes (where VK_AMD_shader_info is available) |
|---|---|---|---|
| precise | s_remap | = on 2130706434 inputs with normal operands and results; 0 differ where a subnormal is involved | omod div:2 ×2, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×0, v_readfirstlane ×0, multiply-add ×0 |
| precise | s_cells | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×48, v_readfirstlane ×50, multiply-add ×0 |
| precise-dp | s_remap | = on 2130706434 inputs with normal operands and results; 0 differ where a subnormal is involved | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×0, v_readfirstlane ×0, multiply-add ×0 |
| precise-dp | s_cells | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×48, v_readfirstlane ×50, multiply-add ×0 |
| precise-nofc | s_remap | = on 2130706434 inputs with normal operands and results; 0 differ where a subnormal is involved | omod div:2 ×2, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×0, v_readfirstlane ×0, multiply-add ×0 |
| precise-nofc | s_cells | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×48, v_readfirstlane ×50, multiply-add ×0 |


## Second run, AMD only, with s_cells_heavy (five arrays, dynamic reads in kept loops, 32 extra live values)

| module | entry | result against the CPU | ISA shapes |
|---|---|---|---|
| precise | s_cells_heavy | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×120, v_readfirstlane ×122, v_movrels ×10, v_swap ×0, scratch ×0, multiply-add ×0 |
| precise-dp | s_cells_heavy | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×120, v_readfirstlane ×122, v_movrels ×10, v_swap ×0, scratch ×0, multiply-add ×0 |
| precise-nofc | s_cells_heavy | scattered, cell 4096: =; scattered, cell 65536: =; line, 2^-16 apart, cell 4096: =; line, 2^-16 apart, cell 65536: = | omod div:2 ×0, omod mul:2/4 ×0, |x|+0 ×0, v_movreld ×120, v_readfirstlane ×122, v_movrels ×10, v_swap ×0, scratch ×0, multiply-add ×0 |
