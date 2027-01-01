// Parts of the library that the port adds to or changes, read after the prelude.
//@section *
// The runtime takes a long double as the struct of its bits.
inline void __ftl_str_from_ld(__ftl_string* p, long double v) { ::__ftl_str_from_ld((struct ::__ftl_string*)(void*)p, *(const struct ::__ftl_ld*)(const void*)&v); }
// A program's specialization of iterator_traits tells the difference of an iterator that does not itself.
template <class I> requires(__is_ftl_user_special(iterator_traits<I>) && !requires { requires is_integral_v<decltype(declval<const I&>() - declval<const I&>())>; })
struct __ftl_iter_diff_sub<I> { using difference_type = typename iterator_traits<I>::difference_type; };
// What throws nothing says so (fmt asks std::is_nothrow_assignable).
//@change     constexpr reference& operator=(bool v) { ==>     constexpr reference& operator=(bool v) noexcept {
//@change     constexpr reference& operator=(const reference& o) { ==>     constexpr reference& operator=(const reference& o) noexcept {
//@change enum class memory_order : int { relaxed, consume, acquire, release, acq_rel, seq_cst }; ==> enum class memory_order : int { relaxed, consume, acquire, release, acq_rel, seq_cst, memory_order_relaxed = relaxed, memory_order_consume = consume, memory_order_acquire = acquire, memory_order_release = release, memory_order_acq_rel = acq_rel, memory_order_seq_cst = seq_cst };
//@change   path(const char8_t* s, format = auto_format) : __s((const char*)s) {} ==>   path(const char8_t* s, format = auto_format) : __s((const char*)s) {} template <class C, class Tr> requires is_same_v<C, char8_t> path(const basic_string_view<C, Tr>& s, format = auto_format) : __s((const char*)s.data(), s.size()) {} template <class C, class Tr> requires(is_same_v<C, wchar_t> || is_same_v<C, char16_t> || is_same_v<C, char32_t>) path(const basic_string_view<C, Tr>& s, format = auto_format) : __s(__narrow(s.data(), s.size())) {}
//@change if constexpr (is_same_v<Ad, __reverse_ad> && requires { __r->rbegin(); }) ==> if constexpr (is_same_v<Ad, __reverse_ad> && requires { requires is_same_v<decltype(__r->rbegin()), reverse_iterator<decltype(__r->begin())>>; })
//@change if constexpr (is_same_v<Ad, __reverse_ad> && requires { __r->rend(); }) ==> if constexpr (is_same_v<Ad, __reverse_ad> && requires { requires is_same_v<decltype(__r->rend()), reverse_iterator<decltype(__r->begin())>>; })
//@change     constexpr operator bool() const { return __s->__get(__i); } ==>     constexpr operator bool() const noexcept { return __s->__get(__i); }
//@change     constexpr reference& flip() { ==>     constexpr reference& flip() noexcept {
//@change inline char* __cxa_demangle(const char*, char*, size_t*, int* status) { ==> inline char* __cxa_demangle(const char* m, char* b, size_t* n, int* status) { return std::__ftl_demangle(m, b, n, status);
//@section cxxabi.h
// The names that typeid gives and those of functions, written as GCC's library writes them. What is not known fails.
class __ftl_demangler {
  // A type stands around its name: void (*x)(int). __k: 1 a function or an array, 2 one that something points to already.
  struct __T { string __l, __r; int __k = 0; };
  const char* __p; bool __ok = true, __tmpl = false, __nocv = false, __conv = false; string __cv; int __depth = 0;
  vector<__T> __subs, __args;
  void __fail() { __ok = false; }
  bool __at(const char* s) { unsigned long n = ::strlen(s); if (::strncmp(__p, s, n) != 0) return false; __p += n; return true; }
  static bool __digit(char c) { return c >= '0' && c <= '9'; }
  long __num() { long v = 0; if (!__digit(*__p)) __fail(); while (__digit(*__p) && v < 100000000) v = v * 10 + *__p++ - '0'; return v; }
  // _ is 0, 0_ is 1 ...
  long __seq(int base) { if (*__p == '_') { ++__p; return 0; } long v = 0; while (__digit(*__p) || (base == 36 && *__p >= 'A' && *__p <= 'Z')) { v = v * base + (__digit(*__p) ? *__p - '0' : *__p - 'A' + 10); ++__p; } if (!__at("_")) __fail(); return v + 1; }
  static string __last(const string& s) {
    long e = (long)s.size(), d = 0;
    if (e && s[e - 1] == '>') { while (e > 0) { --e; if (s[e] == '>') ++d; if (s[e] == '<' && --d == 0) break; } }
    long b = e; d = 0;
    while (b > 0 && !(d == 0 && s[b - 1] == ':')) { --b; if (s[b] == ')' || s[b] == '>' || s[b] == '}') ++d; if (s[b] == '(' || s[b] == '<' || s[b] == '{') --d; }
    return s.substr(b, e - b);
  }
  string __source() {
    long n = __num();
    if (!__ok || ::strlen(__p) < (unsigned long)n) { __fail(); return {}; }
    string s(__p, n); __p += n;
    if (s.size() >= 10 && s.compare(0, 8, "_GLOBAL_") == 0 && s[9] == 'N') s = "(anonymous namespace)";
    while (*__p == 'B') { ++__p; s += "[abi:"; s += __source(); s += "]"; }
    return s;
  }
  string __operator() {
    static constexpr const char* const ops[] = {"nw new", "na new[]", "dl delete", "da delete[]", "ng-", "ad&", "de*", "co~", "pl+", "mi-", "ml*", "dv/", "rm%", "an&", "or|", "eo^", "aS=", "pL+=", "mI-=", "mL*=", "dV/=", "rM%=", "aN&=", "oR|=", "eO^=", "ls<<", "rs>>", "lS<<=", "rS>>=", "eq==", "ne!=", "lt<", "gt>", "le<=", "ge>=", "ss<=>", "nt!", "aa&&", "oo||", "pp++", "mm--", "cm,", "pm->*", "pt->", "cl()", "ix[]", "aw co_await", "ps+"};
    if (__at("cv")) { __conv = true; bool t = __tmpl; string s = "operator " + __text(__type()); __tmpl = t; return s; }
    if (__at("li")) return "operator\"\" " + __source();
    for (const char* o : ops) if (__p[0] == o[0] && __p[0] && __p[1] == o[1]) { __p += 2; return string("operator") + (o + 2); }
    __fail(); return {};
  }
  string __unqualified(const string& in) {
    __tmpl = false;
    if (*__p == 'L') ++__p;
    if (__digit(*__p)) return __source();
    if (*__p == 'C' && __p[1] >= '1' && __p[1] <= '5') { __p += 2; __nocv = true; return __last(in); }
    if (*__p == 'D' && __p[1] >= '0' && __p[1] <= '5') { __p += 2; __nocv = true; return "~" + __last(in); }
    if (__at("Ut")) return "{unnamed type#" + to_string(__seq(10) + 1) + "}";
    if (__at("Ul")) { string s = "{lambda" + __params(); ++__p; return s + "#" + to_string(__seq(10) + 1) + "}"; }
    return __operator();
  }
  void __add(const string& s) { __subs.push_back({s, {}, 0}); }
  string __targs() {
    vector<__T> a; string s = "<"; bool first = true;
    ++__p;
    while (__ok && *__p != 'E') __targ(a, s, first);
    if (*__p) ++__p;
    if (s.back() == '>') s += ' ';
    s += '>';
    __args = static_cast<vector<__T>&&>(a);
    __tmpl = true;
    return s;
  }
  void __targ(vector<__T>& a, string& s, bool& first) {
    if (__at("J")) {
      string in; bool f = true; vector<__T> none;
      while (__ok && *__p != 'E') __targ(none, in, f);
      if (*__p) ++__p;
      if (!in.empty()) { if (!first) s += ", "; first = false; s += in; }
      a.push_back({in, {}, 0});
      return;
    }
    __T t = *__p == 'L' ? __T{__literal(), {}, 0} : *__p == 'X' ? (__fail(), __T()) : __type();
    if (!first) s += ", ";
    first = false;
    s += __text(t);
    a.push_back(static_cast<__T&&>(t));
  }
  string __literal() {
    ++__p;
    if (__at("_Z")) { string s = __encoding(); if (!__at("E")) __fail(); return s; }
    char c = *__p;
    bool lower = c >= 'a' && c <= 'z';
    string t = __text(__type()), v;
    if (*__p == 'n') { v = "-"; ++__p; }
    while (*__p && *__p != 'E') v += *__p++;
    if (!__at("E")) __fail();
    if (c == 'b' && (v == "0" || v == "1")) return v == "1" ? "true" : "false";
    if (c == 'D' && t == "decltype(nullptr)") return "(" + t + ")" + (v.empty() ? "0" : v);
    if (lower) switch (c) { case 'i': return v; case 'j': return v + "u"; case 'l': return v + "l"; case 'm': return v + "ul"; case 'x': return v + "ll"; case 'y': return v + "ull"; }
    if (c == 'd' || c == 'f' || c == 'e') return "(" + t + ")[" + v + "]";
    return "(" + t + ")" + v;
  }
  static string __text(const __T& t) { return t.__l + t.__r; }
  __T __point(__T t, const char* s) {
    if (t.__k == 1) { t.__l += t.__r[0] == '(' ? "(" : " ("; t.__r = ")" + t.__r; t.__k = 2; }
    t.__l += s;
    return t;
  }
  string __params() {
    string s = "(";
    if (*__p == 'v' && (__p[1] == 'E' || __p[1] == '.' || !__p[1])) ++__p;
    else for (bool first = true; __ok && *__p && *__p != 'E' && *__p != '.' && !((*__p == 'R' || *__p == 'O') && __p[1] == 'E');) { string a = __text(__type()); if (!first && !a.empty()) s += ", "; if (!a.empty()) first = false; s += a; }
    return s + ")";
  }
  __T __type() {
    if (++__depth > 200) __fail();
    __T t = __ok ? __type1() : __T();
    --__depth;
    return t;
  }
  __T __kept(__T t) { __subs.push_back(t); return t; }
  __T __type1() {
    static constexpr const char* const plain[] = {"signed char", "bool", "char", "double", "long double", "float", "__float128", "unsigned char", "int", "unsigned int", nullptr, "long", "unsigned long", "__int128", "unsigned __int128", nullptr, nullptr, nullptr, "short", "unsigned short", nullptr, "void", "wchar_t", "long long", "unsigned long long", "..."};
    char c = *__p;
    if (c >= 'a' && c <= 'z' && plain[c - 'a']) { ++__p; return {plain[c - 'a'], {}, 0}; }
    switch (c) {
      case 'P': { ++__p; return __kept(__point(__type(), "*")); }
      case 'R': { ++__p; return __kept(__point(__type(), "&")); }
      case 'O': { ++__p; return __kept(__point(__type(), "&&")); }
      case 'C': { ++__p; __T t = __type(); t.__l += " _Complex"; return __kept(t); }
      case 'r': case 'V': case 'K': {
        string q;
        if (__at("r")) q = " __restrict";
        if (__at("V")) q = " volatile" + q;
        if (__at("K")) q = " const" + q;
        __T t = __type();
        if (t.__k == 1 && !t.__r.empty() && t.__r[0] == '(') t.__r += q; else t.__l += q;
        return __kept(t);
      }
      case 'A': {
        ++__p; string n; while (__digit(*__p)) n += *__p++;
        if (!__at("_")) __fail();
        __T t = __type();
        bool inner = t.__k == 1;
        t.__r = (inner ? "[" : " [") + n + "]" + (inner && !t.__r.empty() && t.__r[0] == ' ' ? t.__r.substr(1) : t.__r);
        if (inner) t.__r = " " + t.__r;
        t.__k = 1;
        return __kept(t);
      }
      case 'M': {
        ++__p; string in = __text(__type()); __T t = __type();
        if (t.__k == 1) return __kept(__point(t, (in + "::*").c_str()));
        t.__l += " " + in + "::*";
        return __kept(t);
      }
      case 'F': return __kept(__function(""));
      case 'T': {
        ++__p; long k = __seq(10);
        if (k >= (long)__args.size()) { __fail(); return {}; }
        __T t = __args[k];
        __subs.push_back(t);
        if (*__p == 'I') { t = {__text(t) + __targs(), {}, 0}; __subs.push_back(t); }
        return t;
      }
      case 'D': {
        char d = __p[1];
        if (d == 'o') { __p += 2; return __kept(__function(" noexcept")); }
        const char* n = d == 'n' ? "decltype(nullptr)" : d == 'i' ? "char32_t" : d == 's' ? "char16_t" : d == 'u' ? "char8_t" : d == 'a' ? "auto" : d == 'c' ? "decltype(auto)" : d == 'h' ? "half" : d == 'f' ? "decimal32" : d == 'd' ? "decimal64" : d == 'e' ? "decimal128" : nullptr;
        if (n) { __p += 2; return {n, {}, 0}; }
        if (__at("Dp")) { __T t = __type(); return t; }
        if (__at("DF")) { string n2 = "_Float" + to_string(__num()); if (__at("x")) n2 += "x"; else if (__at("b")) n2 = "std::bfloat16_t"; else if (!__at("_")) __fail(); return {n2, {}, 0}; }
        __fail(); return {};
      }
    }
    bool sub = c == 'S' && __p[1] != 't';
    unsigned long had = __subs.size();
    if (sub) {
      string s = __substitution();
      __T whole = had && __whole < had ? __subs[__whole] : __T{s, {}, 0};
      if (*__p != 'I') return __whole == ~0ul ? __T{s, {}, 0} : whole;
      return __kept({__text(whole) + __targs(), {}, 0});
    }
    string s = __name(true);
    return {s, {}, 0};
  }
  __T __function(const char* after) {
    if (!__at("F")) __fail();
    __at("Y");
    __T r = __type();
    string a = __params();
    const char* q = __at("R") ? " &" : __at("O") ? " &&" : "";
    if (!__at("E")) __fail();
    return {r.__k == 2 ? r.__l : r.__l + " ", a + q + after + r.__r, 1};
  }
  unsigned long __whole = ~0ul;
  string __substitution() {
    ++__p; __whole = ~0ul;
    switch (*__p) {
      case 't': ++__p; return "std";
      case 'a': ++__p; return "std::allocator";
      case 'b': ++__p; return "std::basic_string";
      case 's': ++__p; return *__p == 'C' || *__p == 'D' ? "std::basic_string<char, std::char_traits<char>, std::allocator<char> >" : "std::string";
      case 'i': ++__p; return "std::istream";
      case 'o': ++__p; return "std::ostream";
      case 'd': ++__p; return "std::iostream";
    }
    long k = __seq(36);
    if (k >= (long)__subs.size()) { __fail(); return {}; }
    __whole = k;
    return __text(__subs[k]);
  }
  // type: the whole name may be named again, too.
  string __name(bool type) {
    if (__at("N")) {
      string q, s;
      if (__at("r")) q = " __restrict";
      if (__at("V")) q = " volatile" + q;
      if (__at("K")) q = " const" + q;
      if (__at("R")) q += " &"; else if (__at("O")) q += " &&";
      bool first = true;
      while (__ok && *__p != 'E') {
        if (*__p == 'S') { s = __substitution(); first = false; continue; }
        if (*__p == 'T') { s = __text(__type1()); first = false; continue; }
        if (*__p == 'I') { if (!s.empty() && s.back() == '<') s += ' '; s += __targs(); }
        else { string u = __unqualified(s); s = first ? u : s + "::" + u; }
        first = false;
        if (*__p != 'E' || type) __add(s);
      }
      if (*__p) ++__p;
      __cv = q;
      return s;
    }
    if (__at("Z")) {
      string f = __encoding(), s;
      if (!__at("E")) __fail();
      if (__at("s")) s = f + "::string literal";
      else {
        if (*__p == 'd') { ++__p; __seq(10); }
        __cv.clear();
        s = f + "::" + __name(false);
      }
      if (__at("__")) { __num(); __at("_"); } else if (*__p == '_') { ++__p; __num(); }
      if (type) __add(s);
      return s;
    }
    string s;
    bool known = false;
    if (*__p == 'S' && __p[1] == 't') { __p += 2; s = "std::" + __unqualified({}); }
    else if (*__p == 'S') { s = __substitution(); known = true; }
    else s = __unqualified({});
    if (*__p == 'I') { if (!known) __add(s); if (!s.empty() && s.back() == '<') s += ' '; s += __targs(); if (type) __add(s); }
    else if (type && !known) __add(s);
    return s;
  }
  static constexpr bool __special(char c) { return c == 'V' || c == 'T' || c == 'I' || c == 'S'; }
  string __encoding() {
    if (*__p == 'T' && __special(__p[1])) {
      const char* n = __p[1] == 'V' ? "vtable for " : __p[1] == 'T' ? "VTT for " : __p[1] == 'I' ? "typeinfo for " : "typeinfo name for ";
      __p += 2;
      return n + __text(__type());
    }
    if (__at("GV")) return "guard variable for " + __name(false);
    __nocv = __conv = __tmpl = false; __cv.clear();
    string s = __name(false), q = __cv;
    if (*__p == 0 || *__p == 'E' || *__p == '.') return s + q;
    if (__tmpl && !__nocv && !__conv) {
      __T r = __type();
      string a = __params();
      return r.__l + (r.__k == 2 ? "" : " ") + s + a + q + r.__r;
    }
    return s + __params() + q;
  }
 public:
  string __run(const char* m, bool& ok) {
    __p = m;
    string s = __at("_Z") ? __encoding() : __text(__type());
    if (*__p == '.') { s += " [clone " + string(__p) + "]"; __p += ::strlen(__p); }
    ok = __ok && *__p == 0;
    return s;
  }
};
inline char* __ftl_demangle(const char* m, char* b, unsigned long* n, int* status) {
  int none; if (!status) status = &none;
  if (!m || (b && !n)) { *status = -3; return nullptr; }
  bool ok = false;
  string s = __ftl_demangler().__run(m, ok);
  if (!ok) { *status = -2; return nullptr; }
  if (!b || *n < s.size() + 1) {
    b = (char*)::realloc(b, s.size() + 1);
    if (!b) { *status = -1; return nullptr; }
    if (n) *n = s.size() + 1;
  }
  ::memcpy(b, s.c_str(), s.size() + 1);
  *status = 0;
  return b;
}
//@section-c execinfo.h
// No frames: what programs that print them must expect.
inline int backtrace(void**, int) { return 0; }
inline char** backtrace_symbols(void* const*, int) { return nullptr; }
inline void backtrace_symbols_fd(void* const*, int, int) {}
//@section iterator locale ios iomanip sstream iostream fstream istream ostream streambuf filesystem syncstream spanstream
template <class Tr> basic_ostream<char, Tr>& operator<<(basic_ostream<char, Tr>& os, basic_string_view<char, Tr> s) {
  return os.__put(s.data(), (long)s.size());
}
//@drop template <class S> requires is_base_of_v<ios_base, S> void swap(S& a, S& b) { a.swap(b); }
//@section vector deque queue stack list forward_list map set memory_resource scoped_allocator @alloc
template <class C> constexpr auto __ftl_seq3(const C& a, const C& b) {
  using R = decltype(__ftl_tup3w(*a.begin(), *b.begin()));
  auto i = a.begin(), ie = a.end();
  auto j = b.begin(), je = b.end();
  for (; i != ie && j != je; ++i, ++j)
    if (R c = __ftl_tup3w(*i, *j); c != 0) return c;
  return R(i != ie ? strong_ordering::greater : j != je ? strong_ordering::less : strong_ordering::equal);
}
template <class C> requires(is_base_of_v<__ftl_seq_ops<C>, C> && __ftl_synth3_ok<typename C::value_type, typename C::value_type>)
auto operator<=>(const C& a, const C& b) { return __ftl_seq3(a, b); }
template <class T> requires __ftl_synth3_ok<T, T> constexpr auto operator<=>(const vector<T>& a, const vector<T>& b) { return __ftl_seq3(a, b); }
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
