// Library functions that the reference compiler answers itself. A definition here takes the place of the library's
// own declaration of the same signature, which there only names the function.
//@replace __ftl_ref_res_t
template <class D, bool C, bool V, int K> struct __ftl_ref_res { using type = D; };
template <class D, bool C, bool V, int K> requires(K != 0) struct __ftl_ref_res<D, C, V, K> {
  using __c = conditional_t<C, const remove_cvref_t<D>, remove_reference_t<D>>;
  using __v = conditional_t<V, volatile __c, __c>;
  using type = conditional_t<K == 1, __v&, __v&&>;
};
template <class D, bool C, bool V, int K> using __ftl_ref_res_t = typename __ftl_ref_res<D, C, V, K>::type;
//@replace invoke bind __ftl_callee_t
//@section *
template <class T, T... I> struct integer_sequence;
template <class T, T N> struct __ftl_make_seq { using type = __make_integer_seq<integer_sequence, T, N>; };
template <class T> inline constexpr unsigned long __ftl_tuple_size = 2;
template <class T> inline constexpr unsigned long __ftl_tuple_size<const T> = __ftl_tuple_size<T>;
template <class T> inline constexpr unsigned long __ftl_tuple_size<volatile T> = __ftl_tuple_size<T>;
template <class T> inline constexpr unsigned long __ftl_tuple_size<const volatile T> = __ftl_tuple_size<T>;
template <class... Ts> inline constexpr unsigned long __ftl_tuple_size<tuple<Ts...>> = sizeof...(Ts);
template <class T, unsigned long N> inline constexpr unsigned long __ftl_tuple_size<array<T, N>> = N;
template <class T> inline constexpr unsigned long tuple_size_v = tuple_size<T>::value;

// std::invoke
template <class F> using __ftl_callee_t = conditional_t<is_function_v<F>, __add_pointer(F), F>;
template <class C, class O> requires(is_same_v<C, remove_cvref_t<O>> || is_base_of_v<C, remove_cvref_t<O>>)
constexpr O&& __ftl_mp_obj(O&& o) noexcept { return static_cast<O&&>(o); }
template <class C, class O> requires(!is_same_v<C, remove_cvref_t<O>> && !is_base_of_v<C, remove_cvref_t<O>> && __ftl_is_refwrap<remove_cvref_t<O>>)
constexpr auto __ftl_mp_obj(O&& o) noexcept -> decltype(o.get()) { return o.get(); }
template <class C, class O> requires(!is_same_v<C, remove_cvref_t<O>> && !is_base_of_v<C, remove_cvref_t<O>> && !__ftl_is_refwrap<remove_cvref_t<O>>)
constexpr auto __ftl_mp_obj(O&& o) noexcept(noexcept(*static_cast<O&&>(o))) -> decltype(*static_cast<O&&>(o)) { return *static_cast<O&&>(o); }
template <class F, class... A> requires(!is_member_pointer_v<remove_cvref_t<F>>)
constexpr auto invoke(F&& f, A&&... a) noexcept(noexcept(static_cast<F&&>(f)(static_cast<A&&>(a)...)))
    -> decltype(static_cast<F&&>(f)(static_cast<A&&>(a)...)) {
  return static_cast<F&&>(f)(static_cast<A&&>(a)...);
}
template <class M, class C, class O, class... A> requires is_function_v<M>
constexpr auto invoke(M C::* pm, O&& o, A&&... a) noexcept(noexcept((std::__ftl_mp_obj<C>(static_cast<O&&>(o)).*pm)(static_cast<A&&>(a)...)))
    -> decltype((std::__ftl_mp_obj<C>(static_cast<O&&>(o)).*pm)(static_cast<A&&>(a)...)) {
  return (std::__ftl_mp_obj<C>(static_cast<O&&>(o)).*pm)(static_cast<A&&>(a)...);
}
template <class M, class C, class O> requires(!is_function_v<M>)
constexpr auto invoke(M C::* pm, O&& o) noexcept(noexcept(std::__ftl_mp_obj<C>(static_cast<O&&>(o))))
    -> decltype((std::__ftl_mp_obj<C>(static_cast<O&&>(o)).*pm)) {
  return std::__ftl_mp_obj<C>(static_cast<O&&>(o)).*pm;
}

// swap; __ftl_own_swap is one that only argument-dependent lookup finds.
template <class T> constexpr bool __ftl_swaps_itself = false;
template <class T> requires(is_move_constructible_v<T> && is_move_assignable_v<T> && !__ftl_swaps_itself<T>)
constexpr void swap(T& a, T& b) noexcept(is_nothrow_move_constructible_v<T> && is_nothrow_move_assignable_v<T>) {
  T t(static_cast<T&&>(a));
  a = static_cast<T&&>(b);
  b = static_cast<T&&>(t);
}
template <class T, unsigned long N> constexpr void swap(T (&a)[N], T (&b)[N]) noexcept(noexcept(swap(*a, *b))) {
  for (unsigned long i = 0; i < N; ++i) swap(a[i], b[i]);
}
namespace __ftl_adl {
void swap() = delete;
template <class T, class U>
constexpr auto call(T&& a, U&& b) noexcept(noexcept(swap(static_cast<T&&>(a), static_cast<U&&>(b))))
    -> decltype(swap(static_cast<T&&>(a), static_cast<U&&>(b))) { return swap(static_cast<T&&>(a), static_cast<U&&>(b)); }
}
template <class T, class U> constexpr auto __ftl_own_swap(T&& a, U&& b) noexcept(noexcept(__ftl_adl::call(static_cast<T&&>(a), static_cast<U&&>(b))))
    -> decltype(__ftl_adl::call(static_cast<T&&>(a), static_cast<U&&>(b))) { return __ftl_adl::call(static_cast<T&&>(a), static_cast<U&&>(b)); }

template <class T, class... Ts> constexpr unsigned long __ftl_index_of_type() {
  unsigned long i = 0, r = -1;
  ((r = r == (unsigned long)-1 && is_same_v<T, Ts> ? i : r, ++i), ...);
  return r;
}
template <class T, class U> constexpr T& get(pair<T, U>& p) noexcept { return p.first; }
template <class T, class U> constexpr const T& get(const pair<T, U>& p) noexcept { return p.first; }
template <class T, class U> constexpr T&& get(pair<T, U>&& p) noexcept { return static_cast<T&&>(p.first); }
template <class T, class U> constexpr const T&& get(const pair<T, U>&& p) noexcept { return static_cast<const T&&>(p.first); }
template <class T, class U> constexpr T& get(pair<U, T>& p) noexcept { return p.second; }
template <class T, class U> constexpr const T& get(const pair<U, T>& p) noexcept { return p.second; }
template <class T, class U> constexpr T&& get(pair<U, T>&& p) noexcept { return static_cast<T&&>(p.second); }
template <class T, class U> constexpr const T&& get(const pair<U, T>&& p) noexcept { return static_cast<const T&&>(p.second); }
template <class T, class... Ts> constexpr enable_if_t<__ftl_tup_one<T, Ts...>, T>& get(tuple<Ts...>& t) noexcept {
  return __builtin_ftl_field<__ftl_index_of_type<T, Ts...>()>(t);
}
template <class T, class... Ts> constexpr const enable_if_t<__ftl_tup_one<T, Ts...>, T>& get(const tuple<Ts...>& t) noexcept {
  return __builtin_ftl_field<__ftl_index_of_type<T, Ts...>()>(t);
}
template <class T, class... Ts>
constexpr enable_if_t<__ftl_tup_one<T, Ts...>, T>&& get(tuple<Ts...>&& t) noexcept {
  return static_cast<T&&>(__builtin_ftl_field<__ftl_index_of_type<T, Ts...>()>(t));
}
template <class T, class... Ts>
constexpr const enable_if_t<__ftl_tup_one<T, Ts...>, T>&& get(const tuple<Ts...>&& t) noexcept {
  return static_cast<const T&&>(__builtin_ftl_field<__ftl_index_of_type<T, Ts...>()>(t));
}

//@section algorithm *
template <class It> void sort(It first, It last) {
  if constexpr (is_pointer_v<It>) __ftl_sort_lt(first, last);
  else __ftl_sort_any(first, last);
}
template <class It, class C> void sort(It first, It last, C cmp) {
  if constexpr (is_pointer_v<It>) __ftl_sort_cmp(first, last, cmp);
  else __ftl_sort_any(first, last, cmp);
}
template <class It> void reverse(It first, It last) { __ftl_reverse_any(first, last); }

//@section variant generator ranges regex
template <unsigned long I, class V> constexpr auto& __ftl_alt(V& v) noexcept { return __builtin_ftl_alt<I>(v); }
template <class T, class... Ts> constexpr bool holds_alternative(const variant<Ts...>& v) noexcept {
  static_assert(__ftl_vonce<T, Ts...>, "the type must be exactly one of the alternatives");
  return v.index() == __ftl_vidx<T, Ts...>();
}
template <unsigned long I, class... Ts> constexpr variant_alternative_t<I, variant<Ts...>>* get_if(variant<Ts...>* p) noexcept {
  return p && p->index() == I ? std::addressof(__ftl_alt<I>(*p)) : nullptr;
}
template <unsigned long I, class... Ts>
constexpr const variant_alternative_t<I, variant<Ts...>>* get_if(const variant<Ts...>* p) noexcept {
  return p && p->index() == I ? std::addressof(__ftl_alt<I>(*p)) : nullptr;
}
template <class T, class... Ts> constexpr T* get_if(variant<Ts...>* p) noexcept {
  static_assert(__ftl_vonce<T, Ts...>, "the type must be exactly one of the alternatives");
  return std::get_if<__ftl_vidx<T, Ts...>()>(p);
}
template <class T, class... Ts> constexpr const T* get_if(const variant<Ts...>* p) noexcept {
  static_assert(__ftl_vonce<T, Ts...>, "the type must be exactly one of the alternatives");
  return std::get_if<__ftl_vidx<T, Ts...>()>(p);
}
template <unsigned long I, class V> constexpr auto& __ftl_vget(V& v) {
  if (v.index() != I) __ftl_bad_variant();
  return __ftl_alt<I>(v);
}
template <unsigned long I, class... Ts> constexpr variant_alternative_t<I, variant<Ts...>>& get(variant<Ts...>& v) { return __ftl_vget<I>(v); }
template <unsigned long I, class... Ts> constexpr const variant_alternative_t<I, variant<Ts...>>& get(const variant<Ts...>& v) { return __ftl_vget<I>(v); }
template <unsigned long I, class... Ts>
constexpr variant_alternative_t<I, variant<Ts...>>&& get(variant<Ts...>&& v) {
  return static_cast<variant_alternative_t<I, variant<Ts...>>&&>(__ftl_vget<I>(v));
}
template <unsigned long I, class... Ts>
constexpr const variant_alternative_t<I, variant<Ts...>>&& get(const variant<Ts...>&& v) {
  return static_cast<const variant_alternative_t<I, variant<Ts...>>&&>(__ftl_vget<I>(v));
}
template <class T, class... Ts> constexpr unsigned long __ftl_vone() {
  static_assert(__ftl_vonce<T, Ts...>, "the type must be exactly one of the alternatives");
  return __ftl_vidx<T, Ts...>();
}
template <class T, class... Ts> constexpr T& get(variant<Ts...>& v) { return __ftl_vget<__ftl_vone<T, Ts...>()>(v); }
template <class T, class... Ts> constexpr const T& get(const variant<Ts...>& v) { return __ftl_vget<__ftl_vone<T, Ts...>()>(v); }
template <class T, class... Ts> constexpr T&& get(variant<Ts...>&& v) { return static_cast<T&&>(__ftl_vget<__ftl_vone<T, Ts...>()>(v)); }
template <class T, class... Ts> constexpr const T&& get(const variant<Ts...>&& v) { return static_cast<const T&&>(__ftl_vget<__ftl_vone<T, Ts...>()>(v)); }

template <class... Ts> constexpr unsigned long __ftl_vcount(const variant<Ts...>*) { return sizeof...(Ts); }
template <class... Ts> constexpr variant<Ts...>& __ftl_vbase(variant<Ts...>& v) { return v; }
template <class... Ts> constexpr const variant<Ts...>& __ftl_vbase(const variant<Ts...>& v) { return v; }
/// The alternative I of a variant given as V&&, with V's category.
template <unsigned long I, class V> constexpr decltype(auto) __ftl_valt(V&& v) noexcept {
  auto& a = __ftl_alt<I>(__ftl_vbase(v));
  if constexpr (is_lvalue_reference_v<V>) return static_cast<decltype(a)>(a);
  else return static_cast<remove_reference_t<decltype(a)>&&>(a);
}
template <class R, unsigned long B, class F, class V> constexpr R __ftl_visit1(F&& f, V&& v, unsigned long i) {
  constexpr unsigned long n = __ftl_vcount((const remove_cvref_t<decltype(__ftl_vbase(v))>*)nullptr);
  switch (i - B) {
#define __FTL_VCASE(K) \
    case K: if constexpr (B + K < n) return static_cast<F&&>(f)(__ftl_valt<B + K>(static_cast<V&&>(v))); else break;
    __FTL_VCASE(0) __FTL_VCASE(1) __FTL_VCASE(2) __FTL_VCASE(3) __FTL_VCASE(4) __FTL_VCASE(5) __FTL_VCASE(6) __FTL_VCASE(7)
#undef __FTL_VCASE
    default: if constexpr (B + 8 < n) return __ftl_visit1<R, B + 8>(static_cast<F&&>(f), static_cast<V&&>(v), i);
  }
  __builtin_unreachable();
}
template <class F, class... V> requires(__ftl_visitable<V> && ...) constexpr decltype(auto) visit(F&& f, V&&... v) {
  if ((__ftl_vbase(v).valueless_by_exception() || ...)) __ftl_bad_visit();
  if constexpr (sizeof...(V) == 0) return invoke(static_cast<F&&>(f));
  else {
    using R = decltype(invoke(static_cast<F&&>(f), __ftl_valt<0>(static_cast<V&&>(v))...));
    return __ftl_visit_n<R>([&f](auto&&... x) -> R { return invoke(static_cast<F&&>(f), static_cast<decltype(x)&&>(x)...); }, static_cast<V&&>(v)...);
  }
}
template <class R, class F, class V> constexpr R __ftl_visit_n(F&& f, V&& v) {
  return __ftl_visit1<R, 0>(static_cast<F&&>(f), static_cast<V&&>(v), __ftl_vbase(v).index());
}
template <class R, class F, class V, class W, class... Vs> constexpr R __ftl_visit_n(F&& f, V&& v, W&& w, Vs&&... vs) {
  return __ftl_visit1<R, 0>([&](auto&& a) -> R {
    return __ftl_visit_n<R>([&](auto&&... b) -> R { return f(static_cast<decltype(a)&&>(a), static_cast<decltype(b)&&>(b)...); },
                            static_cast<W&&>(w), static_cast<Vs&&>(vs)...);
  }, static_cast<V&&>(v), __ftl_vbase(v).index());
}

//@section format print iostream chrono
// Those of a literal that CxxFormat.cs has read: N is its number.
template <int N> struct __ftl_lit {};
inline void __ftl_piece(string_view s) { __ftl_put_str(s.data(), (long)s.size()); }
inline void __ftl_piece_in(string_view s, int fill, int align, int width, int prec) {
  __ftl_fmt_str(s.data(), (long)s.size(), fill, align, width, prec);
}
inline void __ftl_piece_bool(bool b, int fill, int align, int width) { __ftl_fmt_str(b ? "true" : "false", b ? 4 : 5, fill, align, width, -1); }
template <int N, class... A> string format(__ftl_lit<N>, const A&... a) {
  string s;
  __ftl_cap_begin((struct ::__ftl_string*)&s);
  __builtin_ftl_format<N>(a...);
  __ftl_cap_end();
  return s;
}
template <int N, class... A> string format(const locale&, __ftl_lit<N> f, const A&... a) { return format(f, a...); }
template <int N, class... A> unsigned long formatted_size(__ftl_lit<N> f, const A&... a) { return format(f, a...).size(); }
template <int N, class... A> unsigned long formatted_size(const locale&, __ftl_lit<N> f, const A&... a) { return format(f, a...).size(); }
template <int N, class... A> void print(__ftl_lit<N>, const A&... a) {
  if constexpr (sizeof...(a) > 0) __ftl_out_begin();
  __builtin_ftl_format<N>(a...);
  if constexpr (sizeof...(a) > 0) __ftl_out_end();
}
template <int N, class... A> void println(__ftl_lit<N> f, const A&... a) { print(f, a...); }
template <int N, class... A> void print(FILE* fp, __ftl_lit<N> f, const A&... a) { __ftl_print_to(fp, format(f, a...), 0); }
template <int N, class... A> void println(FILE* fp, __ftl_lit<N> f, const A&... a) { __ftl_print_to(fp, format(f, a...), 0); }
template <int N, class... A> void print(ostream& os, __ftl_lit<N> f, const A&... a) { __ftl_print_os(os, format(f, a...), 0); }
template <int N, class... A> void println(ostream& os, __ftl_lit<N> f, const A&... a) { __ftl_print_os(os, format(f, a...), 0); }
template <class O, int N, class... A> O format_to(O o, __ftl_lit<N> f, const A&... a) { return __ftl_fmt_put(static_cast<O&&>(o), format(f, a...)); }
template <class O, int N, class... A> O format_to(O o, const locale&, __ftl_lit<N> f, const A&... a) { return __ftl_fmt_put(static_cast<O&&>(o), format(f, a...)); }
template <class O, int N, class... A> format_to_n_result<O> format_to_n(O o, long n, __ftl_lit<N> f, const A&... a) {
  return __ftl_fmt_put_n(static_cast<O&&>(o), n < 0 ? 0 : n, format(f, a...));
}
template <class O, int N, class... A> format_to_n_result<O> format_to_n(O o, long n, const locale&, __ftl_lit<N> f, const A&... a) {
  return __ftl_fmt_put_n(static_cast<O&&>(o), n < 0 ? 0 : n, format(f, a...));
}
template <class O, class F, class... A> requires __ftl_fmt_strlike<F> O format_to(O o, const F& f, const A&... a) {
  return __ftl_fmt_put(static_cast<O&&>(o), vformat(__ftl_fmt_sv(f), make_format_args(a...)));
}
template <class O, class F, class... A> requires __ftl_fmt_strlike<F> O format_to(O o, const locale&, const F& f, const A&... a) {
  return __ftl_fmt_put(static_cast<O&&>(o), vformat(__ftl_fmt_sv(f), make_format_args(a...)));
}
template <class O, class F, class... A> requires __ftl_fmt_strlike<F> format_to_n_result<O> format_to_n(O o, long n, const F& f, const A&... a) {
  return __ftl_fmt_put_n(static_cast<O&&>(o), n < 0 ? 0 : n, vformat(__ftl_fmt_sv(f), make_format_args(a...)));
}
template <class O, class F, class... A> requires __ftl_fmt_strlike<F> format_to_n_result<O> format_to_n(O o, long n, const locale&, const F& f, const A&... a) {
  return __ftl_fmt_put_n(static_cast<O&&>(o), n < 0 ? 0 : n, vformat(__ftl_fmt_sv(f), make_format_args(a...)));
}

//@section exception future
template <class E> exception_ptr make_exception_ptr(E e) noexcept { return __ftl_make_eptr_copy(e); }

//@section functional barrier chrono condition_variable execution filesystem future generator memory queue ranges regex stack stop_token thread
template <class F, class... A> constexpr auto bind(F&& f, A&&... a) { return __ftl_std_bind(static_cast<F&&>(f), static_cast<A&&>(a)...); }
template <class R, class F, class... A> constexpr auto bind(F&& f, A&&... a) { return __ftl_std_bind<R>(static_cast<F&&>(f), static_cast<A&&>(a)...); }

/// What the function wrappers hold: two words with a small callable, or a pointer to one on the heap.
struct __ftl_fbox {
  void* __w[2];
  void* (*__m)(int, __ftl_fbox*, const __ftl_fbox*);     // 0 destroy, 1 copy from, 2 type, 3 the callable
  __ftl_fbox() noexcept : __w{}, __m(nullptr) {}
  ~__ftl_fbox() { if (__m) __m(0, this, nullptr); }
  __ftl_fbox(__ftl_fbox&& o) noexcept { __take(o); }
  __ftl_fbox(const __ftl_fbox& o) : __w{}, __m(nullptr) { if (o.__m) o.__m(1, this, &o), __m = o.__m; }
  void __take(__ftl_fbox& o) noexcept {
    __w[0] = o.__w[0], __w[1] = o.__w[1], __m = o.__m;
    o.__m = nullptr;
  }
  template <class T> static constexpr bool __in = sizeof(T) <= 2 * sizeof(void*) && alignof(T) <= alignof(void*) && is_trivially_copyable_v<T>;
  template <class T> static T* __at(const __ftl_fbox* b) noexcept {
    if constexpr (__in<T>) return (T*)(void*)b;
    else return (T*)b->__w[0];
  }
  template <class T> static void* __ops(int op, __ftl_fbox* b, const __ftl_fbox* from) {
    switch (op) {
      case 0: if constexpr (!__in<T>) delete __at<T>(b); break;
      case 1:
        if constexpr (__in<T>) b->__w[0] = from->__w[0], b->__w[1] = from->__w[1];
        else if constexpr (is_copy_constructible_v<T>) b->__w[0] = new T(*(const T*)from->__w[0]);
        break;
      case 2: return (void*)&typeid(T);
      default: return (void*)__at<T>(b);
    }
    return nullptr;
  }
  template <class T, class... A> void __make(A&&... a) {
    if constexpr (__in<T>) ::new ((void*)this) T(static_cast<A&&>(a)...);
    else __w[0] = new T(static_cast<A&&>(a)...);
    __m = &__ops<T>;
  }
};
template <class S> class function;
template <class T> inline constexpr bool __ftl_is_function = false;
template <class S> inline constexpr bool __ftl_is_function<function<S>> = true;
template <class T> constexpr bool __ftl_fn_null(const T& f) noexcept {
  if constexpr (is_pointer_v<T> || is_member_pointer_v<T>) return f == nullptr;
  else if constexpr (__ftl_is_function<T> || __ftl_is_mofn<T>) return !f;
  else return false;
}
template <class R, class... A> class function<R(A...)> {
  R (*__f)(const __ftl_fbox*, A&&...) = nullptr;
  __ftl_fbox __b;
  template <class T> static R __call(const __ftl_fbox* b, A&&... a) { return std::invoke_r<R>(*__ftl_fbox::__at<T>(b), static_cast<A&&>(a)...); }
 public:
  using result_type = R;
  function() noexcept {}
  function(decltype(nullptr)) noexcept {}
  function(const function& o) : __f(o.__f), __b(o.__b) {}
  function(function&& o) noexcept : __f(o.__f), __b(static_cast<__ftl_fbox&&>(o.__b)) { o.__f = nullptr; }
  template <class F, class D = decay_t<F>> requires(!is_same_v<remove_cvref_t<F>, function> && is_copy_constructible_v<D> && is_invocable_r_v<R, D&, A...>)
  function(F&& f) {
    if (__ftl_fn_null(f)) return;
    __b.template __make<D>(static_cast<F&&>(f));
    __f = &__call<D>;
  }
  function& operator=(const function& o) { function(o).swap(*this); return *this; }
  function& operator=(function&& o) noexcept {
    if (this != &o) {
      function t(static_cast<function&&>(o));
      t.swap(*this);
    }
    return *this;
  }
  function& operator=(decltype(nullptr)) noexcept { function().swap(*this); return *this; }
  template <class F, class D = decay_t<F>> requires(!is_same_v<remove_cvref_t<F>, function> && is_copy_constructible_v<D> && is_invocable_r_v<R, D&, A...>)
  function& operator=(F&& f) { function(static_cast<F&&>(f)).swap(*this); return *this; }
  template <class F> function& operator=(reference_wrapper<F> f) noexcept { function(f).swap(*this); return *this; }
  void swap(function& o) noexcept {
    __ftl_fbox t(static_cast<__ftl_fbox&&>(__b));
    __b.__take(o.__b), o.__b.__take(t);
    R (*f)(const __ftl_fbox*, A&&...) = __f;
    __f = o.__f, o.__f = f;
  }
  explicit operator bool() const noexcept { return __f != nullptr; }
  R operator()(A... a) const {
    if (!__f) __ftl_throw_bad_function_call();
    return __f(&__b, static_cast<A&&>(a)...);
  }
  const type_info& target_type() const noexcept { return __b.__m ? *(const type_info*)__b.__m(2, nullptr, nullptr) : typeid(void); }
  template <class T> T* target() noexcept { return __b.__m && target_type() == typeid(T) ? (T*)__b.__m(3, &__b, nullptr) : nullptr; }
  template <class T> const T* target() const noexcept { return const_cast<function*>(this)->template target<T>(); }
};
template <class S> void swap(function<S>& a, function<S>& b) noexcept { a.swap(b); }
template <class S> bool operator==(const function<S>& f, decltype(nullptr)) noexcept { return !f; }
template <class M> struct __ftl_fn_sig {};
#define __FTL_FNSIG(Q) template <class C, class R, class... A> struct __ftl_fn_sig<R (C::*)(A...) Q> { using type = R(A...); };
__FTL_FNSIG() __FTL_FNSIG(const) __FTL_FNSIG(&) __FTL_FNSIG(const&)
#undef __FTL_FNSIG
template <class R, class... A> function(R (*)(A...)) -> function<R(A...)>;
template <class F> requires requires { typename __ftl_fn_sig<decltype(&F::operator())>::type; }
function(F) -> function<typename __ftl_fn_sig<decltype(&F::operator())>::type>;

template <class S> class move_only_function;
template <class S> class copyable_function;
template <class T> inline constexpr bool __ftl_is_mofn = false;
template <class S> inline constexpr bool __ftl_is_mofn<move_only_function<S>> = true;
template <class S> inline constexpr bool __ftl_is_mofn<copyable_function<S>> = true;
template <class T> inline constexpr bool __ftl_is_inplace_t = false;
template <class T> inline constexpr bool __ftl_is_inplace_t<in_place_type_t<T>> = true;
#define __FTL_FNWRAP(W, COPY, C, Q, CALLQ, INVQ)                                                                   \
template <class R, class... A, bool NX> class W<R(A...) C Q noexcept(NX)> {                                                      \
  R (*__f)(const __ftl_fbox*, A&&...) = nullptr;                                                                       \
  __ftl_fbox __b;                                                                                                      \
  template <class T> static R __call(const __ftl_fbox* b, A&&... a) {                                                  \
    return std::invoke_r<R>(static_cast<C T INVQ>(*__ftl_fbox::__at<T>(b)), static_cast<A&&>(a)...);                    \
  }                                                                                                                    \
  template <class T> static constexpr bool __ok = NX ? is_nothrow_invocable_r_v<R, C T CALLQ, A...> && is_nothrow_invocable_r_v<R, C T INVQ, A...> : is_invocable_r_v<R, C T CALLQ, A...> && is_invocable_r_v<R, C T INVQ, A...>; \
 public:                                                                                                               \
  using result_type = R;                                                                                               \
  W() noexcept {}                                                                                                      \
  W(decltype(nullptr)) noexcept {}                                                                                     \
  W(const W& o) requires COPY : __f(o.__f), __b(o.__b) {}                                                              \
  W(W&& o) noexcept : __f(o.__f), __b(static_cast<__ftl_fbox&&>(o.__b)) { o.__f = nullptr; }                           \
  template <class F, class D = decay_t<F>>                                                                             \
  requires(!is_same_v<remove_cvref_t<F>, W> && !__ftl_is_inplace_t<remove_cvref_t<F>> && (!COPY || is_copy_constructible_v<D>) && __ok<D>) \
  W(F&& f) {                                                                                                           \
    if (__ftl_fn_null(f)) return;                                                                                      \
    __b.template __make<D>(static_cast<F&&>(f));                                                                       \
    __f = &__call<D>;                                                                                                  \
  }                                                                                                                    \
  template <class T, class... X> requires(is_constructible_v<T, X...> && __ok<T>)                                      \
  explicit W(in_place_type_t<T>, X&&... x) { __b.template __make<T>(static_cast<X&&>(x)...), __f = &__call<T>; }       \
  W& operator=(const W& o) requires COPY { W(o).swap(*this); return *this; }                                           \
  W& operator=(W&& o) noexcept { W t(static_cast<W&&>(o)); t.swap(*this); return *this; }                              \
  W& operator=(decltype(nullptr)) noexcept { W().swap(*this); return *this; }                                          \
  template <class F> requires(!is_same_v<remove_cvref_t<F>, W> && is_constructible_v<W, F>)                            \
  W& operator=(F&& f) { W(static_cast<F&&>(f)).swap(*this); return *this; }                                            \
  void swap(W& o) noexcept {                                                                                           \
    __ftl_fbox t(static_cast<__ftl_fbox&&>(__b));                                                                      \
    __b.__take(o.__b), o.__b.__take(t);                                                                                \
    auto f = __f;                                                                                                      \
    __f = o.__f, o.__f = f;                                                                                            \
  }                                                                                                                    \
  friend void swap(W& a, W& b) noexcept { a.swap(b); }                                                                 \
  explicit operator bool() const noexcept { return __f != nullptr; }                                                   \
  R operator()(A... a) C Q noexcept(NX) { return __f(&__b, static_cast<A&&>(a)...); }                                  \
  friend bool operator==(const W& f, decltype(nullptr)) noexcept { return !f; }                                        \
};
#define __FTL_FNWRAPS(W, COPY)                                                                                        \
  __FTL_FNWRAP(W, COPY, , , , &) __FTL_FNWRAP(W, COPY, const, , , &)                                           \
  __FTL_FNWRAP(W, COPY, , &, &, &) __FTL_FNWRAP(W, COPY, const, &, &, &)                                       \
  __FTL_FNWRAP(W, COPY, , &&, &&, &&) __FTL_FNWRAP(W, COPY, const, &&, &&, &&)
__FTL_FNWRAPS(move_only_function, false) __FTL_FNWRAPS(copyable_function, true)
#undef __FTL_FNWRAPS
#undef __FTL_FNWRAP

//@section *
namespace literals {
using std::operator""s;
using std::operator""sv;
using std::operator""h;
using std::operator""min;
using std::operator""ms;
using std::operator""us;
using std::operator""ns;
using std::operator""y;
using std::operator""d;
using std::operator""i;
using std::operator""il;
using std::operator""if;
namespace string_literals = std::literals;
namespace string_view_literals = std::literals;
namespace chrono_literals = std::literals;
namespace complex_literals = std::literals;
}
namespace string_literals = literals;
namespace string_view_literals = literals;
namespace chrono_literals = literals;
namespace complex_literals = literals;
namespace chrono { using namespace std::literals; }

//@section cmath math.h
inline double fabs(double x) { return __builtin_fabs(x); }
inline long double fabs(long double x) { return fabsl(x); }
template <class T> requires is_integral_v<T> double fabs(T x) { return __builtin_fabs((double)x); }
template <class T> requires is_integral_v<T> double sqrt(T x) { return sqrt((double)x); }
inline long double sqrt(long double x) { return sqrtl(x); }
// The types of <stdfloat> compute as the type of the C library that has their values.
template <class T> concept __ftl_named_float = is_same_v<T, _Float16> || is_same_v<T, __bf16> || is_same_v<T, _Float32> || is_same_v<T, _Float64>;
template <class T> using __ftl_plain_t = conditional_t<sizeof(T) == 8, double, float>;
#define __FTL_NAMED1(N) template <__ftl_named_float T> T N(T x) { return (T)N((__ftl_plain_t<T>)x); }
#define __FTL_NAMED2(N) template <__ftl_named_float T> T N(T x, T y) { return (T)N((__ftl_plain_t<T>)x, (__ftl_plain_t<T>)y); }
#define __FTL_NAMED_INT(R, N) template <__ftl_named_float T> R N(T x) { return N((double)x); }
#define __FTL_NAMED_EXP(N, E) template <__ftl_named_float T> T N(T x, E e) { return (T)N((__ftl_plain_t<T>)x, e); }
__FTL_NAMED1(sqrt) __FTL_NAMED1(fabs) __FTL_NAMED1(abs) __FTL_NAMED1(sin) __FTL_NAMED1(cos) __FTL_NAMED1(tan)
__FTL_NAMED1(asin) __FTL_NAMED1(acos) __FTL_NAMED1(atan) __FTL_NAMED1(sinh) __FTL_NAMED1(cosh) __FTL_NAMED1(tanh)
__FTL_NAMED1(asinh) __FTL_NAMED1(acosh) __FTL_NAMED1(atanh) __FTL_NAMED1(exp) __FTL_NAMED1(exp2) __FTL_NAMED1(expm1)
__FTL_NAMED1(log) __FTL_NAMED1(log2) __FTL_NAMED1(log10) __FTL_NAMED1(log1p) __FTL_NAMED1(cbrt) __FTL_NAMED1(floor)
__FTL_NAMED1(ceil) __FTL_NAMED1(round) __FTL_NAMED1(trunc) __FTL_NAMED1(rint) __FTL_NAMED1(nearbyint) __FTL_NAMED1(erf)
__FTL_NAMED1(erfc) __FTL_NAMED1(tgamma) __FTL_NAMED1(lgamma) __FTL_NAMED1(logb)
__FTL_NAMED2(pow) __FTL_NAMED2(atan2) __FTL_NAMED2(fmod) __FTL_NAMED2(hypot) __FTL_NAMED2(copysign) __FTL_NAMED2(fdim)
__FTL_NAMED2(remainder)
__FTL_NAMED_INT(int, ilogb) __FTL_NAMED_INT(long, lround) __FTL_NAMED_INT(long long, llround)
__FTL_NAMED_INT(long, lrint) __FTL_NAMED_INT(long long, llrint)
__FTL_NAMED_EXP(frexp, int*) __FTL_NAMED_EXP(ldexp, int) __FTL_NAMED_EXP(scalbn, int) __FTL_NAMED_EXP(scalbln, long)
#define __FTL_QUAD1(N) _Float128 __ftl_f128_##N(_Float128); template <class T> requires is_same_v<T, _Float128> T N(T x) { return __ftl_f128_##N(x); }
#define __FTL_QUAD2(N) _Float128 __ftl_f128_##N(_Float128, _Float128); template <class T> requires is_same_v<T, _Float128> T N(T x, T y) { return __ftl_f128_##N(x, y); }
__FTL_QUAD1(sqrt) __FTL_QUAD1(fabs) __FTL_QUAD1(sin) __FTL_QUAD1(cos) __FTL_QUAD1(tan)
__FTL_QUAD1(asin) __FTL_QUAD1(acos) __FTL_QUAD1(atan) __FTL_QUAD1(sinh) __FTL_QUAD1(cosh) __FTL_QUAD1(tanh)
__FTL_QUAD1(asinh) __FTL_QUAD1(acosh) __FTL_QUAD1(atanh) __FTL_QUAD1(exp) __FTL_QUAD1(exp2) __FTL_QUAD1(expm1)
__FTL_QUAD1(log) __FTL_QUAD1(log2) __FTL_QUAD1(log10) __FTL_QUAD1(log1p) __FTL_QUAD1(cbrt) __FTL_QUAD1(floor)
__FTL_QUAD1(ceil) __FTL_QUAD1(round) __FTL_QUAD1(trunc) __FTL_QUAD1(rint) __FTL_QUAD1(nearbyint) __FTL_QUAD1(erf)
__FTL_QUAD1(erfc) __FTL_QUAD1(tgamma) __FTL_QUAD1(lgamma) __FTL_QUAD1(logb)
__FTL_QUAD2(pow) __FTL_QUAD2(atan2) __FTL_QUAD2(fmod) __FTL_QUAD2(hypot) __FTL_QUAD2(copysign) __FTL_QUAD2(fdim)
__FTL_QUAD2(remainder)
template <class T> requires is_same_v<T, _Float128> T abs(T x) { return __ftl_f128_fabs(x); }
#undef __FTL_QUAD1
#undef __FTL_QUAD2
#undef __FTL_NAMED1
#undef __FTL_NAMED2
#undef __FTL_NAMED_INT
#undef __FTL_NAMED_EXP
template <__ftl_named_float T> T modf(T x, T* whole) {
  __ftl_plain_t<T> w, r = modf((__ftl_plain_t<T>)x, &w);
  *whole = (T)w;
  return (T)r;
}
template <__ftl_named_float T> T nextafter(T x, T y) {
  if constexpr (sizeof(T) > 2) return (T)nextafter((__ftl_plain_t<T>)x, (__ftl_plain_t<T>)y);
  else {
    if (x != x || y != y) return x + y;
    if (x == y) return y;
    short bits = __builtin_bit_cast(short, x);
    if (x == 0) bits = y > 0 ? 1 : (short)0x8001;
    else bits += (x < y) == (x > 0) ? 1 : -1;
    return __builtin_bit_cast(T, bits);
  }
}
//@section algorithm
// Pairs of integers are sorted as numbers.
inline int __ftl_radix11_u64(unsigned long* a, long n) {
  if (n > 0xffffffffL) return 0;
  unsigned* cnt = (unsigned*)calloc(6ul << 11, sizeof(unsigned));
  unsigned long* tmp = cnt ? (unsigned long*)malloc((unsigned long)n * 8) : nullptr;
  if (!tmp) { free(cnt); return 0; }
  for (long i = 0; i < n; i++)
    for (int d = 0; d < 6; d++) cnt[((unsigned long)d << 11) + (a[i] >> (11 * d) & 2047)]++;
  unsigned long *src = a, *dst = tmp;
  for (int d = 0; d < 6; d++) {
    unsigned* c = cnt + ((unsigned long)d << 11);
    int shift = 11 * d;
    if (c[src[0] >> shift & 2047] == (unsigned)n) continue;
    unsigned sum = 0;
    for (int i = 0; i < 2048; i++) { unsigned k = c[i]; c[i] = sum; sum += k; }
    for (long i = 0; i < n; i++) dst[c[src[i] >> shift & 2047]++] = src[i];
    unsigned long* t = src; src = dst; dst = t;
  }
  if (src != a) memcpy(a, src, (unsigned long)n * 8);
  free(tmp);
  free(cnt);
  return 1;
}
inline void __ftl_qsort_u64(unsigned long* a, long n) { less<unsigned long> lt; __ftl_intro_sort(a, a + n, 128, lt); }
