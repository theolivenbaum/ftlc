# zlib: compression; its example, files compressed at every level
build() { objects CC "-I$SRC/zlib -DHAVE_UNISTD_H -D_LARGEFILE64_SOURCE=1 -DHAVE_HIDDEN" $SRC/zlib/*.c; mv o lib; $CC $OPT -I$SRC/zlib $SRC/zlib/test/minigzip.c lib/*.o -o main; $CC $OPT -I$SRC/zlib $SRC/zlib/test/example.c lib/*.o -o example; }
check() {
  ./example t.gz
  for f in text binary ppm; do for l in 1 2 4 6 9; do ./main -$l < $DATA/$f > c.gz; sum c.gz; ./main -d < c.gz | cmp - $DATA/$f; done; ./main -h -6 < $DATA/$f | sha256sum; ./main -f -6 < $DATA/$f | sha256sum; done
}
bench() { time_of compress './main -6 < $DATA/text > c6.gz; ./main -6 < $DATA/binary > /dev/null'; time_of decompress 'for i in 1 2 3 4 5 6 7 8; do ./main -d < c6.gz > /dev/null; done'; }
