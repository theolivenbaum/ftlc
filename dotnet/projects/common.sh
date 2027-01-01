# What the recipes share. They run in an empty directory, with CC, CXX, OPT, JOBS, SRC (the sources, read only) and DATA set.

# objects CC|CXX "FLAGS" FILES...: compiles each file to o/PATH.o, several at a time
objects() {
  local cc=${!1} flags=$2 f; shift 2; mkdir -p o
  for f in "$@"; do printf '%s\0' "$f"; done | xargs -0 -P "$JOBS" -I{} bash -c '
    f=$1; o=o/$(echo "${f#$SRC/}" | tr / _).o; '"$cc $OPT $flags"' -c "$f" -o "$o" || { echo "error: $f" >&2; exit 255; }' _ {}
}
# link CC|CXX OUT FLAGS...: all of o/ into one program
link() { local cc=${!1} out=$2; shift 2; $cc $OPT o/*.o -o "$out" "$@"; }
# Benchmarks: a name, and a command to run where the program was built
time_of() { printf '%s\t%s\n' "$1" "$2"; }
# sums of files, without their names
sum() { sha256sum "$@" | cut -c1-32; }
# GoogleTest, compiled to gtest.o
GT=$SRC/googletest
gtest() { $CXX $OPT ${1:--std=c++17} -I$GT/googletest/include -I$GT/googletest -I$GT/googlemock/include -I$GT/googlemock -c $GT/googletest/src/gtest-all.cc -o gtest.o; $CXX $OPT ${1:--std=c++17} -I$GT/googletest/include -I$GT/googletest -I$GT/googlemock/include -I$GT/googlemock -c $GT/googlemock/src/gmock-all.cc -o gmock.o; }
GTI="-I$GT/googletest/include -I$GT/googlemock/include"
# passed FILE: what a program of tests printed, without times; fails when a test did
passed() { if grep -m5 '^\[  FAILED' "$1" >&2; then return 1; fi; grep '^\[       OK\|^\[  SKIPPED\|^\[  PASSED' "$1" | sed 's/ ([0-9]* ms.*)//' | sort -u; }
