# Monocypher: cryptography; its test vectors and properties
S=$SRC/monocypher
build() { $CC $OPT -I$S/src -I$S/src/optional -I$S/tests $S/src/monocypher.c $S/src/optional/monocypher-ed25519.c $S/tests/{test,utils}.c -o main; }
check() { ./main; }
bench() { time_of tests './main > /dev/null'; }
