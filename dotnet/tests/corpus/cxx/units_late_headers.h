#include <algorithm>
#include <chrono>
#include <vector>
struct Timer { std::chrono::milliseconds d{1500}; double seconds() const { return std::chrono::duration_cast<std::chrono::duration<double>>(d).count(); } };
inline int larger(const std::vector<int>& v) { return *std::max_element(v.begin(), v.end()); }
