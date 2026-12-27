// What the C# port gives the C++ library: the parts that the reference compiler builds in. Read before the
// library's own files. A line "//@replace NAME..." drops the library's declarations of those names.
//@section-c *
void* operator new(unsigned long n) { return ::std::__ftl_new_or_throw(n); }
void* operator new[](unsigned long n) { return ::operator new(n); }
void* operator new(unsigned long n, ::std::align_val_t a) { return ::std::__ftl_new_handled(n, (unsigned long)a, false); }
void* operator new[](unsigned long n, ::std::align_val_t a) { return ::operator new(n, a); }
void* operator new(unsigned long n, const ::std::nothrow_t&) noexcept { return ::std::__ftl_new_nothrow_via(&::std::__ftl_op_new, n); }
void* operator new[](unsigned long n, const ::std::nothrow_t&) noexcept { return ::std::__ftl_new_nothrow_via(&::std::__ftl_op_new_array, n); }
void* operator new(unsigned long n, ::std::align_val_t a, const ::std::nothrow_t&) noexcept { return ::std::__ftl_new_handled(n, (unsigned long)a, true); }
void* operator new[](unsigned long n, ::std::align_val_t a, const ::std::nothrow_t&) noexcept { return ::std::__ftl_new_handled(n, (unsigned long)a, true); }
[[nodiscard]] inline constexpr void* operator new(unsigned long, void* p) noexcept { return p; }
[[nodiscard]] inline constexpr void* operator new[](unsigned long, void* p) noexcept { return p; }
void operator delete(void* p) noexcept { free(p); }
void operator delete[](void* p) noexcept { ::operator delete(p); }
void operator delete(void* p, unsigned long) noexcept { ::operator delete(p); }
void operator delete[](void* p, unsigned long) noexcept { ::operator delete[](p); }
void operator delete(void* p, ::std::align_val_t) noexcept { free(p); }
void operator delete[](void* p, ::std::align_val_t a) noexcept { ::operator delete(p, a); }
void operator delete(void* p, unsigned long, ::std::align_val_t a) noexcept { ::operator delete(p, a); }
void operator delete[](void* p, unsigned long, ::std::align_val_t a) noexcept { ::operator delete[](p, a); }
void operator delete(void* p, const ::std::nothrow_t&) noexcept { ::operator delete(p); }
void operator delete[](void* p, const ::std::nothrow_t&) noexcept { ::operator delete[](p); }
void operator delete(void* p, ::std::align_val_t a, const ::std::nothrow_t&) noexcept { ::operator delete(p, a); }
void operator delete[](void* p, ::std::align_val_t a, const ::std::nothrow_t&) noexcept { ::operator delete[](p, a); }
inline constexpr void operator delete(void*, void*) noexcept {}
inline constexpr void operator delete[](void*, void*) noexcept {}
//@section *
struct __ftl_tls_node { void (*f)(); __ftl_tls_node* next; };
inline thread_local __ftl_tls_node* __ftl_tls_list = nullptr;
inline thread_local bool __ftl_tls_known = false;
inline void __ftl_tls_run() noexcept {
  while (__ftl_tls_node* n = __ftl_tls_list) {
    __ftl_tls_list = n->next;
    void (*f)() = n->f;
    free(n);
    f();
  }
}
extern "C" int __ftl_gettid(void);
extern "C" int getpid(void);

// Destructors of static objects: in a list of their own, so that a program without atexit() needs no memory for them.
// Each knows how many functions of atexit() were there before it.
struct __ftl_drop { void (*f)(); __ftl_drop* next; int before; };
extern "C" struct __ftl_exit_rec { void (*f)(void); long seq; };
extern "C" __ftl_exit_rec* __ftl_atexit_recs;
extern "C" int __ftl_atexit_n;
extern "C" int __ftl_threaded;
extern "C" void (*__ftl_statics_hook)(void);
extern "C" void __ftl_mutex_lock(int*);
extern "C" void __ftl_mutex_unlock(int*);
inline __ftl_drop* __ftl_drops;
inline int __ftl_drops_mu;
inline void __ftl_run_drops() {
  for (;;) {
    __ftl_drop* d = __ftl_drops;
    if (__ftl_atexit_n && (!d || __ftl_atexit_n > d->before)) { __ftl_atexit_recs[--__ftl_atexit_n].f(); continue; }
    if (!d) return;
    __ftl_drops = d->next;
    d->f();
  }
}
inline void __ftl_drop_at_exit(__ftl_drop* d, void (*f)()) noexcept {
  bool locked = __builtin_ftl_threads_used() && __ftl_threaded;
  if (locked) __ftl_mutex_lock(&__ftl_drops_mu);
  d->f = f, d->before = __ftl_atexit_n, d->next = __ftl_drops, __ftl_drops = d;
  __ftl_statics_hook = __ftl_run_drops;
  if (locked) __ftl_mutex_unlock(&__ftl_drops_mu);
}
inline void __ftl_tls_atexit(void (*f)()) noexcept {
  __ftl_tls_node* n = (__ftl_tls_node*)malloc(sizeof(__ftl_tls_node));
  n->f = f, n->next = __ftl_tls_list, __ftl_tls_list = n;
  if (!__ftl_tls_known) {
    __ftl_tls_known = true;
    if (__ftl_gettid() == getpid()) atexit(__ftl_tls_run);
  }
}
using size_t = unsigned long;
using ptrdiff_t = long;
using nullptr_t = decltype(nullptr);
inline void* __ftl_op_new(unsigned long n) { return ::operator new(n); }
inline void* __ftl_op_new_array(unsigned long n) { return ::operator new[](n); }

// ---- type information: { name, kind, count, { type, offset, flags }... } ----
// Kind 1: a class with its direct bases. Flag 1: public; 2: virtual, and the offset is that of the pointer to it.
// Kind 2: a pointer, whose only entry has the qualifiers of what it points to as flags. 3: nullptr_t.

struct __ftl_ti {
  const char* name;
  long kind, count;
  struct entry {
    const __ftl_ti* type;
    long offset, flags;
  } e[1];
};
[[noreturn]] void __ftl_pure_virtual() {
  __ftl_terminate_msg("pure virtual method called", nullptr);
  abort();
}
/// A part of an object: known by its place in the closest virtual base around it, also when there is no object.
struct __ftl_part {
  const __ftl_ti* in;
  long off;
  char* at;
  __ftl_part base(const __ftl_ti::entry& e) const {
    if (e.flags & 2) return {e.type, 0, at ? *(char**)(at + e.offset) : nullptr};
    return {in, off + e.offset, at ? at + e.offset : nullptr};
  }
};
struct __ftl_parts {
  __ftl_part one;
  int count;
  bool open;
  void add(const __ftl_part& p, bool pub) {
    if (count && one.in == p.in && one.off == p.off) { open |= pub; return; }
    if (!count) open = pub;
    one = p;
    count++;
  }
};
/// The parts of type `to`, if `p` is given those at that address.
void __ftl_find_parts(const __ftl_ti* t, const __ftl_part& s, bool pub, const __ftl_ti* to, const char* p, __ftl_parts& r) {
  if (t == to) { if (!p || s.at == p) r.add(s, pub); return; }
  if (t->kind == 1) for (long i = 0; i < t->count; i++) __ftl_find_parts(t->e[i].type, s.base(t->e[i]), pub && (t->e[i].flags & 1), to, p, r);
}
/// The parts of type `to` that have the `from` at `p` as a public base.
void __ftl_find_around(const __ftl_ti* t, const __ftl_part& s, const __ftl_ti* to, const __ftl_ti* from, const char* p, __ftl_parts& r) {
  if (t == to) {
    __ftl_parts in = {};
    __ftl_find_parts(t, s, true, from, p, in);
    if (in.count && in.open) r.add(s, true);
    return;
  }
  for (long i = 0; i < t->count; i++) __ftl_find_around(t->e[i].type, s.base(t->e[i]), to, from, p, r);
}
/// The object of type `to` that `p`, a `from`, is part of; or null.
void* __ftl_dyncast(void* p, const void* from, const void* to) {
  if (!p) return nullptr;
  const long* vt = *(const long**)p;
  const __ftl_ti *t = (const __ftl_ti*)vt[-1], *f = (const __ftl_ti*)from, *want = (const __ftl_ti*)to;
  __ftl_part top = {nullptr, 0, (char*)p + vt[-2]};
  // Down to a class that has this part as its base, else across to the only base of that type.
  __ftl_parts down = {};
  __ftl_find_around(t, top, want, f, (char*)p, down);
  if (down.count) return down.count == 1 ? down.one.at : nullptr;
  __ftl_parts here = {}, across = {};
  __ftl_find_parts(t, top, true, f, (char*)p, here);
  __ftl_find_parts(t, top, true, want, nullptr, across);
  return here.open && across.count == 1 && across.open ? across.one.at : nullptr;
}
void* __ftl_dyncast_ref(void* p, const void* from, const void* to) {
  void* r = __ftl_dyncast(p, from, to);
  if (!r) throw bad_cast();
  return r;
}

// ---- the comparison categories ----

struct __ftl_zero_lit { consteval __ftl_zero_lit(__ftl_zero_lit*) noexcept {} };
class partial_ordering {
 public:
  signed char __v;
  static const partial_ordering less;
  static const partial_ordering equivalent;
  static const partial_ordering greater;
  static const partial_ordering unordered;
  friend constexpr bool operator==(partial_ordering a, partial_ordering b) noexcept { return a.__v == b.__v; }
  friend constexpr bool operator==(partial_ordering a, __ftl_zero_lit) noexcept { return a.__v == 0; }
  friend constexpr bool operator<(partial_ordering a, __ftl_zero_lit) noexcept { return a.__v < 0; }
  friend constexpr bool operator<(__ftl_zero_lit, partial_ordering b) noexcept { return 0 < b.__v && b.__v != 2; }
  friend constexpr bool operator>(partial_ordering a, __ftl_zero_lit) noexcept { return a.__v > 0 && a.__v != 2; }
  friend constexpr bool operator>(__ftl_zero_lit, partial_ordering b) noexcept { return 0 > b.__v; }
  friend constexpr bool operator<=(partial_ordering a, __ftl_zero_lit) noexcept { return a.__v <= 0; }
  friend constexpr bool operator<=(__ftl_zero_lit, partial_ordering b) noexcept { return 0 <= b.__v && b.__v != 2; }
  friend constexpr bool operator>=(partial_ordering a, __ftl_zero_lit) noexcept { return a.__v >= 0 && a.__v != 2; }
  friend constexpr bool operator>=(__ftl_zero_lit, partial_ordering b) noexcept { return 0 >= b.__v; }
  friend constexpr partial_ordering operator<=>(partial_ordering a, __ftl_zero_lit) noexcept { return a; }
  friend constexpr partial_ordering operator<=>(__ftl_zero_lit, partial_ordering a) noexcept { return partial_ordering{(signed char)(a.__v == 2 ? 2 : -a.__v)}; }
};
inline constexpr partial_ordering partial_ordering::less{-1};
inline constexpr partial_ordering partial_ordering::equivalent{0};
inline constexpr partial_ordering partial_ordering::greater{1};
inline constexpr partial_ordering partial_ordering::unordered{2};
class weak_ordering {
 public:
  signed char __v;
  static const weak_ordering less;
  static const weak_ordering equivalent;
  static const weak_ordering greater;
  constexpr operator partial_ordering() const noexcept { return partial_ordering{__v}; }
  friend constexpr bool operator==(weak_ordering a, weak_ordering b) noexcept { return a.__v == b.__v; }
  friend constexpr bool operator==(weak_ordering a, __ftl_zero_lit) noexcept { return a.__v == 0; }
  friend constexpr bool operator<(weak_ordering a, __ftl_zero_lit) noexcept { return a.__v < 0; }
  friend constexpr bool operator<(__ftl_zero_lit, weak_ordering b) noexcept { return 0 < b.__v; }
  friend constexpr bool operator>(weak_ordering a, __ftl_zero_lit) noexcept { return a.__v > 0; }
  friend constexpr bool operator>(__ftl_zero_lit, weak_ordering b) noexcept { return 0 > b.__v; }
  friend constexpr bool operator<=(weak_ordering a, __ftl_zero_lit) noexcept { return a.__v <= 0; }
  friend constexpr bool operator<=(__ftl_zero_lit, weak_ordering b) noexcept { return 0 <= b.__v; }
  friend constexpr bool operator>=(weak_ordering a, __ftl_zero_lit) noexcept { return a.__v >= 0; }
  friend constexpr bool operator>=(__ftl_zero_lit, weak_ordering b) noexcept { return 0 >= b.__v; }
  friend constexpr weak_ordering operator<=>(weak_ordering a, __ftl_zero_lit) noexcept { return a; }
  friend constexpr weak_ordering operator<=>(__ftl_zero_lit, weak_ordering a) noexcept { return weak_ordering{(signed char)(-a.__v)}; }
};
inline constexpr weak_ordering weak_ordering::less{-1};
inline constexpr weak_ordering weak_ordering::equivalent{0};
inline constexpr weak_ordering weak_ordering::greater{1};
class strong_ordering {
 public:
  signed char __v;
  static const strong_ordering less;
  static const strong_ordering equal;
  static const strong_ordering equivalent;
  static const strong_ordering greater;
  constexpr operator weak_ordering() const noexcept { return weak_ordering{__v}; }
  constexpr operator partial_ordering() const noexcept { return partial_ordering{__v}; }
  friend constexpr bool operator==(strong_ordering a, strong_ordering b) noexcept { return a.__v == b.__v; }
  friend constexpr bool operator==(strong_ordering a, __ftl_zero_lit) noexcept { return a.__v == 0; }
  friend constexpr bool operator<(strong_ordering a, __ftl_zero_lit) noexcept { return a.__v < 0; }
  friend constexpr bool operator<(__ftl_zero_lit, strong_ordering b) noexcept { return 0 < b.__v; }
  friend constexpr bool operator>(strong_ordering a, __ftl_zero_lit) noexcept { return a.__v > 0; }
  friend constexpr bool operator>(__ftl_zero_lit, strong_ordering b) noexcept { return 0 > b.__v; }
  friend constexpr bool operator<=(strong_ordering a, __ftl_zero_lit) noexcept { return a.__v <= 0; }
  friend constexpr bool operator<=(__ftl_zero_lit, strong_ordering b) noexcept { return 0 <= b.__v; }
  friend constexpr bool operator>=(strong_ordering a, __ftl_zero_lit) noexcept { return a.__v >= 0; }
  friend constexpr bool operator>=(__ftl_zero_lit, strong_ordering b) noexcept { return 0 >= b.__v; }
  friend constexpr strong_ordering operator<=>(strong_ordering a, __ftl_zero_lit) noexcept { return a; }
  friend constexpr strong_ordering operator<=>(__ftl_zero_lit, strong_ordering a) noexcept { return strong_ordering{(signed char)(-a.__v)}; }
};
inline constexpr strong_ordering strong_ordering::less{-1};
inline constexpr strong_ordering strong_ordering::equal{0};
inline constexpr strong_ordering strong_ordering::equivalent{0};
inline constexpr strong_ordering strong_ordering::greater{1};

// ---- exceptions ----

template <class E, class... A> [[noreturn]] [[gnu::noinline]] [[gnu::cold]] constexpr void __ftl_raise(A... a) { throw E(static_cast<A>(a)...); }

struct __ftl_exc_head;
struct __ftl_exc_node {
  __ftl_exc_node* next;
  __ftl_exc_head* head;
};
struct alignas(16) __ftl_exc_head {
  long refs;
  const __ftl_ti* type;
  void (*drop)(void*, int);
  __ftl_exc_node own;       // the first handler's
  bool own_used, dependent;
};
thread_local __ftl_exc_head* __ftl_exc;         // the exception on its way; generated code tests it
thread_local __ftl_exc_node* __ftl_handled;     // those in handlers, the innermost first
thread_local int __ftl_flying;
inline void* __ftl_exc_object(__ftl_exc_head* h) { return h + 1; }
void* __ftl_exc_alloc(unsigned long n) {
  __ftl_exc_head* h = (__ftl_exc_head*)malloc(sizeof(__ftl_exc_head) + n);
  if (!h) abort();
  h->refs = 1;
  h->type = nullptr;
  h->drop = nullptr;
  h->own_used = false;
  return h + 1;
}
void __ftl_exc_free(void* p) { free((__ftl_exc_head*)p - 1); }
void __ftl_exc_put(__ftl_exc_head* h) noexcept {
  if (__atomic_sub_fetch(&h->refs, 1, 4) != 0) return;
  if (h->drop) h->drop(h + 1, 1);
  free(h);
}
void __ftl_throw(void* p, const void* type, void* drop) {
  __ftl_exc_head* h = (__ftl_exc_head*)p - 1;
  h->type = (const __ftl_ti*)type;
  h->drop = (void (*)(void*, int))drop;
  __ftl_flying++;
  __ftl_exc = h;
}
void __ftl_rethrow() {
  if (!__ftl_handled) { __ftl_uncaught(); return; }
  __ftl_exc_head* h = __ftl_handled->head;
  __atomic_add_fetch(&h->refs, 1, 0);
  __ftl_flying++;
  __ftl_exc = h;
}
bool __ftl_exc_match(const __ftl_ti* have, const __ftl_ti* want, void*& p) {
  if (have == want) {
    if (have->kind == 2 || have->kind == 3) p = *(void**)p;
    return true;
  }
  if (have->kind == 1) {
    if (want->kind != 1) return false;
    __ftl_parts r = {};
    __ftl_find_parts(have, {nullptr, 0, (char*)p}, true, want, nullptr, r);
    if (r.count != 1 || !r.open) return false;
    p = r.one.at;
    return true;
  }
  if (have->kind == 3) {
    static const long null[2] = {};
    if (want->name[0] == 'M') { p = (void*)null; return true; }
    if (want->kind != 2) return false;
    p = nullptr;
    return true;
  }
  if (have->kind != 2 || want->kind != 2) return false;
  bool all = true;
  void* o = *(void**)p;
  for (int level = 0;; level++) {
    long fa = have->e[0].flags, fb = want->e[0].flags;
    if ((fa & ~fb) || (fa != fb && !all)) return false;
    if (level) all = all && (fb & 1);
    else all = fb & 1;
    have = have->e[0].type;
    want = want->e[0].type;
    if (have == want) break;
    if (level == 0 && want->name[0] == 'v' && !want->name[1] && have->name[0] != 'F') break;
    if (level == 0 && have->name[0] == 'D' && have->name[1] == 'o' && want->name[0] == 'F') {
      const char *a = have->name + 2, *b = want->name;
      while (*a && *a == *b) a++, b++;
      if (*a == *b) break;
    }
    if (level == 0 && have->kind == 1 && want->kind == 1) {
      if (!__ftl_exc_match(have, want, o)) return false;
      break;
    }
    if (have->kind != 2 || want->kind != 2) return false;
  }
  p = o;
  return true;
}
/// Whether a handler of `type` (null: any) takes the exception on its way. If so it is in the handler from here on.
int __ftl_catch(const void* type, void** to) {
  __ftl_exc_head* h = __ftl_exc;
  void* p = h + 1;
  if (type) {
    if (!__ftl_exc_match(h->type, (const __ftl_ti*)type, p)) return 0;
  }
  __ftl_exc_node* n = &h->own;
  if (h->own_used) n = (__ftl_exc_node*)malloc(sizeof *n);
  else h->own_used = true;
  n->next = __ftl_handled;
  n->head = h;
  __ftl_handled = n;
  __ftl_exc = nullptr;
  __ftl_flying--;
  if (to) *to = p;
  return 1;
}
void __ftl_end_catch() {
  __ftl_exc_node* n = __ftl_handled;
  __ftl_exc_head* h = n->head;
  __ftl_handled = n->next;
  if (n == &h->own) h->own_used = false;
  else free(n);
  __ftl_exc_put(h);
}
inline long __ftl_guard_seq;
inline void __ftl_guard_release(long* g) noexcept { ::__ftl_guard_release(g, &__ftl_guard_seq); }
inline int uncaught_exceptions() noexcept { return __ftl_flying; }
inline bool uncaught_exception() noexcept { return __ftl_flying > 0; }
inline exception_ptr current_exception() noexcept {
  exception_ptr p;
  if (__ftl_handled) {
    p.__o = __ftl_handled->head + 1;
    __ftl_exc_ref(p.__o);
  }
  return p;
}
[[noreturn]] inline void rethrow_exception(exception_ptr p) {
  if (!p.__o) terminate();
  __ftl_exc_ref(p.__o);
  __ftl_flying++;
  __ftl_exc = (__ftl_exc_head*)p.__o - 1;
  __builtin_ftl_unwind();
}
template <class E> exception_ptr make_exception_ptr(E e) noexcept {
  try { throw e; } catch (...) { return current_exception(); }
}
inline void __ftl_exc_ref(void* p) noexcept { if (p) __atomic_add_fetch(&((__ftl_exc_head*)p - 1)->refs, 1, 0); }
inline void __ftl_exc_unref(void* p) noexcept { if (p) __ftl_exc_put((__ftl_exc_head*)p - 1); }
/// Puts the exception on its way in a handler: the terminate handler may look at it.
inline void __ftl_exc_park() noexcept { if (__ftl_exc) __ftl_catch(nullptr, nullptr); }
const char* __ftl_exc_current(const char** what) {
  __ftl_exc_head* h = __ftl_exc ? __ftl_exc : __ftl_handled ? __ftl_handled->head : nullptr;
  if (!h) return nullptr;
  void* p = h + 1;
  if (h->type->kind == 1 && __ftl_exc_match(h->type, (const __ftl_ti*)&typeid(exception), p)) {
    __ftl_exc_head* e = __ftl_exc;
    __ftl_exc = nullptr;
    *what = ((const exception*)p)->what();
    __ftl_exc = e;
  }
  return h->type->name;
}
inline const type_info* __ftl_exc_type_info() noexcept { return __ftl_handled ? (const type_info*)__ftl_handled->head->type : nullptr; }
//@replace __ftl_rebind0
template <class A, class U> struct __ftl_rebind1 { using type = A; };
template <template <class, class...> class C, class T, class... R, class U> struct __ftl_rebind1<C<T, R...>, U> { using type = C<U, R...>; };
template <class A, class U> using __ftl_rebind0 = typename __ftl_rebind1<A, U>::type;
