#include <stdio.h>
__attribute__((import_name("GetProcAddress"))) void *get_proc(void *m, const char *n);
__attribute__((import_name("GetModuleHandleA"))) void *get_module(const char *n);
__attribute__((import_module("ucrtbase.dll"), import_name("pow"))) double host_pow(double, double);
__attribute__((import_module("ucrtbase.dll"), import_name("qsort"))) void host_qsort(void *, unsigned long long, unsigned long long, void *);
__attribute__((import_module("KERNEL32.dll"), import_name("CreateThread"))) void *mk(void *, unsigned long long, void *, void *, unsigned, void *);
__attribute__((import_module("KERNEL32.dll"), import_name("WaitForSingleObject"))) unsigned wait_for(void *, unsigned);
__attribute__((import_module("KERNEL32.dll"), import_name("MulDiv"))) int muldiv(int, int, int);
static _Thread_local int tl = 7;
static int seen;
__attribute__((export_name("cmp"))) int cmp(const int *a, const int *b) { return (*a > *b) - (*a < *b); }
__attribute__((export_name("body"))) static unsigned body(void *p) { seen = tl + *(int *)p; tl = 1; return 0; }
__attribute__((export_name("many"))) double many(int a, double b, signed char c, float d, unsigned short e, double f, long long g, int h, int i, int j, float k)
{ return a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k * 11; }
__attribute__((import_module(SELF), import_name("many"))) double host_many(int, double, signed char, float, unsigned short, double, long long, int, int, int, float);
__attribute__((import_module(SELF), import_name("ten"))) float host_ten(float, float, float, float, float, double, double, double, double, float, double);
__attribute__((export_name("ten"))) float ten(float a, float b, float c, float d, float e, double f, double g, double h, double i, float j, double k)
{ return a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k * 11; }
__attribute__((dllexport)) int shown(int x) { return x + 1; }
int main(void) {
  void *m = get_module(0);
  int v[] = {5, -3, 9, 1};
  host_qsort(v, 4, 4, get_proc(m, "cmp"));
  printf("%d %d %d %d\n", v[0], v[1], v[2], v[3]);
  int five = 5;
  wait_for(mk(0, 0, get_proc(m, "body"), &five, 0, 0), -1);
  printf("%d %d %g %d\n", seen, tl, host_pow(2, 10), muldiv(-7, 6, 2));
  printf("%d %d %d %d\n", get_proc(m, "many") != 0, get_proc(m, "shown") != 0, 1, get_proc(m, "nope") != 0);
  // The program imports its own exports: arguments through both conventions.
  printf("%g %g\n", host_many(-1, 2, -3, 4, 65535, 6, -7, -8, 9, -10, 11), host_ten(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11));
  return 0;
}
