// Bit-fields: layout, sign, neighbours, wide and packed ones, updates through pointers.
#include "common.h"
struct A { int a : 3; unsigned b : 5; int c : 10; unsigned d : 14; }; struct B { u8 a : 1, b : 2, c : 5; i8 d : 4; u8 e; i16 f : 9; u16 g : 7; };
struct C { u64 a : 40; i64 b : 20; u64 c : 33; i64 d : 63; }; struct D { int a : 7; int : 0; int b : 3; char c; int d : 9; _Bool e : 1; };
#pragma pack(1)
struct P { u8 a : 3; int b : 30; unsigned c : 32; i64 d : 50; u8 e; u64 f : 64; i64 g : 61; };
#pragma pack()
union U { struct A a; u32 w; };
static void dump(const char* n, const void* p, int len) { printf("%s", n); for (int i = 0; i < len; i++) printf(" %02x", ((const u8*)p)[i]); puts(""); }
#define SWEEP(T, F) for (int i = 0; i < 70; i++) { s.F = (T)(0x9E3779B97F4A7C15ul * (u64)(i + 1) >> (i & 31)); h((u64)s.F); u8 b[sizeof s]; memcpy(b, &s, sizeof s); for (int k = 0; k < (int)sizeof s; k++) h(b[k]); s.F += 1; h((u64)s.F); h((u64)(s.F++)); h((u64)(--s.F)); s.F ^= 5; h((u64)s.F); h((u64)(s.F = 3)); s.F = (T)-1; h((u64)s.F); }
static struct A ga = {1, 17, -300, 9999}; static struct P gp = {5, -123456789, 0xdeadbeef, -1234567890123, 77, 0x123456789abcdefful, -99}; static NI int sum(struct A x) { return x.a + (int)x.b + x.c + (int)x.d; }
static NI void set(struct C* p, i64 v) { p->b = v; p->c = (u64)v; p->a++; p->d -= v; }
int main(void) {
  printf("%d %d %d %d %d\n", (int)sizeof(struct A), (int)sizeof(struct B), (int)sizeof(struct C), (int)sizeof(struct D), (int)sizeof(struct P));
  dump("ga", &ga, sizeof ga); dump("gp", &gp, sizeof gp); printf("%d %d %ld %ld %lx\n", sum(ga), gp.b, (long)gp.d, (long)gp.g, (unsigned long)gp.f);
  { struct A s; memset(&s, 0x5a, sizeof s); SWEEP(int, a) SWEEP(unsigned, b) SWEEP(int, c) SWEEP(unsigned, d) } show("A");
  { struct B s; memset(&s, 0, sizeof s); SWEEP(u8, a) SWEEP(u8, b) SWEEP(u8, c) SWEEP(i8, d) SWEEP(u8, e) SWEEP(i16, f) SWEEP(u16, g) } show("B");
  { struct C s; memset(&s, 0, sizeof s); SWEEP(u64, a) SWEEP(i64, b) SWEEP(u64, c) SWEEP(i64, d) } show("C");
  { struct P s; memset(&s, 0xff, sizeof s); SWEEP(u8, a) SWEEP(int, b) SWEEP(unsigned, c) SWEEP(i64, d) SWEEP(u8, e) SWEEP(u64, f) SWEEP(i64, g) } show("P");
  struct D d; memset(&d, 0, sizeof d); d.a = -64; d.b = 3; d.c = 'x'; d.d = -256; d.e = 4; dump("D", &d, sizeof d); printf("%d %d %d %d %d\n", d.a, d.b, d.c, d.d, d.e);
  union U u; u.w = 0xCAFEBABE; printf("%d %u %d %u\n", u.a.a, u.a.b, u.a.c, u.a.d); struct C c; memset(&c, 0, sizeof c); set(&c, -12345); set(&c, 77); dump("C", &c, sizeof c);
  // A field narrower than int promotes to int: the comparison is signed.
  struct { unsigned x : 4; } n = {3}; printf("%d %d\n", n.x - 5 < 0, (n.x << 30) != 0); return 0;
}
