// The type traits, which the reference compiler answers itself.
//@section *
template <class T> inline constexpr bool is_integral_v = __is_integral(T);
template <class T> inline constexpr bool is_floating_point_v = __is_floating_point(T);
template <class T> inline constexpr bool is_arithmetic_v = __is_arithmetic(T);
template <class T> inline constexpr bool is_pointer_v = __is_pointer(T);
template <class T> inline constexpr bool is_class_v = __is_class(T);
template <class T> inline constexpr bool is_signed_v = __is_signed(T);
template <class T> inline constexpr bool is_unsigned_v = __is_unsigned(T);
template <class T> inline constexpr bool is_void_v = __is_void(T);
template <class T> inline constexpr bool is_enum_v = __is_enum(T);
template <class T> inline constexpr bool is_reference_v = __is_reference(T);
template <class T> inline constexpr bool is_array_v = __is_array(T);
template <class T> inline constexpr bool is_const_v = __is_const(T);
template <class T> inline constexpr bool is_fundamental_v = __is_fundamental(T);
template <class T> inline constexpr bool is_scalar_v = __is_scalar(T);
template <class T> inline constexpr bool is_lvalue_reference_v = __is_lvalue_reference(T);
template <class T> inline constexpr bool is_rvalue_reference_v = __is_rvalue_reference(T);
template <class T> inline constexpr bool is_trivially_copyable_v = __is_trivially_copyable(T);
template <class T> inline constexpr bool is_trivially_copy_constructible_v = __is_trivially_copy_constructible(T);
template <class T> inline constexpr bool is_trivially_move_constructible_v = __is_trivially_move_constructible(T);
template <class T> inline constexpr bool is_trivially_copy_assignable_v = __is_trivially_copy_assignable(T);
template <class T> inline constexpr bool is_trivially_move_assignable_v = __is_trivially_move_assignable(T);
template <class T> inline constexpr bool is_trivial_v = __is_trivial(T);
template <class T> inline constexpr bool is_trivially_destructible_v = __is_trivially_destructible(T);
template <class T> inline constexpr bool is_trivially_default_constructible_v = __is_trivially_default_constructible(T);
template <class T> inline constexpr bool is_trivially_relocatable_v = __is_trivially_relocatable(T);
template <class T> inline constexpr bool is_nothrow_move_constructible_v = __is_nothrow_move_constructible(T);
template <class T> inline constexpr bool is_nothrow_copy_constructible_v = __is_nothrow_copy_constructible(T);
template <class T> inline constexpr bool is_nothrow_default_constructible_v = __is_nothrow_default_constructible(T);
template <class T> inline constexpr bool is_nothrow_destructible_v = __is_nothrow_destructible(T);
template <class T> inline constexpr bool is_nothrow_move_assignable_v = __is_nothrow_move_assignable(T);
template <class T> inline constexpr bool is_nothrow_copy_assignable_v = __is_nothrow_copy_assignable(T);
template <class T> inline constexpr bool is_default_constructible_v = __is_default_constructible(T);
template <class T> inline constexpr bool is_copy_constructible_v = __is_copy_constructible(T);
template <class T> inline constexpr bool is_move_constructible_v = __is_move_constructible(T);
template <class T> inline constexpr bool is_destructible_v = __is_destructible(T);
template <class T> inline constexpr bool is_copy_assignable_v = __is_copy_assignable(T);
template <class T> inline constexpr bool is_move_assignable_v = __is_move_assignable(T);
template <class T> inline constexpr bool is_empty_v = __is_empty(T);
template <class T> inline constexpr bool is_polymorphic_v = __is_polymorphic(T);
template <class T> inline constexpr bool is_union_v = __is_union(T);
template <class T> inline constexpr bool is_object_v = __is_object(T);
template <class T> inline constexpr bool is_member_pointer_v = __is_member_pointer(T);
template <class T> inline constexpr bool is_member_object_pointer_v = __is_member_object_pointer(T);
template <class T> inline constexpr bool is_member_function_pointer_v = __is_member_function_pointer(T);
template <class T> inline constexpr bool is_function_v = __is_function(T);
template <class T> inline constexpr bool is_standard_layout_v = __is_standard_layout(T);
template <class T> inline constexpr bool is_final_v = __is_final(T);
template <class T> inline constexpr bool is_abstract_v = __is_abstract(T);
template <class T> inline constexpr bool is_null_pointer_v = __is_null_pointer(T);
template <class T> inline constexpr bool is_compound_v = __is_compound(T);
template <class T> inline constexpr bool is_bounded_array_v = __is_bounded_array(T);
template <class T> inline constexpr bool is_unbounded_array_v = __is_unbounded_array(T);
template <class T> inline constexpr bool is_volatile_v = __is_volatile(T);
template <class T> inline constexpr bool has_unique_object_representations_v = __has_unique_object_representations(T);
template <class T> inline constexpr bool has_virtual_destructor_v = __has_virtual_destructor(T);
template <class T> inline constexpr bool is_aggregate_v = __is_aggregate(T);
template <class T> inline constexpr bool is_scoped_enum_v = __is_scoped_enum(T);
template <class T> inline constexpr bool is_implicit_lifetime_v = __is_implicit_lifetime(T);
template <class T, class U> inline constexpr bool is_same_v = __is_same(T, U);
template <class T, class U> inline constexpr bool is_base_of_v = __is_base_of(T, U);
template <class T, class U> inline constexpr bool is_convertible_v = __is_convertible(T, U);
template <class T, class U> inline constexpr bool is_nothrow_assignable_v = __is_nothrow_assignable(T, U);
template <class T, class U> inline constexpr bool is_assignable_v = __is_assignable(T, U);
template <class T, class U> inline constexpr bool is_layout_compatible_v = __is_layout_compatible(T, U);
template <class T, class... A> inline constexpr bool is_nothrow_constructible_v = __is_nothrow_constructible(T, A...);
template <class T, class... A> inline constexpr bool is_constructible_v = __is_constructible(T, A...);
/// Whether value initialization gives all bits zero without a call.
template <class T> inline constexpr bool __ftl_zero_default_v = __is_scalar(T) && !__is_member_pointer(T);
// What numeric_limits<T> says.
struct __ftl_nl_none {
  static constexpr bool is_specialized = false, is_signed = false, is_integer = false, is_exact = false, has_infinity = false, has_quiet_NaN = false,
      has_signaling_NaN = false, is_iec559 = false, is_bounded = false, is_modulo = false, has_denorm_loss = false, tinyness_before = false, traps = false;
  static constexpr int digits = 0, digits10 = 0, max_digits10 = 0, radix = 0, min_exponent = 0, min_exponent10 = 0, max_exponent = 0, max_exponent10 = 0,
      round_style = 0, has_denorm = 0;
};
template <class T> struct __ftl_numeric_limits : __ftl_nl_none {
  static constexpr T min() noexcept { return T(); }
  static constexpr T max() noexcept { return T(); }
  static constexpr T lowest() noexcept { return T(); }
  static constexpr T epsilon() noexcept { return T(); }
  static constexpr T round_error() noexcept { return T(); }
  static constexpr T infinity() noexcept { return T(); }
  static constexpr T quiet_NaN() noexcept { return T(); }
  static constexpr T signaling_NaN() noexcept { return T(); }
  static constexpr T denorm_min() noexcept { return T(); }
};
template <class T> requires(__is_integral(T)) struct __ftl_numeric_limits<T> : __ftl_nl_none {
  static constexpr bool is_specialized = true, is_signed = T(-1) < T(0), is_integer = true, is_exact = true, is_bounded = true, is_modulo = !is_signed && !__is_same(T, bool), traps = !__is_same(T, bool);
  static constexpr int digits = __is_same(T, bool) ? 1 : (int)sizeof(T) * 8 - is_signed, digits10 = digits * 643L / 2136, radix = 2;
  static constexpr T min() noexcept { return is_signed ? T(-max() - 1) : T(0); }
  static constexpr T max() noexcept {
    if constexpr (__is_same(T, bool)) return true;
    else return T(((T(1) << (digits - 1)) - 1) * 2 + 1);
  }
  static constexpr T lowest() noexcept { return min(); }
  static constexpr T epsilon() noexcept { return T(0); }
  static constexpr T round_error() noexcept { return T(0); }
  static constexpr T infinity() noexcept { return T(0); }
  static constexpr T quiet_NaN() noexcept { return T(0); }
  static constexpr T signaling_NaN() noexcept { return T(0); }
  static constexpr T denorm_min() noexcept { return T(0); }
};
struct __ftl_nl_float : __ftl_nl_none {
  static constexpr bool is_specialized = true, is_signed = true, has_infinity = true, has_quiet_NaN = true, has_signaling_NaN = true, is_iec559 = true, is_bounded = true;
  static constexpr int radix = 2, round_style = 1, has_denorm = 1;
};
#define __FTL_NL(T, P, S, B)                                                                                           \
template <> struct __ftl_numeric_limits<T> : __ftl_nl_float {                                                          \
  static constexpr int digits = P##_MANT_DIG__, digits10 = P##_DIG__, max_digits10 = P##_DECIMAL_DIG__, min_exponent = P##_MIN_EXP__, \
      min_exponent10 = P##_MIN_10_EXP__, max_exponent = P##_MAX_EXP__, max_exponent10 = P##_MAX_10_EXP__;              \
  static constexpr T min() noexcept { return P##_MIN__; }                                                              \
  static constexpr T max() noexcept { return P##_MAX__; }                                                              \
  static constexpr T lowest() noexcept { return -P##_MAX__; }                                                          \
  static constexpr T epsilon() noexcept { return P##_EPSILON__; }                                                      \
  static constexpr T round_error() noexcept { return (T)0.5; }                                                         \
  static constexpr T infinity() noexcept { return __builtin_inf##S(); }                                                \
  static constexpr T quiet_NaN() noexcept { return __builtin_nan##S(""); }                                             \
  static constexpr T signaling_NaN() noexcept { return __builtin_nans##S(""); }                                        \
  static constexpr T denorm_min() noexcept { return P##_DENORM_MIN__; }                                                \
};
__FTL_NL(float, __FLT, f, ) __FTL_NL(double, __DBL, , ) __FTL_NL(long double, __LDBL, l, )
// The types of <stdfloat> are types of their own.
__FTL_NL(_Float16, __FLT16, f16, ) __FTL_NL(__bf16, __BFLT16, f16b, ) __FTL_NL(_Float32, __FLT32, f32, ) __FTL_NL(_Float64, __FLT64, f64, ) __FTL_NL(_Float128, __FLT128, f128, )
#undef __FTL_NL
// allocator_traits::rebind_alloc without a member rebind: the allocator with another first argument.
//@replace __ftl_rebind0
template <class A, class U> struct __ftl_rebind1 { using type = A; };
template <template <class, class...> class A, class T, class... R, class U> struct __ftl_rebind1<A<T, R...>, U> { using type = A<U, R...>; };
template <class A, class U> using __ftl_rebind0 = typename __ftl_rebind1<A, U>::type;
