# Catch2: a test framework; its tests of itself
# language: c++
# Not listed: the tests of what compiles; which there are depends on __cplusplus (202302 in FTLC whatever -std says) and on __cpp_consteval.
S=$SRC/catch2
build() { mkdir -p catch2; sed 's/#cmakedefine .*//; s/@CATCH_CONFIG_DEFAULT_REPORTER@/console/; s/@CATCH_CONFIG_CONSOLE_WIDTH@/80/' $S/src/catch2/catch_user_config.hpp.in > catch2/catch_user_config.hpp; cp $S/extras/catch_amalgamated.* .; objects CXX "-std=c++17 -I. -I$S/src -I$S/tests/SelfTest" $(find $S/src -name '*.cpp') $(find $S/tests/SelfTest -name '*.cpp' | grep -v "X[0-9][0-9]-"); link CXX main; }
check() { ./main "~[!nonportable]~[!benchmark]~[approvals]" --order lex > t.log 2>&1 || true; tail -2 t.log; ./main --list-tests "~[compilation]" | sha256sum; ./main "~[!nonportable]~[!benchmark]~[approvals]~[!throws]" --order lex --reporter compact --rng-seed 1 2>/dev/null | sed "s#$S/##g" | grep -v "0x[0-9a-f]" | sha256sum; }
bench() { time_of tests 'for i in 1 2 3; do ./main "~[!nonportable]~[!benchmark]~[approvals]" > /dev/null || true; done'; }
