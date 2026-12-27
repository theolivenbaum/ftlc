// std::basic_string_view. The prelude has two classes, string_view and one for the other characters; here they are one
// template, so that programs can deduce from it.
//@replace string_view basic_string_view __ftl_ustring_view
//@drop template <class Tr> basic_ostream<char, Tr>& operator<<(basic_ostream<char, Tr>& os, string_view s) {
//@drop template <class Tr> basic_ostream<char, Tr>& operator<<(basic_ostream<char, Tr>& os, string_view s);
//@section *
template <class C, class Tr = char_traits<C>> class basic_string_view;
using string_view = basic_string_view<char, char_traits<char>>;
template <class C, class Tr = char_traits<C>> using __ftl_ustring_view = basic_string_view<C, Tr>;
template <> class basic_string_view<char, char_traits<char>> {
 public:
  const char* __p;
  unsigned long __n;
  typedef char value_type;
  typedef void __ftl_borrows;
  typedef char* pointer;
  typedef const char* const_pointer;
  typedef char& reference;
  typedef const char& const_reference;
  typedef const char* iterator;
  typedef const char* const_iterator;
  typedef char_traits<char> traits_type;
  typedef __ftl_rev<const char> reverse_iterator;
  typedef __ftl_rev<const char> const_reverse_iterator;
  typedef unsigned long size_type;
  typedef long difference_type;
  static constexpr unsigned long npos = (unsigned long)-1;
  constexpr basic_string_view() noexcept : __p(nullptr), __n(0) {}
  constexpr basic_string_view(const char* p, unsigned long n) : __p(p), __n(n) {}
  constexpr basic_string_view(const char* p) : __p(p), __n(strlen(p)) {}
  basic_string_view(decltype(nullptr)) = delete;
  template <class It, class End> requires __ftl_sv_iter<It, End, char>
  constexpr basic_string_view(It f, End l) : __p(to_address(f)), __n(l - f) {}
  template <class R> requires __ftl_sv_from_range<R, char, basic_string_view, string>
  constexpr explicit basic_string_view(R&& r) : __p(__ftl_sv_rdata(r)), __n(__ftl_sv_rsize(r)) {}
  basic_string_view(const string& s) noexcept : __p(s.data()), __n(s.size()) {}
  constexpr const char* begin() const noexcept { return __p; }
  constexpr const char* end() const noexcept { return __p + __n; }
  constexpr const char* cbegin() const noexcept { return __p; }
  constexpr const char* cend() const noexcept { return __p + __n; }
  __ftl_rev<const char> rbegin() const noexcept { return __ftl_make_rev(__p + __n); }
  __ftl_rev<const char> rend() const noexcept { return __ftl_make_rev(__p); }
  __ftl_rev<const char> crbegin() const noexcept { return __ftl_make_rev(__p + __n); }
  __ftl_rev<const char> crend() const noexcept { return __ftl_make_rev(__p); }
  constexpr unsigned long size() const noexcept { return __n; }
  constexpr unsigned long length() const noexcept { return __n; }
  constexpr unsigned long max_size() const noexcept { return 0x3ffffffffffffffbUL; }
  constexpr bool empty() const noexcept { return __n == 0; }
  constexpr const char& operator[](unsigned long i) const noexcept { return __p[i]; }
  constexpr const char& at(unsigned long i) const {
    if (i >= __n) __ftl_sv_range("basic_string_view::at: __pos (which is %lu) >= this->size() (which is %lu)", i, __n);
    return __p[i];
  }
  constexpr const char& front() const noexcept { return __p[0]; }
  constexpr const char& back() const noexcept { return __p[__n - 1]; }
  constexpr const char* data() const noexcept { return __p; }
  constexpr void remove_prefix(unsigned long k) noexcept { __p += k; __n -= k; }
  constexpr void remove_suffix(unsigned long k) noexcept { __n -= k; }
  constexpr void swap(basic_string_view& o) noexcept {
    basic_string_view t = *this;
    *this = o;
    o = t;
  }
  unsigned long copy(char* d, unsigned long k, unsigned long pos = 0) const {
    if (pos > __n) __ftl_sv_range("basic_string_view::copy: __pos (which is %lu) > __size (which is %lu)", pos, __n);
    if (k > __n - pos) k = __n - pos;
    memcpy(d, __p + pos, k);
    return k;
  }
  constexpr basic_string_view substr(unsigned long pos = 0, unsigned long k = (unsigned long)-1) const {
    if (pos > __n) __ftl_sv_range("basic_string_view::substr: __pos (which is %lu) > __size (which is %lu)", pos, __n);
    if (k > __n - pos) k = __n - pos;
    return basic_string_view(__p + pos, k);
  }
  constexpr int compare(basic_string_view o) const noexcept { return __ftl_cmp_bytes(__p, __n, o.__p, o.__n); }
  constexpr int compare(unsigned long p1, unsigned long n1, basic_string_view o) const { return substr(p1, n1).compare(o); }
  constexpr int compare(unsigned long p1, unsigned long n1, basic_string_view o, unsigned long p2, unsigned long n2) const {
    return substr(p1, n1).compare(o.substr(p2, n2));
  }
  constexpr int compare(const char* s) const { return compare(basic_string_view(s)); }
  constexpr int compare(unsigned long p1, unsigned long n1, const char* s) const { return substr(p1, n1).compare(basic_string_view(s)); }
  constexpr int compare(unsigned long p1, unsigned long n1, const char* s, unsigned long n2) const {
    return substr(p1, n1).compare(basic_string_view(s, n2));
  }
  constexpr bool starts_with(basic_string_view x) const noexcept { return __n >= x.__n && __ftl_memeq(__p, x.__p, x.__n); }
  constexpr bool starts_with(char c) const noexcept { return __n && __p[0] == c; }
  constexpr bool starts_with(const char* s) const noexcept { return starts_with(basic_string_view(s)); }
  constexpr bool ends_with(basic_string_view x) const noexcept { return __n >= x.__n && __ftl_memeq(__p + __n - x.__n, x.__p, x.__n); }
  constexpr bool ends_with(char c) const noexcept { return __n && __p[__n - 1] == c; }
  constexpr bool ends_with(const char* s) const noexcept { return ends_with(basic_string_view(s)); }
  constexpr bool contains(basic_string_view x) const noexcept { return __ftl_find_raw(__p, __n, x.__p, x.__n, 0) >= 0; }
  constexpr bool contains(char c) const noexcept { return __ftl_find_raw(__p, __n, &c, 1, 0) >= 0; }
  constexpr bool contains(const char* s) const noexcept { return contains(basic_string_view(s)); }
  constexpr unsigned long find(basic_string_view x, unsigned long pos = 0) const noexcept { return __ftl_find_raw(__p, __n, x.__p, x.__n, pos); }
  constexpr unsigned long find(char c, unsigned long pos = 0) const noexcept {
    if (pos >= __n) return -1;
    return __ftl_index_of(__p, pos, __n, c);
  }
  constexpr unsigned long find(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_find_raw(__p, __n, s, k, pos); }
  constexpr unsigned long find(const char* s, unsigned long pos = 0) const noexcept { return __ftl_find_raw(__p, __n, s, strlen(s), pos); }
  constexpr unsigned long rfind(basic_string_view x, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_rfind(__p, __n, x.__p, x.__n, pos); }
  constexpr unsigned long rfind(char c, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_rfind_char(__p, __n, c, pos); }
  constexpr unsigned long rfind(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_sv_rfind(__p, __n, s, k, pos); }
  constexpr unsigned long rfind(const char* s, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_rfind(__p, __n, s, strlen(s), pos); }
  constexpr unsigned long find_first_of(basic_string_view x, unsigned long pos = 0) const noexcept { return __ftl_sv_find_of(__p, __n, x.__p, x.__n, pos, true, true); }
  constexpr unsigned long find_first_of(char c, unsigned long pos = 0) const noexcept { return __ftl_sv_find_char_of(__p, __n, c, pos, true, true); }
  constexpr unsigned long find_first_of(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_sv_find_of(__p, __n, s, k, pos, true, true); }
  constexpr unsigned long find_first_of(const char* s, unsigned long pos = 0) const noexcept { return __ftl_sv_find_of(__p, __n, s, strlen(s), pos, true, true); }
  constexpr unsigned long find_last_of(basic_string_view x, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_of(__p, __n, x.__p, x.__n, pos, true, false); }
  constexpr unsigned long find_last_of(char c, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_char_of(__p, __n, c, pos, true, false); }
  constexpr unsigned long find_last_of(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_sv_find_of(__p, __n, s, k, pos, true, false); }
  constexpr unsigned long find_last_of(const char* s, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_of(__p, __n, s, strlen(s), pos, true, false); }
  constexpr unsigned long find_first_not_of(basic_string_view x, unsigned long pos = 0) const noexcept { return __ftl_sv_find_of(__p, __n, x.__p, x.__n, pos, false, true); }
  constexpr unsigned long find_first_not_of(char c, unsigned long pos = 0) const noexcept { return __ftl_sv_find_char_of(__p, __n, c, pos, false, true); }
  constexpr unsigned long find_first_not_of(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_sv_find_of(__p, __n, s, k, pos, false, true); }
  constexpr unsigned long find_first_not_of(const char* s, unsigned long pos = 0) const noexcept { return __ftl_sv_find_of(__p, __n, s, strlen(s), pos, false, true); }
  constexpr unsigned long find_last_not_of(basic_string_view x, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_of(__p, __n, x.__p, x.__n, pos, false, false); }
  constexpr unsigned long find_last_not_of(char c, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_char_of(__p, __n, c, pos, false, false); }
  constexpr unsigned long find_last_not_of(const char* s, unsigned long pos, unsigned long k) const noexcept { return __ftl_sv_find_of(__p, __n, s, k, pos, false, false); }
  constexpr unsigned long find_last_not_of(const char* s, unsigned long pos = (unsigned long)-1) const noexcept { return __ftl_sv_find_of(__p, __n, s, strlen(s), pos, false, false); }
};
template <class C, class Tr> class basic_string_view {
  const C* p_ = nullptr;
  unsigned long n_ = 0;

 public:
  using value_type = C;
  using traits_type = Tr;
  using size_type = unsigned long;
  using pointer = C*;
  using const_pointer = const C*;
  using reference = C&;
  using const_reference = const C&;
  using difference_type = long;
  using iterator = const C*;
  using const_iterator = const C*;
  using reverse_iterator = __ftl_rev<const C>;
  using const_reverse_iterator = __ftl_rev<const C>;
  using __ftl_borrows = void;
  static constexpr size_type npos = (size_type)-1;
  constexpr basic_string_view() noexcept {}
  constexpr basic_string_view(const C* p, size_type n) : p_(p), n_(n) {}
  constexpr basic_string_view(const C* p) : p_(p), n_(Tr::length(p)) {}
  template <class It, class End> requires __ftl_sv_iter<It, End, C>
  constexpr basic_string_view(It f, End l) : p_(to_address(f)), n_(l - f) {}
  template <class R> requires __ftl_sv_from_range<R, C, basic_string_view, basic_string<C, Tr>>
  constexpr explicit basic_string_view(R&& r) : p_(__ftl_sv_rdata(r)), n_(__ftl_sv_rsize(r)) {}
  template <class A> basic_string_view(const basic_string<C, Tr, A>& s) noexcept : p_(s.data()), n_(s.size()) {}
  constexpr size_type size() const noexcept { return n_; }
  constexpr size_type length() const noexcept { return n_; }
  constexpr bool empty() const noexcept { return n_ == 0; }
  constexpr const C* data() const noexcept { return p_; }
  constexpr const C* begin() const noexcept { return p_; }
  __ftl_rev<const C> rbegin() const noexcept { return __ftl_make_rev(p_ + n_); }
  __ftl_rev<const C> rend() const noexcept { return __ftl_make_rev(p_); }
  __ftl_rev<const C> crbegin() const noexcept { return __ftl_make_rev(p_ + n_); }
  __ftl_rev<const C> crend() const noexcept { return __ftl_make_rev(p_); }
  constexpr const C* end() const noexcept { return p_ + n_; }
  constexpr const C& operator[](size_type i) const noexcept { return p_[i]; }
  constexpr const C& front() const noexcept { return p_[0]; }
  constexpr const C& back() const noexcept { return p_[n_ - 1]; }
  constexpr void remove_prefix(size_type k) noexcept { p_ += k, n_ -= k; }
  constexpr void remove_suffix(size_type k) noexcept { n_ -= k; }
  constexpr basic_string_view substr(size_type pos = 0, size_type k = npos) const {
    if (pos > n_) __ftl_sv_range("basic_string_view::substr: __pos (which is %lu) > __size (which is %lu)", pos, n_);
    return basic_string_view(p_ + pos, k < n_ - pos ? k : n_ - pos);
  }
  constexpr int compare(basic_string_view o) const noexcept {
    size_type k = n_ < o.n_ ? n_ : o.n_;
    if (int r = Tr::compare(p_, o.p_, k)) return r;
    return __ftl_len_cmp(n_, o.n_);
  }
  constexpr bool starts_with(basic_string_view o) const noexcept { return o.n_ <= n_ && Tr::compare(p_, o.p_, o.n_) == 0; }
  constexpr bool ends_with(basic_string_view o) const noexcept {
    return o.n_ <= n_ && Tr::compare(p_ + n_ - o.n_, o.p_, o.n_) == 0;
  }
  constexpr bool starts_with(C c) const noexcept { return n_ && Tr::eq(p_[0], c); }
  constexpr bool ends_with(C c) const noexcept { return n_ && Tr::eq(p_[n_ - 1], c); }
  constexpr bool starts_with(const C* p) const noexcept { return starts_with(basic_string_view(p)); }
  constexpr bool ends_with(const C* p) const noexcept { return ends_with(basic_string_view(p)); }
  constexpr bool contains(basic_string_view o) const noexcept { return find(o) != npos; }
  constexpr bool contains(C c) const noexcept { return find(c) != npos; }
  constexpr bool contains(const C* p) const noexcept { return find(basic_string_view(p)) != npos; }
  constexpr const C& at(size_type i) const {
    if (i >= n_) __ftl_sv_range("basic_string_view::at: __pos (which is %lu) >= this->size() (which is %lu)", i, n_);
    return p_[i];
  }
  constexpr const C* cbegin() const noexcept { return p_; }
  constexpr const C* cend() const noexcept { return p_ + n_; }
  constexpr size_type max_size() const noexcept { return ((size_type)-1 - 16) / sizeof(C) / 4; }
  constexpr void swap(basic_string_view& o) noexcept {
    basic_string_view t = *this;
    *this = o, o = t;
  }
  constexpr size_type copy(C* d, size_type k, size_type pos = 0) const {
    if (pos > n_) __ftl_sv_range("basic_string_view::copy: __pos (which is %lu) > __size (which is %lu)", pos, n_);
    if (k > n_ - pos) k = n_ - pos;
    Tr::copy(d, p_ + pos, k);
    return k;
  }
  constexpr int compare(size_type pos, size_type k, basic_string_view o) const { return substr(pos, k).compare(o); }
  constexpr int compare(size_type pos, size_type k, basic_string_view o, size_type pos2, size_type k2) const {
    return substr(pos, k).compare(o.substr(pos2, k2));
  }
  constexpr int compare(const C* p) const { return compare(basic_string_view(p)); }
  constexpr int compare(size_type pos, size_type k, const C* p) const { return substr(pos, k).compare(basic_string_view(p)); }
  constexpr int compare(size_type pos, size_type k, const C* p, size_type k2) const {
    return substr(pos, k).compare(basic_string_view(p, k2));
  }
  constexpr size_type find(const C* p, size_type pos, size_type k) const noexcept { return find(basic_string_view(p, k), pos); }
  constexpr size_type find(const C* p, size_type pos = 0) const noexcept { return find(basic_string_view(p), pos); }
  constexpr size_type rfind(C c, size_type pos = npos) const noexcept {
    if (!n_) return npos;
    for (size_type i = pos < n_ - 1 ? pos : n_ - 1;; --i) {
      if (Tr::eq(p_[i], c)) return i;
      if (!i) return npos;
    }
  }
  constexpr size_type rfind(basic_string_view o, size_type pos = npos) const noexcept {
    if (o.n_ > n_) return npos;
    for (size_type i = pos < n_ - o.n_ ? pos : n_ - o.n_;; --i) {
      if (Tr::compare(p_ + i, o.p_, o.n_) == 0) return i;
      if (!i) return npos;
    }
  }
  constexpr size_type rfind(const C* p, size_type pos = npos) const noexcept { return rfind(basic_string_view(p), pos); }
  constexpr size_type rfind(const C* p, size_type pos, size_type k) const noexcept { return rfind(basic_string_view(p, k), pos); }
  constexpr size_type __scan(basic_string_view set, size_type pos, bool in, bool back) const {
    if (!n_) return npos;
    if (!back) {
      for (size_type i = pos; i < n_; ++i)
        if ((Tr::find(set.p_, set.n_, p_[i]) != nullptr) == in) return i;
      return npos;
    }
    for (size_type i = pos < n_ - 1 ? pos : n_ - 1;; --i) {
      if ((Tr::find(set.p_, set.n_, p_[i]) != nullptr) == in) return i;
      if (!i) return npos;
    }
  }
  constexpr size_type find_first_of(basic_string_view s, size_type pos = 0) const noexcept { return __scan(s, pos, true, false); }
  constexpr size_type find_last_of(basic_string_view s, size_type pos = npos) const noexcept { return __scan(s, pos, true, true); }
  constexpr size_type find_first_not_of(basic_string_view s, size_type pos = 0) const noexcept {
    return __scan(s, pos, false, false);
  }
  constexpr size_type find_last_not_of(basic_string_view s, size_type pos = npos) const noexcept {
    return __scan(s, pos, false, true);
  }
  constexpr size_type find_first_of(C c, size_type pos = 0) const noexcept { return __scan(basic_string_view(&c, 1), pos, true, false); }
  constexpr size_type find_last_of(C c, size_type pos = npos) const noexcept { return __scan(basic_string_view(&c, 1), pos, true, true); }
  constexpr size_type find_first_not_of(C c, size_type pos = 0) const noexcept {
    return __scan(basic_string_view(&c, 1), pos, false, false);
  }
  constexpr size_type find_last_not_of(C c, size_type pos = npos) const noexcept {
    return __scan(basic_string_view(&c, 1), pos, false, true);
  }
  constexpr size_type find(C c, size_type pos = 0) const noexcept {
    if (pos >= n_) return npos;
    const C* r = Tr::find(p_ + pos, n_ - pos, c);
    return r ? (size_type)(r - p_) : npos;
  }
  constexpr size_type find(basic_string_view o, size_type pos = 0) const noexcept {
    if (o.n_ == 0) return pos <= n_ ? pos : npos;
    for (size_type i = pos; o.n_ <= n_ && i <= n_ - o.n_; ++i) {
      const C* r = Tr::find(p_ + i, n_ - o.n_ + 1 - i, o.p_[0]);
      if (!r) return npos;
      i = (size_type)(r - p_);
      if (Tr::compare(r + 1, o.p_ + 1, o.n_ - 1) == 0) return i;
    }
    return npos;
  }
  friend constexpr bool operator==(basic_string_view a, basic_string_view b) noexcept {
    return a.n_ == b.n_ && a.compare(b) == 0;
  }
  friend constexpr bool operator!=(basic_string_view a, basic_string_view b) noexcept { return !(a == b); }
  friend unsigned long __ftl_hash(basic_string_view v) {
    return __ftl_hash_bytes(reinterpret_cast<const char*>(v.p_), static_cast<long>(v.n_ * sizeof(C)));
  }
  friend constexpr bool operator<(basic_string_view a, basic_string_view b) noexcept { return a.compare(b) < 0; }
  friend constexpr bool operator>(basic_string_view a, basic_string_view b) noexcept { return a.compare(b) > 0; }
  friend constexpr bool operator<=(basic_string_view a, basic_string_view b) noexcept { return a.compare(b) <= 0; }
  friend constexpr bool operator>=(basic_string_view a, basic_string_view b) noexcept { return a.compare(b) >= 0; }
  friend constexpr auto operator<=>(basic_string_view a, basic_string_view b) noexcept { return __ftl_str_order<Tr>(a.compare(b)); }
  template <class A> friend bool operator==(const basic_string<C, Tr, A>& a, basic_string_view b) {
    return basic_string_view(a) == b;
  }
  template <class A> friend auto operator<=>(const basic_string<C, Tr, A>& a, basic_string_view b) { return basic_string_view(a) <=> b; }
};
template <class It, class End> requires(contiguous_iterator<It> && sized_sentinel_for<End, It>)
basic_string_view(It, End) -> basic_string_view<iter_value_t<It>>;
template <class R> requires contiguous_iterator<decltype(begin(declval<R&>()))>
basic_string_view(R&&) -> basic_string_view<iter_value_t<decltype(begin(declval<R&>()))>>;
inline constexpr strong_ordering operator<=>(string_view a, string_view b) noexcept { return a.compare(b) <=> 0; }
