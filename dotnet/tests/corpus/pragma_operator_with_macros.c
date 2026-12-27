#ifndef S
#define V 9
#define S V
#elif ((S != V) && !defined(X))
#error bad
#endif
#ifndef S
#elif ((S != V) && !defined(X))
#error bad2
#endif
#define STR(x) #x
#define P(x) _Pragma(STR(x))
#define D(x) P(GCC diagnostic x)
#if 0
#elif 0
#else
D(push)
#endif
int main(){}
