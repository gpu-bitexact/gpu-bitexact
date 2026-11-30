# bitexact-check isa

- date: 2026-11-30 16:38
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## Driver ISA: float multiply-add instructions per entry point (VK_AMD_shader_info)

### AMD Radeon(TM) Graphics

| module | entry | precise: multiply-add instructions | precise-dp: multiply-add instructions | default: multiply-add instructions |
|---|---|---|---|---|
| kernels | t_value | none | none | v_fma_f32 ×10, v_fmac_f32_e32 ×6 |
| kernels | t_grad | none | none | v_fmac_f32_e32 ×9, v_fmaak_f32 ×6, v_fma_f32 ×1 |
| kernels | t_fbm | none | none | v_fmac_f32_e32 ×8, v_fmaak_f32 ×6 |
| kernels | t_muladd | none | none | v_fma_f32 ×4 |
| kernels | t_hwmath | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | none |
| kernels | t_softmath | none | none | v_fmaak_f32 ×10, v_fmamk_f32 ×3, v_fma_f32 ×2, v_fmac_f32_e32 ×2 |
| kernels | probe | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fmaak_f32 ×46, v_fmac_f32_e32 ×43, v_fma_f32 ×9, v_fmamk_f32 ×8 |
| kernels | t_softfast | none | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | none |
| kernels | t_transc | none | v_fma_f32 ×18, v_fmac_f32_e32 ×12 | v_fmaak_f32 ×26, v_fma_f32 ×22, v_fmamk_f32 ×10, v_fmac_f32_e32 ×6 |
| kernels | t_noiseq | none | none | v_fma_f32 ×10, v_fmamk_f32 ×4 |
| kernels | t_noisesafe | none | none | v_fmac_f32_e32 ×14, v_fmaak_f32 ×12, v_fma_f32 ×7 |
| kernels | b_fbmq | none | none | v_fma_f32 ×3 |
| kernels | t_transc_hw | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | v_fma_legacy_f32 ×16, v_fma_f32 ×6, v_fmac_f32_e32 ×4, v_fmac_legacy_f32_e32 ×2 |
| kernels | b_fbm | none | none | v_fmac_f32_e32 ×8, v_fmaak_f32 ×6 |
| kernels | b_div_hw | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fmaak_f32 ×1, v_fma_f32 ×1 |
| kernels | b_div_soft | none | none | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | b_sqrt_hw | none | none | v_fma_f32 ×1 |
| kernels | b_sqrt_soft | none | none | v_fma_f32 ×1 |
| kernels | b_sin_hw | none | none | v_fma_f32 ×1 |
| kernels | b_sin_soft | none | none | v_fmaak_f32 ×4, v_fmamk_f32 ×3, v_fma_f32 ×2, v_fmac_f32_e32 ×2 |
| kernels | b_exp2_hw | none | none | v_fma_f32 ×1 |
| kernels | b_exp2_soft | none | none | v_fmaak_f32 ×6, v_fma_f32 ×2 |
| kernels | b_div_fast | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | b_div_normal | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | b_div_rcp | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | b_div_det | none | none | v_fma_f32 ×4, v_fmaak_f32 ×3, v_fmac_f32_e32 ×1 |
| kernels | b_div_normal_det | none | none | v_fma_f32 ×4, v_fmaak_f32 ×3, v_fmac_f32_e32 ×1 |
| kernels | b_div_dekker | none | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | v_fma_f32 ×14, v_fmac_f32_e32 ×3, v_fmaak_f32 ×1 |
| kernels | b_log_rat | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×4, v_fmaak_f32 ×2, v_fmac_f32_e32 ×1, v_fmamk_f32 ×1 |
| kernels | b_pow_rat | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fmaak_f32 ×8, v_fma_f32 ×7, v_fmac_f32_e32 ×1, v_fmamk_f32 ×1 |
| kernels | b_powv_hw | none | none | v_fma_f32 ×2 |
| kernels | b_powv_soft | none | none | v_fma_f32 ×14, v_fmaak_f32 ×11, v_fmamk_f32 ×8 |
| kernels | b_powv_rat | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fmaak_f32 ×8, v_fma_f32 ×7, v_fmac_f32_e32 ×1, v_fmamk_f32 ×1 |
| kernels | b_det_div | none | none | v_fma_f32 ×3, v_fmaak_f32 ×3 |
| kernels | b_det_rcp | none | none | v_fmaak_f32 ×3, v_fma_f32 ×3 |
| kernels | b_det_sqrt | none | none | v_fmac_f32_e32 ×2, v_fma_f32 ×1 |
| kernels | b_rsqrt_hw | none | none | v_fma_f32 ×1 |
| kernels | b_det_rsqrt | none | none | v_fmac_f32_e32 ×2, v_fma_f32 ×1 |
| kernels | d_div0 | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | d_div1 | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | d_div2 | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | d_div4 | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×7, v_fmac_f32_e32 ×3, v_fmaak_f32 ×1 |
| kernels | d_div3 | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fma_f32 ×1, v_fmaak_f32 ×1 |
| kernels | b_sqrt_fast | none | none | v_fma_f32 ×1 |
| kernels | b_exp_hw | none | none | v_fma_f32 ×1 |
| kernels | b_exp_soft | none | none | v_fma_f32 ×6, v_fmaak_f32 ×4, v_fmamk_f32 ×1 |
| kernels | b_log_hw | none | none | v_fma_f32 ×1 |
| kernels | b_log_soft | none | none | v_fmaak_f32 ×5, v_fma_f32 ×3, v_fmamk_f32 ×2, v_fmac_f32_e32 ×2 |
| kernels | b_atan2_hw | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | v_fma_legacy_f32 ×16, v_fma_f32 ×7, v_fmac_f32_e32 ×4, v_fmac_legacy_f32_e32 ×2, v_fmaak_f32 ×1 |
| kernels | b_atan2_soft | none | v_fma_f32 ×18, v_fmac_f32_e32 ×12 | v_fmaak_f32 ×7, v_fma_f32 ×3 |
| kernels | b_pow_hw | none | none | v_fma_f32 ×2 |
| kernels | b_pow_soft | none | none | v_fma_f32 ×15, v_fmaak_f32 ×12, v_fmamk_f32 ×6, v_fmac_f32_e32 ×3 |
| kernels | x_unary | none | none | v_fmaak_f32 ×10, v_fmamk_f32 ×3, v_fma_f32 ×2, v_fmac_f32_e32 ×2 |
| kernels | x_fast | none | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | none |
| kernels | x_divn | none | v_fma_f32 ×12, v_fmac_f32_e32 ×8 | none |
| kernels | x_ddet | none | none | v_fma_f32 ×9, v_fmaak_f32 ×6, v_fmac_f32_e32 ×3 |
| kernels | x_det | none | none | v_fmaak_f32 ×4, v_fma_f32 ×4, v_fmac_f32_e32 ×4 |
| kernels | x_det2 | none | v_fma_f32 ×12, v_fmac_f32_e32 ×8 | v_fma_f32 ×28, v_fmac_f32_e32 ×6, v_fmaak_f32 ×2 |
| kernels | x_transc | none | v_fma_f32 ×18, v_fmac_f32_e32 ×12 | v_fmaak_f32 ×27, v_fma_f32 ×23, v_fmamk_f32 ×10, v_fmac_f32_e32 ×5 |
| primitives | f_height | none | none | v_fma_f32 ×3 |
| terrain | t_win_height | none | none | v_fma_f32 ×12 |
| terrain | e_coef | none | v_fma_f32 ×6, v_fmac_f32_e32 ×4 | none |
| terrain | e_jump | none | none | v_fmac_f32_e32 ×1 |
| basins | s_hh | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | none |
| selftest | probe | none | v_fma_f32 ×3, v_fmac_f32_e32 ×2 | v_fmaak_f32 ×46, v_fmac_f32_e32 ×43, v_fma_f32 ×9, v_fmamk_f32 ×8 |
| madtie | m_line1 | none | none | v_fma_f32 ×4 |
| madtie | m_line16 | none | none | v_fma_f32 ×64 |
| madtie | m_line64 | none | none | v_fma_f32 ×256 |
| madtie | m_line256 | none | none | v_fma_f32 ×1024 |
| madtie | m_array16 | none | none | v_fma_f32 ×64 |
| madtie | m_array64 | none | none | v_fma_f32 ×256 |
| madtie | m_loop64 | none | none | v_fma_f32 ×4 |

Entries with no multiply-add instruction in any variant are not listed.

