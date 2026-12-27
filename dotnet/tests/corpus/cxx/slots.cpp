// Tables of virtual functions with slots that nothing calls, slots with one function, calls through pointers to members, and
// what is thrown through them.
#include <cstdio>
#include <memory>
#include <stdexcept>
#include <vector>
struct A {
  virtual ~A() { std::puts("~A"); }
  virtual int one() const { return 1; }
  virtual int two(int k) { return k * 2; }
  virtual int never() { std::puts("never"); return 0; }
  virtual int must() = 0;
};
struct B : A {
  int must() override { return 10; }
  int two(int k) override { if (k > 5) throw std::runtime_error("two"); return k * 3; }
  ~B() override { std::puts("~B"); }
};
struct C { virtual int c() { return 100; } virtual int d() { return 200; } virtual ~C() = default; };
struct D final : B, C {
  int must() override { return 11; }
  int c() override { return one() + 101; }
};
struct Q { virtual int f() noexcept(false) = 0; };
struct R : Q { int f() override { return 7; } };
int calm(Q& q) { try { return q.f(); } catch (...) { return -1; } }
struct V : virtual A { int must() override { return one() + 20; } };
struct W : V { int one() const override { return 2; } };
int main() {
  std::vector<std::unique_ptr<A>> v;
  v.push_back(std::make_unique<B>());
  v.push_back(std::make_unique<D>());
  v.push_back(std::make_unique<W>());
  for (auto& p : v) std::printf("%d %d %d\n", p->one(), p->must(), p->two(3));
  for (auto& p : v) try { std::printf("%d\n", p->two(6)); } catch (const std::exception& e) { std::printf("caught %s\n", e.what()); }
  D d;
  C* c = &d;
  int (C::*m)() = &C::d;
  std::printf("%d %d\n", c->c(), (c->*m)());
  int (A::*n)() = &A::must;
  std::printf("%d %d\n", (d.*n)(), (v[2].get()->*n)());
  std::printf("%s\n", dynamic_cast<D*>(v[1].get()) && !dynamic_cast<D*>(v[0].get()) ? "yes" : "no");
  R r;
  std::printf("%d\n", calm(r));
}
