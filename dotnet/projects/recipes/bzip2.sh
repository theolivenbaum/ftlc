# bzip2: compression; its samples and larger files
S=$SRC/bzip2
build() { objects CC "-D_FILE_OFFSET_BITS=64" $S/{blocksort,huffman,crctable,randtable,compress,decompress,bzlib,bzip2}.c; link CC main; }
check() {
  ./main -1 < $S/sample1.ref | cmp - $S/sample1.bz2; ./main -2 < $S/sample2.ref | cmp - $S/sample2.bz2; ./main -3 < $S/sample3.ref | cmp - $S/sample3.bz2
  ./main -d < $S/sample1.bz2 | cmp - $S/sample1.ref; ./main -d < $S/sample2.bz2 | cmp - $S/sample2.ref; ./main -ds < $S/sample3.bz2 | cmp - $S/sample3.ref
  for f in text binary ppm; do ./main -9 < $DATA/$f > c.bz2; sum c.bz2; ./main -d < c.bz2 | cmp - $DATA/$f; done
  head -c 3000 c.bz2 > cut.bz2; ! ./main -t cut.bz2 2>/dev/null; echo done
}
bench() { time_of compress './main -9 < $DATA/text > c9.bz2'; time_of decompress './main -d < c9.bz2 > /dev/null; ./main -d < c9.bz2 > /dev/null'; }
