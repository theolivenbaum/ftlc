#!/bin/bash
# Writes corpus/*.expected and corpus/cxx/*.expected (arguments: programs, relative to corpus): the output of a program, when GCC and Clang, optimizing and not, agree on it.
cd "$(dirname "$0")/corpus" || exit 1
w=$(mktemp -d); trap 'rm -rf "$w"' EXIT; bad=0
[ $# = 0 ] && set -- "*.c" "cxx/*.cpp"
for f in "$@"; do for f in $f; do
  b=${f%.*}; first=; gcc=gcc; clang=clang
  [ "$f" = "$b.cpp" ] && gcc="$(command -v g++-14 || echo g++) -std=c++23" clang="clang++ -std=c++23"
  for c in "$gcc -O0" "$gcc -O2" "$clang -O0" "$clang -O2"; do
    $c -w -ffp-contract=off "$f" -o "$w/p" -lm -lpthread && timeout 30 "$w/p" > "$w/out" || { echo "$b: $c failed"; bad=1; continue 2; }
    if [ -z "$first" ]; then first=1; cp "$w/out" "$w/first"; elif ! cmp -s "$w/first" "$w/out"; then echo "$b: $c differs"; bad=1; continue 2; fi
  done
  cp "$w/first" "$b.expected"
done; done
exit $bad
