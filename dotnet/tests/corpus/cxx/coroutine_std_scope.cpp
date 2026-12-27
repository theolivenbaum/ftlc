// A program's own part of namespace std sees the program's global names; allocator_traits rebinds a plain allocator.
#include <coroutine>
#include <cstdio>
#include <memory>
int g_count = 0;
struct Base {
  std::suspend_never initial_suspend() const noexcept { return {}; }
  std::suspend_never final_suspend() const noexcept { return {}; }
  void return_void() noexcept {}
  void unhandled_exception() noexcept {}
};
template <class... T> struct std::coroutine_traits<void, T...> {
  struct own;
  using promise_type = own;
  struct own : Base {
    own() { g_count++; }
    void get_return_object() {}
  };
};
void f(int& x) { x++; co_return; }
template <class T> int size() { return sizeof(typename T::value_type); }
int main() {
  int x = 1;
  f(x); f(x);
  printf("%d %d\n", x, g_count);
  printf("%d %d\n", size<std::allocator_traits<std::allocator<int>>::rebind_alloc<double>>(), size<std::allocator_traits<std::allocator<void>>::rebind_alloc<char>>());
}
