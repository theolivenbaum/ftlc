// <regex>: ECMAScript as people use it.
#include <iostream>
#include <iterator>
#include <regex>
#include <string>
#include <vector>
int main() {
    std::string text = "John: 555-1234, Mary: 555-9876; bob@example.com 2024-02-29";
    std::regex phone(R"((\w+): (\d{3})-(\d{4}))"); std::smatch m;
    for (auto it = text.cbegin(); std::regex_search(it, text.cend(), m, phone); it = m.suffix().first) std::cout << m[0] << '|' << m[1] << '|' << m.str(3) << '|' << m.position(2) << '|' << m.length(3) << '|' << m.size() << '\n';
    std::cout << m.empty() << std::regex_match("2024-02-29", std::regex("\\d+-\\d+-\\d+")) << std::regex_match("x2024", std::regex("\\d+")) << std::regex_search("x2024", std::regex("\\d+")) << '\n';
    std::cout << std::regex_replace(text, phone, "<$1=$2$3>") << '\n' << std::regex_replace(text, std::regex("5+"), "[$&]", std::regex_constants::format_first_only) << '\n' << std::regex_replace(std::string("a1b22"), std::regex("\\d+"), "#", std::regex_constants::format_no_copy) << '\n';
    std::regex vow("[aeiou]\\w"); for (std::sregex_iterator i(text.begin(), text.end(), vow), e; i != e; ++i) std::cout << i->str() << ' '; std::cout << '\n';
    std::regex comma("\\s*[,;]\\s*"); std::vector<std::string> parts{std::sregex_token_iterator(text.begin(), text.end(), comma, -1), {}}; for (auto& p : parts) std::cout << '[' << p << ']'; std::cout << '\n';
    std::regex kv("(\\w+)=(\\w+)"); std::string cfg = "a=1 b=2"; for (std::sregex_token_iterator i(cfg.begin(), cfg.end(), kv, {2, 1}), e; i != e; ++i) std::cout << *i << ' '; std::cout << '\n';
    auto t = [](const char* re, const char* s, std::regex::flag_type f = std::regex::ECMAScript) { std::cmatch c; bool r = std::regex_search(s, c, std::regex(re, f)); std::cout << r; if (r) for (auto& x : c) std::cout << '(' << (x.matched ? x.str() : "-") << ')'; std::cout << ' '; };
    t("a*?b", "aaab"); t("(a|ab)(c|bcd)(d*)", "abcd"); t("(?:x|y)+z", "xyxz"); t("(\\w)\\1", "hello"); t("^b", "ab"); t("foo(?=bar)", "foobar"); t("foo(?!bar)", "foobar foox"); t("\\bcat\\b", "concat cat"); t("[^a-c]+", "abcxyz"); t("[[:upper:]]+", "abCDe"); t("a{2,3}", "aaaa"); t("a{2,}?", "aaaa"); t("(a)|(b)", "b"); t("HELLO", "say hello", std::regex::icase); t("[\\d.]+", "v1.2"); t("\\u0041\\x42\\t?", "AB"); t(".", "\n"); t("$", "end"); std::cout << '\n';
    for (const char* bad : {"(", "[a", "*a", "a{2", "\\", "[z-a]", "a{3,1}"}) try { std::regex r(bad); std::cout << "ok "; } catch (const std::regex_error& e) { std::cout << "E" << (e.code() == std::regex_constants::error_paren) << ' '; } std::cout << '\n';
    std::regex r1("(a)(b)"); std::cout << r1.mark_count() << (r1.flags() & std::regex::ECMAScript ? 1 : 0) << '\n'; std::string res; std::smatch fm; std::string ab = "xaby"; std::regex_search(ab, fm, r1); fm.format(std::back_inserter(res), std::string("$2$1$$ $` $'")); std::cout << res << ' ' << fm.prefix() << fm.suffix() << (fm[1] < fm[2]) << (fm[1] == "a") << '\n';
}
