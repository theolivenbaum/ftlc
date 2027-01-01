# QuickJS: a JavaScript engine; its own tests, its microbenchmarks
S=$SRC/quickjs
build() {
  F="-D_GNU_SOURCE -include version.h -DCONFIG_BIGNUM -fwrapv"; echo '#define CONFIG_VERSION "2024-01-13"' > version.h; cp $S/qjscalc.js $S/repl.js .
  objects CC "$F" $S/{quickjs,libregexp,libunicode,cutils,quickjs-libc,libbf}.c; mv o lib
  $CC $OPT $F $S/qjsc.c lib/*.o -lm -lpthread -o qjsc; ./qjsc -c -o repl.c -m repl.js; ./qjsc -fbignum -c -o qjscalc.c qjscalc.js
  $CC $OPT $F -I$S $S/qjs.c repl.c qjscalc.c lib/*.o -lm -lpthread -o main
}
check() {
  cp -r $S/tests .; for t in closure language builtin loop std; do ./main tests/test_$t.js; echo $t; done; ./main --bignum tests/test_op_overloading.js; ./main --bignum tests/test_bignum.js; ./main --qjscalc tests/test_qjscalc.js; ./main --bignum $S/examples/pi_bigint.js 500
  ./main -e 'print([3,1,2].sort(), 0.1+0.2, 1e21, (123.456).toFixed(1), 5e-324, /(a+)(b|c)/.exec("xaab"), JSON.stringify({a:[1,{b:null}]}), new Date(0).toISOString(), parseFloat("1.7976931348623157e308"))'
}
bench() {
  time_of calls "./main -e 'function f(n){return n<2?n:f(n-1)+f(n-2)} print(f(30))'"
  time_of objects "./main -e 'let m=new Map(),o=[];for(let i=0;i<300000;i++){let k=\"k\"+(i*7919%5003);m.set(k,(m.get(k)||0)+i);o.push({x:i%1000,s:k})}o.sort((a,b)=>a.x-b.x);print(m.size,o[77777].x,JSON.stringify(o).length)'"
  time_of bigint "./main --bignum $S/examples/pi_bigint.js 20000 > /dev/null"
}
