# GMP: big numbers in C alone; its own tests
S=$SRC/gmp
# configure looks at the symbols of objects with nm; those of FTLC have none that it can read.
build() { gmp_cv_asm_w32=.long gmp_cv_asm_underscore=no $S/configure --disable-shared --disable-assembly CC="$CC -std=gnu17" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }; make -j $JOBS > make.log 2>&1 || { grep -m3 "error" make.log >&2; return 1; }; cp $S/demos/pexpr-config-h.in pexpr-config.h; sed -i "s/@[A-Z_0-9]*@/0/" pexpr-config.h; $CC $OPT -std=gnu17 -I. $S/demos/pexpr.c .libs/libgmp.a -lm -o main; }
check() { make -k -j $JOBS check > check.log 2>&1 || { grep -m6 "^FAIL\|error" check.log >&2; return 1; }; grep "^# [TPFX]" check.log | sort | uniq -c; ./main '(3^5000-7)/11%2^900*fib(700)'; }
bench() { time_of power './main "2^40000000%(3^200000)" > /dev/null'; time_of decimal './main "7^1200000" > /dev/null'; }
