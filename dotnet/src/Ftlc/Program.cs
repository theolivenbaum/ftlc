using Ftlc;
using Ftlc.Front;
using Ftlc.Support;
try {
var rt = RuntimeSource.Instance;
var names = new Interner(rt.Names); var map = new SourceMap(rt.Map);
var prog = new Ftlc.Front.Program();
var p = new Parser(names, map, prog);
p.ParseRuntime(rt.Tokens);
Console.WriteLine($"{rt.Tokens.Length} tokens, {prog.Funcs.Count} funcs");
int bad = 0;
foreach (var f in prog.Funcs.ToArray()) { try { p.ParseReferenced([f.Name]); } catch (CompileError e) { if (bad++ < 40) Console.WriteLine(e.Message); } }
Console.WriteLine($"bad {bad}");
} catch (CompileError e) { Console.WriteLine(e.Message); }
