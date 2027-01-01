#include <cstdio>
static int live, n;
struct P { int v = 1; P() { if (++n == 11) throw 1; ++live; } ~P() { --live; } };
struct W { P a[10]; P b; };
int main() { try { W w{}; } catch (int) {} printf("%d\n", live); n = 0, live = 0; try { W w; } catch (int) {} printf("%d\n", live); }
