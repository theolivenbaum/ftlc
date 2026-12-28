// std::vector. Its layout is the C runtime's struct __ftl_vec, whose functions do the work for elements that may
// be moved as bytes; __ftl_vec_members, of the library, does the rest. In constant evaluation all goes by __splice.
//@section *
// What v[i] is: for vector<bool>, whose elements are bytes here, an object that assigns to the element it was made for.
class __ftl_bool_ref {
  bool* __b;

 public:
  constexpr explicit __ftl_bool_ref(bool& b) noexcept : __b(&b) {}
  constexpr __ftl_bool_ref(const __ftl_bool_ref&) = default;
  constexpr operator bool() const noexcept { return *__b; }
  constexpr __ftl_bool_ref& operator=(bool v) noexcept { *__b = v; return *this; }
  constexpr const __ftl_bool_ref& operator=(bool v) const noexcept { *__b = v; return *this; }
  constexpr __ftl_bool_ref& operator=(const __ftl_bool_ref& o) noexcept { *__b = *o.__b; return *this; }
  constexpr void flip() noexcept { *__b = !*__b; }
  friend constexpr void swap(__ftl_bool_ref a, __ftl_bool_ref b) noexcept { bool t = a; a = bool(b); b = t; }
  friend constexpr void swap(__ftl_bool_ref a, bool& b) noexcept { bool t = a; a = b; b = t; }
  friend constexpr void swap(bool& a, __ftl_bool_ref b) noexcept { bool t = a; a = bool(b); b = t; }
};
template <class T> struct __ftl_elem { using ref = T&; using cref = const T&; };
template <> struct __ftl_elem<bool> { using ref = __ftl_bool_ref; using cref = bool; };
template <class T> class vector<T, allocator<T>> : public __ftl_vec_members<T> {
  using A = allocator<T>;
  using __m = __ftl_vec_members<T>;
  using __m::__p;
  using __m::__n;
  using __m::__cap;

 public:
  using __ftl_reloc = true_type;
  using value_type = T;
  using allocator_type = A;
  using size_type = unsigned long;
  using difference_type = long;
  using reference = typename __ftl_elem<T>::ref;
  using const_reference = typename __ftl_elem<T>::cref;
  using pointer = T*;
  using const_pointer = const T*;
  using iterator = T*;
  using const_iterator = const T*;
  using reverse_iterator = __ftl_rev<T>;
  using const_reverse_iterator = __ftl_rev<const T>;

 private:
  static constexpr T* __get(long n) {
    if consteval { return n ? static_cast<T*>(::operator new((unsigned long)n * sizeof(T))) : nullptr; }
    else { return n ? __m::__block(n) : nullptr; }
  }
  static constexpr void __drop(T* p) {
    if consteval { if (p) ::operator delete(p); }
    else { free(p); }
  }
  static constexpr void __kill(T* p, long n) {
    if constexpr (!is_trivially_destructible_v<T>) for (long i = 0; i < n; i++) p[i].~T();
  }
  constexpr void __start(unsigned long n) {
    if (n > this->max_size()) throw length_error("cannot create std::vector larger than max_size()");
    if (n > (1UL << 30) / sizeof(T)) __ftl_alloc_guard((long)n, (long)sizeof(T));
    __p = __get((long)n);
    __n = 0;
    __cap = (long)n;
  }
  /// Elements from `f`, into room that is there.
  template <class It> constexpr void __copy(It f, long n) {
    if !consteval {
      if constexpr (is_trivially_copyable_v<T> && (is_same_v<It, const T*> || is_same_v<It, T*>)) {
        if (n) __builtin_memcpy((void*)(__p + __n), (const void*)f, (unsigned long)n * sizeof(T));
        __n += n;
        return;
      }
    }
    if constexpr (is_nothrow_constructible_v<T, decltype(*f)>) {
      for (; n > 0; --n, ++f) ::new ((void*)(__p + __n)) T(*f), ++__n;
    } else {
      try {
        for (; n > 0; --n, ++f) ::new ((void*)(__p + __n)) T(*f), ++__n;
      } catch (...) {
        __leave();
        throw;
      }
    }
  }
  template <class... X> constexpr void __repeat(long n, const X&... x) {
    if constexpr (is_nothrow_constructible_v<T, const X&...>) {
      for (; n > 0; --n) ::new ((void*)(__p + __n)) T(x...), ++__n;
    } else {
      try {
        for (; n > 0; --n) ::new ((void*)(__p + __n)) T(x...), ++__n;
      } catch (...) {
        __leave();
        throw;
      }
    }
  }
  constexpr void __leave() noexcept {
    __kill(__p, __n);
    __drop(__p);
    __p = nullptr;
    __n = __cap = 0;
  }
  /// For constant evaluation: `cut` elements at `at` become `k` that `make` constructs.
  template <class F> constexpr T* __splice(long at, long cut, long k, F make, long cap = 0) {
    long n = __n - cut + k;
    if (cap < n) cap = n > 2 * __n ? n : 2 * __n;
    T* d = __get(cap);
    for (long i = 0; i < k; i++) make(d + at + i, i);
    for (long i = 0; i < at; i++) ::new ((void*)(d + i)) T(std::move_if_noexcept(__p[i]));
    for (long i = at + cut; i < __n; i++) ::new ((void*)(d + i - cut + k)) T(std::move_if_noexcept(__p[i]));
    __kill(__p, __n);
    __drop(__p);
    __p = d;
    __n = n;
    __cap = cap;
    return d + at;
  }

 public:
  constexpr vector() noexcept { __p = nullptr, __n = 0, __cap = 0; }
  constexpr explicit vector(const A&) noexcept : vector() {}
  constexpr explicit vector(size_type n, const A& = A()) {
    __start(n);
    if !consteval {
      if constexpr (__ftl_zero_default_v<T>) {
        if (n) __builtin_memset((void*)__p, 0, n * sizeof(T));
        __n = (long)n;
        return;
      }
    }
    __repeat((long)n);
  }
  constexpr vector(size_type n, const T& x, const A& = A()) {
    if !consteval {
      if constexpr (is_scalar_v<T> && sizeof(T) <= 16) {
        __p = nullptr, __n = 0, __cap = 0;
        __m::assign(n, x);
        return;
      }
    }
    __start(n);
    __repeat((long)n, x);
  }
  template <class It> requires __ftl_iter_arg<It> constexpr vector(It f, It l, const A& = A()) {
    if constexpr (__ftl_fwd17<It>()) {
      long n = 0;
      if constexpr (requires { l - f; }) n = l - f;
      else for (It i = f; i != l; ++i) ++n;
      __start((unsigned long)n);
      __copy(static_cast<It&&>(f), n);
    } else {
      __p = nullptr, __n = 0, __cap = 0;
      try {
        for (; f != l; ++f) emplace_back(*f);
      } catch (...) {
        __leave();
        throw;
      }
    }
  }
  constexpr vector(initializer_list<T> l, const A& = A()) {
    __start(l.size());
    __copy(l.begin(), (long)l.size());
  }
  constexpr vector(const vector& o) {
    __start((unsigned long)o.__n);
    __copy((const T*)o.__p, o.__n);
  }
  constexpr vector(const vector& o, const A&) : vector(o) {}
  constexpr vector(vector&& o) noexcept {
    __p = o.__p, __n = o.__n, __cap = o.__cap;
    o.__p = nullptr, o.__n = 0, o.__cap = 0;
  }
  constexpr vector(vector&& o, const A&) noexcept : vector(static_cast<vector&&>(o)) {}
  template <class R> constexpr vector(from_range_t, R&& r, const A& = A()) : vector() { append_range(static_cast<R&&>(r)); }
  constexpr ~vector() {
    __kill(__p, __n);
    __drop(__p);
  }
  constexpr vector& operator=(const vector& o) {
    if (this == &o) return *this;
    if consteval { return *this = vector(o); }
    else { assign(o.begin(), o.end()); }
    return *this;
  }
  constexpr vector& operator=(vector&& o) noexcept {
    if (this == &o) return *this;
    T* p = __p;
    long n = __n;
    __p = o.__p, __n = o.__n, __cap = o.__cap;
    o.__p = nullptr, o.__n = 0, o.__cap = 0;
    __kill(p, n);
    __drop(p);
    return *this;
  }
  constexpr vector& operator=(initializer_list<T> l) {
    assign(l);
    return *this;
  }

  constexpr T* begin() noexcept { return __p; }
  constexpr T* end() noexcept { return __p + __n; }
  constexpr const T* begin() const noexcept { return __p; }
  constexpr const T* end() const noexcept { return __p + __n; }
  constexpr const T* cbegin() const noexcept { return __p; }
  constexpr const T* cend() const noexcept { return __p + __n; }
  constexpr reverse_iterator rbegin() noexcept { return reverse_iterator(__p + __n); }
  constexpr reverse_iterator rend() noexcept { return reverse_iterator(__p); }
  constexpr const_reverse_iterator rbegin() const noexcept { return const_reverse_iterator(__p + __n); }
  constexpr const_reverse_iterator rend() const noexcept { return const_reverse_iterator(__p); }
  constexpr const_reverse_iterator crbegin() const noexcept { return const_reverse_iterator(__p + __n); }
  constexpr const_reverse_iterator crend() const noexcept { return const_reverse_iterator(__p); }
  [[nodiscard]] constexpr bool empty() const noexcept { return __n == 0; }
  constexpr size_type size() const noexcept { return (unsigned long)__n; }
  constexpr size_type capacity() const noexcept { return (unsigned long)__cap; }
  constexpr T* data() noexcept { return __p; }
  constexpr const T* data() const noexcept { return __p; }
  constexpr reference operator[](size_type i) noexcept { return reference(__p[i]); }
  constexpr const_reference operator[](size_type i) const noexcept { return const_reference(__p[i]); }
  constexpr reference at(size_type i) {
    if (i >= size()) __ftl_sv_range("vector::_M_range_check: __n (which is %lu) >= this->size() (which is %lu)", i, size());
    return reference(__p[i]);
  }
  constexpr const_reference at(size_type i) const {
    if (i >= size()) __ftl_sv_range("vector::_M_range_check: __n (which is %lu) >= this->size() (which is %lu)", i, size());
    return const_reference(__p[i]);
  }
  constexpr reference front() noexcept { return reference(*__p); }
  constexpr const_reference front() const noexcept { return const_reference(*__p); }
  constexpr reference back() noexcept { return reference(__p[__n - 1]); }
  constexpr const_reference back() const noexcept { return const_reference(__p[__n - 1]); }

  constexpr void clear() noexcept {
    __kill(__p, __n);
    __n = 0;
  }
  constexpr void pop_back() noexcept {
    --__n;
    __kill(__p + __n, 1);
  }
  template <class... X> constexpr reference emplace_back(X&&... x) {
    if (__n < __cap) {
      T* s = ::new ((void*)(__p + __n)) T(static_cast<X&&>(x)...);
      ++__n;
      return reference(*s);
    }
    if consteval {
      return reference(*__splice(__n, 0, 1, [&](T* p, long) { ::new ((void*)p) T(static_cast<X&&>(x)...); }));
    } else {
      return reference(__m::emplace_back(static_cast<X&&>(x)...));
    }
  }
  constexpr void push_back(const T& x) { emplace_back(x); }
  constexpr void push_back(T&& x) { emplace_back(static_cast<T&&>(x)); }
  template <class... X> constexpr T* emplace(const T* pos, X&&... x) {
    if consteval { return __splice(pos - __p, 0, 1, [&](T* p, long) { ::new ((void*)p) T(static_cast<X&&>(x)...); }); }
    else { return __m::emplace(pos, static_cast<X&&>(x)...); }
  }
  constexpr T* insert(const T* pos, const T& x) {
    if consteval { return __splice(pos - __p, 0, 1, [&](T* p, long) { ::new ((void*)p) T(x); }); }
    else { return __m::insert(pos, x); }
  }
  constexpr T* insert(const T* pos, T&& x) {
    if consteval { return __splice(pos - __p, 0, 1, [&](T* p, long) { ::new ((void*)p) T(static_cast<T&&>(x)); }); }
    else { return __m::insert(pos, static_cast<T&&>(x)); }
  }
  constexpr T* insert(const T* pos, size_type n, const T& x) {
    if consteval { return __splice(pos - __p, 0, (long)n, [&](T* p, long) { ::new ((void*)p) T(x); }); }
    else { return __m::insert(pos, n, x); }
  }
  template <class It> requires __ftl_iter_arg<It> constexpr T* insert(const T* pos, It f, It l) {
    if consteval {
      vector t(f, l);
      return __splice(pos - __p, 0, t.__n, [&](T* p, long i) { ::new ((void*)p) T(static_cast<T&&>(t.__p[i])); });
    } else {
      return __m::insert(pos, f, l);
    }
  }
  constexpr T* insert(const T* pos, initializer_list<T> l) { return insert(pos, l.begin(), l.end()); }
  constexpr T* erase(const T* pos) { return erase(pos, pos + 1); }
  constexpr T* erase(const T* f, const T* l) {
    if consteval { return __splice(f - __p, l - f, 0, [](T*, long) {}); }
    else { return f == l ? const_cast<T*>(f) : f + 1 == l ? __m::erase(f) : __m::erase(f, l); }
  }
  constexpr void reserve(size_type n) {
    if consteval { if ((long)n > __cap) __splice(0, 0, 0, [](T*, long) {}, (long)n); }
    else { __m::reserve(n); }
  }
  constexpr void resize(size_type n) {
    if consteval {
      if ((long)n <= __n) __kill(__p + n, __n - (long)n), __n = (long)n;
      else __splice(__n, 0, (long)n - __n, [](T* p, long) { ::new ((void*)p) T(); });
    } else {
      __m::resize(n);
    }
  }
  constexpr void resize(size_type n, const T& x) {
    if consteval {
      if ((long)n <= __n) __kill(__p + n, __n - (long)n), __n = (long)n;
      else __splice(__n, 0, (long)n - __n, [&](T* p, long) { ::new ((void*)p) T(x); });
    } else {
      __m::resize(n, x);
    }
  }
  constexpr void assign(size_type n, const T& x) {
    if consteval { *this = vector(n, x); }
    else { __m::assign(n, x); }
  }
  template <class It> requires __ftl_iter_arg<It> constexpr void assign(It f, It l) {
    if consteval { *this = vector(f, l); }
    else { __m::assign(f, l); }
  }
  constexpr void assign(initializer_list<T> l) { assign(l.begin(), l.end()); }
  constexpr void shrink_to_fit() {
    if !consteval { __m::shrink_to_fit(); }
  }
  template <class R> constexpr void append_range(R&& r) {
    if consteval { for (auto&& x : r) emplace_back(static_cast<decltype(x)>(x)); }
    else { __m::append_range(static_cast<R&&>(r)); }
  }
  constexpr void flip() noexcept requires is_same_v<T, bool> { for (long i = 0; i < __n; i++) __p[i] = !__p[i]; }
  static constexpr void swap(reference a, reference b) noexcept requires is_same_v<T, bool> { bool t = a; a = bool(b); b = t; }
  constexpr void swap(vector& o) noexcept {
    T* p = __p;
    long n = __n, c = __cap;
    __p = o.__p, __n = o.__n, __cap = o.__cap;
    o.__p = p, o.__n = n, o.__cap = c;
  }
  friend constexpr void swap(vector& a, vector& b) noexcept { a.swap(b); }
};
// The library's insertion builds what v[0] is: here a bool, not the proxy.
template <class A, class X> void __ftl_vec_put(vector<bool, A>& v, X&& x) {
  __ftl_vraw* r = (__ftl_vraw*)(void*)&v;
  ((bool*)r->p)[r->n++] = static_cast<bool>(x);
}
template <class C> struct formatter<__ftl_bool_ref, C> : formatter<bool, C> {
  template <class X> auto format(__ftl_bool_ref r, X& c) const { return formatter<bool, C>::format(bool(r), c); }
};
