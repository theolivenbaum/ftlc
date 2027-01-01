# LZ4: fast compression; its fuzzers, files at several levels
S=$SRC/lz4
build() {
  F="-I$S/lib -I$S/programs -DXXH_NAMESPACE=LZ4_ -DLZ4IO_MULTITHREAD=0"; objects CC "$F" $S/lib/*.c; mv o lib
  objects CC "$F" $S/programs/*.c; mv o prog; $CC $OPT prog/*.o lib/*.o -o main
  $CC $OPT $F -I$S/tests $S/tests/fuzzer.c prog/programs_lorem.c.o lib/*.o -o fuzzer 2>/dev/null || $CC $OPT $F $S/tests/fuzzer.c $S/programs/lorem.c lib/*.o -o fuzzer
  $CC $OPT $F $S/tests/frametest.c $S/programs/lorem.c lib/*.o -o frametest
}
check() {
  ./fuzzer -s7 -i3000 --no-prompt > fuzz.log 2>&1 || { tail -3 fuzz.log >&2; return 1; }
  ./frametest -s7 -i3000 > frame.log 2>&1 || { tail -3 frame.log >&2; return 1; }
  for f in text binary ppm; do for l in 1 3 9 12; do ./main -q -$l -c $DATA/$f > c.lz4; sum c.lz4; ./main -q -d -c c.lz4 | cmp - $DATA/$f; done; done
}
bench() { time_of fast 'for i in 1 2 3 4 5 6 7 8 9 10; do ./main -q -1 -c $DATA/text > c1.lz4; done'; time_of high './main -q -9 -c $DATA/text > /dev/null'; time_of decompress 'for i in $(seq 20); do ./main -q -d -c c1.lz4 > /dev/null; done'; }
