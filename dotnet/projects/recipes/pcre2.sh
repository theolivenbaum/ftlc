# PCRE2: regular expressions; its own tests, without the JIT
S=$SRC/pcre2
build() {
  $S/configure --disable-shared --enable-utf --disable-jit --disable-dependency-tracking CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }
  make -j $JOBS pcre2test pcre2grep > make.log 2>&1 || { grep -m3 error make.log >&2; return 1; }; cp pcre2test main
}
check() { srcdir=$S $S/RunTest 1 2 4 5 6 7 8 9 10 11 > t.log 2>&1 || { tail -8 t.log >&2; return 1; }; grep "OK\|passed" t.log | sed 's/ *$//'; }
bench() { for p in '/\b(\w+)\s+\1\b/g' '/[aeiou]{3,}[^aeiou\s]+(?=,)/g' '/(?:a|e|i|o)+t(?<n>h|r)?.*?;/g'; do :; done; time_of tests 'for i in 1 2 3 4 5; do ./main -q $S/testdata/testinput1 /dev/null; ./main -q $S/testdata/testinput2 /dev/null; done'; time_of grep 'for i in 1 2 3; do ./pcre2grep -c "\\b(\\w+)\\s+\\1\\b|[aeiou]{3,}[^aeiou\\s]+(?=,)" $DATA/text; done'; }
