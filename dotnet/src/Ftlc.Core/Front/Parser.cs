using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>What the front end hands to lowering: every function and variable, by order of declaration.</summary>
public sealed class Program
{
    public List<Func> Funcs = [];
    public List<Var> Globals = [];
    public HashSet<Func> Slots = [];    // of tables of virtual functions, that something calls through: see SlotKey
    public List<StructDef> Classes = [];    // those of C++
    public List<EnumDef> Enums = [];
    public Func? Main;
    /// <summary>may_alias was seen: no accesses are told apart by their types.</summary>
    public bool AnyAlias;
    public List<Func> Constructors = [], Destructors = [];
    /// <summary>The runtime's functions by name, for calls that lowering makes itself.</summary>
    public readonly RuntimeFunctions Runtime = new();
    /// <summary>The program itself has long double values.</summary>
    public bool LongDoubles;
    /// <summary>What the runtime asks about the whole program: whether a variable is ever written, whether there are threads, or
    /// long doubles. The answer is a variable of its own until everything that is reachable is known.</summary>
    public Dictionary<object, Var> Gates = [];
    public HashSet<Func> HostNamed = [];    // imported or exported under a name

    public Var Gate(object of)
    {
        if (!Gates.TryGetValue(of, out Var? v)) Gates[of] = v = new Var { Name = ".gate", Ty = CType.Int, Global = true, Static = true, Defined = true, Runtime = true, Gate = of };
        return v;
    }
}

/// <summary>Tokens to typed trees, in one pass. Bodies of the runtime's functions are parsed only when something that
/// is reachable refers to them.</summary>
public sealed partial class Parser(Interner names, SourceMap map, Program program)
{
    private enum SymKind : byte { Var, Func, Typedef, EnumConst }

    private sealed class Symbol
    {
        public SymKind Kind;
        public Var? V;
        public Func? F;
        public CType? Ty;
        public long Value;
        public int Depth;
        public bool Runtime;
        public Symbol? Outer;
    }

    private sealed class Tag { public CType Ty = null!; public int Depth; public bool Runtime; public Tag? Outer; }

    private readonly Interner _names = names;
    private readonly SourceMap _map = map;
    private readonly Program _prog = program;
    private Token[] _t = [];
    private int _i;
    private bool _runtime;
    private Symbol?[] _syms = new Symbol?[4096];
    private Tag?[] _tags = new Tag?[4096];
    private Stack<(int Sym, bool Tag)> _undo = new();
    private Stack<int> _marks = new();
    private readonly Dictionary<string, Var> _externVars = [];
    private readonly Dictionary<string, Func> _externFuncs = [];
    private int _pack;
    private readonly Stack<int> _packStack = new();
    private int _anon;

    // ---- the function being parsed ----
    private Func? _fn;
    private List<Stmt>? _pendingVla;

    /// <summary>Accepts what C99 and C23 took away: implicit int and functions, parameters without types.</summary>
    public bool OldC { get; set; }
    /// <summary>__STDC_VERSION__</summary>
    public int StdC { get; set; } = 202311;
    public bool Gnu89Inline { get; set; }
    public bool CommonVars { get; set; }
    public bool Rounding { get; init; }
    private bool _constant;         // in the initializer of a static variable
    private int _unevaluated;

    private int Depth => _marks.Count;
    private int P => _t[_i].Pos;
    private Tok K => _t[_i].Kind;
    private Tok Peek(int n = 1) => _i + n < _t.Length ? _t[_i + n].Kind : Tok.Eof;

    private CompileError Err(int pos, string m) => _map.Error(pos, m);
    private CompileError Err(string m) => _map.Error(P, m);
    private CompileError Unsupported(int pos, string feature) => _map.Error(pos, "FTLC does not support " + feature);

    private void Advance()
    {
        _i++;
        while (_t[_i].Kind == Tok.PragmaPack) ApplyPack(_t[_i++].Sym);
    }

    private void ApplyPack(int v)
    {
        int kind = v >> 8, n = v & 255;
        if (kind == 2) _pack = _packStack.Count > 0 ? _packStack.Pop() : 0;
        else
        {
            if (kind == 1) _packStack.Push(_pack);
            if (kind == 0 || n != 0) _pack = n;
        }
    }

    private bool Accept(Tok k)
    {
        if (K != k) return false;
        Advance();
        return true;
    }

    private void Expect(Tok k)
    {
        if (Accept(k)) return;
        int before = PosOf(Math.Max(_i - 1, 0));
        if (k == Tok.Semi && Recovers && _fn != null && _map.At(before).Line < _map.At(P).Line)
            Soft(Err("expected ';'").After(before).Label("add ';' here").Fix(new Support.Edit(Support.EditKind.AfterToken, ";", before)));
        else throw Err($"expected '{System.Text.Encoding.UTF8.GetString(Lexer.Spelling(k))}' but found {Shown()}");
    }

    private string Shown() => K switch
    {
        Tok.Eof => "end of file",
        Tok.Ident or Tok.Num or Tok.Str or Tok.Char or Tok.Other => $"'{_names.Name(_t[_i].Sym)}'",
        _ => $"'{System.Text.Encoding.UTF8.GetString(Lexer.Spelling(K))}'",
    };

    private bool IsKw(Kw k) => K == Tok.Ident && _t[_i].Sym < (int)Kw.Count && Keywords.Canonical(_t[_i].Sym) == k;

    private bool AcceptKw(Kw k)
    {
        if (!IsKw(k)) return false;
        Advance();
        return true;
    }

    /// <summary>The keyword at hand, or <c>Kw.Count</c>.</summary>
    private Kw CurKw => K == Tok.Ident && _t[_i].Sym < (int)Kw.Count ? Keywords.Canonical(_t[_i].Sym) : Kw.Count;

    private int Ident()
    {
        if (K != Tok.Ident || _t[_i].Sym < (int)Kw.Count) throw Err($"expected a name but found {Shown()}");
        int s = _t[_i].Sym;
        Advance();
        return s;
    }

    // ---- scopes ----

    private void Enter() => _marks.Push(_undo.Count);

    private void Leave()
    {
        int to = _marks.Pop();
        while (_undo.Count > to)
        {
            var (s, tag) = _undo.Pop();
            if (tag) _tags[s] = _tags[s]!.Outer;
            else _syms[s] = _syms[s]!.Outer;
        }
    }

    private Symbol? Lookup(int s)
    {
        Symbol? x = s < _syms.Length ? _syms[s] : null;
        if (_inLate) while (x is { Runtime: false }) x = x.Outer;
        return x == null && _onDemand != null && LoadLate(s) ? Lookup(s) : x;
    }

    private Tag? LookupTag(int s)
    {
        Tag? x = s < _tags.Length ? _tags[s] : null;
        if (_inLate) while (x is { Runtime: false }) x = x.Outer;
        return x;
    }

    private void Bind(int s, Symbol x)
    {
        if (s >= _syms.Length) Array.Resize(ref _syms, Math.Max(s + 1, _syms.Length * 2));
        x.Depth = Depth;
        x.Runtime = _runtime;
        if (_inLate && Depth == 0) { BindLate(s, x); return; }
        x.Outer = _syms[s];
        _syms[s] = x;
        _undo.Push((s, false));
    }

    private void BindTag(int s, CType t)
    {
        if (s >= _tags.Length) Array.Resize(ref _tags, Math.Max(s + 1, _tags.Length * 2));
        _tags[s] = new Tag { Ty = t, Depth = Depth, Runtime = _runtime, Outer = _tags[s] };
        _undo.Push((s, true));
    }

    // ---- translation units ----

    /// <summary>The runtime's declarations, in the outermost scope. Its function bodies are only marked.</summary>
    public void ParseRuntime(Token[] tokens)
    {
        _runtime = true;
        BuiltinTypes();
        ParseUnit(tokens);
        foreach (var (name, by) in _wide) Stand(name, by);
        _runtime = false;
    }

    private void BuiltinTypes()
    {
        foreach (var (n, t) in new[]
        {
            ("_Float16", CType.Float16), ("__bf16", CType.BFloat16), ("_Float32", CType.Float32), ("_Float64", CType.Float64), ("_Float32x", CType.Float32x),
            ("_Float64x", CType.Float64x), ("_Float128", CType.Float128),
        })
            Bind(_names.Intern(n), new Symbol { Kind = SymKind.Typedef, Ty = t });
        Bind(_names.Intern("__int128_t"), new Symbol { Kind = SymKind.Typedef, Ty = CType.Int128 });
        Bind(_names.Intern("__uint128_t"), new Symbol { Kind = SymKind.Typedef, Ty = CType.UInt128 });
    }

    /// <summary>More of the runtime, which only programs that include its header have.</summary>
    public void ParseRuntimePart(Token[] tokens)
    {
        _runtime = true;
        ParseUnit(tokens);
        _runtime = false;
    }

    /// <summary>The next file was compiled and reported before.</summary>
    public bool Reported { get; set; }

    /// <summary>One source file of the user, in a scope of its own inside the runtime's.</summary>
    public void ParseUser(Token[] tokens)
    {
        _unit++;
        _externVars.Clear();
        _externFuncs.Clear();
        Enter();
        _warnOn = Recovers && !Reported && !Engine!.Warnings.None;
        ParseUnit(tokens);
        _warnOn = false;
        Leave();
        _poison.Clear();
    }

    /// <summary>Parses the body of a runtime function that turned out to be reachable.</summary>
    public void Need(Func f)
    {
        if (f.LazyStart < 0) return;
        _runtime = true;
        _t = f.LazyTokens!;
        _i = f.LazyStart;
        f.LazyStart = -1;
        try { FunctionBody(f); }
        finally { _runtime = false; }
    }

    /// <summary>Reads the bodies of the C++ functions that are referred to, and of those that they refer to.</summary>
    public void ReadReferenced() { while (_root != null! && _bodies.Count > 0 && ReadBodies()) { } }

    /// <summary>The function a use means: the definition, else the runtime's function of that name.</summary>
    public Func Refer(Func f)
    {
        if (_onlyUser != null) NoteUser(f);
        if (f.Referenced) return f;
        f.Referenced = true;
        if (f.AliasTo is { } to) Refer(to);
        if (f.LazyStart < 0 && f.X != null && f.Body == null) NeedBody(f);
        if (!_runtime && !_lib) foreach (CType p in (ReadOnlySpan<CType>)[f.Ty.Base!, .. f.Ty.Params]) _prog.LongDoubles |= p.Kind == TypeKind.LDouble;
        return f;
    }

    /// <summary>After all files: binds declarations without a definition to the runtime.</summary>
    public void ResolveFallbacks()
    {
        DefineAsmSymbols();
        ResolveAliases();
        ResolveAsmReferences();
        foreach (Func f in _prog.Funcs)
            if (f.Referenced && !f.HasBody && f.AliasTo == null && f.Fallback is { } r) Refer(r);
    }

    private void ParseUnit(Token[] tokens)
    {
        _t = tokens;
        _i = 0;
        _pack = 0;
        while (K == Tok.PragmaPack) ApplyPack(_t[_i++].Sym);
        while (K != Tok.Eof)
        {
            if (Accept(Tok.Semi)) continue;
            if (Recovers) GuardedDecl();
            else ExternalDecl();
        }
    }

    // ---- static data ----

    private Var NewStatic(string name, CType ty, int pos) => AddGlobal(new Var
    {
        Name = name, Ty = ty, Pos = pos, Global = true, Static = true, Defined = true, Runtime = _runtime,
    });

    private Var AddGlobal(Var v)
    {
        _prog.Globals.Add(v);
        return v;
    }
}
