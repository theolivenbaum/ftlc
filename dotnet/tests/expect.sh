#!/bin/bash
# Writes corpus/*.expected: the output of a program, when GCC and Clang, optimizing and not, agree on it.
# A first line "// c23" asks for gcc-14 and -std=gnu23.
cd "$(dirname "$0")/corpus" || exit 1
w=$(mktemp -d); trap 'rm -rf "$w"' EXIT; bad=0
for f in "${@:-*.c}"; do for f in $f; do
  b=$(basename "$f" .c); first=
  g=gcc; std=; if [ "$(head -1 "$b.c")" = "// c23" ]; then g=gcc-14; std=-std=gnu2x; fi
  for c in "$g -O0" "$g -O2" "clang -O0" "clang -O2"; do
    $c $std -w -ffp-contract=off "$b.c" -o "$w/p" -lm -latomic -lpthread && timeout 30 "$w/p" > "$w/out" || { echo "$b: $c failed"; bad=1; continue 2; }
    if [ -z "$first" ]; then first=1; cp "$w/out" "$w/first"; elif ! cmp -s "$w/first" "$w/out"; then echo "$b: $c differs"; bad=1; continue 2; fi
  done
  cp "$w/first" "$b.expected"
done; done
exit $bad
