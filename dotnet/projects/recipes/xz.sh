# XZ Utils: compression; its own tests, files at several levels
S=$SRC/xz
build() { $S/configure --disable-shared --disable-nls --disable-scripts --disable-dependency-tracking CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }; make -j $JOBS > make.log 2>&1 || { grep -m3 error make.log >&2; return 1; }; cp src/xz/xz main; }
check() { make -j $JOBS check > check.log 2>&1 || { grep -m3 "^FAIL" check.log >&2; return 1; }; grep "^# [TPFX]" check.log; for f in binary ppm; do for l in 0 3 6; do ./main -T1 -$l -c $DATA/$f > c.xz; sum c.xz; ./main -d -c c.xz | cmp - $DATA/$f; done; done; }
bench() { time_of compress './main -T1 -3 -c $DATA/text > c3.xz'; time_of decompress './main -d -c c3.xz > /dev/null; ./main -d -c c3.xz > /dev/null; ./main -d -c c3.xz > /dev/null'; }
