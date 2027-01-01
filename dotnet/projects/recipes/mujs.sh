# MuJS: a JavaScript interpreter
build() { $CC $OPT -std=c99 -I$SRC/mujs $SRC/mujs/one.c $SRC/mujs/main.c -lm -o main; }
check() {
  cat > t.js <<'J'
function fib(n) { return n < 2 ? n : fib(n-1) + fib(n-2); } print(fib(18));
print(JSON.stringify({b: [1, 2.5, null, {c: 'x"'}], a: 1e21}), JSON.parse('[1e-7,5e-324,123456789012345680000]'), [3, 20, 100].sort(function (a, b) { return a - b; }), /(\d+)-(\w*)/.exec('a 12-zz'));
print(0.1 + 0.2, 1 / 3, (255).toString(16), (1234.5678).toFixed(2), 4.35.toPrecision(2), Math.sin(1), parseInt('0x1f'), -7 % 3, -1 >>> 28, 1 << 33, new Date(86400000).toISOString());
try { null.x } catch (e) { print(e.name) } for (var i = 0, s = ''; i < 300; i++) s += i * i / 7; print(s);
J
  ./main t.js
}
bench() { time_of calls "echo 'function f(n){return n<2?n:f(n-1)+f(n-2)} print(f(28))' > f.js; ./main f.js"; }
