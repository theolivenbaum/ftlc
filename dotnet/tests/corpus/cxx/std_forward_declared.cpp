// What programs declare in std themselves (doctest does).
namespace std { template <class charT> struct char_traits; template <> struct char_traits<char>; template <class charT, class traits> class basic_ostream; typedef basic_ostream<char, char_traits<char>> ostream; template <class T> class allocator; template <class T> struct hash; template <> struct hash<int>; }
std::ostream* p;
#include <functional>
#include <iostream>
#include <string>
int main() { p = &std::cout; std::string s = "ab"; *p << s << std::char_traits<char>::eof() << std::hash<int>()(4) << "\n"; }
