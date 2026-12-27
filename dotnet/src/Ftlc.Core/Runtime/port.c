// MIT License, see LICENSE
// Copyright (c) 2026 Rysana, Inc.

// What the port's runtime has beyond the original's: long double _Complex with all its bits.

#if defined(__x86_64__)
#define isinf(x) __builtin_isinf_sign(x)
#define isnan(x) __builtin_isnan(x)
#define isfinite(x) __builtin_isfinite(x)
long double __ftl_port_ldexpl(long double x, int n) { return __ftl_x87_ldexpl(x, n); }
struct __ftl_cplxl { long double re, im; };
struct __ftl_cplxl __ftl_cmkl(long double re, long double im) {
  struct __ftl_cplxl z;
  z.re = re, z.im = im;
  return z;
}
__FTL_CMUL(long double, l, struct __ftl_cplxl, __ftl_cmkl)
__FTL_CDIV(long double, l, struct __ftl_cplxl, __ftl_cmkl, 0x1.fffffffffffffffep16382L, 0x1p-16382L, 0x1p-16317L, 0x1p129L, 129)
struct __ftl_cplxl __ftl_cdivl(struct __ftl_cplxl z, struct __ftl_cplxl w) { return __ftl_cdiv_kl(z.re, z.im, w.re, w.im); }
#undef isinf
#undef isnan
#undef isfinite
long double dreml(long double x, long double y) { return remainderl(x, y); }
long double significandl(long double x) { return scalblnl(x, -(long)ilogbl(x)); }
#endif

// Of <stdatomic.h>, what the original has not got.
typedef _Atomic signed char atomic_int_least8_t;    typedef _Atomic unsigned char atomic_uint_least8_t;
typedef _Atomic short       atomic_int_least16_t;   typedef _Atomic unsigned short atomic_uint_least16_t;
typedef _Atomic int         atomic_int_least32_t;   typedef _Atomic unsigned int  atomic_uint_least32_t;
typedef _Atomic long        atomic_int_least64_t;   typedef _Atomic unsigned long atomic_uint_least64_t;
typedef _Atomic signed char atomic_int_fast8_t;     typedef _Atomic unsigned char atomic_uint_fast8_t;
typedef _Atomic long        atomic_int_fast16_t;    typedef _Atomic unsigned long atomic_uint_fast16_t;
typedef _Atomic unsigned long atomic_uint_fast32_t;
typedef _Atomic long        atomic_int_fast64_t;    typedef _Atomic unsigned long atomic_uint_fast64_t;
