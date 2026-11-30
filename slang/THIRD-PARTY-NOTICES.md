# Third-party notices

The code in this repository is original. Some functions borrow coefficients
and methods from earlier libraries; **no code was copied** from them. The
notices below are reproduced because the borrowed constants come from code
that carries them.

## fdlibm (Sun Microsystems)

Borrowed coefficients and methods, no code copied:

- `softSqrtBits` (`bx_softmath.slang`; in the full repository also `src/BitExact/Cpu/SoftMath.cs`):
  the bit-by-bit square-root scheme of `e_sqrtf.c`.
- `softExp`: the range reduction x = n·ln 2 + r with the two-part ln 2 split
  of `e_expf.c`.
- `softLogRational` and the combination step of `softLog`: the `e_logf.c`
  polynomial in s = f / (2 + f), its coefficients, and the order of the
  final sum (FreeBSD's float version of fdlibm).

Notice of the fdlibm sources these come from:

```
Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.

Developed at SunPro, a Sun Microsystems, Inc. business.
Permission to use, copy, modify, and distribute this
software is freely granted, provided that this notice
is preserved.
```

## Cephes Math Library (S. L. Moshier)

Borrowed coefficients and methods, no code copied:

- `softSin` and `softCos`: the three-part π/2 reduction constants and the
  single-precision minimax polynomials of `sinf.c`.
- `softAtan` and `softAtan2`: the reduction and polynomial of `atanf.c`.
