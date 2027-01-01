# GoogleTest and GoogleMock: their own tests
# language: c++
S=$SRC/googletest
# The names of types in messages are readable when the library is known to have <cxxabi.h>; it asks that of __GLIBCXX__, which
# only GCC's own library defines. Not listed: the tests of char8_t, which C++17 has not and FTLC, always at C++23, has.
build() {
  export CXX OPT S I="-std=c++17 -w -DGTEST_HAS_CXXABI_H_=1 $GTI -I$S/googletest -I$S/googlemock -I$S"
  for f in googletest/src/gtest-all googlemock/src/gmock-all googlemock/src/gmock_main; do $CXX $OPT $I -c $S/$f.cc -o $(basename $f).o; done
  cat > tests.list <<'T'
gtest_unittest
googletest-printers-test
googletest-param-test-test
googletest-death-test-test
googletest-port-test
gtest-typed-test_test
gmock-matchers-arithmetic_test
gmock-matchers-comparisons_test
gmock-matchers-containers_test
gmock-matchers-misc_test
gmock-actions_test
gmock-cardinalities_test
gmock-function-mocker_test
gmock-internal-utils_test
gmock-more-actions_test
gmock-nice-strict_test
gmock-spec-builders_test
T
  one() {
    m=gmock_main.o; x=
    case $1 in
      *param-test*) x=$S/googletest/test/googletest-param-test2-test.cc m= ;;
      *typed-test*) x=$S/googletest/test/gtest-typed-test2_test.cc ;;
      *spec-builders*) m= ;;
    esac
    $CXX $OPT $I $S/google*/test/$1.cc $x $m gtest-all.o gmock-all.o -lpthread -o t-$1
  }
  export -f one; xargs -P $JOBS -I{} bash -c 'one {} || exit 255' < tests.list
}
check() { for t in $(< tests.list); do ./t-$t > $t.log 2>&1 || { passed $t.log || true; echo "$t failed" >&2; return 1; }; echo $t; passed $t.log; done | grep -v "Char8\|U8String\|PASSED"; }
