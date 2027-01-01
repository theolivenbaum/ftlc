# Brotli: compression; files at several qualities
build() { objects CC "-I$SRC/brotli/c/include" $SRC/brotli/c/{common,dec,enc}/*.c $SRC/brotli/c/tools/brotli.c; link CC main -lm; }
check() { for f in text binary ppm; do for q in 0 1 2 5 9; do ./main -q $q -c $DATA/$f > c.br; sum c.br; ./main -d -c c.br | cmp - $DATA/$f; done; done; head -c 400000 $DATA/text > short; ./main -q 11 -c short > c.br; sum c.br; ./main -dc c.br | cmp - short; }
bench() { time_of quality5 './main -q 5 -c $DATA/text > c5.br'; time_of quality11 './main -q 11 -c short > /dev/null'; time_of decompress 'for i in 1 2 3 4 5; do ./main -d -c c5.br > /dev/null; done'; }
