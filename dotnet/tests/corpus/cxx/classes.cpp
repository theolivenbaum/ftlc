#include <cstdio>
struct T { static int live; int id; T(int i = 0) : id(i) { live++; printf("+%d ", id); } T(const T& o) : id(o.id + 100) { live++; printf("c%d ", id); } T(T&& o) : id(o.id + 1000) { o.id = -1; live++; printf("m%d ", id); }
  T& operator=(const T& o) { id = o.id; printf("=%d ", id); return *this; } T& operator=(T&& o) { id = o.id; o.id = -2; printf("M%d ", id); return *this; } ~T() { live--; printf("-%d ", id); } };
int T::live = 0;
class V { int x_, y_; mutable int reads = 0; public: V(int x, int y) : x_{x}, y_{y} {} explicit V(int x) : V(x, x) {} int x() const { reads++; return x_; } int& y() { return y_; } int n() const { return reads; }
  friend V operator+(V a, const V& b) { return V(a.x_ + b.x_, a.y_ + b.y_); } V& operator+=(const V& o) { x_ += o.x_; y_ += o.y_; return *this; } V operator-() const { return {-x_, -y_}; }
  bool operator==(const V& o) const { return x_ == o.x_ && y_ == o.y_; } int operator[](int i) const { return i ? y_ : x_; } int operator()(int a, int b) const { return a * x_ + b * y_; } explicit operator bool() const { return x_ || y_; } operator int() const { return x_ * 1000 + y_; }
  V& operator++() { ++x_; return *this; } V operator++(int) { V t = *this; ++x_; return t; } static V zero() { return V(0, 0); } friend void show(const V&); };
void show(const V& v) { printf("(%d,%d) ", v.x_, v.y_); }
T make(int i) { return T(i); } T named(int i) { T t(i); t.id++; return t; } T cond(bool b) { T x(1), y(2); if (b) return x; return y; }
void byval(T t) { printf("[%d] ", t.id); } void byref(const T& t) { printf("(%d) ", t.id); }
struct M { T a, b{5}; int z = 3; M() : a(4) {} }; struct Arr { T t[2]; };
int main() {
  { T a(1); T b = a; T c = static_cast<T&&>(a); b = c; c = T(7); } printf("| %d\n", T::live);
  { T a = make(3); T b = named(4); T c = cond(true); T d = cond(false); } printf("| %d\n", T::live);
  { byval(make(1)); byval(T(2)); T x(3); byval(x); byref(x); byref(T(4)); byref(5); } printf("| %d\n", T::live);
  { M m; M n = m; Arr a{{T(1), 2}}; Arr b = a; } printf("| %d\n", T::live);
  { const T& r = make(8); printf("ref "); T* p = new T(9); delete p; T* q = new T[3]; delete[] q; } printf("| %d\n", T::live);
  V a(1, 2), b(3); show(a + b); show(-a); a += b; show(a); printf("%d %d %d\n", a == V(4, 5), a[0], a(1, 10)); a.y() = 50; show(a); show(a++); show(++a); if (a) printf("yes "); int i = a; printf("%d %d\n", i, a.x() + a.n()); show(V::zero()); printf("\n");
  for (int k = 0; k < 3; k++) { T t(k); if (k == 1) continue; printf("k%d ", k); } printf("\n");
  T arr[2] = {T(1), T(2)}; arr[0] = arr[1]; printf("%d\n", T::live); T(1), T(2); printf("\n"); (void)(T(5).id + T(6).id); printf("end\n");
}
