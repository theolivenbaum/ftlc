#include <list>
#include <memory>
struct Later;
class Holder {
public:
    Holder(); ~Holder();
    void set(std::list<Later> l);
    int n() const { return static_cast<int>(all.size()); }
private:
    std::list<Later> all;
    std::unique_ptr<Later> one;
};
