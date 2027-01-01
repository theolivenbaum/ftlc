#include <cmath>
#include <cstdio>
template <class T> void t(T n) { volatile T v = n; n = v; printf("%d %d %d %d %d %d ", std::isfinite(n), std::isinf(n), std::isnan(n), std::isnormal(n), std::signbit(n), std::fpclassify(n) == FP_NORMAL); printf("%d%d%d%d%d%d\n", std::isgreater(n, (T)1), std::isless(n, (T)1), std::isgreaterequal(n, (T)1), std::islessequal(n, (T)1), std::islessgreater(n, (T)1), std::isunordered(n, (T)1)); }
int main() { t(1.18e4932L); t(-1e-4940L); t(1.18e4932L * 10); t(3e-310); t(1e-40f); t(1.0L + 0x1p-60L); t(NAN); t((long double)-NAN); t(2); printf("%d %d\n", std::isgreater(1.0L + 0x1p-60L, 1.0), std::isless(1.0, 1.0L + 0x1p-60L)); }
