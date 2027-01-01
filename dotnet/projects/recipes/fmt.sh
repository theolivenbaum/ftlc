# {fmt}: text formatting; its own tests
# language: c++
# needs: fmt googletest
S=$SRC/fmt
build() {
  gtest -std=c++20; objects CXX "-std=c++20 -I$S/include -I$S/test $GTI" $S/src/{format,os}.cc $S/test/{gtest-extra,util,test-main}.cc; mv o lib
  for t in args base chrono color compile format format-impl os ostream printf ranges scan std unicode xchar; do echo $t; done > tests.list
  xargs -P $JOBS -I{} $CXX $OPT -std=c++20 -I$S/include -I$S/src -I$S/test $GTI $S/test/{}-test.cc lib/*.o gtest.o gmock.o -lpthread -o {}-test < tests.list
  cat > m.cpp <<'C'
#include <fmt/format.h>
#include <fmt/compile.h>
#include <cstdio>
#include <iterator>
int main() { size_t n = 0; fmt::memory_buffer b; double x = 0.1; for (int i = 0; i < 1500000; i++) { b.clear(); x = x * 1.0000123 + i * 1e-3; fmt::format_to(std::back_inserter(b), "{} {:>8} {:.3f} {:x} {}\n", i, i * 7, x, i, x); fmt::format_to(std::back_inserter(b), FMT_COMPILE("{}:{}"), i, "abc"); n += b.size() + (unsigned char)b[b.size() / 2]; } std::printf("%zu\n", n); }
C
  $CXX $OPT -std=c++20 -I$S/include m.cpp lib/*format.cc.o -o main
}
check() { while read t; do ./$t-test > $t.log 2>&1 || true; echo $t; passed $t.log; done < tests.list; ./main; }
bench() { time_of format './main'; }
