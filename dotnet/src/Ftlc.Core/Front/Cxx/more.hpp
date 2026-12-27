// Parts of the library that the port adds to or changes, read after the prelude.
//@section *
// The runtime takes a long double as the struct of its bits.
inline void __ftl_str_from_ld(__ftl_string* p, long double v) { ::__ftl_str_from_ld((struct ::__ftl_string*)(void*)p, *(const struct ::__ftl_ld*)(const void*)&v); }
//@section iterator locale ios iomanip sstream iostream fstream istream ostream streambuf filesystem syncstream spanstream
template <class Tr> basic_ostream<char, Tr>& operator<<(basic_ostream<char, Tr>& os, basic_string_view<char, Tr> s) {
  return os.__put(s.data(), (long)s.size());
}
