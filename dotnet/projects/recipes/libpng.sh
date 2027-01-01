# libpng: reads and writes PNG; its tests over its collection of pictures
# needs: libpng zlib
S=$SRC/libpng
build() {
  cp $S/scripts/pnglibconf.h.prebuilt pnglibconf.h; F="-I. -I$S -I$SRC/zlib -DPNG_INTEL_SSE_OPT=0 -DHAVE_UNISTD_H"
  objects CC "$F" $(ls $S/png*.c | grep -v pngtest) $SRC/zlib/*.c; mv o lib
  $CC $OPT $F $S/pngtest.c lib/*.o -lm -o main & $CC $OPT $F $S/contrib/libtests/pngvalid.c lib/*.o -lm -o pngvalid & $CC $OPT $F $S/contrib/libtests/pngstest.c lib/*.o -lm -o pngstest; wait; ls main pngvalid pngstest
}
check() { ./main -m $S/pngtest.png $S/contrib/pngsuite/*.png > t.log 2>&1 || { grep -m3 FAIL t.log >&2; return 1; }; grep -c PASS t.log; sum pngout.png; ./pngvalid --strict --standard --transform --size > v.log 2>&1 || { tail -3 v.log >&2; return 1; }; grep PASS v.log; ./pngstest --tmpfile t- $S/contrib/pngsuite/basn*.png > s.log 2>&1 || { tail -3 s.log >&2; return 1; }; sed 's#/.*/##' s.log | sha256sum; }
bench() { time_of gamma './pngvalid --strict --gamma-threshold --gamma-transform > /dev/null'; time_of transform './pngvalid --transform > /dev/null'; }
