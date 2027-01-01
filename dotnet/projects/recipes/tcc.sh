# TinyCC: a C compiler; the objects that it writes for its own source and tests
S=$SRC/tcc
build() {
  printf '#define TCC_VERSION "0.9.27"\n#define CONFIG_TCCDIR "."\n#define TCC_TARGET_X86_64 1\n#define CONFIG_TCC_STATIC 1\n' > config.h; $CC $OPT -I. -I$S -DONE_SOURCE=1 $S/tcc.c -lm -ldl -lpthread -o main
}
check() { for f in $S/tests/tests2/*.c $S/examples/*.c $S/tests/tcctest.c; do echo "$(basename $f) $(rm -f t.o; ./main -nostdinc -I$S/include -I$S -I/usr/include -I/usr/include/x86_64-linux-gnu -c $f -o t.o > m.log 2>&1; echo $?; sed "s#$S/##g" m.log | sha256sum | cut -c1-12; [ -f t.o ] && sum t.o)"; done; }
bench() { time_of itself 'for i in $(seq 40); do ./main -nostdinc -I$S/include -I. -I$S -I/usr/include -I/usr/include/x86_64-linux-gnu -DONE_SOURCE=1 -c $S/tcc.c -o t.o; done'; }
