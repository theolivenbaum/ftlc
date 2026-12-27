// Division of loop counters: signs known from the exit test, multipliers of 64 bits, counters that wrap.
#include <stdio.h>
typedef unsigned u32; typedef unsigned long u64;
#define NI __attribute__((noinline))
NI static u64 up(void) { u64 s = 0; for (u32 i = 1; i < 10000; i++) s = s * 3 + (u64)((int)i / -13) + (u64)((int)i % -7) + i / 7; return s; }
NI static u64 high(void) { u64 s = 0; for (u32 i = 0xfffffff0u; i > 0x7ffffff0u; i += 5) s = s * 3 + (u64)((int)i / 13) + i / 7 + i % 641; return s; }
NI static u64 wrap(void) { u64 s = 0; u32 i = 0xffffff00u; do { s = s * 3 + (u64)((int)i / 13) + (u64)((int)i % 8); i += 100; } while (i < 0xffffffb0u); return s; }
NI static u64 past(void) { u64 s = 0; u32 i = 0x7fffff00u; do { s = s * 3 + (u64)((int)i / 13) + (u64)((int)i / 16); i += 100; } while (i < 0x80001000u); return s; }
NI static u64 down(void) { u64 s = 0; for (int i = 900; i > -900; i -= 7) s = s * 3 + (u64)(i / 13) + (u64)(i % 16) + (u64)(i / -8); return s; }
NI static u64 same(void) { u64 s = 0; for (int i = 5; i != 1005; i += 10) s = s * 3 + (u64)(i / 13) + (u64)(i % 16); return s; }
NI static u64 wide(long n) { u64 s = 0; for (long i = 3; i < 5000; i += 3) s = s * 3 + (u64)(i / 1000000007) + (u64)((i << 40) / -1000000007) + (u64)(i % n) + (u64)i / 7; return s; }
NI static u32 all(u32 x) { return x / 7 ^ x / 19 ^ x / 641 ^ x / 0x80000001u ^ x / 0xffffffffu ^ x % 0xfffffffeu ^ x / 100; }
int main(void) {
    printf("%lx %lx %lx %lx\n%lx %lx %lx\n", up(), high(), wrap(), past(), down(), same(), wide(77));
    u32 v[] = { 0, 1, 6, 7, 0x7fffffff, 0x80000000, 0x80000001, 0x80000002, 0xfffffffd, 0xfffffffe, 0xffffffff }, h = 0;
    for (int k = 0; k < 11; k++) printf("%x ", all(v[k]));
    for (u32 x = 0, n = 0; n < 1000000; n++, x += 4294967) h = h * 31 + all(x) + all(~x);
    printf("%x\n", h);
}
