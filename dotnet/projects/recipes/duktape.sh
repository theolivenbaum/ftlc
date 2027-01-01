# Duktape: a JavaScript engine in one file
S=$SRC/duktape
build() { $CC $OPT -std=c99 -I$S/src -I$S/extras/print-alert -I$S/extras/console -I$S/extras/module-duktape -I$S/extras/logging -I$S/examples/cmdline -DDUK_CMDLINE_PRINTALERT_SUPPORT -DDUK_CMDLINE_CONSOLE_SUPPORT -DDUK_CMDLINE_MODULE_SUPPORT -DDUK_CMDLINE_LOGGING_SUPPORT $S/src/duktape.c $S/examples/cmdline/duk_cmdline.c $S/extras/*/duk_print_alert.c $S/extras/*/duk_console.c $S/extras/*/duk_module_duktape.c $S/extras/*/duk_logging.c -lm -o main; }
check() {
  cat > t.js <<'J'
function fib(n) { return n < 2 ? n : fib(n-1) + fib(n-2); } print(fib(20));
var o = {b: [1, 2.5, null, {c: 'x\u00e9"'}], a: 1e21, d: -0}; print(JSON.stringify(o), JSON.parse('[1e-7,5e-324,123456789012345680000]'));
print([10, 9, 1].sort(), [3, 20, 100].sort(function (a, b) { return a - b; }), 'aXbXc'.split('X'), /(\d+)-(\w*)/.exec('a 12-zz'), 'x'.replace(/x/g, '$&$&'));
print(0.1 + 0.2, 1 / 3, 1e300 * 1e10, (255).toString(16), (0.000001234).toString(), (1234.5678).toFixed(2), 4.35.toPrecision(2), Math.sin(1), Math.pow(2, 0.5), parseInt('0x1f'), -7 % 3, -1 >>> 28, 1 << 33);
try { null.x } catch (e) { print(e.name, e instanceof TypeError) } var s = 0; for (var k in [1, 2, 3]) s += k; print(s, new Date(86400000).toISOString(), new Uint8Array([1, 300, -1]), typeof Symbol);
J
  ./main t.js; ./main $S/mandel.js | sha256sum
}
bench() { time_of calls "./main -e 'function f(n){return n<2?n:f(n-1)+f(n-2)} print(f(29))'"; time_of strings "./main -e 'var s=[];for(var i=0;i<200000;i++)s.push(\"k\"+(i*7919%5003));s.sort();var o={};s.forEach(function(x){o[x]=(o[x]||0)+1});print(JSON.stringify(o).length)'"; }
