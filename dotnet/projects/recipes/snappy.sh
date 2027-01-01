# Snappy: fast compression
# language: c++
S=$SRC/snappy
build() {
  # SNAPPY_HAVE_BMI2 is left to the compiler: with 0 no compiler that has AVX can build it (snappy.cc uses __m256i without immintrin.h).
  sed 's/#cmakedefine01 HAVE_SYS_UIO_H_01/#define X/; s/\${HAVE_SYS_UIO_H_01}/1/; s/\${PROJECT_VERSION_MAJOR}/1/; s/\${PROJECT_VERSION_MINOR}/2/; s/\${PROJECT_VERSION_PATCH}/2/' $S/snappy-stubs-public.h.in > snappy-stubs-public.h
  cat > m.cpp <<'C'
#include "snappy.h"
#include <cstdio>
#include <fstream>
#include <sstream>
int main(int, char** v) { int n = atoi(v[1]); size_t sum = 0; for (v += 2; *v; v++) { std::ifstream f(*v); std::stringstream s; s << f.rdbuf(); std::string t = s.str(), c, d; unsigned h = 0;
  for (int l = 1; l <= 2; l++) { for (int i = 0; i < n; i++) { snappy::Compress(t.data(), t.size(), &c, snappy::CompressionOptions(l)); if (!snappy::Uncompress(c.data(), c.size(), &d) || d != t) return 1; sum += c.size(); } for (unsigned char x : c) h = h * 31 + x; }
  std::string bad = c; for (size_t i = 7; i < bad.size(); i += 97) bad[i] ^= 0x55; std::printf("%zu %u %d\n", c.size(), h, (int)snappy::Uncompress(bad.data(), bad.size(), &d)); } return sum == 0; }
C
  $CXX $OPT -std=c++17 -DSNAPPY_HAVE_SSSE3=0 -DSNAPPY_HAVE_X86_CRC32=0 -DHAVE_BUILTIN_EXPECT=1 -DHAVE_BUILTIN_CTZ=1 -I. -I$S m.cpp $S/snappy{,-c,-sinksource,-stubs-internal}.cc -o main
}
check() { ./main 1 $DATA/{text,binary,ppm,json,xml} $S/testdata/*; }
bench() { time_of round-trip './main 12 $DATA/text $DATA/binary $DATA/json'; }
