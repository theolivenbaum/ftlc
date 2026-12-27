// std::function around lambdas that capture several references, longs and doubles: what fits in it depends on the target.
#include <cstdio>
#include <functional>
#include <string>

int main()
{
    int k = 3, j = 4;
    std::function<void(int)> two = [&k, &j](int n) { std::printf("%d %d %d\n", n, k, j); };
    two(1);
    std::function<void(int)> copy = two, moved = std::move(two);
    k = 5;
    copy(2);
    moved(3);
    std::function<void(int)> self = [&k, &self](int n) { if (!n) return; std::printf("%d %d\n", n, k); self(n - 1); };
    self(2);
    long long a = 1LL << 40;
    double d = 2.5;
    std::function<double()> values = [a, d] { return a + d; }, again = values;
    std::printf("%.1f\n", again());
    std::function<std::string(std::string)> join = [&k, d](std::string s) { return s + std::to_string(k) + std::to_string((int)d); };
    std::printf("%s\n", join("x").c_str());
}
