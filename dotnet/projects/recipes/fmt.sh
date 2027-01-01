# {fmt}: text formatting; its own tests
# language: c++
# needs: fmt googletest
S=$SRC/fmt
# C++23, which FTLC compiles whatever -std= says: some tests are there or not by the version.
build() {
  gtest -std=c++23; I="-std=c++23 -I$S/include -I$S/src -I$S/test $GTI"
  objects CXX "$I" $S/src/{format,os}.cc $S/test/{gtest-extra,util,test-main}.cc; mv o lib
  objects CXX "$I -DFMT_HEADER_ONLY" $S/src/os.cc $S/test/{gtest-extra,util,test-main}.cc; mv o libh
  for t in args base chrono color compile format format-impl:h os ostream printf ranges scan:h std unicode:h xchar; do echo $t; done > tests.list
  one() { t=${1%:h}; h=; l=lib; [ $t = $1 ] || { h=-DFMT_HEADER_ONLY; l=libh; }; $CXX $OPT $I $h $S/test/$t-test.cc $l/*.o gtest.o gmock.o -lpthread -o $t-test; }
  export -f one; export CXX OPT I S; xargs -P $JOBS -I{} bash -c 'one {} || exit 255' < tests.list
  cat > m.cpp <<'C'
#include <fmt/format.h>
#include <fmt/compile.h>
#include <cstdio>
int main() { size_t n = 0; fmt::memory_buffer b; double x = 0.1; for (int i = 0; i < 1500000; i++) { b.clear(); x = x * 1.0000123 + i * 1e-3; fmt::format_to(fmt::appender(b), "{} {:>8} {:.3f} {:x} {}\n", i, i * 7, x, i, x); fmt::format_to(fmt::appender(b), FMT_COMPILE("{}:{}"), i, "abc"); n += b.size() + (unsigned char)b[b.size() / 2]; } std::printf("%zu\n", n); }
C
  $CXX $OPT -std=c++23 -I$S/include m.cpp lib/*format.cc.o -o main
}
check() { while IFS=: read t _; do ./$t-test > $t.log 2>&1 || true; echo $t; passed $t.log; done < tests.list | library; ./main; }
# Which of these tests there are depends on the compiler's macros and library.
library() { grep -v "chrono_test.\(local_system_clock_time_point\|localtime\|utc_clock\)$\|format_test.\(strong_enum\|bitint\)$\|ranges_test.nested_ranges$\|PASSED"; }
bench() { time_of format './main'; }
