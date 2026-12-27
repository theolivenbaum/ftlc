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
  requires(is_lvalue_reference_v<A> && is_bounded_array_v<remove_reference_t<A>> && requires(__range_view<T*> v, Ad ad) { typename Ad::__ftl_ad; static_cast<__range_view<T*>&&>(v) | ad; })
auto operator|(A&& a, Ad ad) { return __range_view<T*>{a, a + extent_v<remove_reference_t<A>>} | ad; }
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
