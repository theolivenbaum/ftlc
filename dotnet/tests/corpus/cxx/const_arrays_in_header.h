#pragma once
const int tab[3] = {1, 2, 3};
constexpr int ctab[] = {4, 5};
const char* const names[] = {"a", "b"};
struct P { int x, y; };
const P ps[2] = {{1, 2}, {3, 4}};
constexpr P cp{5, 6};
int other();
