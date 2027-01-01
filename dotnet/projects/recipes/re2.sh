# RE2: regular expressions; its own tests
# language: c++
# needs: re2 unicode
S=$SRC/re2
# The archive has not the files that RE2's scripts make of Unicode's tables.
tables() {
  mkdir -p ucd gen; python3 -I -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1]).extractall("ucd", sys.argv[2:])' $SRC/unicode/UCD.zip UnicodeData.txt Scripts.txt CaseFolding.txt
  cp $S/re2/{unicode,make_unicode_casefold,make_unicode_groups}.py gen; sed -i "s|^_UNICODE_DIR = .*|_UNICODE_DIR = \"$PWD/ucd\"|" gen/unicode.py
  perl $S/re2/make_perl_groups.pl > gen/perl_groups.cc; for t in casefold groups; do python3 gen/make_unicode_$t.py > gen/unicode_$t.cc; done
}
build() {
  tables; F="-std=c++17 -I$S"; objects CXX "$F" $S/re2/{bitstate,compile,dfa,filtered_re2,mimics_pcre,nfa,onepass,parse,prefilter,prefilter_tree,prog,re2,regexp,set,simplify,stringpiece,tostring}.cc gen/*.cc $S/util/{rune,strutil}.cc; mv o lib
  objects CXX "$F" $S/util/{pcre,test}.cc $S/re2/testing/{backtrack,dump,exhaustive_tester,null_walker,regexp_generator,string_generator,tester}.cc; mv o test
  for t in charclass compile filtered_re2 mimics_pcre parse possible_match re2_arg re2 regexp required_prefix search set simplify string_generator dfa exhaustive1 random; do echo $t; done > tests.list
  xargs -P $JOBS -I{} $CXX $OPT $F $S/re2/testing/{}_test.cc test/*.o lib/*.o -lpthread -o t-{} < tests.list
  cat > m.cpp <<'C'
#include <re2/re2.h>
#include <cstdio>
#include <fstream>
#include <sstream>
int main(int, char** v) { std::ifstream f(v[1]); std::stringstream s; s << f.rdbuf(); std::string t = s.str();
  for (const char* p : {"(\\w+)ing\\b", "[aeiou]{3,}([^aeiou\\s]+),", "(a|e)+t(h|r)?.{0,9};", "(?i)QU[a-m]+", "^([a-z]+) ([a-z]+)"}) { RE2 r(std::string("(?m)") + p); re2::StringPiece in(t), w; long n = 0, l = 0; while (RE2::FindAndConsume(&in, r, &w)) n++, l += w.size(); std::printf("%ld %ld\n", n, l); } }
C
  $CXX $OPT $F m.cpp lib/*.o -lpthread -o main
}
check() { while read t; do ./t-$t > $t.log 2>&1 || { echo "$t failed" >&2; tail -3 $t.log >&2; return 1; }; echo "$t $(tail -1 $t.log)"; done < tests.list; ./main $DATA/text; }
bench() { time_of search './main $DATA/text'; }
