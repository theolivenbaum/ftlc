// A _Float16 or __bf16 that is not a constant, converted to a 128-bit integer or a long double, gave 0 or garbage.
int printf(const char *, ...);

__attribute__((noinline)) __int128 a(_Float16 x) { return x; }
__attribute__((noinline)) unsigned __int128 b(_Float16 x) { return x; }
__attribute__((noinline)) __int128 c(__bf16 x) { return x; }
__attribute__((noinline)) long double d(_Float16 x) { return x; }

int main(void) {
    volatile _Float16 v = 42.5f16, w = -65504.0f16;
    volatile __bf16 z = (__bf16)-170141183460469231731687303715884105728.0f;
    printf("%lld %lld\n", (long long)a(v), (long long)b(v));
    printf("%lld %lld\n", (long long)a(w), (long long)(a(w) >> 64));
    printf("%llx %llx\n", (unsigned long long)c(z), (unsigned long long)(c(z) >> 64));
    printf("%Lg %Lg\n", d(v), d(w));
}
