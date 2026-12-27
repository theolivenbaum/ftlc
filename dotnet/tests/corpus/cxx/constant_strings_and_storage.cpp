// Constants that hold strings and vectors: evaluated at compile time with storage of their own, short strings kept in place.
#include <cstdio>
#include <memory>
#include <optional>
#include <string>
#include <vector>
#include <algorithm>
struct Node { int v; std::unique_ptr<Node> next; };
constexpr int arrays() { auto p = std::make_unique<int>(4); int* q = new int[3]{1, 2, 3}; int s = *p + q[2]; delete[] q; return s; }
constexpr int sorted() {
    std::vector<std::string> v;
    for (int i = 0; i < 5; i++) v.push_back(std::string(20 + i, 'x'));
    std::sort(v.begin(), v.end(), [](auto& x, auto& y) { return x.size() > y.size(); });
    return v[0].size();
}
constexpr int list() {
    std::unique_ptr<Node> h;
    for (int i = 0; i < 4; i++) h = std::make_unique<Node>(i, std::move(h));
    int s = 0;
    for (Node* n = h.get(); n; n = n->next.get()) s = s * 10 + n->v;
    return s;
}
constexpr std::string join(std::initializer_list<const char*> l) { std::string r; for (auto s : l) { if (!r.empty()) r += ", "; r += s; } return r; }
static_assert(arrays() == 7 && sorted() == 24 && list() == 3210 && join({"a", "b"}) == "a, b");
struct Row { std::string name; int n; std::optional<std::string> more; };
constexpr std::string empty;
constinit std::string text = "abc";
static constexpr std::string word = "short";
constinit std::vector<int> numbers;
constinit Row rows[2] = {{"one", 1, {}}, {"fifteen letters", 2, "more"}};
constexpr std::string words[] = {"alpha", "beta"};
static_assert(word.size() == 5 && word == "short" && word + "er" == "shorter" && words[1][0] == 'b' && std::string(word).append("!").back() == '!');
int main() {
    text += "d, and longer than what fits in place";
    numbers.push_back(1);
    rows[1].name += "!";
    printf("%s|%s|%s|%zu|%zu\n", empty.c_str(), text.c_str(), word.c_str(), word.size(), numbers.size());
    for (auto& r : rows) printf("%s %d %s\n", r.name.c_str(), r.n, r.more.value_or("-").c_str());
    std::string copy = words[0]; copy += words[1]; puts(copy.c_str());
}
