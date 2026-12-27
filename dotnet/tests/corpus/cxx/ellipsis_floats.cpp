// float becomes double in an ellipsis; _Float32, _Float64 and _Float16 stay what they are.
#include <cstdarg>
#include <cstdio>
#ifdef __clang__
using F32 = double; using F64 = double;      // Clang has no such types
#else
using F32 = _Float32; using F64 = _Float64;
#endif
template <class T> double get(int n, ...) { va_list a; va_start(a, n); double s = 0; while (n--) s = s * 10 + (double)va_arg(a, T); va_end(a); return s; }
int main()
{
    volatile F32 a = 1.5f; volatile F64 b = 2.5; volatile float c = 3.5f; volatile _Float16 d = 4.5f16;
    printf("%g %g %g %g %.2f\n", get<F32>(2, a, a), get<F64>(2, b, b), get<double>(2, c, c), get<_Float16>(2, d, d), c);
}
