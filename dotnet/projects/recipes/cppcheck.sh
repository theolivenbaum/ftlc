# Cppcheck: analysis of C++; its own tests, its own source
# language: c++
S=$SRC/cppcheck
build() {
  F="-std=c++17 -I$S/lib -I$S/cli -I$S/frontend -isystem $S/externals/picojson -isystem $S/externals/simplecpp -isystem $S/externals/tinyxml2 -DSIMPLECPP_TOKENLIST_ALLOW_PTR=1 -DFILESDIR=\\\"$S\\\""
  objects CXX "$F" $S/lib/*.cpp $S/frontend/*.cpp $S/externals/*/*.cpp $(ls $S/cli/*.cpp | grep -v main.cpp); mv o lib; $CXX $OPT ${F//\\/} $S/cli/main.cpp lib/*.o -o main
  objects CXX "$F" $S/test/*.cpp; $CXX $OPT o/*.o lib/*.o -o testrunner
}
# Its tests look for the repository around them, and write into it.
check() { ln -sfn $S/cfg cfg; ln -sfn $S/platforms platforms; rm -rf repo; cp -r $S repo; (cd repo && ../testrunner -q > ../t.log 2>&1) || true; tail -12 t.log; ./main -q --enable=all --inconclusive --suppress='*:*/externals/*' $S/lib/{utils,mathlib,timer,path}.cpp 2>&1 | sed "s#$S/##g" | sort | sha256sum; }
bench() { time_of analyze './main -q --enable=all --max-configs=1 $S/lib/mathlib.cpp $S/lib/utils.cpp $S/lib/path.cpp 2> /dev/null'; }
