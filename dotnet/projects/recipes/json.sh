# nlohmann/json: JSON; those of its tests that need no downloads (of json_patch all but the cases in files)
# language: c++
S=$SRC/json
# C++23, which FTLC compiles whatever -std= says: how much there is to test depends on the version.
build() {
  echo '#define TEST_DATA_DIRECTORY "."' > test_data.hpp
  F="-std=c++23 -I$S/single_include -I$S/tests/thirdparty/doctest -I$S/tests/thirdparty -I. -DJSON_TEST_KEEP_MACROS"; $CXX $OPT $F -c $S/tests/src/unit.cpp -o unit.o
  for t in algorithms allocator capacity class_const_iterator class_iterator comparison concepts constructor1 convenience conversions deserialization element_access1 element_access2 hash items iterators2 json_patch json_pointer merge_patch modifiers ordered_json pointer_access readme serialization to_chars udt udt_macro; do echo $t; done > tests.list
  xargs -P $JOBS -I{} $CXX $OPT $F $S/tests/src/unit-{}.cpp unit.o -o t-{} < tests.list
  cat > m.cpp <<'C'
#include <nlohmann/json.hpp>
#include <cstdio>
#include <fstream>
#include <sstream>
int main(int n, char** v) { std::ifstream f(v[1]); std::stringstream s; s << f.rdbuf(); std::string t = s.str(), o; size_t sum = 0;
  for (int i = atoi(v[2]); i > 0; i--) { auto j = nlohmann::json::parse(t); o = j.dump(); sum += o.size(); auto c = nlohmann::json::to_cbor(j); sum += c.size(); if (nlohmann::json::from_cbor(c) != j) return 1; } if (n > 3) puts(o.c_str()); std::printf("%zu\n", sum); }
C
  $CXX $OPT $F m.cpp -o main
}
check() { while read t; do ./t-$t -tce="check test suite*" -sce="Tests from github*" > $t.log 2>&1 || { grep -m3 -A3 ERROR $t.log >&2; return 1; }; echo $t; sed 's/\x1b\[[0-9;]*m//g' $t.log | grep "test cases\|assertions"; done < tests.list; ./main $DATA/json 1 print | sha256sum; }
bench() { time_of read-write './main $DATA/json 4'; }
