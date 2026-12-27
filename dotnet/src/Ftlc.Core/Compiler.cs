using Ftlc.Backend;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc;

public sealed record CompileOptions
{
    /// <summary>0: no optimization; 1: per function, no inlining; 2: everything; 3: more inlining.</summary>
    public int Level { get; init; } = 2;
    public IReadOnlyList<string> IncludeDirs { get; init; } = [];
    /// <summary>NAME or NAME=VALUE.</summary>
    public IReadOnlyList<string> Defines { get; init; } = [];
    public bool Symbols { get; init; }
    public int Threads { get; init; } = Environment.ProcessorCount;
    /// <summary>Gets each function's IR before code generation: for --emit-ir.</summary>
    public Action<Function>? Dump { get; init; }
    /// <summary>Compiles all of the runtime, used or not: a test of the compiler.</summary>
    public bool WholeRuntime { get; init; }
    public bool OldC { get; init; }
    public IFileProvider Files { get; init; } = new DiskFiles();
}

/// <summary>A source file: its name as diagnostics give it, and its bytes.</summary>
public readonly record struct Source(string Path, byte[] Text);

/// <summary>C source to a static ELF executable. Synchronous; parallel per function; the same input gives the same bytes.</summary>
public sealed class Compiler
{
    private readonly CompileOptions _o;
    private readonly Interner _names;
    private readonly SourceMap _map;
    private readonly Front.Program _prog = new();
    private readonly Parser _parser;
    private readonly List<Func> _order = [];
    private readonly HashSet<Func> _seen = [];
    private readonly HashSet<Var> _vars = [];

    private Compiler(CompileOptions o)
    {
        _o = o;
        RuntimeSource rt = RuntimeSource.Instance;
        _names = new Interner(rt.Names);
        _map = new SourceMap(rt.Map);
        _parser = new Parser(_names, _map, _prog) { OldC = o.OldC };
    }

    public static byte[] Compile(IReadOnlyList<Source> sources, CompileOptions options)
    {
        try { return new Compiler(options).Run(sources); }
        catch (AggregateException e) when (e.InnerExceptions.OfType<CompileError>().FirstOrDefault() is { } first) { throw first; }
    }

    private byte[] Run(IReadOnlyList<Source> sources)
    {
        if (!Target.Current.Supported) throw new CompileError($"error: FTLC does not support the target {Target.Current.Name} yet (C# port)");
        _parser.ParseRuntime(RuntimeSource.Instance.Tokens);
        foreach (Source s in sources)
        {
            var pp = new Preprocessor(_names, _map, _o.Files, _o.IncludeDirs);
            pp.DefineHeaderMacros();
            if (_o.Level == 0) pp.Undefine("__OPTIMIZE__");
            foreach (string d in _o.Defines) pp.Define(d);
            _parser.ParseUser(pp.Run(_map.Add(s.Path, Lexer.JoinLines(s.Text))));
        }
        _parser.WrapMain();
        if (_prog.Main is not { } main) throw new CompileError("error: undefined function 'main'");
        _parser.ParseReferenced(["__ftl_exit"]);
        _parser.ResolveFallbacks();
        _parser.ParseReferenced([]);

        // Lowering finds what is reachable, in one order whatever happens later.
        Func exit = _prog.Runtime["__ftl_exit"];
        Reach(main);
        Reach(exit);
        ReachVar("environ");
        ReachVar("__ftl_envp");
        if (_o.WholeRuntime) WholeRuntime();
        var lower = new Lower(_map, RuntimeFunction);
        var functions = new List<Function>();
        for (int k = 0; k < _order.Count; k++)
        {
            Func f = _order[k];
            if (f.Asm is { } asm)
            {
                if (asm.Error != null) throw asm.Error;
                foreach (CodeReloc r in asm.Relocs) Reach(r);
                continue;
            }
            if (f.Host != null) { Reach(f.Host); continue; }
            if (MachineCode.Is(f))
            {
                if (MachineCode.Callee(f) is { } c) Reach(RuntimeFunction(c));
                continue;
            }
            Function ir = lower.Run(f);
            Verify(ir, "lowering");
            functions.Add(ir);
            Refs(ir);
        }

        if (_o.Level > 0)
        {
            Each(functions, Optimizer.Early);
            if (_o.Level > 1) new Inliner(functions, _o.Level).Run();
            functions = Live(functions, main, exit);
            Each(functions, Optimizer.Late);
        }
        Each(functions, Optimizer.Prepare);
        if (_o.Dump != null) foreach (Function f in functions) _o.Dump(f);

        // Code, in the order of the list.
        var code = new FuncCode[functions.Count];
        Parallel.For(0, functions.Count, Parallelism, () => new Codegen(), (k, _, gen) =>
        {
            code[k] = gen.Run(functions[k], _o.Level > 0);
            return gen;
        }, _ => { });
        var all = new List<FuncCode>(code);
        foreach (Func f in _order)
            if (f.Asm is { } asm) all.Add(new FuncCode { Name = f.Name, Fn = f, Code = asm.Bytes, Relocs = asm.Relocs, Align = asm.Align });
            else if (f.Host == null && MachineCode.Is(f)) all.Add(MachineCode.Make(f, MachineCode.Callee(f) is { } c ? _prog.Runtime[c] : null));
        return new Linker().Link(all, main, exit, _vars.Where(v => v.Name is "environ" or "__ftl_envp" && v.Runtime), _o.Symbols);
    }

    private ParallelOptions Parallelism => new() { MaxDegreeOfParallelism = Math.Max(1, _o.Threads) };

    private void Each(List<Function> l, Action<Function> a) => Parallel.For(0, l.Count, Parallelism, k => a(l[k]));

    private static void Verify(Function f, string after) { if (Verifier.Enabled) Verifier.Check(f, after); }

    /// <summary>A runtime function that generated code needs: its body is parsed now if it was not.</summary>
    private Func RuntimeFunction(string name)
    {
        if (!_prog.Runtime.TryGetValue(name, out Func? f)) throw new CompileError($"error: the runtime has no '{name}'");
        _parser.Refer(f);
        _parser.ParseReferenced([]);
        return f;
    }

    private void WholeRuntime()
    {
        foreach (Func f in _prog.Runtime.Values.ToArray())
        {
            if (!f.HasBody) continue;
            Reach(RuntimeFunction(f.Name));
        }
    }

    private void Reach(Func f)
    {
        f = f.Resolved;
        if (f.Weak && !f.HasBody) return;
        if (_seen.Add(f)) _order.Add(f);
    }

    private void Reach(in CodeReloc r)
    {
        if (r.Fn != null) Reach(r.Fn);
        if (r.Sym != null) ReachVar(r.Sym);
    }

    private void ReachVar(string name)
    {
        foreach (Var v in _prog.Globals) if (v.Runtime && v.Defined && v.Name == name) ReachVar(v);
    }

    private void ReachVar(Var v)
    {
        v = v.Resolved;
        if (v is { Weak: true, Defined: false }) return;
        if (!_vars.Add(v)) return;
        if (v.Host != null) ReachVar(v.Host);
        foreach (Reloc r in v.Relocs)
        {
            if (r.Fn != null) Reach(r.Fn);
            if (r.Label != null) Reach(r.Label.Owner!);
            if (r.Target != null) ReachVar(r.Target);
        }
    }

    private void Refs(Function f)
    {
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Fn != null) Reach(i.Fn);
                if (i.Sym != null) ReachVar(i.Sym);
            }
    }

    /// <summary>The functions that are still used after inlining.</summary>
    private List<Function> Live(List<Function> all, Func main, Func exit)
    {
        _seen.Clear();
        _order.Clear();
        _vars.Clear();
        var by = all.ToDictionary(f => f.Source);
        Reach(main);
        Reach(exit);
        ReachVar("environ");
        ReachVar("__ftl_envp");
        if (_o.WholeRuntime) foreach (Function f in all) Reach(f.Source);
        for (int k = 0; k < _order.Count; k++)
        {
            if (by.TryGetValue(_order[k], out Function? f)) Refs(f);
            else if (_order[k].Asm is { } asm) foreach (CodeReloc r in asm.Relocs) Reach(r);
            else if (_order[k].Host is { } host) Reach(host);
            else if (MachineCode.Callee(_order[k]) is { } c) Reach(_prog.Runtime[c]);
        }
        return [.. all.Where(f => _seen.Contains(f.Source))];
    }
}
