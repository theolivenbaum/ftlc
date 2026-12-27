// Threads: every primitive of <thread>, <mutex>, <condition_variable>, <future>, <atomic>, <barrier>, <latch>, <semaphore>, <stop_token>.
#include <atomic>
#include <barrier>
#include <chrono>
#include <condition_variable>
#include <future>
#include <iostream>
#include <latch>
#include <memory>
#include <mutex>
#include <numeric>
#include <optional>
#include <queue>
#include <semaphore>
#include <shared_mutex>
#include <stop_token>
#include <string>
#include <thread>
#include <vector>
using namespace std::chrono_literals;
template <class T> class Channel { std::queue<T> q; std::mutex m; std::condition_variable cv; bool closed = false; public: void put(T t) { { std::lock_guard g(m); q.push(std::move(t)); } cv.notify_one(); } void close() { { std::scoped_lock g(m); closed = true; } cv.notify_all(); } std::optional<T> get() { std::unique_lock l(m); cv.wait(l, [&] { return !q.empty() || closed; }); if (q.empty()) return {}; T t = std::move(q.front()); q.pop(); return t; } };
struct Pt { int x, y; bool operator==(const Pt&) const = default; };
int main() {
    { std::atomic<long> n = 0; long plain = 0; std::mutex m; std::vector<std::thread> ts; for (int i = 0; i < 4; i++) ts.emplace_back([&, i] { for (int k = 0; k < 1000; k++) { n += i; std::lock_guard g(m); plain += i; } }); for (auto& t : ts) t.join(); std::cout << n << ' ' << plain << '\n'; }
    { Channel<std::string> c; std::jthread p([&] { for (int i = 0; i < 5; i++) c.put(std::to_string(i)); c.close(); }); std::string all; while (auto s = c.get()) all += *s; std::cout << all << '\n'; }
    { auto f = std::async(std::launch::async, [](int a, int b) { return a * b; }, 6, 7); auto d = std::async(std::launch::deferred, [] { return std::string("lazy"); }); std::cout << f.get() << ' ' << (d.wait_for(0s) == std::future_status::deferred) << d.get() << '\n'; auto e = std::async(std::launch::async, []() -> int { throw std::runtime_error("inside"); }); try { e.get(); } catch (const std::exception& x) { std::cout << x.what() << '\n'; } }
    { std::promise<int> p; auto f = p.get_future(); std::thread t([&] { std::this_thread::sleep_for(5ms); p.set_value(3); }); std::cout << (f.wait_for(1ns) == std::future_status::timeout) << f.get() << f.valid() << '\n'; t.join(); std::promise<void> q; std::shared_future<void> s = q.get_future().share(), s2 = s; q.set_value(); s.get(); s2.wait(); try { q.set_value(); } catch (const std::future_error& e) { std::cout << (e.code() == std::future_errc::promise_already_satisfied) << '\n'; } std::future<int> br; { std::promise<int> dead; br = dead.get_future(); } try { br.get(); } catch (const std::future_error& e) { std::cout << (e.code() == std::future_errc::broken_promise) << '\n'; } }
    { std::packaged_task<int(int)> t([](int x) { return x + 1; }); auto f = t.get_future(); std::thread(std::move(t), 9).join(); std::cout << f.get() << '\n'; std::promise<int&> pr; int k = 5; pr.set_value(k); pr.get_future().get() = 6; std::cout << k << '\n'; }
    { std::barrier b(3, [n = 0]() mutable noexcept { ++n; }); std::latch l(3); std::atomic<int> sum{0}; { std::vector<std::jthread> v; for (int i = 0; i < 3; i++) v.emplace_back([&, i] { for (int r = 0; r < 10; r++) { sum += i; b.arrive_and_wait(); } l.count_down(); }); l.wait(); } std::cout << sum << l.try_wait() << '\n'; }
    { std::counting_semaphore<4> s(2); std::cout << s.try_acquire() << s.try_acquire() << s.try_acquire() << s.try_acquire_for(1ms) << s.max(); s.release(2); s.acquire(); std::binary_semaphore b(0); std::jthread t([&] { b.release(); }); b.acquire(); std::cout << " bin\n"; }
    { std::jthread t([](std::stop_token st) { while (!st.stop_requested()) std::this_thread::yield(); }); std::cout << t.joinable() << t.request_stop() << t.get_stop_token().stop_requested(); t.join(); std::cout << t.joinable() << '\n'; std::stop_source src; int hits = 0; std::stop_callback cb(src.get_token(), [&] { ++hits; }); { std::stop_callback gone(src.get_token(), [&] { hits += 10; }); } src.request_stop(); std::stop_callback late(src.get_token(), [&] { hits += 100; }); std::cout << hits << src.stop_possible() << src.request_stop() << '\n';
      std::mutex m; std::condition_variable_any cv; std::jthread w([&](std::stop_token st) { std::unique_lock l(m); bool r = cv.wait(l, st, [] { return false; }); std::cout << "stopped " << r << '\n'; }); }
    { std::shared_mutex m; std::shared_lock a(m), b(m); std::cout << m.try_lock() << a.owns_lock(); a.unlock(); b.unlock(); std::unique_lock w(m); std::cout << m.try_lock_shared() << '\n'; std::recursive_mutex r; std::lock_guard g(r); std::lock_guard h(r); std::timed_mutex t; std::unique_lock tl(t, 1ms); std::jthread([&] { std::cout << t.try_lock_for(1ms) << '\n'; }); std::mutex x, y; { std::scoped_lock both(x, y); } std::lock(x, y); std::lock_guard ax(x, std::adopt_lock); std::unique_lock ay(y, std::adopt_lock); std::unique_lock df(m, std::defer_lock); std::cout << df.owns_lock() << std::try_lock(ay.mutex()[0], x) << '\n'; }
    { static std::once_flag once; int n = 0; for (int i = 0; i < 3; i++) std::call_once(once, [&] { ++n; }); std::cout << n << '\n'; static thread_local int tl = 1; std::thread([&] { tl = 50; n = tl; }).join(); std::cout << tl << n << '\n'; std::cout << (std::this_thread::get_id() != std::thread::id()) << (std::thread::hardware_concurrency() > 0) << '\n'; }
    { std::atomic<int> a(5); int e = 4; std::cout << a.compare_exchange_strong(e, 9) << e << a.compare_exchange_strong(e, 9) << a.load(std::memory_order_acquire) << a.exchange(2) << a.fetch_add(3) << a.fetch_sub(1) << a.fetch_or(8) << a.fetch_and(12) << a.fetch_xor(1) << ++a << a-- << a.is_lock_free() << std::atomic<int>::is_always_lock_free << '\n'; std::atomic<Pt> p(Pt{1, 2}); Pt q{1, 2}; std::cout << p.compare_exchange_weak(q, Pt{3, 4}) << p.load().y << '\n'; std::atomic<double> d(1.5); d += 2; std::cout << d << '\n'; int arr[3]{1, 2, 3}; std::atomic<int*> ap(arr); std::cout << *++ap << *(ap += 1) << '\n'; int raw = 1; std::atomic_ref<int> r(raw); r.fetch_add(4); std::cout << raw << '\n'; std::atomic_flag f; std::cout << f.test_and_set() << f.test(); f.clear(); std::cout << f.test() << '\n'; std::atomic<std::shared_ptr<int>> sp(std::make_shared<int>(8)); auto o = sp.exchange(std::make_shared<int>(9)); std::cout << *o << *sp.load() << '\n'; std::atomic_store(&a, 3); std::cout << std::atomic_load(&a) << std::atomic_fetch_add(&a, 1) << a << '\n';
      std::atomic<int> w(0); std::jthread t([&] { w = 1; w.notify_all(); }); w.wait(0); std::cout << w << '\n'; std::atomic_thread_fence(std::memory_order_seq_cst); std::atomic_signal_fence(std::memory_order_seq_cst); }
}
