# Expat: an XML parser; its own tests
S=$SRC/expat/expat
build() {
  printf '#define HAVE_GETRANDOM 1\n#define HAVE_MMAP 1\n#define HAVE_UNISTD_H 1\n#define HAVE_FCNTL_H 1\n#define BYTEORDER 1234\n#define XML_CONTEXT_BYTES 1024\n#define XML_DTD 1\n#define XML_GE 1\n#define XML_NS 1\n#define XML_TESTING 1\n#define PACKAGE_STRING "expat"\n#define XML_ATTR_INFO 1\n' > expat_config.h
  F="-I. -I$S/lib -DXML_TESTING"; objects CC "$F" $S/lib/xml{parse,role,tok}.c $S/lib/xcs.c $(ls $S/lib/random*.c | grep -v 'rand_s\|arc4'); mv o lib
  $CC $OPT $F $(ls $S/tests/*.c | grep -v "udiffer\|benchmark") lib/*.o -lm -o runtests; $CC $OPT $F $S/tests/benchmark/benchmark.c lib/*.o -lm -o benchmark; $CC $OPT $F $S/xmlwf/{codepage,unixfilemap,xmlfile,xmlwf}.c lib/*.o -lm -o main
}
check() { ./runtests -q > r.log 2>&1 || { tail -4 r.log >&2; return 1; }; tail -2 r.log; mkdir -p out; ./main -d out $DATA/xml; sum out/xml; ./main -m $S/../testdata/*/*.xml 2>/dev/null | sha256sum; }
bench() { time_of parse './benchmark $DATA/xml 4096 12 > /dev/null'; }
