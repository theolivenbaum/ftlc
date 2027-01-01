# TinyXML-2: an XML parser; its own tests
# language: c++
S=$SRC/tinyxml2
build() { $CXX $OPT $S/tinyxml2.cpp $S/xmltest.cpp -I$S -o main; printf '#include "tinyxml2.h"\n#include <cstdio>\nint main(int, char** v) { size_t s = 0; for (int i = 0; i < 12; i++) { tinyxml2::XMLDocument d; if (d.LoadFile(v[1])) return 1; tinyxml2::XMLPrinter p; d.Print(&p); s += p.CStrSize(); } printf("%%zu\\n", s); }\n' > m.cpp; $CXX $OPT -I$S m.cpp $S/tinyxml2.cpp -o rw; }
check() { mkdir -p resources/out; cp $S/resources/*.xml resources/; ./main > t.log 2>&1 || true; grep "Pass\|Fail" t.log; ! grep '\[fail\]' t.log >&2; ./rw $DATA/xml; }
bench() { time_of read-write './rw $DATA/xml'; }
