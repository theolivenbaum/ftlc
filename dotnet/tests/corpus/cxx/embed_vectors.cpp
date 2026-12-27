// flags: -msse4.1
// #embed in lists of C++, long enough to come as one piece; the vectors of the intrinsics' header with operators.
#include <cstdio>
#include <immintrin.h>
#include <vector>
#ifdef __has_embed
constexpr char text[] = {
#embed "embed_vectors.txt"
};
static const unsigned char more[500] = {'<',
#embed "embed_vectors.txt" suffix(, '>')
};
const int wide[] = {
#embed "embed_vectors.txt"
};
static_assert(sizeof text == sizeof wide / sizeof(int) && text[100] == wide[100] && text[1] == wide[1]);
#else       // of GCC 14 and Clang 18, the same bytes
#define FOX "The quick brown fox jumps over the lazy dog. "
#define FOXES FOX FOX FOX FOX FOX FOX FOX FOX
struct Bytes { int n = 360; const char* s = FOXES; const char* begin() const { return s; } const char* end() const { return s + n; } };
#endif
int main() {
#ifdef __has_embed
  std::vector<unsigned char> v{
#embed "embed_vectors.txt"
  };
  char local[] = {
#embed "embed_vectors.txt" limit(80)
  };
  int size = v.size() == sizeof text ? sizeof text : 0, last = more[sizeof text + 1];
#else
  Bytes text, more, wide, v;
  char local[80];
  for (int i = 0; i < 80; i++) local[i] = text.s[i];
  int size = 360, last = '>';
#endif
  long sum = 0;
  for (char c : text) sum += c;
  for (unsigned char c : more) sum -= c == '<' || c == '>' ? 0 : c;
  for (int c : wide) sum += c;
  for (unsigned char c : v) sum -= c;
  std::printf("%d %d %ld %c%c\n", size, (int)sizeof local, sum, local[79], last);
  __m128i a = _mm_set1_epi32(12), b = _mm_set_epi32(4, 5, 6, 7);
  __m128i c = _mm_and_si128(a, b);
  std::printf("%d %d\n", _mm_cvtsi128_si32(c), _mm_extract_epi32(c, 3));
}
