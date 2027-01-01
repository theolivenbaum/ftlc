# CaDiCaL: a SAT solver; its formulas, with every model checked
# language: c++
S=$SRC/cadical
build() { objects CXX "-std=c++17 -DNBUILD -DNDEBUG -DQUIET -DNCLOSEFROM" $S/src/*.cpp; rm -f o/*mobical* ; link CXX main; $CC $OPT $S/test/cnf/drat-trim.c -o drat-trim; }
check() {
  for f in $S/test/cnf/*.cnf; do r=0; ./main --check --checkproof=1 $f p.drat --no-binary > s.log 2>&1 || r=$?; echo "$(basename $f) $r $(sha256sum < p.drat | cut -c1-12)"; [ $r = 10 ] || [ $r = 20 ] || { tail -3 s.log >&2; return 1; }; done
}
bench() {
  python3 -c "
import random; r = random.Random(5)
for name, n, m in (('a', 260, 1090), ('b', 240, 1030)):
    with open(name + '.cnf', 'w') as f: print('p cnf', n, m, file=f); [print(*[v * r.choice((1, -1)) for v in r.sample(range(1, n + 1), 3)], 0, file=f) for _ in range(m)]"
  for k in ../*/; do [ "$k" -ef . ] || cp a.cnf b.cnf $k; done
  # (They exit with 10 or 20.)
  time_of random './main a.cnf > /dev/null || [ $? -lt 21 ]; ./main b.cnf > /dev/null || [ $? -lt 21 ]'; time_of factors 'for f in prime65537 sqrt1042441 add128; do ./main $S/test/cnf/$f.cnf > /dev/null || [ $? -lt 21 ]; done'
}
