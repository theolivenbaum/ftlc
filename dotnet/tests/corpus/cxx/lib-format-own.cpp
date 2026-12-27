// Formatters of a class and of an enumeration, next to literal formats of plain types, and other parts of the library as programs use them.
#include <cstdio>
#include <string>
#include <vector>
#include <map>
#include <unordered_map>
#include <set>
#include <sstream>
#include <iomanip>
#include <numeric>
#include <ranges>
#include <algorithm>
#include <chrono>
#include <format>
#include <iostream>
struct Money { long c; }; 
template<> struct std::formatter<Money> : std::formatter<std::string> { auto format(Money m, auto& ctx) const { return std::formatter<std::string>::format(std::format("${}.{:02}", m.c/100, m.c%100), ctx); } };
enum class Col { R, G };
template<> struct std::formatter<Col, char> { bool up=false; constexpr auto parse(auto& c){ auto i=c.begin(); if(i!=c.end()&&*i=='U'){up=true;++i;} return i;} auto format(Col c, auto& ctx) const { return std::format_to(ctx.out(), "{}", up? (c==Col::R?"RED":"GREEN"):(c==Col::R?"red":"green")); } };
int main(){
 std::cout << std::format("[{:>10}] [{:*^9}] {:U} {}", Money{12345}, Money{7}, Col::R, Col::G) << '\n';
 std::string w="the quick brown the lazy dog the end"; std::map<std::string,int> m; std::istringstream is(w); for(std::string s; is>>s;) ++m[s];
 for(auto& [k,n]:m) std::cout<<std::left<<std::setw(8)<<k<<std::right<<std::setw(3)<<n<<'\n';
 std::cout << std::format("{:.3f} {:e} {:#x} {:+} {:08.2f} {} {}\n", 3.14159, 12345.678, 255, 5, -3.14159, true, 'c');
 std::vector<std::pair<std::string,int>> v(m.begin(),m.end()); std::ranges::sort(v, std::greater{}, &std::pair<std::string,int>::second); std::cout<<v[0].first<<'\n';
 using namespace std::chrono; auto d=2024y/February/29; std::cout << std::format("{:%Y-%m-%d %a} {}\n", sys_days{d}, 90min+5s);
 for (auto [i,c] : std::views::enumerate(std::string("abc"))) std::cout<<i<<c<<' '; 
 for (auto s : std::views::split(std::string_view("a,b,,c"), ',')) std::cout<<'<'<<std::string_view(s)<<'>'; std::cout<<'\n';
 std::unordered_map<std::string,std::vector<int>> g; for(int i=0;i<10;i++) g[i%2?"odd":"even"].push_back(i); std::cout<<std::accumulate(g["odd"].begin(),g["odd"].end(),0)<<' '<<std::ranges::fold_left(g["even"],0,std::plus{})<<'\n';
 int wd=6; std::cout<<std::format("{:{}}|{:<{}}|{:.{}}\n", 42, wd, "ab", 4, "abcdef", 3);
}
