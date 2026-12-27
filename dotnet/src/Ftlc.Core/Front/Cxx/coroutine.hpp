// Coroutines, in place of the prelude's coroutine.hpp: there a coroutine's body is a lambda that is inlined into a
// template; here the front end makes a function of it (CxxCoroutine.cs), which IR/Coroutines.cs cuts at its suspensions.
//@section coroutine generator
template <class R> struct __ftl_coro_traits {};
template <class R> requires requires { typename R::promise_type; }
struct __ftl_coro_traits<R> { using promise_type = typename R::promise_type; };
template <class R, class... A> struct coroutine_traits : __ftl_coro_traits<R> {};

/// What every frame begins with; IR/Coroutines.cs knows where `state` and `cmd` are. After it: the promise, the copies of
/// the parameters, and the locals that live through a suspension.
struct __ftl_coro {
  int (*resume)(__ftl_coro*);          // runs it until it suspends (0), suspends with a question (1), or is over (2)
  void (*drop)(__ftl_coro*);           // destroys the promise and the parameters, frees the frame
  int state;                           // where to go on; 0: at the beginning; -1: nowhere, an exception left it
  char done, noop;
  char cmd;                            // for who is resumed: 0: go on; 1: destroy your locals; 2: await_suspend threw `aw`
  char begun;                          // the initial await_resume was called: exceptions are the promise's
  unsigned long size;
  __ftl_coro* (*ask)(__ftl_coro*);     // await_suspend, called when the coroutine is suspended: who runs next, or null
  void* aw;
};
template <class P> inline constexpr unsigned long __ftl_co_at = (sizeof(__ftl_coro) + alignof(P) - 1) / alignof(P) * alignof(P);

/// The elements of a variable-length array: on the heap, for the stack is another's after a suspension.
struct __ftl_co_vla {
  char *p, *all;
  __ftl_co_vla(unsigned long n, unsigned long align, bool zero) : all((char*)__builtin_malloc(n + align)) {
    if (!all) __builtin_trap();
    p = (char*)(((unsigned long)all + align - 1) & -align);
    if (zero) __builtin_memset(p, 0, n);
  }
  __ftl_co_vla(const __ftl_co_vla&) = delete;
  ~__ftl_co_vla() { __builtin_free(all); }
};

inline __ftl_coro* __ftl_co_step(__ftl_coro* h) {
  int r = h->resume(h);
  if (r == 1) return h->ask(h);
  if (r == 2) h->drop(h);
  return nullptr;
}
inline void __ftl_co_run(__ftl_coro* h) {
  while (h) h = __ftl_co_step(h);
}
/// Runs a new coroutine for its caller. What it throws before its body begins ends it.
inline void __ftl_co_start(__ftl_coro* h) {
  __ftl_coro* c = h;
  bool here = true;
  try {
    while (c) {
      c = __ftl_co_step(c);
      here = here && c == h;
    }
  } catch (...) {
    if (here && !h->begun) h->drop(h);
    throw;
  }
}
inline void __ftl_co_destroy(__ftl_coro* h) {
  if (h->noop) return;
  if (h->state != -1) {
    h->cmd = 1;
    h->resume(h);
  }
  h->drop(h);
}
/// In a coroutine that is resumed with a command: puts what unwinds it on its way.
[[gnu::noinline]] inline void __ftl_co_resumed(__ftl_coro* h) {
  if (h->cmd == 1) {
    __ftl_exc = (__ftl_exc_head*)1;
    return;
  }
  h->cmd = 0;
  exception_ptr e;
  e.__o = h->aw;
  rethrow_exception(e);
}

template <class P = void> struct coroutine_handle;
#define __FTL_CORO_HANDLE_OPS                                                                                          \
  constexpr void* address() const noexcept { return __p; }                                                             \
  static constexpr coroutine_handle from_address(void* a) noexcept { coroutine_handle h; h.__p = a; return h; }        \
  bool done() const noexcept { return ((__ftl_coro*)__p)->done != 0; }                                                 \
  constexpr explicit operator bool() const noexcept { return __p != nullptr; }                                         \
  void resume() const { __ftl_co_run((__ftl_coro*)__p); }                                                              \
  void operator()() const { __ftl_co_run((__ftl_coro*)__p); }                                                          \
  void destroy() const { __ftl_co_destroy((__ftl_coro*)__p); }
template <> struct coroutine_handle<void> {
  void* __p = nullptr;
  constexpr coroutine_handle() noexcept {}
  constexpr coroutine_handle(nullptr_t) noexcept {}
  coroutine_handle& operator=(nullptr_t) noexcept { __p = nullptr; return *this; }
  __FTL_CORO_HANDLE_OPS
};
template <class P> struct coroutine_handle {
  void* __p = nullptr;
  constexpr coroutine_handle() noexcept {}
  constexpr coroutine_handle(nullptr_t) noexcept {}
  coroutine_handle& operator=(nullptr_t) noexcept { __p = nullptr; return *this; }
  static coroutine_handle from_promise(P& pr) {
    coroutine_handle h;
    h.__p = (char*)__builtin_addressof(pr) - __ftl_co_at<remove_cv_t<P>>;
    return h;
  }
  P& promise() const { return *(P*)((char*)__p + __ftl_co_at<remove_cv_t<P>>); }
  constexpr operator coroutine_handle<>() const noexcept { return coroutine_handle<>::from_address(__p); }
  __FTL_CORO_HANDLE_OPS
};
constexpr bool operator==(coroutine_handle<> a, coroutine_handle<> b) noexcept { return a.address() == b.address(); }
constexpr strong_ordering operator<=>(coroutine_handle<> a, coroutine_handle<> b) noexcept {
  return (unsigned long)a.address() <=> (unsigned long)b.address();
}
template <class P> unsigned long __ftl_hash(const coroutine_handle<P>& h) { return (unsigned long)h.address(); }

struct noop_coroutine_promise {};
inline int __ftl_co_nothing(__ftl_coro*) { return 0; }
inline __ftl_coro __ftl_co_noop_frame = {.resume = &__ftl_co_nothing, .noop = 1};
inline noop_coroutine_promise __ftl_co_noop_promise;
template <> struct coroutine_handle<noop_coroutine_promise> {
  void* __p = &__ftl_co_noop_frame;
  constexpr operator coroutine_handle<>() const noexcept { return coroutine_handle<>::from_address(__p); }
  constexpr explicit operator bool() const noexcept { return true; }
  constexpr bool done() const noexcept { return false; }
  constexpr void operator()() const noexcept {}
  constexpr void resume() const noexcept {}
  constexpr void destroy() const noexcept {}
  noop_coroutine_promise& promise() const noexcept { return __ftl_co_noop_promise; }
  constexpr void* address() const noexcept { return __p; }
};
using noop_coroutine_handle = coroutine_handle<noop_coroutine_promise>;
inline noop_coroutine_handle noop_coroutine() noexcept { return {}; }

struct suspend_always {
  constexpr bool await_ready() const noexcept { return false; }
  constexpr void await_suspend(coroutine_handle<>) const noexcept {}
  constexpr void await_resume() const noexcept {}
};
struct suspend_never {
  constexpr bool await_ready() const noexcept { return true; }
  constexpr void await_suspend(coroutine_handle<>) const noexcept {}
  constexpr void await_resume() const noexcept {}
};

template <class T> inline constexpr bool __ftl_co_is_handle = false;
template <class P> inline constexpr bool __ftl_co_is_handle<coroutine_handle<P>> = true;
template <class P, class A> __ftl_coro* __ftl_co_call(__ftl_coro* f) {
  coroutine_handle<P> h = coroutine_handle<P>::from_address(f);
  A& a = *(A*)f->aw;
  using S = decltype(a.await_suspend(h));
  static_assert(is_void_v<S> || is_same_v<S, bool> || __ftl_co_is_handle<remove_cvref_t<S>>, "'await_suspend' must return 'void', 'bool' or a coroutine handle");
  try {
    if constexpr (is_void_v<S>) {
      a.await_suspend(h);
      return nullptr;
    } else if constexpr (is_same_v<S, bool>) {
      return a.await_suspend(h) ? nullptr : f;
    } else {
      return (__ftl_coro*)a.await_suspend(h).address();
    }
  } catch (...) {
    exception_ptr e = current_exception();
    f->aw = e.__o;
    e.__o = nullptr;
    f->cmd = 2;
    return f;
  }
}
/// Before a suspension: what to call when the coroutine has stopped.
template <class P, class A> void __ftl_co_want(__ftl_coro* h, P&, A& a) noexcept {
  h->ask = &__ftl_co_call<P, A>;
  h->aw = (void*)__builtin_addressof(a);
}

template <class P, class L> struct __ftl_co_frame {
  __ftl_coro h;
  alignas(P) unsigned char pr[sizeof(P)];
  alignas(L) unsigned char ps[sizeof(L)];
};
template <class P, class... A> void* __ftl_co_new(unsigned long n, unsigned long align, A&... a) {
  if constexpr (requires { P::operator new(n, a...); }) return P::operator new(n, a...);
  else if constexpr (requires { P::operator new(n); }) return P::operator new(n);
  else if constexpr (requires { &P::operator new; }) static_assert(false, "no 'operator new' of the promise type takes a size, with or without the coroutine's parameters");
  else if constexpr (requires { P::get_return_object_on_allocation_failure(); }) return ::operator new(n, nothrow);
  else if (align > 16) return ::operator new(n, (align_val_t)align);
  else return ::operator new(n);
}
template <class P> void __ftl_co_delete(void* p, unsigned long n, unsigned long align) {
  if constexpr (requires { P::operator delete(p, n); }) P::operator delete(p, n);
  else if constexpr (requires { P::operator delete(p); }) P::operator delete(p);
  else if constexpr (requires { P::operator new(n); } || requires { P::get_return_object_on_allocation_failure(); }) ::operator delete(p, n);
  else if (align > 16) ::operator delete(p, n, (align_val_t)align);
  else ::operator delete(p, n);
}
/// A frame being made, or being destroyed: `stage` tells how much of it there is.
template <class P, class L> struct __ftl_co_maker {
  __ftl_co_frame<P, L>* f;
  unsigned long n;
  int stage;
  ~__ftl_co_maker() {
    if (!f) return;
    struct last {
      void* p;
      unsigned long n;
      ~last() { __ftl_co_delete<P>(p, n, alignof(__ftl_co_frame<P, L>)); }
    } l{f, n};
    if (stage > 1) ((P*)f->pr)->~P();
    if (stage > 0) ((L*)f->ps)->~L();
  }
};
/// Runs the coroutine when the returned object, which cannot be moved, is made.
template <class M> struct __ftl_co_starter {
  M& g;
  int flying = uncaught_exceptions();
  ~__ftl_co_starter() noexcept(false) {
    if (uncaught_exceptions() > flying) return;
    __ftl_coro* h = &g.f->h;
    g.f = nullptr;
    __ftl_co_start(h);
  }
};
template <class P, class L> void __ftl_co_drop(__ftl_coro* h) {
  __ftl_co_maker<P, L> m{(__ftl_co_frame<P, L>*)h, h->size, 2};
}
template <class R, class... A> using __ftl_co_promise = typename coroutine_traits<R, A...>::promise_type;

// The bodies of these are never compiled as they stand: CxxCoroutine.cs reads them in the scope of each coroutine, where
// __P is its promise type, __R what it returns, __L the class of its parameters' copies; the packs __T and __i are the
// types and the originals of those, __a the original object and parameters, __c the object and the copies.
template <class> void __ftl_co_ramp_text() {
  using __F = __ftl_co_frame<__P, __L>;
  unsigned long __n = __builtin_ftl_co_size(sizeof(__F));
  void* __m = __ftl_co_new<__P>(__n, alignof(__F), __a...);
  if constexpr (requires { __P::get_return_object_on_allocation_failure(); })
    if (!__m) return __P::get_return_object_on_allocation_failure();
  __F* __f = (__F*)__m;
  __ftl_co_maker<__P, __L> __g{__f, __n, 0};
  ::new ((void*)__f->ps) __L{static_cast<__T&&>(__i)...};
  __g.stage = 1;
  if constexpr (sizeof...(__c) != 0 && !std::is_aggregate_v<__P> && requires { ::new ((void*)__f->pr) __P(__c...); }) ::new ((void*)__f->pr) __P(__c...);
  else ::new ((void*)__f->pr) __P;
  __g.stage = 2;
  __f->h = {__builtin_ftl_co_actor(), &__ftl_co_drop<__P, __L>, 0, 0, 0, 0, 0, __n, nullptr, nullptr};
}
template <class> void __ftl_co_ramp_void() {
  ((__P*)__f->pr)->get_return_object();
  __g.f = nullptr;
  __ftl_co_start(&__f->h);
}
template <class> void __ftl_co_ramp_none() {
  ((__P*)__f->pr)->get_return_object();
  __g.f = nullptr;
  __ftl_co_start(&__f->h);
  return __R();
}
template <class> void __ftl_co_ramp_same() {
  __R __r = ((__P*)__f->pr)->get_return_object();
  __g.f = nullptr;
  __ftl_co_start(&__f->h);
  return __r;
}
template <class> void __ftl_co_ramp_other() {
  auto&& __r = ((__P*)__f->pr)->get_return_object();
  __g.f = nullptr;
  __ftl_co_start(&__f->h);
  return static_cast<decltype(__r)&&>(__r);
}
template <class> void __ftl_co_ramp_fixed() {
  __ftl_co_starter<__ftl_co_maker<__P, __L>> __s{__g};
  return ((__P*)__f->pr)->get_return_object();
}
template <class> void __ftl_co_actor_text() {
  try {
    __builtin_ftl_co_initial(__p.initial_suspend());
    __builtin_ftl_co_body();
    if constexpr (requires { __p.return_void(); }) __p.return_void();
  } catch (...) {
    __h->state = -1;
    if (!__h->begun) throw;
    __h->done = 1;
    __p.unhandled_exception();
  }
__ftl_co_end:;
  __h->state = -1;
  __h->done = 1;
  __builtin_ftl_co_final(__p.final_suspend());
}
//@section generator
template <class R, class A = allocator<byte>> struct __ranges_elements_of {
  R range;
  [[no_unique_address]] A allocator;
};
template <class R, class A = allocator<byte>> __ranges_elements_of(R&&, A = A()) -> __ranges_elements_of<R&&, A>;
template <class Y> struct __ftl_gen_base {
  remove_reference_t<Y>* __cur = nullptr;
  __ftl_gen_base *__root = this, *__leaf = this, *__parent = nullptr;
  exception_ptr __exc;
  void __advance() {
    for (;;) {
      __ftl_gen_base* l = __leaf;
      coroutine_handle<> h = coroutine_handle<>::from_address((char*)l - __ftl_co_at<__ftl_gen_base>);
      try {
        h.resume();
      } catch (...) {
        if (l == this) throw;
        l->__parent->__exc = current_exception();
        __leaf = l->__parent;
        continue;
      }
      if (__leaf != l) continue;
      if (l == this || !h.done()) return;
      __leaf = l->__parent;
    }
  }
};
template <class T, class V = void, class Al = void> class generator {
  template <class, class, class> friend class generator;
 public:
  using value_type = conditional_t<is_void_v<V>, remove_cvref_t<T>, V>;
  using reference = conditional_t<is_void_v<V>, T&&, T>;
  using yielded = conditional_t<is_reference_v<reference>, reference, const reference&>;
  using __ftl_single_pass = void;
  struct promise_type : __ftl_gen_base<yielded> {
    generator get_return_object() { return generator(coroutine_handle<promise_type>::from_promise(*this)); }
    suspend_always initial_suspend() const noexcept { return {}; }
    suspend_always final_suspend() const noexcept { return {}; }
    suspend_always yield_value(yielded v) noexcept {
      this->__root->__cur = (remove_reference_t<yielded>*)&v;
      return {};
    }
    struct __copy_awaiter {
      remove_cvref_t<yielded> __v;
      promise_type* __p;
      bool await_ready() const noexcept { return false; }
      void await_suspend(coroutine_handle<>) noexcept { __p->__root->__cur = (remove_reference_t<yielded>*)&__v; }
      void await_resume() const noexcept {}
    };
    __copy_awaiter yield_value(const remove_reference_t<yielded>& v)
      requires(is_rvalue_reference_v<yielded> && constructible_from<remove_cvref_t<yielded>, const remove_reference_t<yielded>&>) {
      return __copy_awaiter{v, this};
    }
    template <class G> struct __nest_awaiter {
      G __g;
      __ftl_gen_base<yielded>* __p;
      bool await_ready() const noexcept { return !__g.__h; }
      void await_suspend(coroutine_handle<>) noexcept {
        __ftl_gen_base<yielded>& c = __g.__h.promise();
        c.__parent = __p;
        c.__root = __p->__root;
        __p->__root->__leaf = &c;
      }
      void await_resume() {
        exception_ptr e = __p->__exc;
        __p->__exc = nullptr;
        if (e) rethrow_exception(e);
      }
    };
    template <class T2, class V2, class A2, class Al> requires is_same_v<typename generator<T2, V2, A2>::yielded, yielded>
    __nest_awaiter<generator<T2, V2, A2>> yield_value(__ranges_elements_of<generator<T2, V2, A2>&&, Al> e) noexcept {
      return {static_cast<generator<T2, V2, A2>&&>(e.range), this};
    }
    template <class R, class Al> auto yield_value(__ranges_elements_of<R, Al> e) {
      auto nested = [](auto i, auto s) -> generator<yielded> {
        for (; i != s; ++i) co_yield static_cast<yielded>(*i);
      };
      auto&& r = static_cast<R&&>(e.range);
      return this->yield_value(__ranges_elements_of<generator<yielded>&&>{nested(__ranges_begin(r), __ranges_end(r))});
    }
    void return_void() const noexcept {}
    void unhandled_exception() { throw; }
    template <class B> struct __tail {
      void (*del)(void*, size_t);
      B b;
    };
    static size_t __at(size_t n) { return (n + 15) / 16 * 16; }
    template <class B> static size_t __blocks(size_t n) { return (__at(n) + sizeof(__tail<B>) + sizeof(max_align_t) - 1) / sizeof(max_align_t); }
    template <class B> static void __free(void* p, size_t n) {
      __tail<B>* t = (__tail<B>*)((char*)p + __at(n));
      B b(static_cast<B&&>(t->b));
      t->~__tail<B>();
      allocator_traits<B>::deallocate(b, (max_align_t*)p, __blocks<B>(n));
    }
    template <class A> static void* __alloc(size_t n, const A& a) {
      using B = typename allocator_traits<conditional_t<is_void_v<Al>, A, Al>>::template rebind_alloc<max_align_t>;
      B b(a);
      char* p = (char*)allocator_traits<B>::allocate(b, __blocks<B>(n));
      new (p + __at(n)) __tail<B>{&__free<B>, static_cast<B&&>(b)};
      return p;
    }
    static void* operator new(size_t n) requires(is_void_v<Al> || is_default_constructible_v<Al>) {
      return __alloc(n, conditional_t<is_void_v<Al>, allocator<void>, Al>());
    }
    template <class A, class... R> static void* operator new(size_t n, allocator_arg_t, const A& a, const R&...) {
      return __alloc(n, a);
    }
    template <class O, class A, class... R>
    static void* operator new(size_t n, const O&, allocator_arg_t, const A& a, const R&...) {
      return __alloc(n, a);
    }
    static void operator delete(void* p, size_t n) { (*(void (**)(void*, size_t))((char*)p + __at(n)))(p, n); }
  };
  struct iterator {
    coroutine_handle<promise_type> __h;
    using iterator_concept = input_iterator_tag;
    using value_type = generator::value_type;
    using difference_type = ptrdiff_t;
    reference operator*() const { return static_cast<reference>(*__h.promise().__cur); }
    iterator& operator++() {
      __h.promise().__advance();
      return *this;
    }
    void operator++(int) { __h.promise().__advance(); }
    bool operator==(default_sentinel_t) const { return !__h || __h.done(); }
  };
  explicit generator(coroutine_handle<promise_type> h) : __h(h) {}
  generator(const generator&) = delete;
  generator(generator&& o) noexcept : __h(o.__h) { o.__h = nullptr; }
  generator& operator=(generator o) noexcept {
    std::swap(__h, o.__h);
    return *this;
  }
  ~generator() {
    if (__h) __h.destroy();
  }
  iterator begin() {
    __h.promise().__advance();
    return iterator{__h};
  }
  default_sentinel_t end() const noexcept { return {}; }
 private:
  coroutine_handle<promise_type> __h;
};
