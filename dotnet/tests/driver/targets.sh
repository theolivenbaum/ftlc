# What the command line does for other targets.
printf 'int main(void) { return 0; }\n' > m.c
for t in x64-windows a64-macos wasm64-wasi; do
    try --target=$t m.c
    ls a.*; rm a.*
    try --target=$t -S m.c
done
try --target=a64-linux -fhardened -g m.c -o m
try --target=a64-linux -fstack-protector -mbranch-protection=standard m.c -o m
try run --target=a64-linux m.c
try run --target=wasm32-wasi m.c
try --target=wasm32-wasi -Wl,--max-memory=65536000 -Wl,-z,stack-size=100000 -msimd128 m.c -o m.wasm
try --target=wasm32-wasi -Wl,--max-memory=100 m.c
try --target=wasm32-wasi -Wl,-z,stack-size=100000000 m.c
try --target=wasm32-wasi -Wl,--gc-sections m.c -o m.wasm
try --target=wasm32-wasi -mno-simd128 m.c
try --target=wasm32-wasi -mrelaxed-simd m.c
try --target=x64-windows -mwindows m.c -o m.exe
od -An -tu2 -j220 -N2 m.exe
try --target=x64-windows -arch arm64 m.c
try --target=a64-macos -arch arm64 -isysroot / -mmacosx-version-min=13 m.c -o m
try --target=a64-macos -arch x86_64 m.c
try --target=a64-linux -march=armv8.2-a -mno-outline-atomics m.c -o m
try --target=a64-linux -march=haswell -dumpmachine
try -march=armv8.2-a m.c
try -mexec-model=reactor m.c
try --target=vax m.c
cat > s.c <<'C'
extern volatile int g[4];
volatile int g[4] = { 1, 2, 3, 4 };
int f(int a) { switch (a) { case 0: return g[1]; case 1: return 7; case 2: return a + g[3]; case 3: return 9; case 4: return -1; case 5: return 80; } return 6; }
double h(double x) { return x * 3.7; }
C
try --target=a64-linux -S -O2 s.c -o s.s
grep -E '^[a-z.]|globl|adrp.*g|lo12:g|quad' s.s | sort | uniq -c | sort -k2 | sed 's/^ *//'
try --target=wasm32-wasi -Wl,--export=nope m.c
try --target=x64-windows -Wl,--export=main m.c
