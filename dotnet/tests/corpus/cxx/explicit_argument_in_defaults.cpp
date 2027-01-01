// Explicit template arguments that settle a parameter whose default arguments depend on them: then any conversion will do.
#include <cstdio>
template<bool B,class A,class C> struct cond{ typedef A type; }; template<class A,class C> struct cond<false,A,C>{ typedef C type; };
template<class T> struct Base{}; 
template<class T,int O=0,class S=typename cond<T::V,int,long>::type> struct Ref{}; 
template<class T> struct Mat : Base<Mat<T>> { enum {V=0}; };
template<class T,int O,class S> struct Ref<const Mat<T>,O,S> { template<class D> Ref(const Base<D>&){} Ref(const Ref&){} };
template<class T> int t1(const Ref<const T>&,int){ return 1; }
template<class T> int t2(const Ref<const T>*,int){ return 2; }
template<class T> int t3(const Ref<T>*,int){ return 3; }
template<class T> int t4(Ref<const T>,int){ return 4; }
int main(){ Mat<int> m; printf("%d\n", t2<Mat<int>>(0,0)); printf("%d\n", t3<Mat<int>>(0,0));printf("%d\n",t4<Mat<int>>(m,0));printf("%d\n",t1<Mat<int>>(m,0)); }
