// Division and remainder by constants, which compilers turn into multiplications: many divisors, values at the edges of quotients.
#include "common.h"
#define D32(X) X(1) X(2) X(3) X(5) X(6) X(7) X(9) X(10) X(11) X(12) X(13) X(14) X(19) X(25) X(28) X(31) X(60) X(64) X(100) X(125) X(127) X(128) X(255) X(365) X(641) X(1000) \
  X(1023) X(1024) X(3600) X(9999) X(10000) X(65535) X(65537) X(86400) X(100000) X(1000000) X(6700417) X(16777213) X(1000000007) X(1431655765) X(1431655766) X(2147483646) X(2147483647)
#define U32(X) X(2147483648) X(2147483649) X(2863311531) X(4294967294) X(4294967295)
#define D64(X) X(4294967296) X(4294967297) X(10000000000) X(1000000000000007) X(6148914691236517205) X(9223372036854775807)
#define F(T, n, C) static NI T n##_q_##C(T a) { return a / (T)C##ul; } static NI T n##_r_##C(T a) { return a % (T)C##ul; } static NI int n##_z_##C(T a) { return a % (T)C##ul == 0; }
#define G(T, n, C) static NI T n##_nq_##C(T a) { return a / -(T)C##l; } static NI T n##_nr_##C(T a) { return a % -(T)C##l; }
#define A(C) F(u32, u, C) F(i32, s, C) F(u64, U, C) F(i64, S, C) G(i64, S, C) F(u16, w, C) F(i8, b, C)
#define B(C) F(u32, u, C) F(u64, U, C)
#define E(C) F(u64, U, C) F(i64, S, C)
#define AN(C) static NI i32 s_nq_##C(i32 a) { return a / -C; } static NI i32 s_nr_##C(i32 a) { return a % -C; }
D32(A) U32(B) D64(E) 
AN(2) AN(3) AN(5) AN(7) AN(10) AN(64) AN(1000) AN(2147483647)
static u64 rnd = 88172645463325252ul;
static u64 next(void) { rnd ^= rnd << 13; rnd ^= rnd >> 7; rnd ^= rnd << 17; return rnd; }
static u64 val(int i, u64 c) {
  switch (i % 8) {
    case 0: return next(); case 1: return next() >> (next() & 63); case 2: return (next() % 1000) * c; case 3: return (next() % 1000) * c - 1;
    case 4: return (next() % 1000) * c + c / 2; case 5: return -((next() % 1000) * c); case 6: return ~0ul >> (i & 63); default: return (~0ul / c) * c - (next() & 1); }
}
int main(void) {
#define RA(C) for (int i = 0; i < 400; i++) { u64 v = val(i, C##ul); h(u_q_##C((u32)v)); h(u_r_##C((u32)v)); h((u64)s_q_##C((i32)v)); h((u64)s_r_##C((i32)v)); h(U_q_##C(v)); h(U_r_##C(v)); \
    h((u64)S_q_##C((i64)v)); h((u64)S_r_##C((i64)v)); if (C != 1) { h((u64)S_nq_##C((i64)v)); h((u64)S_nr_##C((i64)v)); } \
    if ((u16)C) { h(w_q_##C((u16)v)); h(w_r_##C((u16)v)); } if ((i8)C && (i8)C != -1) { h((u64)b_q_##C((i8)v)); h((u64)b_r_##C((i8)v)); } \
    h((u64)(u_z_##C((u32)v) | s_z_##C((i32)v) << 1 | U_z_##C(v) << 2 | S_z_##C((i64)v) << 3)); } show(#C);
#define RB(C) for (int i = 0; i < 400; i++) { u64 v = val(i, C##ul); h(u_q_##C((u32)v)); h(u_r_##C((u32)v)); h(U_q_##C(v)); h(U_r_##C(v)); h((u64)(u_z_##C((u32)v) | U_z_##C(v) << 2)); } show(#C);
#define RE(C) for (int i = 0; i < 400; i++) { u64 v = val(i, C##ul); h(U_q_##C(v)); h(U_r_##C(v)); h((u64)S_q_##C((i64)v)); h((u64)S_r_##C((i64)v)); h((u64)S_z_##C((i64)v)); } show(#C);
#define RN(C) for (int i = 0; i < 400; i++) { u64 v = val(i, C##ul); h((u64)s_nq_##C((i32)v)); h((u64)s_nr_##C((i32)v)); } show("-" #C);
  D32(RA) U32(RB) D64(RE) RN(2) RN(3) RN(5) RN(7) RN(10) RN(64) RN(1000) RN(2147483647)
  return 0;
}
