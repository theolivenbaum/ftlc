// Parts of the library that the port adds to or changes, read after the prelude.
//@section *
// The runtime takes a long double as the struct of its bits.
inline void __ftl_str_from_ld(__ftl_string* p, long double v) { ::__ftl_str_from_ld((struct ::__ftl_string*)(void*)p, *(const struct ::__ftl_ld*)(const void*)&v); }
//@section iterator locale ios iomanip sstream iostream fstream istream ostream streambuf filesystem syncstream spanstream
template <class Tr> basic_ostream<char, Tr>& operator<<(basic_ostream<char, Tr>& os, basic_string_view<char, Tr> s) {
  return os.__put(s.data(), (long)s.size());
}
//@drop template <class S> requires is_base_of_v<ios_base, S> void swap(S& a, S& b) { a.swap(b); }
//@section vector deque queue stack list forward_list map set memory_resource scoped_allocator @alloc
template <class C> requires(is_base_of_v<__ftl_seq_ops<C>, C> && __ftl_synth3_ok<typename C::value_type, typename C::value_type>)
auto operator<=>(const C& a, const C& b) {
  using R = decltype(__ftl_tup3w(*a.begin(), *b.begin()));
  auto i = a.begin(), ie = a.end();
  auto j = b.begin(), je = b.end();
  for (; i != ie && j != je; ++i, ++j)
    if (R c = __ftl_tup3w(*i, *j); c != 0) return c;
  return R(i != ie ? strong_ordering::greater : j != je ? strong_ordering::less : strong_ordering::equal);
}
//@section stack
template <class T, class C> struct __ftl_stack_c : stack<T, C> { static const C& __of(const stack<T, C>& s) { return s.*&__ftl_stack_c::c; } };
template <class T, class C> requires three_way_comparable<C>
compare_three_way_result_t<C> operator<=>(const stack<T, C>& a, const stack<T, C>& b) { return __ftl_stack_c<T, C>::__of(a) <=> __ftl_stack_c<T, C>::__of(b); }
//@section queue
template <class T, class C> struct __ftl_queue_c : queue<T, C> { static const C& __of(const queue<T, C>& s) { return s.*&__ftl_queue_c::c; } };
template <class T, class C> requires three_way_comparable<C>
compare_three_way_result_t<C> operator<=>(const queue<T, C>& a, const queue<T, C>& b) { return __ftl_queue_c<T, C>::__of(a) <=> __ftl_queue_c<T, C>::__of(b); }
//@section ranges ?ranges ?views
// As the prelude's, but less special than what each adaptor has for ranges.
//@drop template <class T, unsigned long N, class Ad> requires requires(__range_view<T*> v, Ad ad) { typename Ad::__ftl_ad; static_cast<__range_view<T*>&&>(v) | ad; }
template <class A, class Ad, class T = remove_extent_t<remove_reference_t<A>>>
  requires(is_lvalue_reference_v<A> && is_bounded_array_v<remove_reference_t<A>> && !requires { typename Ad::__ftl_pipe_a; } && requires(__range_view<T*> v, Ad ad) { typename Ad::__ftl_ad; static_cast<__range_view<T*>&&>(v) | ad; })
auto operator|(A&& a, Ad ad) { return __range_view<T*>{a, a + extent_v<remove_reference_t<A>>} | ad; }
//@drop template <class R, class Ad> requires(__ftl_rg<R> && !__ftl_owned_container<R> && requires { typename remove_cvref_t<Ad>::__ftl_user_closure; })
template <class R, class Ad> requires(__ftl_rg<R> && !__ftl_owned_container<R> && !is_bounded_array_v<remove_reference_t<R>> && requires { typename remove_cvref_t<Ad>::__ftl_user_closure; })
auto operator|(R&& r, Ad&& a) { return static_cast<Ad&&>(a)(static_cast<R&&>(r)); }
//@replace __ftl_nonconst_it __ftl_lib_transform __ftl_tk_lib
template <class R> concept __ftl_tk_lib = !is_array_v<R> && !__ftl_tk_named<const R&>;
template <class T, unsigned long N> auto __ftl_rev_of(const T (&r)[N]) { return __mk_reverse(r + 0, r + N); }
template <class R> concept __ftl_nonconst_it = !is_const_v<R> && !is_array_v<R> && !__ftl_is_span<R>
    && (!requires(const R& c) { c.begin(); } || !is_same_v<decltype(declval<R&>().begin()), decltype(declval<const R&>().begin())>);
template <class R, class F> requires __ftl_rg<R> auto __ftl_lib_transform(R& r, F f) {
  using X = remove_const_t<R>;
  if constexpr (is_array_v<R>) return __mk_transform(r + 0, r + extent_v<R>, static_cast<F&&>(f));
  else if constexpr (requires(X& c) { typename X::iterator; c.clear(); c.size(); } || __ftl_prog_fwd<X>)
    return __ftl_tr_ref<X, F>{&r, static_cast<F&&>(f)};
  else return __mk_transform(r.begin(), r.end(), static_cast<F&&>(f));
}
//@section *
// An allocator without a rebind of its own.
template <template <class, class...> class Al, class T, class... R, class U> requires(!requires { typename Al<T, R...>::template rebind<U>::other; })
struct __ftl_rebind_of<Al<T, R...>, U> { using type = Al<U, R...>; };
//@section optional ?optional
template <class T> constexpr bool __ftl_swaps_itself<optional<T>> = true;
template <class T> requires(is_move_constructible_v<T> && is_swappable_v<T>) constexpr void swap(optional<T>& a, optional<T>& b) noexcept(noexcept(a.swap(b))) { a.swap(b); }
//@section *
template <class A, class B> requires(is_swappable_v<const A> && is_swappable_v<const B>)
constexpr void swap(const pair<A, B>& a, const pair<A, B>& b) noexcept(noexcept(a.swap(b))) { a.swap(b); }
//@section tuple ?tuple
template <class... T> requires(is_swappable_v<const T> && ...) constexpr void swap(const tuple<T...>& a, const tuple<T...>& b) noexcept(noexcept(a.swap(b))) { a.swap(b); }
//@section memory
template <class T, class D> requires(is_swappable_v<D> && !(is_move_constructible_v<D> && is_move_assignable_v<D>))
constexpr void swap(unique_ptr<T, D>& a, unique_ptr<T, D>& b) noexcept { a.swap(b); }
//@drop template <class T> requires(is_move_constructible_v<T> && is_move_assignable_v<T>)
//@replace __ftl_flat_v __ftl_scalar_ptr_v
//@section *
template <class It, class O = It> constexpr bool __ftl_flat_v = is_pointer_v<It> && is_pointer_v<O> && !is_volatile_v<remove_pointer_t<O>> &&
    is_same_v<remove_const_t<remove_pointer_t<It>>, remove_pointer_t<O>> && is_trivially_copyable_v<remove_pointer_t<O>>;
template <class It> constexpr bool __ftl_scalar_ptr_v = is_pointer_v<It> && !is_volatile_v<remove_pointer_t<It>>
    && (is_integral_v<remove_cv_t<remove_pointer_t<It>>> || is_pointer_v<remove_cv_t<remove_pointer_t<It>>>);
//@section array
template <class T, class... U> array(T, U...) -> array<T, 1 + sizeof...(U)>;
//@section *
template <class A, class B> pair(A, B) -> pair<A, B>;
//@section vector deque queue stack list forward_list map set memory_resource scoped_allocator @alloc
template <input_iterator I> deque(I, I) -> deque<iter_value_t<I>>;
template <input_iterator I> list(I, I) -> list<iter_value_t<I>>;
template <input_iterator I> forward_list(I, I) -> forward_list<iter_value_t<I>>;
//@replace atomic_flag
//@section atomic stdatomic.h thread mutex condition_variable stop_token shared_mutex future semaphore latch barrier
struct atomic_flag {
  bool __v = false;
  constexpr atomic_flag() noexcept {}
  constexpr atomic_flag(int) noexcept {}
  atomic_flag(const atomic_flag&) = delete;
  atomic_flag& operator=(const atomic_flag&) = delete;
  bool test_and_set(memory_order = memory_order_seq_cst) noexcept { return __ftl_axchg(&__v, true); }
  bool test_and_set(memory_order = memory_order_seq_cst) volatile noexcept { return __ftl_axchg(const_cast<bool*>(&__v), true); }
  bool test(memory_order = memory_order_seq_cst) const noexcept { return __ftl_aload(&__v); }
  bool test(memory_order = memory_order_seq_cst) const volatile noexcept { return __ftl_aload(const_cast<const bool*>(&__v)); }
  void clear(memory_order o = memory_order_seq_cst) noexcept { __ftl_astore(&__v, false, (int)o); }
  void clear(memory_order o = memory_order_seq_cst) volatile noexcept { __ftl_astore(const_cast<bool*>(&__v), false, (int)o); }
  void wait(bool old, memory_order = memory_order_seq_cst) const noexcept {
    while (__ftl_aload(&__v) == old) __ftl_atomic_wait(&__v, old, 1);
  }
  void notify_one() noexcept { __ftl_atomic_notify(&__v); }
  void notify_all() noexcept { __ftl_atomic_notify(&__v); }
};
inline bool atomic_flag_test_and_set(volatile atomic_flag* f) { return f->test_and_set(); }
inline bool atomic_flag_test_and_set_explicit(volatile atomic_flag* f, memory_order o) { return f->test_and_set(o); }
inline void atomic_flag_clear(volatile atomic_flag* f) { f->clear(); }
inline void atomic_flag_clear_explicit(volatile atomic_flag* f, memory_order o) { f->clear(o); }
inline bool atomic_flag_test(const volatile atomic_flag* f) noexcept { return f->test(); }
inline bool atomic_flag_test_explicit(const volatile atomic_flag* f, memory_order o) noexcept { return f->test(o); }
//@drop template <class T> struct atomic<shared_ptr<T>> : __ftl_atomic_sp<shared_ptr<T>> {
template <class T> struct atomic<shared_ptr<T>> : __ftl_atomic_sp<shared_ptr<T>> {
  using __ftl_atomic_sp<shared_ptr<T>>::__ftl_atomic_sp;
  using __ftl_atomic_sp<shared_ptr<T>>::operator=;
  void operator=(nullptr_t) { this->store(nullptr); }
};
//@section *
template <class I1, class I2> requires requires(I1 a, I2 b) { b <=> a; }
constexpr auto operator<=>(const __ftl_rev_it<I1>& a, const __ftl_rev_it<I2>& b) { return b.it <=> a.it; }
//@drop template <class T> T* __ftl_flat_copy(const T* f, const T* l, T* out) {
template <class T> T* __ftl_flat_copy(const T* f, const T* l, T* out) {
  // One object may be a base of something that uses its padding.
  if constexpr (is_class_v<T> && is_assignable_v<T&, T&>)
    if (l - f == 1) return *out = const_cast<T&>(*f), out + 1;
  memmove(out, f, (unsigned long)((const char*)l - (const char*)f));
  return out + (l - f);
}
//@drop template <__ftl_bit_uint T> constexpr T bit_ceil(T x) { return x <= 1 ? (T)1 : (T)((T)1 << bit_width((T)(x - 1))); }
template <__ftl_bit_uint T> constexpr T bit_ceil(T x) {
  if consteval { if (x > (T)((T)1 << (sizeof(T) * 8 - 1))) __builtin_trap(); }
  return x <= 1 ? (T)1 : (T)((T)1 << bit_width((T)(x - 1)));
}
//@section ranges ?ranges ?views
template <class S, class I> bool operator==(const __counted_end<S>& e, const __counted_it<I>& i) requires requires { i != e; } { return i == e; }
template <class S, class I> bool operator!=(const __counted_end<S>& e, const __counted_it<I>& i) requires requires { i != e; } { return i != e; }
//@section experimental/propagate_const
//@drop template <class T> class __ftl_propagate_const {
template <class T> class __ftl_propagate_const {
  template <class U> friend class __ftl_propagate_const;
  T __t;
  template <class U> static constexpr auto __get(U& u) {
    if constexpr (is_pointer_v<U>) return u;
    else return u.get();
  }
 public:
  using element_type = remove_reference_t<decltype(*declval<T&>())>;
  constexpr __ftl_propagate_const() = default;
  __ftl_propagate_const(const __ftl_propagate_const&) = delete;
  constexpr __ftl_propagate_const(__ftl_propagate_const&&) = default;
  template <class U> requires is_constructible_v<T, U&&>
  constexpr explicit(!is_convertible_v<U&&, T>) __ftl_propagate_const(__ftl_propagate_const<U>&& pu) : __t(static_cast<U&&>(pu.__t)) {}
  template <class U> requires(is_constructible_v<T, U&&> && !__ftl_is_pc<decay_t<U>>)
  constexpr explicit(!is_convertible_v<U&&, T>) __ftl_propagate_const(U&& u) : __t(static_cast<U&&>(u)) {}
  __ftl_propagate_const& operator=(const __ftl_propagate_const&) = delete;
  constexpr __ftl_propagate_const& operator=(__ftl_propagate_const&&) = default;
  template <class U> requires is_convertible_v<U&&, T>
  constexpr __ftl_propagate_const& operator=(__ftl_propagate_const<U>&& pu) { __t = static_cast<U&&>(pu.__t); return *this; }
  template <class U> requires(is_convertible_v<U&&, T> && !__ftl_is_pc<decay_t<U>>)
  constexpr __ftl_propagate_const& operator=(U&& u) { __t = static_cast<U&&>(u); return *this; }
  constexpr explicit operator bool() const { return bool(__t); }
  constexpr const element_type* get() const { return __get(__t); }
  constexpr element_type* get() { return __get(__t); }
  constexpr const element_type* operator->() const { return get(); }
  constexpr element_type* operator->() { return get(); }
  constexpr const element_type& operator*() const { return *get(); }
  constexpr element_type& operator*() { return *get(); }
  // (No templates: a pointer to the element's base is made from them, too.)
  constexpr operator const element_type*() const requires(is_pointer_v<T> || is_convertible_v<const T, const element_type*>) { return get(); }
  constexpr operator element_type*() requires(is_pointer_v<T> || is_convertible_v<T, element_type*>) { return get(); }
  constexpr void swap(__ftl_propagate_const& o) noexcept(is_nothrow_swappable_v<T>) {
    using std::swap;
    swap(__t, o.__t);
  }
  constexpr T& __u() { return __t; }
  constexpr const T& __u() const { return __t; }
};
//@section experimental/string_view
namespace experimental {
inline namespace fundamentals_v1 {
using ::std::basic_string_view;
using ::std::string_view;
using ::std::wstring_view;
using ::std::u16string_view;
using ::std::u32string_view;
}
}
//@section experimental/memory_resource
namespace experimental {
inline namespace fundamentals_v2 {
namespace pmr {
using ::std::pmr::memory_resource;
using ::std::pmr::polymorphic_allocator;
using ::std::pmr::new_delete_resource;
using ::std::pmr::null_memory_resource;
using ::std::pmr::get_default_resource;
using ::std::pmr::set_default_resource;
using ::std::pmr::pool_options;
using ::std::pmr::synchronized_pool_resource;
using ::std::pmr::unsynchronized_pool_resource;
using ::std::pmr::monotonic_buffer_resource;
}
}
}
//@section memory
//@drop template <class C, class Tr, class P>
template <class C, class Tr, class P>
requires(__ftl_is_uptr<P> && requires(basic_ostream<C, Tr>& os, const P& p) { os << p.get(); })
basic_ostream<C, Tr>& operator<<(basic_ostream<C, Tr>& os, const P& p) { os << p.get(); return os; }
//@section format print
//@drop template <class Ctx> struct basic_format_args {
template <class Ctx> struct basic_format_args {
  const __ftl_fmt_arg* __a = nullptr;
  long __n = 0;
  template <unsigned long N> basic_format_args(const __ftl_fmt_store<N>& s) noexcept : __a(s.__a), __n((long)N) {}
  basic_format_arg<Ctx> get(unsigned long i) const noexcept {
    if (i >= (unsigned long)__n) return {};
    basic_format_arg<format_context> a = __a[i].ba(__a[i].ptr());
    if constexpr (is_same_v<Ctx, format_context>) return a;
    else {
      basic_format_arg<Ctx> r;
      r.__t = a.__t, r.__i = a.__i, r.__u = a.__u, r.__d = a.__d, r.__p = a.__p, r.__n = a.__n;
      return r;
    }
  }
};
