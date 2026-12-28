// What the library moves and what it copies.
#include <array>
#include <tuple>
#include <string>
#include <memory>
#include <cstdio>
#include <vector>
#include <variant>
#include <optional>
#include <any>
#include <functional>
#include <algorithm>
struct M { std::string s; M(const char*c):s(c){} M(M&&o):s(std::move(o.s)){o.s="moved";} M(const M&o):s(o.s+"+"){} M&operator=(M&&o){s=std::move(o.s);o.s="moved=";return *this;} M&operator=(const M&o){s=o.s+"=";return *this;} };
int main(){
 std::vector<M> v; v.reserve(8); v.emplace_back("a"); v.emplace_back("b"); v.insert(v.begin(), M("c")); v.erase(v.begin()+1); for(auto&m:v) printf("%s ", m.s.c_str()); puts("");
 auto [x,y] = std::tuple<M,M>(M("p"),M("q")); printf("%s %s\n",x.s.c_str(),y.s.c_str());
 std::optional<M> o(std::in_place,"o"); M t=std::move(*o); printf("%s %s\n",o->s.c_str(),t.s.c_str()); M u=std::move(o).value(); printf("%s\n",u.s.c_str());
 std::variant<int,M> r(std::in_place_type<M>,"r"); M k=std::get<1>(std::move(r)); printf("%s %s\n",std::get<1>(r).s.c_str(),k.s.c_str());
 std::any a=M("any"); M n=std::any_cast<M>(std::move(a)); printf("%s %s\n",std::any_cast<M&>(a).s.c_str(),n.s.c_str());
 auto f=[](M m){return m.s;}; auto tt=std::make_tuple(M("t")); printf("%s\n", std::apply(f,std::move(tt)).c_str()); printf("%s\n", std::get<0>(tt).s.c_str());
 M arr[3]={"1","2","3"}; std::rotate(arr,arr+1,arr+3); for(auto&m:arr)printf("%s ",m.s.c_str()); puts("");
 std::vector<M> z(std::make_move_iterator(arr),std::make_move_iterator(arr+3)); printf("%s %s\n",arr[0].s.c_str(),z[2].s.c_str());
 auto b=std::bind_front(f,M("bf")); printf("%s ", b().c_str()); puts(std::move(b)().c_str());
 auto p=std::make_pair(M("x"),1); auto [c,d]=std::move(p); printf("%s %s %d\n",c.s.c_str(),p.first.s.c_str(),d);
 std::array<M,2> am{"i","j"}; auto [i,j]=std::move(am); printf("%s %s\n",i.s.c_str(),am[1].s.c_str());
}
