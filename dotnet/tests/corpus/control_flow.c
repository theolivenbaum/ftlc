// goto, computed goto, nested loops, short circuits, comma, conditional operators, recursion.
#include "common.h"
static int calls; static NI int t(int x) { calls = calls * 3 + x; return x; }
static NI int logic(int a, int b, int c) { int r = 0; if (t(a) && t(b)) r |= 1; if (t(a) || t(b)) r |= 2; if ((a && b) || c) r |= 4; if (a && (b || c)) r |= 8; if (!(a && b) == (!a || !b)) r |= 16; r |= (a && b && c) << 5; r |= (a || b || c) << 6; r |= (a ? b : c) ? 128 : 0; r |= (!a ? b && c : b || c) << 8; return r; }
static NI int gotos(int n) { int i = 0, s = 0; again: if (i >= n) goto out; i++; if (i % 3 == 0) goto again; for (int j = 0; j < 5; j++) { if (j == i % 5) goto next; s += j; } next: s += i; goto again; out: return s; }
static NI int computed(const u8* p, int x) { static void* const T[] = {&&halt, &&inc, &&dbl, &&neg, &&jz, &&loop}; int n = 0; goto *T[*p++]; inc: x++; goto *T[*p++]; dbl: x *= 2; goto *T[*p++]; neg: x = -x; goto *T[*p++]; jz: if (x == 0) p++; goto *T[*p++]; loop: if (++n < 6) p -= *p; else p++; goto *T[*p++]; halt: return x; }
static NI int nest(int n) { int r = 0; for (int i = 0; i < n; i++) { for (int j = i; j < n; j++) { if ((i ^ j) & 1) continue; for (int k = 0; ; k++) { if (k > j) break; if (k * k > i + 20) goto skip; r += k ^ j; } r *= 3; skip:; } if (r < 0) r = ~r; } return r; }
static NI u32 ack(u32 m, u32 n) { return m == 0 ? n + 1 : n == 0 ? ack(m - 1, 1) : ack(m - 1, ack(m, n - 1)); } static NI int tak(int x, int y, int z) { return y >= x ? z : tak(tak(x - 1, y, z), tak(y - 1, z, x), tak(z - 1, x, y)); }
static int odd(unsigned n); static int even(unsigned n) { return n == 0 ? 1 : odd(n - 1); } static int odd(unsigned n) { return n == 0 ? 0 : even(n - 1); }
static NI long tail(long n, long a, long b) { if (n == 0) return a; return tail(n - 1, b, (a + b) % 1000007); } static NI int gcd(int a, int b) { return b ? gcd(b, a % b) : a; }
static NI int comma(int x) { int y = (x++, x *= 2, x + 1); for (int i = 0, j = 10; i < j; i++, j--) y += i * j; return y; } static NI int dw(int n) { int c = 0; do { c++; if (n == 27) { n = 82; continue; } n = n & 1 ? 3 * n + 1 : n / 2; } while (n != 1 && c < 200); return c; }
static NI int cond(int a, int b) { return a > b ? a > 10 ? 1 : 2 : a < b ? b > 10 ? 3 : 4 : a == 0 ? 5 : 6; } static NI int lots(int a) { int x = a; if (a & 1) x += 3; if (a & 2) x ^= 9; if (a & 4) x -= 7; if (a & 8) x *= 5; if (a & 16) x = -x; if (a & 32) x |= 1; return x; }
static NI int inf(int n) { for (;;) { while (1) { if (--n < 0) return n; if (n % 7 == 3) break; } n -= 2; } } static NI int unreach(int x) { if (x > 5) return 1; else return 2; x++; return x; }
int main(void) {
  for (int i = 0; i < 8; i++) { h((u64)logic(i & 1, i & 2, i & 4)); h((u64)calls); } show("logic"); for (int i = 0; i < 30; i++) { h((u64)gotos(i)); h((u64)nest(i)); h((u64)comma(i)); h((u64)dw(i + 2)); h((u64)inf(i)); h((u64)unreach(i)); } show("loops");
  u8 p[] = {1, 2, 5, 3, 3, 4, 1, 2, 0, 0}; for (int i = -3; i < 3; i++) printf("%d ", computed(p, i)); puts(""); printf("%u %d %d %d %ld %d\n", ack(2, 7), tak(14, 8, 3), even(1001), odd(77777), tail(50000, 0, 1), gcd(1071, 462));
  for (int a = -2; a < 14; a += 2) for (int b = -2; b < 14; b += 3) h((u64)cond(a, b)); for (int i = 0; i < 64; i++) h((u64)lots(i)); show("cond"); return 0;
}
