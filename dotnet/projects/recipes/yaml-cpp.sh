# yaml-cpp: YAML; its own tests
# language: c++
# needs: yaml-cpp googletest
S=$SRC/yaml-cpp
build() { gtest; F="-std=c++17 -I$S/include -I$S/src -I$S/test -DYAML_CPP_STATIC_DEFINE $GTI"; objects CXX "$F" $(find $S/src $S/test -name '*.cpp'); $CXX $OPT o/*.o gtest.o gmock.o -lpthread -o main; }
check() { ./main > t.log 2>&1 || true; passed t.log; }
bench() { time_of tests 'for i in 1 2 3 4 5 6; do ./main > /dev/null; done'; }
