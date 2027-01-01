# libjpeg: reads and writes JPEG; its reference pictures
S=$SRC/jpeg
build() {
  $S/configure --disable-shared CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }
  objects CC "-I. -I$S" $(ls $S/j*.c | grep -v "jmem[d]\|jmemname\|jmemansi\|jmemmac\|jpegtran"); mv o lib; X="-I. -I$S"
  $CC $OPT $X $S/cjpeg.c $S/cdjpeg.c $S/rd{bmp,colmap,gif,ppm,rle,switch,targa}.c lib/*.o -o main; $CC $OPT $X $S/djpeg.c $S/cdjpeg.c $S/wr{bmp,gif,ppm,rle,targa}.c $S/rdcolmap.c lib/*.o -o djpeg; $CC $OPT $X $S/jpegtran.c $S/cdjpeg.c $S/rdswitch.c $S/transupp.c lib/*.o -o jpegtran
}
check() {
  ./djpeg -dct int -ppm $S/testorig.jpg | cmp - $S/testimg.ppm; ./djpeg -dct int -gif $S/testorig.jpg | cmp - $S/testimg.gif; ./djpeg -dct int -bmp -colors 256 $S/testorig.jpg | cmp - $S/testimg.bmp
  ./main -dct int $S/testimg.ppm | cmp - $S/testimg.jpg; ./main -dct int -progressive -opt $S/testimg.ppm | cmp - $S/testimgp.jpg; ./djpeg -dct int -ppm $S/testprog.jpg | cmp - $S/testimg.ppm; ./jpegtran $S/testprog.jpg | cmp - $S/testorig.jpg
  for o in "-quality 90" "-progressive" "-arithmetic" "-optimize -sample 1x1" "-dct fast"; do ./main -dct int $o $DATA/ppm > c.jpg; sum c.jpg; ./djpeg -dct int c.jpg | sha256sum; done; ./jpegtran -rotate 90 -trim c.jpg | sha256sum
}
bench() { time_of encode './main -quality 90 $DATA/ppm > e.jpg; for i in 1 2 3 4 5 6 7 8 9; do ./main -quality 90 $DATA/ppm > /dev/null; done'; time_of decode 'for i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15; do ./djpeg e.jpg > /dev/null; done'; }
