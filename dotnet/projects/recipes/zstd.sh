# Zstandard: compression; its fuzzers, files at several levels
S=$SRC/zstd
build() {
  F="-I$S/lib -I$S/lib/common -I$S/programs -DXXH_NAMESPACE=ZSTD_ -DZSTD_DISABLE_ASM=1 -DZSTD_LEGACY_SUPPORT=0 -DZSTD_MULTITHREAD -pthread"; objects CC "$F" $S/lib/{common,compress,decompress,dictBuilder}/*.c; mv o lib
  objects CC "$F" $S/programs/*.c; mv o prog; $CC $OPT prog/*.o lib/*.o -o main -lpthread
  $CC $OPT $F -I$S/tests -I$S/lib/compress $S/tests/fuzzer.c $S/programs/{datagen,lorem,util,timefn}.c lib/*.o -lm -lpthread -o fuzzer
}
check() {
  ./fuzzer -s7 -i400 > fuzz.log 2>&1 || { tail -c 300 fuzz.log >&2; return 1; }
  for f in text binary ppm; do for l in 1 3 6 13 19; do ./main -q -$l --single-thread -c $DATA/$f > c.zst; sum c.zst; ./main -q -d -c c.zst | cmp - $DATA/$f; done; done
}
bench() { time_of level3 './main -q -3 --single-thread -c $DATA/text > c3.zst; ./main -q -3 --single-thread -c $DATA/ppm > /dev/null'; time_of level15 './main -q -15 --single-thread -c $DATA/binary > /dev/null'; time_of decompress 'for i in $(seq 10); do ./main -q -d -c c3.zst > /dev/null; done'; }
