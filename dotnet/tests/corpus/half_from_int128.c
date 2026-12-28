// c23
#include <stdio.h>
typedef int I __attribute__((mode(TI))); typedef unsigned U __attribute__((mode(TI)));
int main(){ volatile U u=1; volatile I i=-1; volatile _Float16 f; 
#define P(e) f=(e); printf("%a\n",(double)f);
P(u) P(i) u=~(U)0; P(u) P(~(U)0) i=(I)(u>>1); P(i) P((I)(~(U)0>>1)) P(i+1) i=(I)1<<63; P(i) P((I)1<<63) P((U)1<<126) 
P(((I)1<<126)+((I)1<<115)) i=((I)1<<126)+((I)1<<115); P(i) P(1<<16) P(65519u) int j=65519; P(j) j++; P(j) unsigned long l=-1; P(l) long k=1L<<40; P(-k)
 f=1000; i=f; printf("%d\n",(int)i); f=-5; i=f; printf("%d\n",(int)i); u=f=7; printf("%d\n",(int)u);
}
