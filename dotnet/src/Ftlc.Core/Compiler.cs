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
    /// <summary>With it, <see cref="Compiler.Build"/> reports every error, and warnings.</summary>
    public DiagnosticOptions? Diagnostics { get; init; }
    public bool Symbols { get; init; }
    /// <summary>-S: all functions of the sources, with or without a main and definitions of what they use.</summary>
    public bool Listing { get; init; }
    /// <summary>-g: DWARF, and at level 0 also where variables are.</summary>
    public bool Debug { get; init; }
    /// <summary>The name that the output file will have; only a signed Mach-O file contains it.</summary>
    public string OutputName { get; init; } = "a.out";
    public int Threads { get; init; } = Environment.ProcessorCount;
    /// <summary>Gets each function's IR before code generation: for --emit-ir.</summary>
    public Action<Function>? Dump { get; init; }
    /// <summary>Compiles all of the runtime, used or not: a test of the compiler.</summary>
    public bool WholeRuntime { get; init; }
    public bool OldC { get; init; }
    public CheckOptions Checks { get; init; }
    /// <summary>1 -fstack-protector, 2 -strong, 3 -all.</summary>
    public int StackProtector { get; init; }
    /// <summary>-fhardened: the runtime's checks of the heap.</summary>
    public bool Hardened { get; init; }
    public bool FramePointer { get; init; }
    /// <summary>--facts: gets the text.</summary>
    public Action<string>? Facts { get; init; }
    /// <summary>-fwrapv; -fno-strict-aliasing; -frounding-math: what is inexact is not computed by the compiler.</summary>
    public bool Wrapv { get; init; }
    public bool AnyAlias { get; init; }
    public bool Rounding { get; init; }
    /// <summary>Paths of sources that were compiled and reported before: they give errors, not warnings.</summary>
    public IReadOnlyList<string> QuietSources { get; init; } = [];
    /// <summary>-P: the preprocessed text without the lines that say where it is from.</summary>
    public bool NoLineMarkers { get; init; }
    /// <summary>In bytes, for WebAssembly; 0: no limit.</summary>
    public long MaxMemory { get; init; }
    /// <summary>-mexec-model=reactor, and -Wl,--export: functions that the host finds under their own names.</summary>
    public bool Reactor { get; init; }
    public IReadOnlyList<string> Exports { get; init; } = [];
    /// <summary>-mwindows: a Windows program without a console.</summary>
    public bool WindowsGui { get; init; }
    /// <summary>-Os: no copies of loops and calls that make the program larger, no padding.</summary>
    public bool ForSize { get; init; }
    public IFileProvider Files { get; init; } = new DiskFiles();
    /// <summary>--plugin-trace: shows what plugins write.</summary>
    public Action<string>? PluginTrace { get; init; }
    /// <summary>-fprofile-generate, with where the program writes the counts, or -fprofile-use, with what one wrote.</summary>
    public ProfileUse Profile { get; init; }
    public string ProfilePath { get; init; } = "";
    public byte[] ProfileData { get; init; } = [];
}

/// <summary>A source file: its name as diagnostics give it, and its bytes.</summary>
public readonly record struct Source(string Path, byte[] Text)
{
    /// <summary>What differs from the options of the whole compilation.</summary>
    public UnitOptions? Unit { get; init; }
}

/// <summary>What one source file is preprocessed and parsed with.</summary>
public sealed record UnitOptions
{
    public IReadOnlyList<string> IncludeDirs { get; init; } = [];
    /// <summary>How many of the directories only <c>#include "..."</c> searches.</summary>
    public int QuoteCount { get; init; }
    /// <summary>The directories from this one on have system headers.</summary>
    public int SystemFrom { get; init; } = int.MaxValue;
    /// <summary>In order: NAME, NAME=VALUE, or -NAME to undefine.</summary>
    public IReadOnlyList<string> Defines { get; init; } = [];
    /// <summary>-include: read before the source.</summary>
    public IReadOnlyList<string> Forced { get; init; } = [];
    public bool OldC { get; init; }
    /// <summary>Whether it is C++; null: by the file's name. And the year of the standard.</summary>
    public bool? Cxx { get; init; }
    public int StdCxx { get; init; } = 2023;
    /// <summary>C++26 contracts: 0 off, 1 ignore, 2 observe, 3 enforce, 4 quick_enforce.</summary>
    public int Contracts { get; init; }
    /// <summary>__STDC_VERSION__ of the C standard to follow; 0 for C90.</summary>
    public int StdC { get; init; } = 202311;
    /// <summary>-fgnu89-inline; -fcommon.</summary>
    public bool Gnu89Inline { get; init; }
    public bool Common { get; init; }
    /// <summary>-fmacro-prefix-map: for __FILE__.</summary>
    public IReadOnlyList<(string From, string To)> PrefixMap { get; init; } = [];
    public IFileProvider Files { get; init; } = new DiskFiles();
}

/// <summary>What a compilation gave. <see cref="Image"/> is null when there were errors, or nothing was to be made.</summary>
public sealed record CompileResult(byte[]? Image, string Diagnostics, int Errors, IReadOnlyList<Fix> Fixes, IReadOnlyList<(string Path, bool System)> Headers)
{
    /// <summary>-E: the preprocessed text.</summary>
    public string? Text { get; init; }
    /// <summary>The names with external linkage that the sources define, and those that they use and do not define.</summary>
    public IReadOnlyList<string> Defined { get; init; } = [];
    public IReadOnlyList<string> Undefined { get; init; } = [];
    /// <summary>With <see cref="CompileOptions.Listing"/>: the functions to show.</summary>
    public IReadOnlyList<string> Functions { get; init; } = [];
    /// <summary>With <see cref="ProfileUse.Use"/>: whether the counts were this program's.</summary>
    public bool ProfileUsed { get; init; }
}

public enum Stage : byte { Preprocess, Macros, Check, Link }

/// <summary>C source to a static ELF executable. Synchronous; parallel per function; the same input gives the same bytes.</summary>
public sealed partial class Compiler
{
    private readonly CompileOptions _o;
    private readonly Interner _names;
    private readonly SourceMap _map;
    private readonly Front.Program _prog = new();
    private Parser _parser;
    private readonly DiagnosticEngine? _engine;
    private readonly List<(string, bool)> _headers = [];
    private readonly List<Func> _order = [];
    private readonly HashSet<Func> _seen = [];
    private readonly HashSet<Var> _vars = [];
    private readonly Gates _gates;
    private readonly Virtuals _virtuals;

    private Compiler(CompileOptions o, bool cxx)
    {
        _o = o;
        RuntimeSource rt = RuntimeSource.Instance;
        Library? lib = cxx ? Library.Instance : null;
        _names = new Interner(lib?.Names ?? rt.Names);
        _map = new SourceMap(lib?.Map ?? rt.Map);
        if (o.Diagnostics != null) _engine = new DiagnosticEngine(_map, o.Diagnostics);
        _parser = new Parser(_names, _map, _prog) { OldC = o.OldC, Engine = _engine, Checks = o.Checks.On, Hardened = o.Hardened, StackProtector = o.StackProtector, Rounding = o.Rounding };
        _parser.FollowUsers = cxx && _engine?.On(Warn.UnusedFunction) == true;
        _gates = new Gates(_prog, o.WholeRuntime, Refs);
        _virtuals = new Virtuals(_prog, o.WholeRuntime || o.Listing, Reach);
    }

    public static byte[] Compile(IReadOnlyList<Source> sources, CompileOptions options)
    {
        var c = new Compiler(options with { Diagnostics = null }, sources.Any(IsCxx));
        c.Read(sources);
        return c.Link();
    }

    /// <summary>As <see cref="Compile"/>, up to a stage; errors of the program do not throw, they are in the result.</summary>
    public static CompileResult Build(IReadOnlyList<Source> sources, CompileOptions options, Stage stage = Stage.Link)
    {
        var c = new Compiler(options.Diagnostics != null ? options : options with { Diagnostics = new DiagnosticOptions() }, sources.Any(IsCxx));
        DiagnosticEngine d = c._engine!;
        d.MainPath = sources.Count > 0 ? sources[0].Path : "";
        byte[]? image = null;
        string? text = null;
        try
        {
            if (stage <= Stage.Macros) text = c.Preprocessed(sources, stage == Stage.Macros, options.NoLineMarkers);
            else
            {
                c._parser.WholeProgram = stage == Stage.Link && sources.Count == 1;
                c._parser.MakeTables = stage == Stage.Link && !options.Listing;
                c.Read(sources);
                if (stage == Stage.Link && d.Errors == 0) image = c.Link();
            }
        }
        catch (CompileError e) { d.Error(e.Diagnostic); }
        catch (Parser.TooManyErrors) { }
        return new CompileResult(d.Errors == 0 ? image : null, d.Text(), d.Errors, d.Fixes, c._headers)
        {
            Text = text, Defined = c.Names(true), Undefined = c.Names(false), Functions = c._shown, ProfileUsed = c._profiled,
        };
    }

    /// <summary>C++ by the file's name.</summary>
    public static bool IsCxx(string path) => Path.GetExtension(path) is ".cpp" or ".cc" or ".cxx" or ".c++" or ".C" or ".cp" or ".CPP" or ".ii" or ".hpp" or ".hh" or ".hxx" or ".cppm";

    private static bool IsCxx(Source s) => s.Unit?.Cxx ?? IsCxx(s.Path);

    private List<string> Names(bool defined)
    {
        IEnumerable<string> f = _prog.Funcs.Where(f => !f.Runtime && !f.Static && f.HasBody == defined && (defined || f.Referenced)).Select(f => f.Name);
        IEnumerable<string> v = _prog.Globals.Where(v => !v.Runtime && !v.Static && v.Defined == defined).Select(v => v.Name);
        return [.. f.Concat(v).Where(n => !n.StartsWith('.')).Distinct()];
    }

    private Preprocessor NewPreprocessor(in Source s, bool verbatim)
    {
        UnitOptions u = s.Unit ?? new UnitOptions { IncludeDirs = _o.IncludeDirs, Files = _o.Files };
        var pp = new Preprocessor(_names, _map, u.Files, u.IncludeDirs) { Cxx = IsCxx(s), StdCxx = u.StdCxx, Contracts = u.Contracts != 0, Engine = _engine, QuoteCount = u.QuoteCount, SystemFrom = u.SystemFrom, Verbatim = verbatim, Constants = !verbatim, Followed = _engine?.On(Warn.Include) == true ? [] : null, StdC = u.StdC, PrefixMap = u.PrefixMap, Trace = _o.PluginTrace };
        if (_engine != null) _engine.Macros = pp;
        if (_o.Level == 0) pp.Undefine("__OPTIMIZE__");
        if (_o.ForSize) pp.Define("__OPTIMIZE_SIZE__");
        foreach (string d in (IEnumerable<string>)[.. _o.Defines, .. u.Defines])
            if (d.StartsWith('-')) pp.Undefine(d[1..]);
            else pp.Define(d);
        return pp;
    }

    private Token[] Tokens(Preprocessor pp, in Source s)
    {
        SourceFile main = _map.Add(s.Path, s.Text, cxx: IsCxx(s));
        main.System = _o.QuietSources.Contains(s.Path);
        SourceFile[] files = [.. (s.Unit?.Forced ?? []).Select(pp.Forced), main];
        try { return pp.Run(files); }
        finally { _headers.AddRange(pp.HeadersRead); }
    }

    private string Preprocessed(IReadOnlyList<Source> sources, bool macros, bool noMarkers)
    {
        var o = new System.Text.StringBuilder();
        _input = sources.Count > 0 ? sources[0].Path : "";
        foreach (Source s in sources)
        {
            Preprocessor pp = NewPreprocessor(s, true);
            Token[] t = Tokens(pp, s);
            o.Append(macros ? pp.PrintMacros() : pp.Print(t, noMarkers));
        }
        return o.ToString();
    }

    /// <summary>The front end: the runtime's declarations and all sources.</summary>
    private void Read(IReadOnlyList<Source> sources)
    {
        _parser.MoreUnits = sources.Count > 1;
        _parser.PluginTrace = _o.PluginTrace;
        _ = BackEnd.Current;        // an error for a target without one
        _parser.ParseRuntime(RuntimeSource.Instance);
        _input = sources.Count > 0 ? sources[0].Path : "";
        foreach (Source s in sources)
        {
            _units.Add(s.Path);
            bool cxx = IsCxx(s);
            _cxx |= cxx;
            Preprocessor pp = NewPreprocessor(s, false);
            PhaseTimes.Mark("start");
            Token[] t = Tokens(pp, s);
            PhaseTimes.Mark("preprocess");
            foreach (HeaderPart h in HeaderPart.Of(pp.Included))
                if (_parts.Add(h)) _parser.ParseRuntimePart(h.Tokens(_names, _map));
            _parser.Included = pp.Included;
            _parser.OldC = _o.OldC || s.Unit is { OldC: true };
            _parser.Reported = _o.QuietSources.Contains(s.Path);
            _parser.StdC = s.Unit?.StdC ?? 202311;
            (_parser.StdCxx, _parser.ContractMode) = (s.Unit?.StdCxx ?? 2023, s.Unit?.Contracts ?? 0);
            (_parser.Gnu89Inline, _parser.CommonVars) = (s.Unit?.Gnu89Inline ?? false, s.Unit?.Common ?? false);
            UnitOptions u = s.Unit ?? new UnitOptions { IncludeDirs = _o.IncludeDirs, Files = _o.Files };
            _parser.Loads = new LoadContext(u.Files, u.IncludeDirs, f => { if (!_headers.Contains((f, false))) _headers.Add((f, false)); });
            if (cxx) { _parser.ParseUserCxx(t, pp.Headers); continue; }
            _parser.ParseUser(t);
            if (pp.Followed != null && sources.Count == 1 && _engine is { Errors: 0 }) IncludeReport.Run(_engine, _map, _map.Named(s.Path)!, pp.Followed);
        }
        _map.Forget();
        if (_engine is { Errors: > 0 } && sources.Any(IsCxx)) throw new Parser.TooManyErrors();
        if (_o.Reactor) _parser.MakeReactor();
        _parser.FinishCxx();
        _parser.WrapMain();
        PhaseTimes.Mark("parse");
    }

    private bool _cxx;              // one of the files is C++
    private string _input = "";
    private readonly HashSet<HeaderPart> _parts = [];
    private readonly List<string> _units = [];

    private byte[] Link()
    {
        BackEnd back = BackEnd.Current;
        if (_o.Listing) foreach (Func f in _prog.Funcs) if (Listed(f)) _parser.Refer(f);
        if (_prog.Main == null && !_o.Listing) throw new CompileError("error: no definition of 'main'");
        foreach (string f in (IEnumerable<string>)["__ftl_exit", .. back.Roots, .. Guard, .. Counting]) if (_prog.Runtime.TryGetValue(f, out Func? root)) _parser.Refer(root);
        _parser.ResolveFallbacks();
        List<(string Name, Func Fn)> exports = Exported();
        _parser.ReadReferenced();

        // Lowering finds what is reachable, in one order whatever happens later.
        Func exit = _prog.Runtime["__ftl_exit"], main = _prog.Main ?? exit;
        _listed = _o.Listing ? _prog.Funcs.FindAll(Listed) : [];
        ReachRoots(main, exit);
        if (_o.WholeRuntime) WholeRuntime();
        var lower = new Lower(_map, RuntimeFunction, LibraryVariable, LibraryFunction) { MissingAborts = _o.WholeRuntime, Debug = _o.Debug || _o.Facts != null, DebugVars = _o.Debug && _o.Level == 0, Checks = _o.Checks, Rounding = _o.Rounding, Wrapv = _o.Wrapv, AnyAlias = _o.AnyAlias || _prog.AnyAlias, RuntimeVar = RuntimeVar, Movable = _parser.MayMove };
        var functions = new List<Function>();
        bool keeps = Keeps;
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
            if (back.Provides(f))
            {
                foreach (string c in back.Callees(f)) Reach(RuntimeFunction(c));
                continue;
            }
            Parse(f);
            if (!f.HasBody) continue;       // an error, if it is still used in the end
            Function ir = lower.Run(f);
            if (!keeps) (f.Body, f.LazyStart, f.Locals) = (null, 0, []);        // (HasBody stays true.)
            Verify(ir, "lowering");
            if (_o.Facts != null) ir.Facts = new FunctionFacts { Before = SizeOf(ir) };
            functions.Add(ir);
            if (ir.Uncaught != null) Reach(ir.Uncaught);
            _gates.Follow(ir);
            _virtuals.Follow();
        }
        PhaseTimes.Mark("lower");
        _gates.Decide(functions, _vars);
        _virtuals.Decide(functions, _vars, _o.Level > 0);

        Coroutines.Split(functions, _o.Level);
        Exceptions.Prune(functions);
        UndefinedVars(lower);
        LetGo();
        // Of a large program most of what is alive was the syntax trees: gone now, before the passes add theirs.
        if (GC.GetTotalMemory(false) > 1L << 30) GC.Collect();
        PhaseTimes.Mark("let go");
        Profile(functions, main);
        if (_o.Level > 0)
        {
            Each(functions, Optimizer.Early);
            Summaries.Globals(functions, _vars);
            PhaseTimes.Mark("early");
            if (_o.Level > 1) new Inliner(functions, _vars, _o.Level, _o.ForSize, Math.Max(1, _o.Threads)).Run();
            functions = Live(functions, main, exit);
            Summaries.Globals(functions, _vars);
            PhaseTimes.Mark("inline");
            Each(functions, f => Optimizer.Late(f, _o.Level, _o.ForSize));
            functions = Live(functions, main, exit);
        }
        UndefinedFuncs(lower);
        if (_cxx && _parser is { FollowUsers: true }) _parser.UnusedFunctions(_seen);
        if (_engine is { Errors: > 0 }) return [];
        foreach (Function f in functions) f.TailCalls = _o.Level > 2;
        Each(functions, back.Prepare);
        if (_o.Dump != null) foreach (Function f in functions) _o.Dump(f);

        PhaseTimes.Mark("late");
        // Code, in the order of the list.
        var code = new FuncCode[functions.Count];
        var options = new CodeOptions(_o.Debug, _o.FramePointer, _o.StackProtector, _o.StackProtector != 0 ? _prog.Runtime["__stack_chk_fail"] : null, new VectorPool());
        ForEach(functions.Count, () => back.NewGenerator(options), (k, gen) => { code[k] = gen.Run(functions[k], _o.Level > 0); if (!keeps) functions[k] = null!; });
        PhaseTimes.Mark("code");
        _o.Facts?.Invoke(FactsText(functions, code));
        var all = new List<FuncCode>(code);
        foreach (Func f in _order)
            if (f.Asm is { } asm) all.Add(new FuncCode { Name = f.Name, Fn = f, Code = asm.Bytes, Relocs = asm.Relocs, Align = asm.Align });
            else if (f.Host == null && back.Provides(f) && back.Make(f, n => _prog.Runtime[n]) is { } made) all.Add(made);
        if (_o.Listing) _shown = [.. functions.Where(f => !f.Source.Runtime).Select(f => f.Name)];
        if (_o.Listing) foreach (Func f in _order) if (Missing(f)) all.Add(new FuncCode { Name = f.Name, Fn = f, Code = Target.Current.Arch == Arch.X64 ? [0x0F, 0x0B] : [0, 0, 0, 0] });
        Var[] extra = [.. _vars.Where(v => back.RootVars.Contains(v.Name) && v.Runtime)];
        PhaseTimes.Mark("collect");
        return Timed(back.Link(new LinkInput(all, main, exit, n => _prog.Runtime[n], extra, _o.Symbols || _o.Listing || _o.Debug, _o.OutputName, _o.MaxMemory)
        {
            Gui = _o.WindowsGui, Packed = _o.ForSize, Reactor = _o.Reactor, Exports = exports,
            Debug = _o.Debug ? new Dwarf(_map, _names.Name, _input) { Names = _parser, Cxx = _cxx } : null, First = _o.StackProtector != 0 ? _prog.Runtime["__ftl_ssp_init"] : null,
        }));

        static byte[] Timed(byte[] image) { PhaseTimes.Mark("link"); return image; }
    }

    private ParallelOptions Parallelism => new() { MaxDegreeOfParallelism = Math.Max(1, _o.Threads) };

    /// <summary>In parallel. When several fail, the error of the first in order is the one that is thrown.</summary>
    private void ForEach<T>(int n, Func<T> state, Action<int, T> a)
    {
        var failed = new CompileError?[n];
        bool any = false;
        Parallel.For(0, n, Parallelism, state, (k, _, s) =>
        {
            try { a(k, s); }
            catch (CompileError e) { failed[k] = e; Volatile.Write(ref any, true); }
            return s;
        }, _ => { });
        if (any) throw failed.First(e => e != null)!;
    }

    private void Each(List<Function> l, Action<Function> a) => ForEach(l.Count, () => 0, (k, _) => a(l[k]));

    private static void Verify(Function f, string after) { if (Verifier.Enabled) Verifier.Check(f, after); }

    /// <summary>A runtime function that generated code needs: its body is parsed now if it was not.</summary>
    private Func RuntimeFunction(string name)
    {
        if (!_prog.Runtime.TryGetValue(name, out Func? f)) throw new CompileError($"error: the runtime has no '{name}'");
        return _parser.Refer(f);
    }

    private Var LibraryVariable(string name) => _parser.LibraryVariable(name);

    private Func LibraryFunction(string name)
    {
        Func f = _parser.LibraryFunction(name);
        _parser.ReadReferenced();
        return f;
    }

    private void WholeRuntime()
    {
        foreach (Func f in _prog.Runtime.Values.ToArray())
        {
            if (!f.HasBody || Target.Current.Arch != Arch.X64 && f.Name.StartsWith("__builtin_ia32_", StringComparison.Ordinal)) continue;
            Reach(RuntimeFunction(f.Name));
        }
    }

    private void Parse(Func f)
    {
        try { _parser.Need(f); }
        // Of all of the runtime: a system other than Linux lacks some of its calls.
        catch (CompileError e) when (_o.WholeRuntime && Target.Current.Os != Os.Linux && (e.Message.Contains("'__FTL_NR_") || e.Message.Contains("f128'"))) { }
    }

    private void ReachRoots(Func main, Func exit)
    {
        Reach(main);
        Reach(exit);
        foreach (string f in BackEnd.Current.Roots) Reach(_prog.Runtime[f]);
        foreach (string v in BackEnd.Current.RootVars) ReachVar(v);
        _listed.ForEach(Reach);
        _exported.ForEach(Reach);
        foreach (string f in Guard) Reach(_prog.Runtime[f]);
        foreach (string f in Counting) Reach(_prog.Runtime[f]);
    }

    private void Reach(Func f)
    {
        f = f.Resolved;
        if (f.Weak && !f.HasBody) return;
        if (!_seen.Add(f)) return;
        _order.Add(f);
        if (f is { Runtime: true, Name: "__ftl_thread_create" }) _gates.Open("threads");
    }

    private readonly Dictionary<string, Var> _runtimeVars = [];

    private Var RuntimeVar(string name)
    {
        _parser?.DeclareRuntime(name);
        if (!_runtimeVars.TryGetValue(name, out Var? v)) _runtimeVars[name] = v = _prog.Globals.Find(v => v.Runtime && v.Defined && v.Name == name) ?? throw new InvalidOperationException(name);
        return v;
    }

    private void Reach(in CodeReloc r)
    {
        if (r.Fn != null) { r.Fn.Resolved.Outside = true; Reach(r.Fn); }
        if (r.Sym != null) { _gates.Written(r.Sym.Resolved); r.Sym.Resolved.InAsm = true; ReachVar(r.Sym); }
    }

    private void ReachVar(string name)
    {
        _parser?.DeclareRuntime(name);
        foreach (Var v in _prog.Globals) if (v.Runtime && v.Defined && v.Name == name) ReachVar(v);
    }

    private void ReachVar(Var v)
    {
        v = v.Resolved;
        if (v is { Weak: true, Defined: false }) return;
        if (!_vars.Add(v)) return;
        if (v.Host != null) ReachVar(v.Host);
        if (v.Runtime && (v.Relocs.Count > 0 || v.Data != null && v.Data.AsSpan().ContainsAnyExcept((byte)0))) _gates.Written(v);
        foreach (Reloc r in v.Relocs)
        {
            if (r.Slot != null) _virtuals.Slot(r);
            else if (r.Fn != null) Reach(r.Fn);
            if (r.Label != null) Reach(r.Label.Owner!);
            if (r.Target != null) { _gates.Written(r.Target.Resolved); ReachVar(r.Target); }
        }
    }

    private void Refs(Function f)
    {
        foreach (Block b in f.Blocks) Refs(b);
    }

    private void Refs(Block b)
    {
        foreach (Inst i in b.Insts)
        {
            if (i.Fn != null) Reach(i.Fn);
            if (i.Sym is { Gate: null } v) ReachVar(v);
        }
    }

    /// <summary>The functions that are still used after inlining.</summary>
    private List<Function> Live(List<Function> all, Func main, Func exit)
    {
        _seen.Clear();
        _order.Clear();
        _vars.Clear();
        var by = all.ToDictionary(f => f.Source);
        ReachRoots(main, exit);
        if (_o.WholeRuntime) foreach (Function f in all) Reach(f.Source);
        for (int k = 0; k < _order.Count; k++)
        {
            if (by.TryGetValue(_order[k], out Function? f)) Refs(f);
            else if (_order[k].Asm is { } asm) foreach (CodeReloc r in asm.Relocs) Reach(r);
            else if (_order[k].Host is { } host) Reach(host);
            else foreach (string c in BackEnd.Current.Callees(_order[k])) Reach(_prog.Runtime[c]);
        }
        return [.. all.Where(f => _seen.Contains(f.Source))];
    }
}
