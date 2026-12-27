#include <stdio.h>
#include <stdlib.h>
__attribute__((import_module("host"), import_name("add"))) int hadd(int a, double b);
__attribute__((import_name("log_it"))) void log_it(const char *p, int n, ...);
static int calls;
__attribute__((export_name("twice"))) int two(int x) { calls++; return 2 * x; }
__attribute__((export_name("total"))) static double total(double a, float b, signed char c) { return a + b + c + calls; }
int plain(int x) { return x + 100; }
int (*p)(int, double) = hadd;
__attribute__((constructor)) static void init(void) { calls = 10; }
#ifndef REACTOR
int main(void) { printf("%d %d\n", hadd(3, 4.5), p(5, 6)); log_it("hey", 3); return 0; }
#else
__attribute__((export_name("useit"))) int useit(void) { log_it("hey", 3); printf("in reactor\n"); fflush(stdout); return hadd(3, 4.5) + p(1, 2); }
#endif
