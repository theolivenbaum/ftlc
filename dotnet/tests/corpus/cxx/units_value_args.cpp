// Instances that differ only in the value of a template argument, in a program of more files than one.
#include <cstdio>
#include "units_value_args.h"
int g1 = 1, g2 = 2; static int s1 = 3, s2 = 4;
int main() { printf("%d %d %d %d %d %d %g %g %d %d %d %d %d\n", f<S<2>{"a"}>(), f<S<2>{"b"}>(), at<&g1>(), at<&g2>(), at<&s1>(), at<&s2>(), d<1.5>(), d<2.5>(), call<[] { return 5; }>(), call<[] { return 6; }>(), rr<R{&g1, 1}>(), rr<R{&g2, 1}>(), other()); }
