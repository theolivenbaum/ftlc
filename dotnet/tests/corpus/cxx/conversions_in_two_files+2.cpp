struct Any {
  int v;
  operator bool() const { return v != 0; }
  operator const char*() const { return v ? "text" : "none"; }
  explicit operator double() const { return v / 2.0; }
  template<class T> explicit operator T*() const { static T x; x = T(v + sizeof(T)); return &x; }
};
int other(const Any& a) {
  bool b = a;
  const char* s = a;
  return b + s[0] + int(double(a) * 10) + *static_cast<short*>(a);
}
