# SQLite: a database; its fuzz corpus, a long SQL session, speedtest1
# needs: sqlite sqlite-src
S=$SRC/sqlite; T=$SRC/sqlite-src
D="-I$S -DSQLITE_THREADSAFE=0 -DSQLITE_OMIT_LOAD_EXTENSION -DSQLITE_ENABLE_RTREE -DSQLITE_ENABLE_FTS4 -DSQLITE_ENABLE_FTS5 -DSQLITE_ENABLE_MATH_FUNCTIONS -DSQLITE_ENABLE_DBSTAT_VTAB -DSQLITE_ENABLE_BYTECODE_VTAB"
build() {
  objects CC "$D" $S/sqlite3.c; mkdir lib; mv o/* lib/
  $CC $OPT $D $S/shell.c lib/*.o -o main -lm &
  $CC $OPT $D $T/test/speedtest1.c lib/*.o -o speedtest1 -lm & a=$!
  $CC $OPT $D -DSQLITE_OSS_FUZZ -I$T/ext/recover $T/ext/recover/sqlite3recover.c $T/ext/recover/dbdata.c $T/ext/misc/randomjson.c $T/test/fuzzcheck.c $T/test/ossfuzz.c $T/test/fuzzinvariants.c $T/test/vt02.c lib/*.o -o fuzzcheck -lm & b=$!
  wait $a; wait $b; wait; ls main
}
check() {
  for n in 1 2 3 4 5 6 7 8; do cp $T/test/fuzzdata$n.db f.db; ./fuzzcheck --limit-mem 200M f.db | grep -o "0 errors out of [0-9]* tests"; done
  rm -f t.db; ./main t.db <<'Q'
create table t(a integer primary key, b text, c real); create index ib on t(b); create table u(x, y);
with recursive n(i) as (select 1 union all select i+1 from n where i<20000) insert into t select i, printf('%x', i*7919%10007), (i*7919%10007)*0.37 from n;
insert into u select a%100, sum(c) from t group by 1;
select count(*), sum(a), round(total(c),6), min(b), max(b) from t; select x, round(y,4) from u order by y desc limit 10;
select b, count(*) n from t group by substr(b,1,2) order by n desc, b limit 10;
select a, lag(b) over w, round(avg(c) over (order by a rows 3 preceding),6) from t where a%1777=0 window w as (order by b);
create virtual table f using fts5(w); insert into f select b||' '||a from t where a<3000; select count(*) from f where f match 'a* not 1*';
update t set c=c*2 where b like '%a%'; delete from t where a%3=0; select count(*), round(total(c),6) from t; vacuum;
select json_group_array(json_object('k',a,'v',b)) from t where a<12; select hex(zeroblob(4)), quote(1e300*10), 0.1+0.2, 9223372036854775807+1, typeof(1/2);
pragma integrity_check;
Q
  sha256sum < t.db
  ./speedtest1 --memdb --size 10 --verify --testset main | grep -i "hash"
}
bench() {
  time_of main './speedtest1 --memdb --size 60 --testset main'
  time_of rtree './speedtest1 --memdb --size 60 --testset rtree'
}
