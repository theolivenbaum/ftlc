#!/bin/bash
# Writes corpus/*.expected: the output of a program, when GCC and Clang, optimizing and not, agree on it.
# A first line "// c23" asks for gcc-14 and -std=gnu23.
# With --a64 first: corpus/*.a64.expected, from the compilers for ARM64, under qemu, for programs whose output depends on
# the signedness of char or on long double (which FTLC computes as double there, so double replaces it in the source).
cd "$(dirname "$0")/corpus" || exit 1
w=$(mktemp -d); trap 'rm -rf "$w"' EXIT; bad=0; out=.expected; run=; gcc=gcc; clang=clang
if [ "$1" = --a64 ]; then
  shift; out=.a64.expected; run=qemu-aarch64; gcc="aarch64-linux-gnu-gcc -static"; clang="clang --target=aarch64-linux-gnu -static"
fi
for f in "${@:-*.c}"; do for f in $f; do
  b=$(basename "$f" .c); first=; src=$b.c; std=; g=$gcc
  flags=$(sed -n '1s,^// flags: ,,p' "$b.c")
  if [ "$(head -1 "$b.c")" = "// c23" ]; then std=-std=gnu2x; [ -n "$run" ] || g=gcc-14; fi
  if [ -n "$run" ]; then src=$w/p.c; sed 's/long double/double/g' "$b.c" > "$src"; fi
  for c in "$g -O0" "$g -O2" "$clang -O0" "$clang -O2"; do
    $c $std -w -I. -ffp-contract=off $flags "$src" -o "$w/p" -lm -lpthread -latomic && timeout 30 $run "$w/p" > "$w/out" || { echo "$b: $c failed"; bad=1; continue 2; }
    if [ -z "$first" ]; then first=1; cp "$w/out" "$w/first"; elif ! cmp -s "$w/first" "$w/out"; then echo "$b: $c differs"; bad=1; continue 2; fi
  done
  cp "$w/first" "$b$out"
done; done
exit $bad
