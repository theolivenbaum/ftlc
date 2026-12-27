#include <stdio.h>
#include <stdlib.h>
#include <string.h>
static void end(int* p) { printf("end %d\n", *p); }
static void fr(char** p) { printf("free %s\n", *p); free(*p); }
__attribute__((constructor(200))) static void c2(void) { puts("c2"); }
__attribute__((constructor(101))) static void c1(void) { puts("c1"); }
__attribute__((constructor)) static void c3(void) { puts("c3"); }
__attribute__((destructor(101))) static void d1(void) { puts("d1"); }
__attribute__((destructor)) static void d3(void) { puts("d3"); }
extern int real_impl(int); int real_impl(int x) { return x + 1; }
extern int other(int) __attribute__((alias("real_impl")));
extern int missing(void) __attribute__((weak));
int maybe(void) __attribute__((weak)); int maybe(void) { return 5; }
typedef union { int* i; float* f; } U __attribute__((transparent_union));
static int tu(U u) { return *u.i; }
typedef int V4 __attribute__((mode(DI))); typedef unsigned Q __attribute__((mode(QI))); typedef float XF __attribute__((mode(XF)));
typedef int A16 __attribute__((aligned(16))); struct al { char c; A16 x; }; typedef int U1 __attribute__((aligned(1)));
struct un { char c; U1 x; } __attribute__((packed)); int data __attribute__((section("mydata"))) = 9; int comm __attribute__((common));
struct __attribute__((packed, aligned(4))) pk { char a; int b; short c; };
int renamed(void) __asm__("the_other_name"); int renamed(void) { return 77; }
static int loop(int n) { int s = 0; for (int i = 0; i < n; i++) { int z __attribute__((cleanup(end))) = i; if (i == 1) continue; if (i == 3) break; s += i; } return s; }
static int gt(void) { { int a __attribute__((cleanup(end))) = 50; goto out; } out: return 1; }
static char* ret(void) { char* p __attribute__((cleanup(fr))) = strdup("abc"); char* q __attribute__((cleanup(fr))) = strdup("def"); return p[0] == 'a' ? "yes" : "no"; }
int main(void) {
  int i = 4; float f = 1; printf("%d %d %d\n", other(1), !missing, maybe()); printf("%d %x\n", tu(&i), tu(&f));
  printf("%zu %zu %zu %zu %zu %zu\n", sizeof(V4), sizeof(Q), sizeof(struct al), _Alignof(struct al), sizeof(struct un), sizeof(struct pk));
  printf("%d %d %d\n", data, comm, renamed()); printf("%d\n", loop(6)); gt(); puts(ret());
  printf("%s\n", __func__); Q q = 255; q++; printf("%d\n", q);
}
