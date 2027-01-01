# MPFR: floating-point numbers of any precision, on GMP; its own tests (without _Decimal64, which FTLC does not have)
# needs: mpfr gmp
S=$SRC/mpfr
build() {
  mkdir g; (cd g; gmp_cv_asm_w32=.long gmp_cv_asm_underscore=no $SRC/gmp/configure --disable-shared --disable-assembly --prefix=$PWD/to CC="$CC -std=gnu17" CFLAGS="$OPT" > conf.log 2>&1 && make -j $JOBS install > make.log 2>&1) || { grep -m3 error g/make.log >&2; return 1; }
  $S/configure --disable-shared --disable-decimal-float --with-gmp=$PWD/g/to --disable-dependency-tracking CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }; make -j $JOBS > make.log 2>&1 || { grep -m3 error make.log >&2; return 1; }
  cat > m.c <<'C'
#include <mpfr.h>
#include <stdio.h>
#include <stdlib.h>
int main(int n, char **v) { mpfr_t a, b; int p = atoi(v[1]); mpfr_init2(a, p); mpfr_init2(b, p); mpfr_const_pi(a, MPFR_RNDN); mpfr_exp(b, a, MPFR_RNDN); mpfr_sin(a, b, MPFR_RNDU); mpfr_sqr(a, a, MPFR_RNDN); mpfr_log(b, a, MPFR_RNDZ); mpfr_gamma(a, a, MPFR_RNDN); mpfr_printf("%.60Rg %.60Rg\n", a, b); }
C
  $CC $OPT -Isrc -I$S/src -Ig/to/include m.c src/.libs/libmpfr.a g/to/lib/libgmp.a -lm -o main
}
check() { make -k -j $JOBS check > check.log 2>&1 || { grep -m6 "^FAIL\|error" check.log >&2; return 1; }; grep "^# [TPFX]" check.log; ./main 3000; }
bench() { time_of functions './main 30000'; }
