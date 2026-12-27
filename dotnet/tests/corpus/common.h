#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <stdint.h>
#include <limits.h>
typedef signed char i8; typedef unsigned char u8; typedef short i16; typedef unsigned short u16;
typedef int i32; typedef unsigned u32; typedef long i64; typedef unsigned long u64;
typedef __int128 i128; typedef unsigned __int128 u128;
#define NI __attribute__((noinline))
#define LEN(a) ((int)(sizeof(a) / sizeof((a)[0])))
static u64 H = 14695981039346656037ul;
static NI void h(u64 x) { H = (H ^ x) * 0x100000001b3ul; H ^= H >> 29; }
static void hf(float x) { u32 b; if (x != x) { h(7); return; } memcpy(&b, &x, 4); h(b); }
static void hd(double x) { u64 b; if (x != x) { h(7); return; } memcpy(&b, &x, 8); h(b); }
static void hq(u128 x) { h((u64)x); h((u64)(x >> 64)); }
static NI void show(const char* n) { printf("%-28s %016lx\n", n, H); H = 14695981039346656037ul; }
static inline void unused_(void) { (void)hf; (void)hd; (void)hq; (void)show; }
