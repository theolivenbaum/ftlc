# double-conversion: numbers and text; its own tests
# language: c++
S=$SRC/double-conversion
build() { objects CXX "-std=c++11 -I$S" $S/double-conversion/*.cc $S/test/cctest/*.cc; link CXX main; }
check() { for t in $(./main --list | tr -d '<'); do ./main $t > t.log 2>&1 || { echo "$t failed: $(tail -1 t.log)" >&2; return 1; }; echo $t; done; }
bench() { time_of shortest 'for i in 1 2 3; do for t in $(./main --list | tr -d "<" | grep -i "gay\|bignum"); do ./main $t; done; done > /dev/null'; }
