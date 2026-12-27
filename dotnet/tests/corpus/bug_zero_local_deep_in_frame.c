// Zeroing 16 bytes of a local more than 504 bytes from the stack pointer used an instruction that reaches less far.
#include <stdio.h>
#include <string.h>

__attribute__((noinline)) static void use(void *p, void *q) { __asm__ volatile("" : : : "memory"); (void)p; (void)q; }
__attribute__((noinline)) static void dirty(void) {
    volatile unsigned char b[8192];
    for (int i = 0; i < 8192; i++) b[i] = 0xAA;
}

#define TEST(PAD, SIZE)                                                                   \
    __attribute__((noinline)) static int t_##PAD##_##SIZE(void) {                         \
        _Alignas(16) char a[SIZE] = {1}, low[PAD], b[SIZE] = {2};                         \
        use(low, a); use(b, a);                                                           \
        int bad = a[0] != 1 || b[0] != 2;                                                 \
        for (int i = 1; i < SIZE; i++) bad += a[i] != 0, bad += b[i] != 0;                \
        return bad;                                                                       \
    }
#define SIZES(PAD) TEST(PAD, 16) TEST(PAD, 23) TEST(PAD, 32) TEST(PAD, 48) TEST(PAD, 63) TEST(PAD, 112)
SIZES(16) SIZES(400) SIZES(464) SIZES(480) SIZES(496) SIZES(512) SIZES(800) SIZES(928) SIZES(960) SIZES(1008) SIZES(4096)

#define CALL(PAD, SIZE) dirty(); bad = t_##PAD##_##SIZE(); if (bad) printf(#PAD " " #SIZE ": %d\n", bad); total++;
#define CALLS(PAD) CALL(PAD, 16) CALL(PAD, 23) CALL(PAD, 32) CALL(PAD, 48) CALL(PAD, 63) CALL(PAD, 112)
int main(void) {
    int bad, total = 0;
    CALLS(16) CALLS(400) CALLS(464) CALLS(480) CALLS(496) CALLS(512) CALLS(800) CALLS(928) CALLS(960) CALLS(1008) CALLS(4096)
    printf("%d frames\n", total);
}
