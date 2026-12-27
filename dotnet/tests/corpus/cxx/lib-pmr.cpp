// <memory_resource>, allocators, and containers that use them.
#include <cstddef>
#include <iostream>
#include <list>
#include <map>
#include <memory>
#include <memory_resource>
#include <scoped_allocator>
#include <string>
#include <unordered_map>
#include <vector>
struct Counting : std::pmr::memory_resource {
    int news = 0, dels = 0; std::size_t live = 0; std::pmr::memory_resource* up = std::pmr::new_delete_resource();
    void* do_allocate(std::size_t n, std::size_t a) override { ++news; live += n; return up->allocate(n, a); }
    void do_deallocate(void* p, std::size_t n, std::size_t a) override { ++dels; live -= n; up->deallocate(p, n, a); }
    bool do_is_equal(const memory_resource& o) const noexcept override { return this == &o; }
};
template <class T> struct Arena { using value_type = T; static inline std::size_t used = 0; Arena() = default; template <class U> Arena(const Arena<U>&) {} T* allocate(std::size_t n) { used += n * sizeof(T); return static_cast<T*>(::operator new(n * sizeof(T))); } void deallocate(T* p, std::size_t) { ::operator delete(p); } bool operator==(const Arena&) const = default; };
struct Aware { using allocator_type = std::pmr::polymorphic_allocator<>; std::pmr::string s; Aware(allocator_type a = {}) : s("a string too long for the object itself", a) {} Aware(const Aware& o, allocator_type a) : s(o.s, a) {} Aware(Aware&& o, allocator_type a) : s(std::move(o.s), a) {} };
int main() {
    Counting c; { std::pmr::vector<int> v(&c); for (int i = 0; i < 100; i++) v.push_back(i); std::cout << v.size() << (c.news > 0) << (v.get_allocator().resource() == &c) << '\n'; std::pmr::vector<int> w(v, &c), x = v; std::cout << (w == v) << (x.get_allocator().resource() == std::pmr::get_default_resource()) << '\n'; }
    std::cout << (c.news == c.dels) << c.live << '\n';
    { std::pmr::vector<std::pmr::string> v(&c); v.emplace_back("short"); v.emplace_back("this one is longer than the small buffer"); v.resize(3); std::cout << (v[1].get_allocator().resource() == &c) << (v[2].get_allocator().resource() == &c) << '\n'; std::pmr::map<int, std::pmr::string> m(&c); m[1] = "x"; m.emplace(2, "y"); std::cout << (m[1].get_allocator() == v.get_allocator()) << m.size() << '\n'; std::pmr::vector<Aware> aw(&c); aw.emplace_back(); aw.push_back(aw[0]); std::cout << (aw[1].s.get_allocator().resource() == &c) << aw[1].s.size() << '\n'; }
    std::cout << (c.news == c.dels) << c.live << '\n'; int before = c.news;
    { char buf[1024]; std::pmr::monotonic_buffer_resource mono(buf, sizeof buf, &c); std::pmr::vector<int> v(&mono); v.reserve(10); std::cout << ((char*)v.data() >= buf && (char*)v.data() < buf + sizeof buf) << c.news - before; std::pmr::list<int> l(&mono); for (int i = 0; i < 200; i++) l.push_back(i); std::cout << (c.news > before) << l.size(); mono.release(); std::cout << (mono.upstream_resource() == &c) << '\n'; l.~list(); new (&l) std::pmr::list<int>(); v.~vector(); new (&v) std::pmr::vector<int>(); }
    { std::pmr::unsynchronized_pool_resource pool({.max_blocks_per_chunk = 16, .largest_required_pool_block = 256}, &c); std::pmr::unordered_map<int, std::pmr::string> um(&pool); for (int i = 0; i < 50; i++) um.emplace(i, std::to_string(i)); std::cout << um.size() << um.at(42) << (pool.options().largest_required_pool_block >= 256) << '\n'; std::pmr::synchronized_pool_resource sp(&c); void* p = sp.allocate(100, 32); std::cout << ((unsigned long)p % 32) << '\n'; sp.deallocate(p, 100, 32); }
    std::cout << (c.news == c.dels) << c.live << '\n'; try { (void)std::pmr::null_memory_resource()->allocate(1); } catch (const std::bad_alloc&) { std::cout << "bad_alloc\n"; }
    auto* old = std::pmr::set_default_resource(&c); { std::pmr::string s("another string that needs memory of its own"); std::cout << (s.get_allocator().resource() == &c) << '\n'; } std::pmr::set_default_resource(old); std::pmr::polymorphic_allocator<> pa(&c); int* q = pa.new_object<int>(5); std::cout << *q << '\n'; pa.delete_object(q); auto* bytes = pa.allocate_bytes(64); pa.deallocate_bytes(bytes, 64); int* arr = pa.allocate_object<int>(4); pa.deallocate_object(arr, 4); std::cout << c.live << '\n';
    { std::vector<int, Arena<int>> v{1, 2, 3}; std::list<int, Arena<int>> l{1}; std::map<int, int, std::less<>, Arena<std::pair<const int, int>>> m{{1, 2}}; std::basic_string<char, std::char_traits<char>, Arena<char>> s(100, 'x'); std::cout << (Arena<int>::used >= 12) << (Arena<char>::used >= 101) << v.size() + l.size() + m.size() + s.size() << '\n'; auto sp = std::allocate_shared<int>(Arena<int>(), 3); std::cout << *sp << '\n'; }
    using Str = std::basic_string<char, std::char_traits<char>, Arena<char>>; std::vector<Str, std::scoped_allocator_adaptor<Arena<Str>>> sv; sv.emplace_back("abc"); std::cout << sv[0] << sv.size() << '\n';
    using Tr = std::allocator_traits<Arena<int>>; Arena<int> a; int* p = Tr::allocate(a, 2); Tr::construct(a, p, 4); std::cout << *p << Tr::is_always_equal::value << Tr::propagate_on_container_move_assignment::value << (Tr::max_size(a) > 1000) << '\n'; Tr::destroy(a, p); Tr::deallocate(a, p, 2);
    alignas(16) char store[64]; void* at = store + 1; std::size_t room = 63; std::cout << (std::align(16, 8, at, room) == store + 16) << room << '\n'; int raw[4]; std::uninitialized_fill_n(raw, 4, 7); std::uninitialized_copy(raw, raw + 2, raw + 2); std::construct_at(raw, 1); std::destroy_at(raw); std::ranges::uninitialized_default_construct(raw, raw); std::cout << raw[3] << std::to_address(raw)[1] << '\n';
}
