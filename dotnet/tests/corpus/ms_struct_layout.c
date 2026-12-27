#include <stdio.h>
struct __attribute__((ms_struct)) s { char a:4; int b:4; short c:3; char d; };
struct __attribute__((ms_struct)) t { int a:4; int:0; char b; long c:3; char d:2; };
struct u { char a:4; int b:4; short c:3; char d; };
int main(){ printf("%zu %zu %zu\n", sizeof(struct s), sizeof(struct t), sizeof(struct u)); }
#define S __attribute__((ms_struct))
struct S a{char c; int x:3; int y:29; int z:1; unsigned char w;}; struct S b{int :0; char c; short :0; short d:9; short:0; char e:1; int f:30; }; union S c{ int a:3; char b:7; long long c:40;};
struct S __attribute__((packed)) d{char c; int x:3; int y:30; char q; short :0; long z:3;};
#pragma pack(2)
struct S e{char c; int x:3; long y:30; char q; };
#pragma pack()
#include <string.h>
#define D(T) {struct T x; memset(&x,0,sizeof x); 
#define E int i; unsigned char*p=(void*)&x; for(i=0;i<sizeof x;i++)printf("%02x",p[i]); printf(" %zu %zu\n",sizeof x,_Alignof(__typeof(x)));}
__attribute__((constructor)) void k(void){ D(a) x.x=-1;x.z=-1;x.y=1; x.w=5; E D(b) x.c=1;x.d=-1;x.e=1;x.f=5; E D(e) x.x=1;x.y=3;x.q=4; E printf("%zu\n",sizeof(union c)); }
