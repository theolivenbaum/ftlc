// std::get of an array that is moved from or const, and what pair and tuple take out of one.
#include <array>
#include <string>
#include <tuple>
#include <utility>
#include <type_traits>
#include <cstdio>
struct A{};
struct B { int m; B(A&):m(0){} B(A&&):m(1){} B(const A&):m(2){} B(const A&&):m(3){} };
int main(){ std::array<A,2> a; const std::array<A,2> c;
 static_assert(std::is_same_v<decltype(std::get<1>(std::move(a))), A&&>); static_assert(std::is_same_v<decltype(std::get<1>(std::move(c))), const A&&>);
 printf("%d%d%d%d\n", B(std::get<1>(a)).m, B(std::get<1>(std::move(a))).m, B(std::get<1>(c)).m, B(std::get<1>(std::move(c))).m);
 std::pair<B,B> p=std::move(a), q=std::move(c), r=c, s=a; printf("%d%d%d%d\n",p.first.m,q.first.m,r.second.m,s.second.m);
 std::tuple<B,B> t=std::move(a); printf("%d\n", std::get<1>(t).m); std::array<std::string,2> z{"abcdefghijklmnopqrstuvwxyz1234567890","b"}; std::pair<std::string,std::string> y=std::move(z); printf("%d\n",(int)z[0].size()); }
