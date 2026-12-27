# Literals in backticks: template strings are part of the language without any plugin.
cat > t.cpp <<'C'
#include <cstdio>
#include <string>
#define F(x) `x=${x} ${1+(x)}`
#define G(x) F(x)
#define S(x) #x
#define V 7
#define ID(x) x
#if 0
`ok ${` 'x
#endif
static void put(const std::string& s) { std::puts(s.c_str()); }
int main() {
  int a = 3;
  put(`a=${a+1} \`x\` ${V} {b}`); put(`plain`); put(F(a)); put(G(4+1));
  std::puts(S(`q ${a}` z)); std::puts(S(G(`q${a}`)));
  put(``two `x` $${a} ${a}``);
  put(`spl\
ice $x ${"}`"} ${'}'} ${ /* } */ a } \$ \\ {{}}`);
  put(`${`in ${`deep ${a}`}`} ${std::string("a,b")} ${R"(})"} ${1'000}`);
  put(`${[&]{ return a * 2; }()} f${a, 4}|${std::string{"x{}"}}`);
  put(ID(`a,b${a},c`)); put(`"quoted" \n é ??/`);
  put(`
    block ${`n ${a}`}

      more
    `);
  static_assert(sizeof(`x`) == sizeof(std::string));
}
C
try t.cpp -o t
launch ./t
printf '#include <cstdio>\nint main(){ std::puts(`\n\tx\n  \ty\n\t`.c_str()); std::printf("%%zu\\n", `a\r\nb`.size()); }\n' > w.cpp
try w.cpp -o w
launch ./w
try -Wno-template-string w.cpp -o w
bad() { printf '%s\n' "$1" > bad.cpp; try bad.cpp; }
bad 'int main() { int a = 3; auto s = `x ${} y`; }'
bad 'int main() { auto s = foo`x`; }'
bad 'int main() { auto s = `x${1 + bb}`; }'
bad 'int main() { auto s = `x
 y; }'
bad 'int main() { auto s = ``x`; }'
printf 'int main(void) { `x`; }\n' > c.c
try c.c
try --plugins
try --plugin-trace w.cpp -o w -w
printf '__import("x.sql");\nint main() {}\n' > i.cpp
try i.cpp
# What -E writes can be compiled.
ftlc -E t.cpp -o t.ii
try -x c++ t.ii -o t2
./t > t.out; ./t2 > t2.out; cmp t.out t2.out && echo same
