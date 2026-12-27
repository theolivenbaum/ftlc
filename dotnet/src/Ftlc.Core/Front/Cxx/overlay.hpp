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
using size_t = unsigned long;
using ptrdiff_t = long;
using nullptr_t = decltype(nullptr);
inline void* __ftl_op_new(unsigned long n) { return ::operator new(n); }
inline void* __ftl_op_new_array(unsigned long n) { return ::operator new[](n); }

// ---- type information: { name, kind, count, { type, offset, flags }... } ----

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
/// The object of type `to` that `p`, a `from`, is part of; or null.
void* __ftl_dyncast(void* p, const void* from, const void* to) {
  if (!p) return nullptr;
  const long* vt = *(const long**)p;
  char* top = (char*)p + vt[-2];
  const __ftl_ti* t = (const __ftl_ti*)vt[-1];
  if (!to) return top;
  if (t == to) {
    long me = (char*)p - top;
    if (t == from) return top;
    // The part has to be public to be cast from.
    bool found = false;
    for (long i = 0; i < t->count; i++)
      if (t->e[i].type == from && t->e[i].offset == me && t->e[i].flags) found = true;
    return found ? top : nullptr;
  }
  long me = (char*)p - top;
  // Down to a class that has this part as its base, else across to the only base of that type.
  long down = -1, across = -1;
  bool manyDown = false, manyAcross = false, open = t == from;
  for (long i = 0; i < t->count; i++) {
    if (t->e[i].type == from && t->e[i].offset == me && t->e[i].flags) open = true;
    if (t->e[i].type != to) continue;
    long at = t->e[i].offset;
    const __ftl_ti* d = t->e[i].type;
    for (long k = 0; k < d->count; k++)
      if (d->e[k].type == from && d->e[k].flags && at + d->e[k].offset == me) {
        if (down >= 0 && down != at) manyDown = true;
        down = at;
      }
    if (across >= 0 && across != at) manyAcross = true;
    if (t->e[i].flags) across = at;
  }
  if (down >= 0) return manyDown ? nullptr : top + down;
  if (across >= 0 && !manyAcross && open) return top + across;
  return nullptr;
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
    long at = -1;
    for (long i = 0; i < have->count; i++) {
      if (have->e[i].type != want) continue;
      if (at >= 0 && at != have->e[i].offset) return false;
      if (at < 0 && !have->e[i].flags) return false;
      at = have->e[i].offset;
    }
    if (at < 0) return false;
    p = (char*)p + at;
    return true;
  }
  if (have->kind == 3) {
    if (want->kind != 2) return false;
    p = nullptr;
    return true;
  }
  if (have->kind == 2 && want->kind == 2) {
    if (have->e[0].flags & ~want->e[0].flags) return false;
    const __ftl_ti *a = have->e[0].type, *b = want->e[0].type;
    void* o = *(void**)p;
    if (a == b || (b->name[0] == 'v' && !b->name[1])) {
      p = o;
      return true;
    }
    if (a->kind == 1 && b->kind == 1) {
      if (!o) { void* q = nullptr; long n = 0; for (long i = 0; i < a->count; i++) n += a->e[i].type == b && a->e[i].flags; if (n != 1) return false; p = q; return true; }
      if (!__ftl_exc_match(a, b, o)) return false;
      p = o;
      return true;
    }
    if (a->kind == 2 && b->kind == 2 && a->e[0].type == b->e[0].type && !(a->e[0].flags & ~b->e[0].flags) && (want->e[0].flags & 1)) {
      p = o;
      return true;
    }
  }
  return false;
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
