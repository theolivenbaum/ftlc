# simdjson: JSON, with the code for plain processors
# language: c++
S=$SRC/simdjson
build() {
  cat > m.cpp <<'C'
#include "simdjson.h"
#include <cstdio>
#include <cstdlib>
using namespace simdjson;
int main(int, char** v) { padded_string j = padded_string::load(v[1]); dom::parser p; ondemand::parser q; double sum = 0; size_t n = 0;
  for (int i = atoi(v[2]); i > 0; i--) { dom::element e = p.parse(j); for (dom::element x : e) { n += std::string_view(x["name"]).size(); sum += double(x["at"].at(0)); } if (i == 1) n += minify(e).size(); ondemand::document d = q.iterate(j); for (auto x : d) { n += uint64_t(x["id"]) & 1; for (double y : x["at"]) sum += y; } } std::printf("%zu %.6f\n", n, sum); }
C
  $CXX $OPT -std=c++17 -DSIMDJSON_IMPLEMENTATION_ICELAKE=0 -DSIMDJSON_IMPLEMENTATION_HASWELL=0 -DSIMDJSON_IMPLEMENTATION_WESTMERE=0 -I$S/singleheader m.cpp $S/singleheader/simdjson.cpp -lpthread -o main
}
check() { ./main $DATA/json 2; }
bench() { time_of parse './main $DATA/json 40'; }
