// Every binary operator on every integer type, with operands in registers and with one operand constant.
#include "common.h"
static const i64 V[] = {0, 1, 2, 3, 5, 7, 10, 31, 32, 63, 64, 100, 127, 128, 255, 256, 1000, 32767, 32768, 65535, 65536, 123456789,
  2147483647L, 2147483648L, 4294967295L, 4294967296L, 0x123456789abcdefL, 9223372036854775807L, -1, -2, -3, -7, -10, -127, -128, -129,
  -255, -256, -1000, -32768, -32769, -65536, -2147483647L, -2147483648L, -2147483649L, -9223372036854775807L, -9223372036854775807L - 1};
// Arithmetic in the unsigned type of the promoted width, so that nothing overflows.
#define OPS(T, U, S) \
  static NI T add_##T(T a, T b) { return (T)((U)a + (U)b); } static NI T sub_##T(T a, T b) { return (T)((U)a - (U)b); } \
  static NI T mul_##T(T a, T b) { return (T)((U)a * (U)b); } static NI T and_##T(T a, T b) { return a & b; } \
  static NI T or_##T(T a, T b) { return a | b; } static NI T xor_##T(T a, T b) { return a ^ b; } \
  static NI T div_##T(T a, T b) { return (T)(a / b); } static NI T rem_##T(T a, T b) { return (T)(a % b); } \
  static NI T shl_##T(T a, int n) { return (T)((U)a << n); } static NI T shr_##T(T a, int n) { return (T)(a >> n); } \
  static NI T neg_##T(T a) { return (T)-(U)a; } static NI T not_##T(T a) { return (T)~a; } \
  static NI int lt_##T(T a, T b) { return a < b; } static NI int le_##T(T a, T b) { return a <= b; } static NI int gt_##T(T a, T b) { return a > b; } \
  static NI int ge_##T(T a, T b) { return a >= b; } static NI int eq_##T(T a, T b) { return a == b; } static NI int ne_##T(T a, T b) { return a != b; } \
  static NI T sel_##T(T a, T b) { return a < b ? a : b; } static NI T max_##T(T a, T b) { if (a > b) return a; return b; } \
  static NI T abs_##T(T a) { return (T)(a < 0 ? -(U)a : (U)a); } \
  static NI T mix_##T(T a, T b, T c) { return (T)(((U)a + (U)b * 3u) ^ ((U)c - ((U)a >> 1))); } \
  static NI T lea_##T(T a, T b) { return (T)((U)a + (U)b * 8u + 40u); } \
  static NI int br_##T(T a, T b) { int r = 0; if (a < b) r |= 1; if (a <= b) r |= 2; if (a == b) r |= 4; if (a > 5) r |= 8; if (b != 0) r |= 16; if (!(a & b)) r |= 32; if (a & 4) r |= 64; return r; } \
  static void run_##T(void) { \
    for (int i = 0; i < LEN(V); i++) for (int j = 0; j < LEN(V); j++) { T a = (T)V[i], b = (T)V[j]; \
      h((u64)add_##T(a, b)); h((u64)sub_##T(a, b)); h((u64)mul_##T(a, b)); h((u64)and_##T(a, b)); h((u64)or_##T(a, b)); h((u64)xor_##T(a, b)); \
      if (b != 0 && !(S && (T)(b + 1) == 0)) { h((u64)div_##T(a, b)); h((u64)rem_##T(a, b)); } \
      int n = (int)(V[j] & (sizeof(T) * 8 - 1)); h((u64)shl_##T(a, n)); h((u64)shr_##T(a, n)); \
      h((u64)(lt_##T(a, b) | le_##T(a, b) << 1 | gt_##T(a, b) << 2 | ge_##T(a, b) << 3 | eq_##T(a, b) << 4 | ne_##T(a, b) << 5)); \
      h((u64)sel_##T(a, b)); h((u64)max_##T(a, b)); h((u64)mix_##T(a, b, (T)(V[i] ^ V[j]))); h((u64)lea_##T(a, b)); h((u64)br_##T(a, b)); } \
    for (int i = 0; i < LEN(V); i++) { T a = (T)V[i]; h((u64)neg_##T(a)); h((u64)not_##T(a)); h((u64)abs_##T(a)); } show(#T); }
OPS(i8, u32, 1) OPS(u8, u32, 0) OPS(i16, u32, 1) OPS(u16, u32, 0) OPS(i32, u32, 1) OPS(u32, u32, 0) OPS(i64, u64, 1) OPS(u64, u64, 0)
#define K(T, U, C) static NI u64 k_##T##_##C(T a) { u64 r = 0; r += (u64)(T)((U)a + (U)C##ll); r = r * 31 + (u64)(T)((U)a * (U)C##ll); r = r * 31 + (u64)(T)(a & (T)C##ll); \
  r = r * 31 + (u64)(T)(a | (T)C##ll); r = r * 31 + (u64)(T)(a ^ (T)C##ll); r = r * 31 + (a < (T)C##ll); r = r * 31 + (a > (T)C##ll); r = r * 31 + (a == (T)C##ll); r = r * 31 + (u64)(T)((U)C##ll - (U)a); return r; }
#define KS(X) X(0) X(1) X(2) X(3) X(5) X(8) X(9) X(12) X(24) X(100) X(127) X(128) X(255) X(256) X(4095) X(65535) X(65536) X(2147483647) X(2147483648) X(4294967295) X(4294967296) X(1311768467463790320)
#define K1(C) K(i32, u32, C) K(u32, u32, C) K(i64, u64, C) K(u64, u64, C) K(u8, u32, C) K(i16, u32, C)
KS(K1)
int main(void) {
  run_i8(); run_u8(); run_i16(); run_u16(); run_i32(); run_u32(); run_i64(); run_u64();
#define K2(C) for (int i = 0; i < LEN(V); i++) { h(k_i32_##C((i32)V[i])); h(k_u32_##C((u32)V[i])); h(k_i64_##C(V[i])); h(k_u64_##C((u64)V[i])); h(k_u8_##C((u8)V[i])); h(k_i16_##C((i16)V[i])); } show("const " #C);
  KS(K2)
  return 0;
}
