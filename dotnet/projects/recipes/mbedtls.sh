# Mbed TLS: cryptography and TLS; its self test
S=$SRC/mbedtls
build() { objects CC "-I$S/include -I$S/library -I$S/3rdparty/everest/include -I$S/3rdparty/p256-m" $S/library/*.c $S/3rdparty/p256-m/p256-m_driver_entrypoints.c $S/3rdparty/p256-m/p256-m/p256-m.c; mv o lib; $CC $OPT -I$S/include $S/programs/test/selftest.c lib/*.o -o main; $CC $OPT -I$S/include -I$S/library $S/programs/test/benchmark.c lib/*.o -o benchmark; }
check() { ./main -x timing entropy > s.log 2>&1 || { grep -i -m3 fail s.log >&2; return 1; }; grep -v "ENTROPY\|seconds\|cycles" s.log; }
bench() { time_of selftest 'for i in 1 2 3; do ./main -x timing entropy > /dev/null; done'; }
