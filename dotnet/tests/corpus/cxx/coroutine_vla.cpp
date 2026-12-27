// A variable-length array of a coroutine keeps its elements while others run, and is freed however its scope ends.
// GCC and Clang have none in coroutines: for them the arrays are vectors.
#include <coroutine>
#include <cstdio>
#include <exception>
#include <stdexcept>
#include <vector>

#ifdef __FTLC__
#define ARRAY(T, a, n) T a[n]
#define ROWS(a, n) long a[n][3]
#define ALIGNED(T, a, n, k) alignas(k) T a[n]
#define BYTES(a) sizeof(a)
#define OFF(p, k) (long)((unsigned long)(p) % k)
#else
#define ARRAY(T, a, n) std::vector<T> a(n)
struct Row { long v[3]; long& operator[](int i) { return v[i]; } };
#define ROWS(a, n) std::vector<Row> a(n)
#define ALIGNED(T, a, n, k) std::vector<T> a(n)
#define BYTES(a) a.size() * sizeof(a[0])
#define OFF(p, k) 0L
#endif

struct Task {
  struct promise_type {
    Task get_return_object() { return {std::coroutine_handle<promise_type>::from_promise(*this)}; }
    std::suspend_never initial_suspend() { return {}; }
    std::suspend_always final_suspend() noexcept { return {}; }
    std::suspend_always yield_value(long v) { last = v; return {}; }
    void return_void() {}
    void unhandled_exception() { last = -1; }
    long last = 0;
  };
  std::coroutine_handle<promise_type> h;
  Task(std::coroutine_handle<promise_type> c) : h(c) {}
  Task(const Task&) = delete;
  ~Task() { h.destroy(); }
  long next() { h.resume(); return h.promise().last; }
};

long sum(const int* a, int n) { long s = 0; for (int i = 0; i < n; i++) s += a[i]; return s; }

Task fill(int n, int k) {
  ARRAY(int, a, n);
  for (int i = 0; i < n; i++) { a[i] = i * k; co_yield a[i]; }
  co_yield sum(&a[0], n) + (long)BYTES(a);
}

Task nested(int n) {
  for (int r = 1; r <= n; r++) {
    ROWS(b, r);
    for (int i = 0; i < r; i++) for (int j = 0; j < 3; j++) b[i][j] = i * 10 + j;
    if (r == 2) continue;
    co_yield b[r - 1][2];
    ALIGNED(char, c, r * 5, 64);
    for (char& x : c) x = 1;
    co_yield OFF(&c[0], 64);
    int s = 0;
    for (char x : c) s += x;
    if (r == 4) break;
    co_yield s + b[r - 1][1];
  }
  co_yield 1000;
}

Task thrower(int n) {
  ARRAY(int, a, n);
  a[n - 1] = 5;
  try {
    ARRAY(int, b, n);
    b[0] = 6;
    co_yield a[n - 1];
    if (b[0] == 6) throw std::runtime_error("x");
  } catch (std::exception& e) { a[0] = e.what()[0]; }
  co_yield a[0] + a[n - 1];
  throw 1;
}

long plain(int n) {
  ARRAY(int, a, n);
  for (int i = 0; i < n; i++) a[i] = 100 + i;
  Task t = fill(n, 3);
  for (int i = 1; i < n; i++) t.next();
  return sum(&a[0], n) * 10000 + t.next();
}

int main() {
  Task a = fill(3, 1), b = fill(4, 10);
  for (int i = 0; i < 3; i++) { long x = a.next(), y = b.next(); std::printf("%ld %ld\n", x, y); }
  std::printf("%ld %ld\n", plain(20), b.next());
  {
    Task c = nested(5);
    for (long v = c.h.promise().last; v != 1000; v = c.next()) std::printf("n %ld\n", v);
  }
  Task d = thrower(7);
  std::printf("t %ld", d.h.promise().last);
  std::printf(" %ld", d.next());
  std::printf(" %ld\n", d.next());
  long total = 0;
  for (int i = 0; i < 20000; i++) { Task e = fill(1000, 1); total += e.next(); }     // destroyed while suspended
  std::printf("%ld\n", total);
}
