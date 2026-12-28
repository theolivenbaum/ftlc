// std::string. Its layout is the C runtime's struct __ftl_string: up to 22 characters in place, their number in the
// last byte; else a pointer, the length and the capacity with the sign bit set. Constant evaluation always uses the
// pointer, and one function, __ce, for all that changes.
//@section *
// Where an iterator is wanted: a literal 0 is a position first.
struct __ftl_str_at {
  const char* __p;
  constexpr __ftl_str_at(const char* p) : __p(p) {}
  constexpr operator const char*() const { return __p; }
};
template <> class basic_string<char, char_traits<char>, allocator<char>> : public __ftl_str_members<char> {
  using __m = __ftl_str_members<char>;
  __ftl_string* __r() const { return (__ftl_string*)(void*)this; }
  // With 32-bit addresses characters lie also between the pointer and the length.
  constexpr void __gap(const basic_string& o) {
    if constexpr (sizeof(char*) < 8) { if !consteval { ((int*)(void*)this)[1] = ((const int*)(const void*)&o)[1]; } }
  }
  constexpr void __zero() { __p = nullptr, __n = 0, __cap = 0; }
  constexpr void __ce(unsigned long at, unsigned long cut, const char* p, unsigned long k, bool fill = false, char c = 0) {
    unsigned long n = size(), m = n - cut + k;
    const char* o = data();
    char* d = static_cast<char*>(::operator new(m + 1));
    for (unsigned long i = 0; i < at; i++) ::new ((void*)(d + i)) char(o[i]);
    for (unsigned long i = 0; i < k; i++) ::new ((void*)(d + at + i)) char(fill ? c : p[i]);
    for (unsigned long i = at + cut; i < n; i++) ::new ((void*)(d + i - cut + k)) char(o[i]);
    ::new ((void*)(d + m)) char(0);
    if (__cap < 0) ::operator delete(__p);
    __p = d;
    __n = (long)m;
    __cap = (long)((m + 1) | 0x8000000000000000UL);
  }
  static constexpr unsigned long __len(const char* s) {
    if consteval {
      unsigned long n = 0;
      while (s[n]) ++n;
      return n;
    } else {
      return strlen(s);
    }
  }
  constexpr void __at(unsigned long pos, const char* what) const { if (pos > size()) __ftl_str_range_fail(pos, size(), what); }
  constexpr unsigned long __lim(unsigned long pos, unsigned long n) const { return n < size() - pos ? n : size() - pos; }
  constexpr basic_string& __set(const char* p, unsigned long n) {
    if consteval { __ce(0, size(), p, n); }
    else { __big(n); __ftl_str_set(__r(), p, (long)n); }
    return *this;
  }
  static constexpr void __big(unsigned long n, unsigned long have = 0) {
    if (n > 0x7ffffffffffffffeUL - have) throw length_error("basic_string::_M_create");
    if (n += have; n > (1UL << 30)) __ftl_alloc_guard((long)n, 1);
  }
  constexpr basic_string& __put(unsigned long at, unsigned long cut, const char* p, unsigned long k) {
    if consteval { __ce(at, cut, p, k); }
    else { __big(k, size() - cut); __ftl_str_splice(__r(), (long)at, (long)cut, p, (long)k); }
    return *this;
  }
  constexpr basic_string& __putn(unsigned long at, unsigned long cut, unsigned long k, char c) {
    if consteval { __ce(at, cut, nullptr, k, true, c); }
    else {
      if (at == size() && !cut) { __big(k, at); __ftl_str_resize(*this, (long)(at + k), c); return *this; }
      basic_string t(k, c);
      __put(at, cut, t.data(), k);
    }
    return *this;
  }
  static constexpr const char* __chr(const char* p, unsigned long n, char c) {
    if consteval {
      for (unsigned long i = 0; i < n; i++) if (p[i] == c) return p + i;
      return nullptr;
    } else {
      return (const char*)memchr(p, c, n);
    }
  }
  template <class T> static constexpr bool __svl = is_convertible_v<const T&, string_view> && !is_convertible_v<const T&, const char*>
      && !is_convertible_v<const T*, const basic_string*>;

 public:
  using __ftl_reloc = true_type;
  using traits_type = char_traits<char>;
  using value_type = char;
  using allocator_type = allocator<char>;
  using size_type = unsigned long;
  using difference_type = long;
  using reference = char&;
  using const_reference = const char&;
  using pointer = char*;
  using const_pointer = const char*;
  using iterator = char*;
  using const_iterator = const char*;
  using reverse_iterator = __ftl_rev<char>;
  using const_reverse_iterator = __ftl_rev<const char>;
  static constexpr size_type npos = ~0UL;

  constexpr basic_string() noexcept { __zero(); }
  constexpr explicit basic_string(const allocator<char>&) noexcept { __zero(); }
  constexpr basic_string(const basic_string& o) {
    if consteval { __zero(); __ce(0, 0, o.data(), o.size()); }
    else {
      if (o.__cap >= 0) __p = o.__p, __n = o.__n, __cap = o.__cap, __gap(o);
      else { __zero(); __ftl_str_set(__r(), o.__p, o.__n); }
    }
  }
  constexpr basic_string(const basic_string& o, const allocator<char>&) : basic_string(o) {}
  constexpr basic_string(basic_string&& o) noexcept {
    __p = o.__p, __n = o.__n, __cap = o.__cap, __gap(o);
    o.__zero();
  }
  constexpr basic_string(basic_string&& o, const allocator<char>&) noexcept : basic_string(static_cast<basic_string&&>(o)) {}
  constexpr basic_string(const basic_string& o, size_type pos, size_type n = npos, const allocator<char>& = {}) {
    __zero();
    o.__at(pos, "basic_string::basic_string");
    __set(o.data() + pos, o.__lim(pos, n));
  }
  constexpr basic_string(const basic_string& o, size_type pos, const allocator<char>&) : basic_string(o, pos) {}
  constexpr basic_string(const char* s, size_type n, const allocator<char>& = {}) {
    __zero();
    if (!s && n) throw logic_error("basic_string: construction from null is not valid");
    __set(s, n);
  }
  constexpr basic_string(const char* s, const allocator<char>& = {}) {
    __zero();
    if (!s) throw logic_error("basic_string: construction from null is not valid");
    __set(s, __len(s));
  }
  basic_string(nullptr_t) = delete;
  constexpr basic_string(size_type n, char c, const allocator<char>& = {}) {
    __zero();
    if consteval { __ce(0, 0, nullptr, n, true, c); }
    else { __big(n); __ftl_str_fill(__r(), (long)n, c); }
  }
  template <class It> requires __ftl_iter_arg<It> constexpr basic_string(It f, It l, const allocator<char>& = {}) {
    __zero();
    append(static_cast<It&&>(f), static_cast<It&&>(l));
  }
  constexpr basic_string(initializer_list<char> l, const allocator<char>& = {}) : basic_string(l.begin(), l.size()) {}
  template <class T> requires __svl<T> constexpr explicit basic_string(const T& t, const allocator<char>& = {}) {
    __zero();
    string_view v = t;
    __set(v.data(), v.size());
  }
  template <class T> requires is_convertible_v<const T&, string_view>
  constexpr basic_string(const T& t, size_type pos, size_type n, const allocator<char>& = {}) {
    __zero();
    string_view v = string_view(t).substr(pos, n);
    __set(v.data(), v.size());
  }
  template <class R> constexpr basic_string(from_range_t, R&& r, const allocator<char>& = {}) {
    __zero();
    this->append_range(static_cast<R&&>(r));
  }
  constexpr ~basic_string() {
    if consteval { if (__cap < 0) ::operator delete(__p); }
    else { if (__cap < 0) free(__p); }
  }

  constexpr basic_string& operator=(const basic_string& o) {
    if (this == &o) return *this;
    if consteval { __ce(0, size(), o.data(), o.size()); }
    else { __ftl_str_copy(__r(), o.__r()); }
    return *this;
  }
  constexpr basic_string& operator=(basic_string&& o) noexcept {
    if (this == &o) return *this;
    if consteval { if (__cap < 0) ::operator delete(__p); }
    else { if (__cap < 0) free(__p); }
    __p = o.__p, __n = o.__n, __cap = o.__cap, __gap(o);
    o.__zero();
    return *this;
  }
  constexpr basic_string& operator=(const char* s) { return __set(s, __len(s)); }
  constexpr basic_string& operator=(char c) { return __set(&c, 1); }
  basic_string& operator=(nullptr_t) = delete;
  constexpr basic_string& operator=(initializer_list<char> l) { return __set(l.begin(), l.size()); }
  template <class T> requires __svl<T> constexpr basic_string& operator=(const T& t) {
    string_view v = t;
    return __set(v.data(), v.size());
  }

  constexpr size_type size() const noexcept { return __cap < 0 ? (unsigned long)__n : (unsigned long)__cap >> 56; }
  constexpr size_type length() const noexcept { return size(); }
  [[nodiscard]] constexpr bool empty() const noexcept { return size() == 0; }
  constexpr size_type capacity() const noexcept { return __cap < 0 ? ((unsigned long)__cap & 0x7fffffffffffffffUL) - 1 : 22; }
  constexpr char* data() noexcept {
    if consteval { return __cap < 0 ? __p : __cap ? (char*)(void*)this : const_cast<char*>(""); }
    else { return __cap < 0 ? __p : (char*)(void*)this; }
  }
  constexpr const char* data() const noexcept { return const_cast<basic_string*>(this)->data(); }
  constexpr const char* c_str() const noexcept { return data(); }
  constexpr char* begin() noexcept { return data(); }
  constexpr char* end() noexcept { return data() + size(); }
  constexpr const char* begin() const noexcept { return data(); }
  constexpr const char* end() const noexcept { return data() + size(); }
  constexpr const char* cbegin() const noexcept { return data(); }
  constexpr const char* cend() const noexcept { return data() + size(); }
  constexpr reverse_iterator rbegin() noexcept { return reverse_iterator(end()); }
  constexpr reverse_iterator rend() noexcept { return reverse_iterator(begin()); }
  constexpr const_reverse_iterator rbegin() const noexcept { return const_reverse_iterator(end()); }
  constexpr const_reverse_iterator rend() const noexcept { return const_reverse_iterator(begin()); }
  constexpr const_reverse_iterator crbegin() const noexcept { return const_reverse_iterator(end()); }
  constexpr const_reverse_iterator crend() const noexcept { return const_reverse_iterator(begin()); }
  constexpr char& operator[](size_type i) noexcept { return data()[i]; }
  constexpr const char& operator[](size_type i) const noexcept { return data()[i]; }
  constexpr char& at(size_type i) {
    if (i >= size()) __ftl_sv_range("basic_string::at: __n (which is %lu) >= this->size() (which is %lu)", i, size());
    return data()[i];
  }
  constexpr const char& at(size_type i) const { return const_cast<basic_string*>(this)->at(i); }
  constexpr char& front() noexcept { return data()[0]; }
  constexpr const char& front() const noexcept { return data()[0]; }
  constexpr char& back() noexcept { return data()[size() - 1]; }
  constexpr const char& back() const noexcept { return data()[size() - 1]; }

  constexpr void clear() noexcept {
    if consteval { if (__cap < 0) __n = 0, __p[0] = 0; }
    else { __ftl_ssetlen(__r(), 0); }
  }
  constexpr void push_back(char c) {
    if consteval { __ce(size(), 0, nullptr, 1, true, c); }
    else { __ftl_str_push(__r(), c); }
  }
  constexpr void pop_back() noexcept {
    if consteval { __p[--__n] = 0; }
    else { __ftl_ssetlen(__r(), (long)size() - 1); }
  }
  constexpr void reserve(size_type n) {
    if !consteval { __big(n); __ftl_str_reserve(__r(), (long)n); }
  }
  void reserve() { shrink_to_fit(); }
  constexpr void shrink_to_fit() {
    if !consteval { __ftl_str_shrink(__r()); }
  }
  constexpr void resize(size_type n, char c = 0) {
    unsigned long o = size();
    if (n > o) __putn(o, 0, n - o, c);
    else if consteval { __ce(n, o - n, nullptr, 0); }
    else { __ftl_ssetlen(__r(), (long)n); }
  }
  constexpr void swap(basic_string& o) noexcept {
    char* p = __p;
    long n = __n, c = __cap;
    int g = 0;
    if constexpr (sizeof(char*) < 8) { if !consteval { g = ((int*)(void*)this)[1]; } }
    __p = o.__p, __n = o.__n, __cap = o.__cap, __gap(o);
    o.__p = p, o.__n = n, o.__cap = c;
    if constexpr (sizeof(char*) < 8) { if !consteval { ((int*)(void*)&o)[1] = g; } }
  }

  constexpr basic_string& append(const char* s, size_type n) {
    if consteval { __ce(size(), 0, s, n); }
    else { __big(n, size()); __ftl_str_append_raw(__r(), s, (long)n); }
    return *this;
  }
  constexpr basic_string& append(const char* s) { return append(s, __len(s)); }
  constexpr basic_string& append(const basic_string& o) { return append(o.data(), o.size()); }
  constexpr basic_string& append(const basic_string& o, size_type pos, size_type n = npos) {
    o.__at(pos, "basic_string::append");
    return append(o.data() + pos, o.__lim(pos, n));
  }
  constexpr basic_string& append(size_type n, char c) { return __putn(size(), 0, n, c); }
  constexpr basic_string& append(initializer_list<char> l) { return append(l.begin(), l.size()); }
  template <class It> requires __ftl_iter_arg<It> constexpr basic_string& append(It f, It l) {
    if constexpr (is_same_v<It, char*> || is_same_v<It, const char*>) return append((const char*)f, (unsigned long)(l - f));
    else {
      for (; f != l; ++f) push_back(static_cast<char>(*f));
      return *this;
    }
  }
  template <class T> requires __svl<T> constexpr basic_string& append(const T& t) {
    string_view v = t;
    return append(v.data(), v.size());
  }
  template <class T> requires __svl<T> constexpr basic_string& append(const T& t, size_type pos, size_type n = npos) {
    return append(string_view(t).substr(pos, n));
  }
  constexpr basic_string& operator+=(const basic_string& o) { return append(o.data(), o.size()); }
  constexpr basic_string& operator+=(const char* s) { return append(s, __len(s)); }
  constexpr basic_string& operator+=(char c) {
    push_back(c);
    return *this;
  }
  constexpr basic_string& operator+=(initializer_list<char> l) { return append(l.begin(), l.size()); }
  template <class T> requires __svl<T> constexpr basic_string& operator+=(const T& t) { return append(t); }

  constexpr basic_string& assign(const basic_string& o) { return *this = o; }
  constexpr basic_string& assign(basic_string&& o) noexcept { return *this = static_cast<basic_string&&>(o); }
  constexpr basic_string& assign(const basic_string& o, size_type pos, size_type n = npos) {
    o.__at(pos, "basic_string::assign");
    return __set(o.data() + pos, o.__lim(pos, n));
  }
  constexpr basic_string& assign(const char* s, size_type n) { return __set(s, n); }
  constexpr basic_string& assign(const char* s) { return __set(s, __len(s)); }
  constexpr basic_string& assign(size_type n, char c) { return *this = basic_string(n, c); }
  constexpr basic_string& assign(initializer_list<char> l) { return __set(l.begin(), l.size()); }
  template <class It> requires __ftl_iter_arg<It> constexpr basic_string& assign(It f, It l) { return *this = basic_string(f, l); }
  template <class T> requires __svl<T> constexpr basic_string& assign(const T& t) { return *this = t; }
  template <class T> requires __svl<T> constexpr basic_string& assign(const T& t, size_type pos, size_type n = npos) {
    return *this = string_view(t).substr(pos, n);
  }

  constexpr basic_string& insert(size_type at, const char* s, size_type n) {
    __at(at, "basic_string::insert");
    return __put(at, 0, s, n);
  }
  constexpr basic_string& insert(size_type at, const char* s) { return insert(at, s, __len(s)); }
  constexpr basic_string& insert(size_type at, const basic_string& o) { return insert(at, o.data(), o.size()); }
  constexpr basic_string& insert(size_type at, const basic_string& o, size_type pos, size_type n = npos) {
    o.__at(pos, "basic_string::insert");
    return insert(at, o.data() + pos, o.__lim(pos, n));
  }
  constexpr basic_string& insert(size_type at, size_type n, char c) {
    __at(at, "basic_string::insert");
    return __putn(at, 0, n, c);
  }
  template <class T> requires __svl<T> constexpr basic_string& insert(size_type at, const T& t) {
    string_view v = t;
    return insert(at, v.data(), v.size());
  }
  template <class T> requires __svl<T> constexpr basic_string& insert(size_type at, const T& t, size_type pos, size_type n = npos) {
    return insert(at, string_view(t).substr(pos, n));
  }
  constexpr char* insert(__ftl_str_at p, char c) { return insert(p, 1, c); }
  constexpr char* insert(__ftl_str_at p, size_type n, char c) {
    unsigned long at = (unsigned long)(p - data());
    __putn(at, 0, n, c);
    return data() + at;
  }
  template <class It> requires __ftl_iter_arg<It> constexpr char* insert(__ftl_str_at p, It f, It l) {
    unsigned long at = (unsigned long)(p - data());
    basic_string t(f, l);
    __put(at, 0, t.data(), t.size());
    return data() + at;
  }
  constexpr char* insert(__ftl_str_at p, initializer_list<char> l) { return insert(p, l.begin(), l.end()); }

  constexpr basic_string& erase(size_type at = 0, size_type n = npos) {
    __at(at, "basic_string::erase");
    return __put(at, __lim(at, n), nullptr, 0);
  }
  constexpr char* erase(__ftl_str_at p) { return erase(p, p + 1); }
  constexpr char* erase(__ftl_str_at f, __ftl_str_at l) {
    unsigned long at = (unsigned long)(f - data());
    __put(at, (unsigned long)(l - f), nullptr, 0);
    return data() + at;
  }

  constexpr basic_string& replace(size_type at, size_type cut, const char* s, size_type n) {
    __at(at, "basic_string::replace");
    return __put(at, __lim(at, cut), s, n);
  }
  constexpr basic_string& replace(size_type at, size_type cut, const char* s) { return replace(at, cut, s, __len(s)); }
  constexpr basic_string& replace(size_type at, size_type cut, const basic_string& o) { return replace(at, cut, o.data(), o.size()); }
  constexpr basic_string& replace(size_type at, size_type cut, const basic_string& o, size_type pos, size_type n = npos) {
    o.__at(pos, "basic_string::replace");
    return replace(at, cut, o.data() + pos, o.__lim(pos, n));
  }
  constexpr basic_string& replace(size_type at, size_type cut, size_type n, char c) {
    __at(at, "basic_string::replace");
    return __putn(at, __lim(at, cut), n, c);
  }
  template <class T> requires __svl<T> constexpr basic_string& replace(size_type at, size_type cut, const T& t) {
    string_view v = t;
    return replace(at, cut, v.data(), v.size());
  }
  template <class T> requires __svl<T>
  constexpr basic_string& replace(size_type at, size_type cut, const T& t, size_type pos, size_type n = npos) {
    return replace(at, cut, string_view(t).substr(pos, n));
  }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, const char* s, size_type n) {
    return replace((unsigned long)(f - data()), (unsigned long)(l - f), s, n);
  }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, const char* s) { return replace(f, l, s, __len(s)); }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, const basic_string& o) { return replace(f, l, o.data(), o.size()); }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, size_type n, char c) {
    return replace((unsigned long)(f - data()), (unsigned long)(l - f), n, c);
  }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, initializer_list<char> i) { return replace(f, l, i.begin(), i.size()); }
  template <class T> requires __svl<T> constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, const T& t) {
    string_view v = t;
    return replace(f, l, v.data(), v.size());
  }
  template <class It> requires(__ftl_iter_arg<It> && !is_convertible_v<It, const char*>)
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, It a, It b) {
    basic_string t(a, b);
    return replace(f, l, t.data(), t.size());
  }
  constexpr basic_string& replace(__ftl_str_at f, __ftl_str_at l, const char* a, const char* b) { return replace(f, l, a, (unsigned long)(b - a)); }

  constexpr basic_string substr(size_type pos = 0, size_type n = npos) const& {
    __at(pos, "basic_string::substr");
    return basic_string(data() + pos, __lim(pos, n));
  }
  constexpr basic_string substr(size_type pos = 0, size_type n = npos) && {
    __at(pos, "basic_string::substr");
    if (pos == 0 && __lim(pos, n) == size()) return static_cast<basic_string&&>(*this);
    return basic_string(data() + pos, __lim(pos, n));
  }
  constexpr size_type copy(char* d, size_type n, size_type pos = 0) const {
    __at(pos, "basic_string::copy");
    n = __lim(pos, n);
    const char* s = data() + pos;
    for (unsigned long i = 0; i < n; i++) d[i] = s[i];
    return n;
  }

  constexpr size_type find(const char* s, size_type pos, size_type n) const noexcept {
    if consteval {
      const char* d = data();
      for (unsigned long i = pos; i + n <= size(); i++) {
        unsigned long k = 0;
        while (k < n && d[i + k] == s[k]) ++k;
        if (k == n) return i;
      }
      return npos;
    } else {
      return (unsigned long)__ftl_str_find_raw(__r(), s, (long)n, (long)pos);
    }
  }
  constexpr size_type find(const char* s, size_type pos = 0) const { return find(s, pos, __len(s)); }
  constexpr size_type find(const basic_string& o, size_type pos = 0) const noexcept { return find(o.data(), pos, o.size()); }
  constexpr size_type find(char c, size_type pos = 0) const noexcept {
    if (pos >= size()) return npos;
    const char* d = data();
    const char* r = __chr(d + pos, size() - pos, c);
    return r ? (unsigned long)(r - d) : npos;
  }
  constexpr size_type rfind(const char* s, size_type pos, size_type n) const noexcept {
    unsigned long z = size();
    if (n > z) return npos;
    const char* d = data();
    for (unsigned long i = pos < z - n ? pos : z - n;; --i) {
      unsigned long k = 0;
      while (k < n && d[i + k] == s[k]) ++k;
      if (k == n) return i;
      if (i == 0) return npos;
    }
  }
  constexpr size_type rfind(const char* s, size_type pos = npos) const { return rfind(s, pos, __len(s)); }
  constexpr size_type rfind(const basic_string& o, size_type pos = npos) const noexcept { return rfind(o.data(), pos, o.size()); }
  constexpr size_type rfind(char c, size_type pos = npos) const noexcept { return rfind(&c, pos, 1); }
  constexpr size_type find_first_of(const char* s, size_type pos, size_type n) const noexcept {
    const char* d = data();
    for (unsigned long i = pos, z = size(); i < z; i++) if (__chr(s, n, d[i]) != nullptr) return i;
    return npos;
  }
  constexpr size_type find_first_of(const char* s, size_type pos = 0) const { return find_first_of(s, pos, __len(s)); }
  constexpr size_type find_first_of(const basic_string& o, size_type pos = 0) const noexcept { return find_first_of(o.data(), pos, o.size()); }
  constexpr size_type find_first_of(char c, size_type pos = 0) const noexcept { return find_first_of(&c, pos, 1); }
  constexpr size_type find_first_not_of(const char* s, size_type pos, size_type n) const noexcept {
    const char* d = data();
    for (unsigned long i = pos, z = size(); i < z; i++) if (__chr(s, n, d[i]) == nullptr) return i;
    return npos;
  }
  constexpr size_type find_first_not_of(const char* s, size_type pos = 0) const { return find_first_not_of(s, pos, __len(s)); }
  constexpr size_type find_first_not_of(const basic_string& o, size_type pos = 0) const noexcept { return find_first_not_of(o.data(), pos, o.size()); }
  constexpr size_type find_first_not_of(char c, size_type pos = 0) const noexcept { return find_first_not_of(&c, pos, 1); }
  constexpr size_type find_last_of(const char* s, size_type pos, size_type n) const noexcept {
    const char* d = data();
    for (unsigned long i = pos < size() ? pos + 1 : size(); i-- > 0;) if (__chr(s, n, d[i]) != nullptr) return i;
    return npos;
  }
  constexpr size_type find_last_of(const char* s, size_type pos = npos) const { return find_last_of(s, pos, __len(s)); }
  constexpr size_type find_last_of(const basic_string& o, size_type pos = npos) const noexcept { return find_last_of(o.data(), pos, o.size()); }
  constexpr size_type find_last_of(char c, size_type pos = npos) const noexcept { return find_last_of(&c, pos, 1); }
  constexpr size_type find_last_not_of(const char* s, size_type pos, size_type n) const noexcept {
    const char* d = data();
    for (unsigned long i = pos < size() ? pos + 1 : size(); i-- > 0;) if (__chr(s, n, d[i]) == nullptr) return i;
    return npos;
  }
  constexpr size_type find_last_not_of(const char* s, size_type pos = npos) const { return find_last_not_of(s, pos, __len(s)); }
  constexpr size_type find_last_not_of(const basic_string& o, size_type pos = npos) const noexcept { return find_last_not_of(o.data(), pos, o.size()); }
  constexpr size_type find_last_not_of(char c, size_type pos = npos) const noexcept { return find_last_not_of(&c, pos, 1); }
  template <class T> requires __svl<T> constexpr size_type find(const T& t, size_type pos = 0) const noexcept {
    string_view v = t;
    return find(v.data(), pos, v.size());
  }
  template <class T> requires __svl<T> constexpr size_type rfind(const T& t, size_type pos = npos) const noexcept {
    string_view v = t;
    return rfind(v.data(), pos, v.size());
  }
  template <class T> requires __svl<T> constexpr size_type find_first_of(const T& t, size_type pos = 0) const noexcept {
    string_view v = t;
    return find_first_of(v.data(), pos, v.size());
  }
  template <class T> requires __svl<T> constexpr size_type find_first_not_of(const T& t, size_type pos = 0) const noexcept {
    string_view v = t;
    return find_first_not_of(v.data(), pos, v.size());
  }
  template <class T> requires __svl<T> constexpr size_type find_last_of(const T& t, size_type pos = npos) const noexcept {
    string_view v = t;
    return find_last_of(v.data(), pos, v.size());
  }
  template <class T> requires __svl<T> constexpr size_type find_last_not_of(const T& t, size_type pos = npos) const noexcept {
    string_view v = t;
    return find_last_not_of(v.data(), pos, v.size());
  }

  constexpr int compare(const basic_string& o) const noexcept { return __cmp(data(), size(), o.data(), o.size()); }
  constexpr int compare(const char* s) const { return __cmp(data(), size(), s, __len(s)); }
  constexpr int compare(size_type pos, size_type n, const char* s, size_type k) const {
    __at(pos, "basic_string::compare");
    return __cmp(data() + pos, __lim(pos, n), s, k);
  }
  constexpr int compare(size_type pos, size_type n, const char* s) const { return compare(pos, n, s, __len(s)); }
  constexpr int compare(size_type pos, size_type n, const basic_string& o) const { return compare(pos, n, o.data(), o.size()); }
  constexpr int compare(size_type pos, size_type n, const basic_string& o, size_type pos2, size_type n2 = npos) const {
    o.__at(pos2, "basic_string::compare");
    return compare(pos, n, o.data() + pos2, o.__lim(pos2, n2));
  }
  template <class T> requires __svl<T> constexpr int compare(const T& t) const noexcept {
    string_view v = t;
    return __cmp(data(), size(), v.data(), v.size());
  }
  template <class T> requires __svl<T> constexpr int compare(size_type pos, size_type n, const T& t) const {
    string_view v = t;
    return compare(pos, n, v.data(), v.size());
  }
  template <class T> requires __svl<T> constexpr int compare(size_type pos, size_type n, const T& t, size_type pos2, size_type n2 = npos) const {
    return compare(pos, n, string_view(t).substr(pos2, n2));
  }
  static constexpr int __cmp(const char* a, unsigned long n, const char* b, unsigned long m) {
    if consteval {
      for (unsigned long i = 0; i < n && i < m; i++) if (a[i] != b[i]) return (unsigned char)a[i] < (unsigned char)b[i] ? -1 : 1;
      return n < m ? -1 : n > m;
    } else {
      return __ftl_cmp_bytes(a, (long)n, b, (long)m);
    }
  }
  static constexpr bool __same(const char* a, unsigned long n, const char* b, unsigned long m) {
    if (n != m) return false;
    if consteval { return __cmp(a, n, b, m) == 0; }
    else { return __ftl_memeq(a, b, (long)n); }
  }
  constexpr bool starts_with(string_view v) const noexcept { return size() >= v.size() && __same(data(), v.size(), v.data(), v.size()); }
  constexpr bool starts_with(char c) const noexcept { return !empty() && front() == c; }
  constexpr bool starts_with(const char* s) const { return starts_with(string_view(s)); }
  constexpr bool ends_with(string_view v) const noexcept { return size() >= v.size() && __same(data() + size() - v.size(), v.size(), v.data(), v.size()); }
  constexpr bool ends_with(char c) const noexcept { return !empty() && back() == c; }
  constexpr bool ends_with(const char* s) const { return ends_with(string_view(s)); }
  constexpr bool contains(string_view v) const noexcept { return find(v.data(), 0, v.size()) != npos; }
  constexpr bool contains(char c) const noexcept { return find(c) != npos; }
  constexpr bool contains(const char* s) const { return find(s) != npos; }

  friend constexpr bool operator==(const basic_string& a, const basic_string& b) noexcept {
    if consteval { return __same(a.data(), a.size(), b.data(), b.size()); }
    else { return __ftl_str_eq(a.__r(), b.__r()); }
  }
  friend constexpr bool operator==(const basic_string& a, const char* b) { return __same(a.data(), a.size(), b, __len(b)); }
  friend constexpr strong_ordering operator<=>(const basic_string& a, const basic_string& b) noexcept { return a.compare(b) <=> 0; }
  friend constexpr strong_ordering operator<=>(const basic_string& a, const char* b) { return a.compare(b) <=> 0; }
  static constexpr basic_string __cat(const char* a, unsigned long n, const char* b, unsigned long m) {
    basic_string r;
    if consteval { r.__ce(0, 0, a, n); r.__ce(n, 0, b, m); }
    else { __big(m, n); r.reserve(n + m); r.append(a, n); r.append(b, m); }
    return r;
  }
  friend constexpr basic_string operator+(const basic_string& a, const basic_string& b) { return __cat(a.data(), a.size(), b.data(), b.size()); }
  friend constexpr basic_string operator+(const basic_string& a, const char* b) { return __cat(a.data(), a.size(), b, __len(b)); }
  friend constexpr basic_string operator+(const char* a, const basic_string& b) { return __cat(a, __len(a), b.data(), b.size()); }
  friend constexpr basic_string operator+(const basic_string& a, char b) { return __cat(a.data(), a.size(), &b, 1); }
  friend constexpr basic_string operator+(char a, const basic_string& b) { return __cat(&a, 1, b.data(), b.size()); }
  friend constexpr basic_string operator+(basic_string&& a, const basic_string& b) { return static_cast<basic_string&&>(a.append(b)); }
  friend constexpr basic_string operator+(basic_string&& a, const char* b) { return static_cast<basic_string&&>(a.append(b)); }
  friend constexpr basic_string operator+(basic_string&& a, char b) { return static_cast<basic_string&&>(a += b); }
  friend constexpr basic_string operator+(basic_string&& a, basic_string&& b) { return static_cast<basic_string&&>(a.append(b)); }
  friend constexpr basic_string operator+(const basic_string& a, basic_string&& b) { return static_cast<basic_string&&>(b.insert(0, a)); }
  friend constexpr basic_string operator+(const char* a, basic_string&& b) { return static_cast<basic_string&&>(b.insert(0, a)); }
  friend constexpr basic_string operator+(char a, basic_string&& b) { return static_cast<basic_string&&>(b.insert(0, 1, a)); }
  friend constexpr void swap(basic_string& a, basic_string& b) noexcept { a.swap(b); }
  friend unsigned long __ftl_hash(const basic_string& s) noexcept { return __ftl_str_hash(s.__r()); }
};
template <class C, class Tr, class A> requires(!is_same_v<A, allocator<C>>)
class basic_string<C, Tr, A> : public __ftl_astring<C, Tr, A> {
 public:
  using __ftl_astring<C, Tr, A>::__ftl_astring;
  using __ftl_astring<C, Tr, A>::operator=;
};
