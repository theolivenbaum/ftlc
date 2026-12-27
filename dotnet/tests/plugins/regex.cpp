// Fixed and random patterns of the re plugin on some texts; the expected output is that of the original.
#include <cstdio>
#include <string_view>
#include <cstring>
template<class R> void run(int id, const R& r, std::string_view s){
 auto f=r.search(s); std::printf("%d %d %d %zu %zu %zu",id,(int)r.match(s),(int)f.found,f.begin,f.end,r.count(s));
 if(auto g=r.search_groups(s)) for(auto x:g) std::printf(" [%.*s]",(int)x.size(),x.data()?x.data():"");
 std::printf("\n"); }
static const char* const texts[]={"","a","b","abc","aabbcc","xxay","foo a.txt bar","2026-12-23 GET /i 200 12ms\n","hello HeLLo","abcabcab x","aaaaaaaaaaaaaaaaab","x_9 \t-c","needle in a needle","me@you.com, you@me.com","abababababababababababababac","dcba\ndcba"};
void t0(){ auto r = re`\d+(\.\d+)?`; for (auto t: texts) run(0,r,t); }
void t1(){ auto r = re`[a-z]+`; for (auto t: texts) run(1,r,t); }
void t2(){ auto r = re`(\d{4})-(\d\d)-(\d\d) (GET|POST) (\S+) (\d{3}) (\d+)ms`; for (auto t: texts) run(2,r,t); }
void t3(){ auto r = re`[^\n]+`; for (auto t: texts) run(3,r,t); }
void t4(){ auto r = re`a.*b|a`; for (auto t: texts) run(4,r,t); }
void t5(){ auto r = re`^abc$`; for (auto t: texts) run(5,r,t); }
void t6(){ auto r = re`(a|b)*?c`; for (auto t: texts) run(6,r,t); }
void t7(){ auto r = re`(?i)hello`; for (auto t: texts) run(7,r,t); }
void t8(){ auto r = re`(a*)*`; for (auto t: texts) run(8,r,t); }
void t9(){ auto r = re`(|a)+b`; for (auto t: texts) run(9,r,t); }
void t10(){ auto r = re`x{2,5}?y`; for (auto t: texts) run(10,r,t); }
void t11(){ auto r = re`[^a-z\d_-]`; for (auto t: texts) run(11,r,t); }
void t12(){ auto r = re`\x41[\x42-\x44]`; for (auto t: texts) run(12,r,t); }
void t13(){ auto r = re`é+`; for (auto t: texts) run(13,r,t); }
void t14(){ auto r = re`(a?){3}b`; for (auto t: texts) run(14,r,t); }
void t15(){ auto r = re`foo|bar|baz|qux`; for (auto t: texts) run(15,r,t); }
void t16(){ auto r = re`needle`; for (auto t: texts) run(16,r,t); }
void t17(){ auto r = re`(?:ab|cd)+$`; for (auto t: texts) run(17,r,t); }
void t18(){ auto r = re`(?:)`; for (auto t: texts) run(18,r,t); }
void t19(){ auto r = re`^`; for (auto t: texts) run(19,r,t); }
void t20(){ auto r = re`$`; for (auto t: texts) run(20,r,t); }
void t21(){ auto r = re`(^a|b$)+`; for (auto t: texts) run(21,r,t); }
void t22(){ auto r = re`([a-c]*x){1,40}y`; for (auto t: texts) run(22,r,t); }
void t23(){ auto r = re`(a|aa)+$`; for (auto t: texts) run(23,r,t); }
void t24(){ auto r = re`[ab]{0,6}a[ab]{8}`; for (auto t: texts) run(24,r,t); }
void t25(){ auto r = re`.*\.txt`; for (auto t: texts) run(25,r,t); }
void t26(){ auto r = re`(\w+)@(\w+)\.com`; for (auto t: texts) run(26,r,t); }
void t27(){ auto r = re`[\w\W]`; for (auto t: texts) run(27,r,t); }
void t28(){ auto r = re`\$\{|\{x\}`; for (auto t: texts) run(28,r,t); }
void t29(){ auto r = re`(a|b|c|d|e)*abcde`; for (auto t: texts) run(29,r,t); }
void t30(){ auto r = re`(x+x+)+y`; for (auto t: texts) run(30,r,t); }
void t31(){ auto r = re`[ab]*a[ab]{9}c`; for (auto t: texts) run(31,r,t); }
void t32(){ auto r = re`[a-c]`; for (auto t: texts) run(32,r,t); }
void t33(){ auto r = re`x+[ab]{2}`; for (auto t: texts) run(33,r,t); }
void t34(){ auto r = re`(?:|a((?:b*?[\w]*?.d)()$)([^ab][\w]c??x)+d|)+?d{2}c{1,3}[\d]+?`; for (auto t: texts) run(34,r,t); }
void t35(){ auto r = re`[^a-c]{2}`; for (auto t: texts) run(35,r,t); }
void t36(){ auto r = re`d(b?(?:(?:$xa)x[\d](?:[^\w]*x??a)|c)(.+cx{2,}|([\s_].[\w].)b))|()|(c[a-c]*?[^\w])()(d[^\d]b?){1,3}`; for (auto t: texts) run(36,r,t); }
void t37(){ auto r = re`d[a-c]+^[ab]*?`; for (auto t: texts) run(37,r,t); }
void t38(){ auto r = re`([a-c][^\s_]db)((.)[^a-c](?:)a).d`; for (auto t: texts) run(38,r,t); }
void t39(){ auto r = re`xcb(?:(?:a)??(a|(x)[\s_][^\d])|x()+?(c).)+?|`; for (auto t: texts) run(39,r,t); }
void t40(){ auto r = re`cc*?(|d(?:b?|c|([b-dx]*x)){1,3}){2}`; for (auto t: texts) run(40,r,t); }
void t41(){ auto r = re`d[ab]?[^a-c]((?:ca(x*c?){2}(?:.+?)|[\d]+?)([^\s_]()xx{2,})a)|(?:)`; for (auto t: texts) run(41,r,t); }
void t42(){ auto r = re`(?:.+|a()(..x)?[^\w]|).(?:c.{2,}|[\d]{1,3}){2,}d|()(x+)((?:[\d]??(a[\s_]??){2}x{2}|c+?b+?)[^\d]d|^(cx{1,3}[^b-dx]+?[b-dx]|(.).{1,3}[ab]??)[^b-dx](?:[\d]*.[a-c]*?|[^\d]a{2}d)){2,}`; for (auto t: texts) run(42,r,t); }
void t43(){ auto r = re`(?:^)d*(?:|c[a-c]{2,}|(?:||[^b-dx]b(?:[\d]a{2}|[\s_]{2}[^ab]+?).*?)*?(?:).*?.)?|(?:[ab]|a[\s_]|(d*(?:|bc[\s_][^ab]{1,3}){2}|d*)a+c)*((||(d[^ab]+?b|da)){2}(?:[^a-c](?:.[ab]b)a(?:[^ab][ab]*?){2}|xa|){1,3})()`; for (auto t: texts) run(43,r,t); }
void t44(){ auto r = re`(?:)`; for (auto t: texts) run(44,r,t); }
void t45(){ auto r = re`x+`; for (auto t: texts) run(45,r,t); }
void t46(){ auto r = re`da??()+?()`; for (auto t: texts) run(46,r,t); }
void t47(){}
void t48(){ auto r = re`c[^\d]|((d?|[\d]a)??x{2,}b+|a{1,3}(([^\d]{2,}))x[ab]?)|d+?(^(([\d]*|c??a+?|dba*c??)[^\w]??|b*?d?c(?:xd*||))(?:))`; for (auto t: texts) run(48,r,t); }
void t49(){ auto r = re`[^\w]+?`; for (auto t: texts) run(49,r,t); }
void t50(){ auto r = re`d(|(a+?)(cb{2,}(?:c{2})*?[^\d]|)[\w])`; for (auto t: texts) run(50,r,t); }
void t51(){ auto r = re`x(?:ca*a??(|(?:)+c([^b-dx]+?a)|xx)){2,}c(b$a{1,3}(x?(?:[\d]a[^\d])[b-dx]+?))|[\d]*`; for (auto t: texts) run(51,r,t); }
void t52(){ auto r = re`[\d]bc((b|^()+(?:d+a{2})(.|[^\w][\d]d)|b.+bb{2})(c|a{2,}([^\w]{1,3}.x{1,3}[\d])x|){2}[a-c][^\w]*?){2}`; for (auto t: texts) run(52,r,t); }
void t53(){ auto r = re`d|(b(xdc|bc)[^\d])??|d??`; for (auto t: texts) run(53,r,t); }
void t54(){ auto r = re`x*(?:x*?(x+))c*?$`; for (auto t: texts) run(54,r,t); }
void t55(){ auto r = re`(.{1,3}d?^)??.d[ab]`; for (auto t: texts) run(55,r,t); }
void t56(){ auto r = re`(?:)`; for (auto t: texts) run(56,r,t); }
void t57(){ auto r = re`|a.|`; for (auto t: texts) run(57,r,t); }
void t58(){ auto r = re`c??[b-dx][b-dx]{1,3}`; for (auto t: texts) run(58,r,t); }
void t59(){ auto r = re`.{2,}[\s_]|`; for (auto t: texts) run(59,r,t); }
void t60(){ auto r = re`[^ab]`; for (auto t: texts) run(60,r,t); }
void t61(){ auto r = re`(?:)`; for (auto t: texts) run(61,r,t); }
void t62(){ auto r = re`x[a-c]{1,3}ax|x`; for (auto t: texts) run(62,r,t); }
void t63(){ auto r = re`()`; for (auto t: texts) run(63,r,t); }
void t64(){ auto r = re`ac(|(|add{2}|b[a-c](?:[a-c]+[b-dx][a-c])b){2,}d)`; for (auto t: texts) run(64,r,t); }
void t65(){ auto r = re`(?:)`; for (auto t: texts) run(65,r,t); }
void t66(){ auto r = re`(?:)`; for (auto t: texts) run(66,r,t); }
void t67(){ auto r = re`(d|[^\d](d)|x+?(ac|[^\w]|c)+?[b-dx])x{2,}d+$`; for (auto t: texts) run(67,r,t); }
void t68(){ auto r = re`b*|.+?a.??`; for (auto t: texts) run(68,r,t); }
void t69(){ auto r = re`[^\w]{2,}`; for (auto t: texts) run(69,r,t); }
int main(){t0();t1();t2();t3();t4();t5();t6();t7();t8();t9();t10();t11();t12();t13();t14();t15();t16();t17();t18();t19();t20();t21();t22();t23();t24();t25();t26();t27();t28();t29();t30();t31();t32();t33();t34();t35();t36();t37();t38();t39();t40();t41();t42();t43();t44();t45();t46();t47();t48();t49();t50();t51();t52();t53();t54();t55();t56();t57();t58();t59();t60();t61();t62();t63();t64();t65();t66();t67();t68();t69();}
