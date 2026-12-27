#!/bin/bash
# Writes corpus/*.expected and corpus/cxx/*.expected (arguments: programs, relative to corpus): the output of a program,
# when GCC and Clang, optimizing and not, agree on it. A first line "// c23" asks for gcc-14 and -std=gnu23.
# A first line "// library: libc++ 20" names libraries newer than those: clang++ $LIBCXX is asked too (the options that find it),
# and g++-14 only where the line says "and g++-14".
# With --a64 first: corpus/*.a64.expected, from the compilers for ARM64, under qemu, for programs whose output depends on
# the signedness of char or on long double (which FTLC computes as double there, so double replaces it in the source).
cd "$(dirname "$0")/corpus" || exit 1
w=$(mktemp -d); trap 'rm -rf "$w"' EXIT; bad=0; out=.expected; run=; gcc=gcc; clang=clang
if [ "$1" = --a64 ]; then
  shift; out=.a64.expected; run=qemu-aarch64; gcc="aarch64-linux-gnu-gcc -static"; clang="clang --target=aarch64-linux-gnu -static"
fi
[ $# = 0 ] && set -- "*.c" "cxx/*.cpp"
for f in "$@"; do for f in $f; do
  case $f in *+*) continue; esac    # a+b.cpp is another file of the program a.cpp
  b=${f%.*}; first=; src=$f; std=; more=$(ls "${f%.*}"+*.cpp 2>/dev/null); g=$gcc; l=$clang
  flags=$(sed -n '1s,^// flags: ,,p' "$f")
  if [ "$(head -1 "$f")" = "// c23" ]; then std=-std=gnu2x; [ -n "$run" ] || g=gcc-14; fi
  if [ "$f" = "$b.cpp" ]; then g="$(command -v g++-14 || echo g++)"; l=clang++; std=-std=c++23; [ -n "$run" ] && continue
  elif [ -n "$run" ]; then src=$w/p.c; sed 's/long double/double/g' "$f" > "$src"; fi
  lib=$(sed -n '1s,^// library: ,,p' "$f")
  if [ -n "$lib" ]; then
    [ -n "$LIBCXX" ] || { echo "$b: needs LIBCXX"; bad=1; continue; }
    l="$l $LIBCXX"; case $lib in *g++*) ;; *) g=$l;; esac
  fi
  for c in "$g -O0" "$g -O2" "$l -O0" "$l -O2"; do
    $c $std -w -I. -ffp-contract=off $flags "$src" $more -o "$w/p" -lm -lpthread -latomic && timeout 30 $run "$w/p" > "$w/out" || { echo "$b: $c failed"; bad=1; continue 2; }
    if [ -z "$first" ]; then first=1; cp "$w/out" "$w/first"; elif ! cmp -s "$w/first" "$w/out"; then echo "$b: $c differs"; bad=1; continue 2; fi
  done
  cp "$w/first" "$b$out"
done; done
exit $bad
