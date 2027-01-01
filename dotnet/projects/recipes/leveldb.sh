# LevelDB: a key-value store; its own tests
# language: c++
# needs: leveldb googletest
S=$SRC/leveldb
build() {
  mkdir -p port; sed 's/#cmakedefine01 \(.*\)/#define \1 0/; s/HAVE_FDATASYNC 0/HAVE_FDATASYNC 1/' $S/port/port_config.h.in > port/port_config.h; F="-std=c++17 -I. -I$S -I$S/include -DLEVELDB_PLATFORM_POSIX=1 -DHAVE_FDATASYNC=1 -DHAVE_FULLFSYNC=0 -DHAVE_O_CLOEXEC=1 -DHAVE_CRC32C=0 -DHAVE_SNAPPY=0 -DHAVE_ZSTD=0"
  objects CXX "$F" $(ls $S/db/*.cc $S/table/*.cc $S/util/*.cc $S/helpers/memenv/memenv.cc | grep -v "_test\|testutil\|windows\|leveldbutil"); mv o lib; gtest; $CXX $OPT $F $GTI -c $S/util/testutil.cc -o testutil.o
  for t in db/autocompact db/corruption db/db db/dbformat db/filename db/log db/recovery db/skiplist db/version_edit db/version_set db/write_batch helpers/memenv/memenv table/filter_block table/table util/arena util/bloom util/cache util/coding util/crc32c util/hash util/logging; do echo $t; done > tests.list
  for t in $(< tests.list); do echo "$S/${t}_test.cc -o t-$(basename $t)"; done | xargs -P $JOBS -L1 $CXX $OPT $F $GTI testutil.o lib/*.o gtest.o gmock.o -lpthread
  $CXX $OPT $F $GTI $S/benchmarks/db_bench.cc lib/*.o testutil.o gtest.o gmock.o -lpthread -o main
}
check() { export TEST_TMPDIR=$PWD/tmp; mkdir -p tmp; for t in $(< tests.list); do t=$(basename $t); ./t-$t $(grep -q gtest_main /dev/null || true) > $t.log 2>&1 || true; echo $t; passed $t.log; done; rm -rf tmp; }
bench() { for b in fillrandom,readrandom readseq,compact,readseq; do :; done; time_of fill-read './main --benchmarks=fillrandom,readrandom,readseq,compact,readrandom --num=250000 --db=$PWD/db > /dev/null 2>&1; rm -rf db'; }
