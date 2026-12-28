// Conversions between all arithmetic types.
#include "common.h"
#define INTS(X, A) X(A, i8) X(A, u8) X(A, i16) X(A, u16) X(A, i32) X(A, u32) X(A, i64) X(A, u64) X(A, i128) X(A, u128) X(A, _Bool)
#define C1(A, B) static NI B A##_to_##B(A x) { return (B)x; }
INTS(C1, i8) INTS(C1, u8) INTS(C1, i16) INTS(C1, u16) INTS(C1, i32) INTS(C1, u32) INTS(C1, i64) INTS(C1, u64) INTS(C1, i128) INTS(C1, u128)
typedef float f32; typedef double f64; typedef long double f80;
#define C2(A) static NI f32 A##_f32(A x) { return (f32)x; } static NI f64 A##_f64(A x) { return (f64)x; } static NI f80 A##_f80(A x) { return (f80)x; } \
  static NI A f32_##A(f32 x) { return (A)x; } static NI A f64_##A(f64 x) { return (A)x; } static NI A f80_##A(f80 x) { return (A)x; }
C2(i8) C2(u8) C2(i16) C2(u16) C2(i32) C2(u32) C2(i64) C2(u64) C2(i128) C2(u128)
static NI f32 d2f(f64 x) { return (f32)x; } static NI f64 f2d(f32 x) { return x; } static NI f64 l2d(f80 x) { return (f64)x; } static NI f32 l2f(f80 x) { return (f32)x; }
static NI _Bool f2b(f32 x) { return x; } static NI _Bool d2b(f64 x) { return x; } static NI _Bool l2b(f80 x) { return x; }
static const u64 V[] = {0, 1, 2, 127, 128, 255, 256, 32767, 32768, 65535, 65536, 16777215, 16777216, 16777217, 16777219, 33554431, 2147483647, 2147483648ul, 4294967295ul, 4294967296ul,
  9007199254740991ul, 9007199254740992ul, 9007199254740993ul, 9007199254740995ul, 0x7ffffffffffffbfful, 0x7ffffffffffffc00ul, 0x7ffffffffffffffful, 0x8000000000000000ul, 0x8000000000000001ul,
  0x8000000000000400ul, 0x8000000000000401ul, 0xfffffffffffffbfful, 0xfffffffffffffc00ul, 0xfffffffffffffffful, 0xffffffff80000000ul, 0xffffffff7ffffffful, 0xffffffffffffff80ul, 0xffffff7ffffffffful, 0x8000008000000000ul, 0x8000008000000001ul};
int main(void) {
#define R1(A, B) h((u64)A##_to_##B(x));
#define R(A) for (int i = 0; i < LEN(V); i++) { A x = (A)V[i]; INTS(R1, A) } show(#A);
  R(i8) R(u8) R(i16) R(u16) R(i32) R(u32) R(i64) R(u64) R(i128) R(u128)
#define S(A) for (int i = 0; i < LEN(V); i++) { A x = (A)V[i]; hf(A##_f32(x)); hd(A##_f64(x)); hd((f64)A##_f80(x)); h((u64)(A##_f80(x) == (f80)A##_f64(x))); } show("float from " #A);
  S(i8) S(u8) S(i16) S(u16) S(i32) S(u32) S(i64) S(u64) S(i128) S(u128)
  for (int i = 0; i < LEN(V); i++) { i128 x = (i128)((u128)V[i] << 64 | V[(i * 7 + 3) % LEN(V)]); hf(i128_f32(x)); hd(i128_f64(x)); hf(u128_f32((u128)x)); hd(u128_f64((u128)x)); hd((f64)(i128_f80(x) - (f80)i128_f64(x))); } show("wide");
  static const f64 F[] = {0.0, -0.0, 0.5, -0.5, 0.99999, -0.99999, 1.0, 1.5, -1.5, 2.5, 100.7, 126.99, -127.99};
#define T(A) for (int i = 0; i < LEN(F); i++) { f64 x = F[i]; if (x <= -1.0 && (A)-1 > (A)0) continue; h((u64)f32_##A((f32)x)); h((u64)f64_##A(x)); h((u64)f80_##A((f80)x)); } show(#A " from float");
  T(i8) T(u8) T(i16) T(u16) T(i32) T(u32) T(i64) T(u64) T(i128) T(u128)
  static const f64 G[] = {2147483647.0, 2147483648.0, 4294967295.0, 4294967296.0, 1e15, 9007199254740993.0, 9223372036854774784.0, 9223372036854775808.0, 1.2e19, 18446744073709549568.0};
  for (int i = 0; i < LEN(G); i++) { h(f64_u64(G[i])); h(f80_u64((f80)G[i])); hq(f64_u128(G[i] * 1e15)); hq((u128)f64_i128(-G[i] * 1e15)); if (G[i] < 9.2e18) { h((u64)f64_i64(G[i])); h((u64)f64_i64(-G[i])); h((u64)f32_i64((f32)(G[i] / 2))); } if (G[i] < 1.8e19) h(f32_u64((f32)(G[i] * 0.9))); } show("large");
  static const f64 L[] = {0.1, 1.0 / 3, 1e30, 1e-30, 1e39, 1e-46, 1e-40, 3.4028235677973366e38, 3.4028235e38, 1.17549435e-38, 16777217.0, 0.0, -0.0, 5e-324, 1e308};
  for (int i = 0; i < LEN(L); i++) { hf(d2f(L[i])); hf(d2f(-L[i])); hd(f2d((f32)L[i])); hd(l2d((f80)L[i] / 3)); hf(l2f((f80)L[i] / 3)); h((u64)(f2b((f32)L[i]) | d2b(L[i]) << 1 | l2b(L[i]) << 2)); } show("between floats");
  return 0;
}
