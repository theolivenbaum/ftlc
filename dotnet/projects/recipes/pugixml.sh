# pugixml: XML and XPath; its own tests
# language: c++
S=$SRC/pugixml
build() { objects CXX "-std=c++11" $S/src/pugixml.cpp $(ls $S/tests/*.cpp | grep -v "fuzz_"); link CXX main; ln -sfn $S/tests tests; }
check() { ./main > t.log 2>&1 || { tail -4 t.log >&2; return 1; }; tail -1 t.log; }
bench() { time_of tests 'for i in 1 2 3; do ./main > /dev/null; done'; }
