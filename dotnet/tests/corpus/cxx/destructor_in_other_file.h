#pragma once
#include <cstdio>
struct Tracked {
    int v;
    Tracked();
    explicit Tracked(int v);
    Tracked& operator=(const Tracked& o) &;
    virtual ~Tracked();
};
struct Derived : Tracked {
    explicit Derived(int v);
    ~Derived() override;
};
extern volatile const int limit;
extern const int step;
