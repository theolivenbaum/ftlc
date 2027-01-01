# libsodium: cryptography; its own tests
S=$SRC/libsodium
build() { $S/configure --disable-shared --disable-asm --disable-pie --disable-ssp --disable-dependency-tracking CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }; make -j $JOBS > make.log 2>&1 || { grep -m3 error make.log >&2; return 1; }; }
check() { make -j $JOBS check > check.log 2>&1 || { grep -m5 "^FAIL\|error" check.log >&2; return 1; }; grep "^# [TPFX]" check.log; }
bench() { T=test/default; time_of hash "for i in 1 2 3 4 5; do (cd $T; ./generichash2; ./hash; ./onetimeauth2; ./stream2) > /dev/null; done"; time_of curves "for i in 1 2 3; do (cd $T; ./core_ed25519; ./scalarmult_ed25519; ./sign) > /dev/null; done"; }
