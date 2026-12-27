#include <cmath>
#include <cstdio>
int main(int c, char**) { printf("%g\n", std::pow(2, 10 * c)); fflush(stdout);printf("%g\n", std::fabs(2.0 * c));fflush(stdout); printf("%g\n", std::sqrt(2.0 * c)); printf("%g %g %g\n", std::sqrt(2), sqrt(3.f), std::abs(-3.5)); }
