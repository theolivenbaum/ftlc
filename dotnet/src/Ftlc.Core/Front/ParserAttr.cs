using Ftlc.Support;

namespace Ftlc.Front;

// Attributes, GNU's and the standard's, and what they do to types and declarations.
public sealed partial class Parser
{
    internal struct Attrs
    {
        public bool Packed, PackStruct, MsStruct, NoInline, AlwaysInline, NoReturn, Weak, Naked, Transparent, GnuInline, WeakRef;
        public int Align;
        public long VectorSize;
        public bool VectorOfPattern;
        public string? Mode, Alias, Section;
        public Backend.HostNames? Host;
        public Func? Cleanup;
        public int Ctor, Dtor;      // the priority + 1; 0: none
        public bool Unused;         // for warnings
        public string? Deprecated, NoDiscard;
        public int Format;
        public bool NoSanitize, ReturnsNonnull;
        public ulong Nonnull;
        public bool NoUnique, Final;    // C++
        public int Priority;            // of a variable's initialization
    }

    private const int DefaultPriority = 65536;

    private void Attributes(ref Attrs a)
    {
        while (true)
        {
            if (K == Tok.LBracket && Peek() == Tok.LBracket)
            {
                Advance();
                Advance();
                // [[using gnu: packed, unused]]
                bool all = false;
                if (_cxx && K == Tok.Ident && _t[_i].Sym == (int)Kw.Using && Peek(2) == Tok.Colon) { all = _names.Name(_t[_i + 1].Sym).Trim('_') is "gnu" or "clang"; _i += 3; }
                while (K != Tok.RBracket)
                {
                    if (Accept(Tok.Comma)) continue;
                    if (K != Tok.Ident) throw Err("expected an attribute name");
                    if (_cxx && (Peek() == Tok.Colon || (Peek() == Tok.Ident && _t[_i + 2].Kind == Tok.Colon)) && _names.Name(_t[_i].Sym) is "pre" or "post" or "assert")
                        {
                        string old = _names.Name(_t[_i].Sym);
                        throw Err($"'[[{old}: ...]]' is not a C++ contract: write '{(old == "assert" ? "contract_assert" : old)}(...)'");
                    }
                    // [[gnu::packed]] is __attribute__((packed)); of the standard ones only noreturn matters here.
                    bool scoped = Peek() == Tok.ColonColon, gnu = all;
                    if (scoped) { gnu = _names.Name(_t[_i].Sym).Trim('_') is "gnu" or "clang"; Advance(); Advance(); }
                    if (gnu) { Attribute(ref a); continue; }
                    if (!scoped && _names.Name(_t[_i].Sym).Trim('_').Equals("noreturn", StringComparison.OrdinalIgnoreCase)) a.NoReturn = true;
                    else if (_cxx && !scoped && _names.Name(_t[_i].Sym) == "no_unique_address") a.NoUnique = true;
                    if (_warn && !scoped) WarningAttribute(ref a, _names.Name(_t[_i].Sym).Trim('_'), _i + 1);
                    Advance();
                    if (K == Tok.LParen) SkipBalanced();
                }
                Expect(Tok.RBracket);
                Expect(Tok.RBracket);
            }
            else if (IsKw(Kw.Attribute))
            {
                Advance();
                Expect(Tok.LParen);
                Expect(Tok.LParen);
                while (K != Tok.RParen)
                {
                    if (Accept(Tok.Comma)) continue;
                    Attribute(ref a);
                }
                Expect(Tok.RParen);
                Expect(Tok.RParen);
            }
            else if (IsKw(Kw.Extension)) Advance();
            else return;
        }
    }

    private void Attribute(ref Attrs a)
    {
        if (K != Tok.Ident) throw Err("expected an attribute name");
        string n = _names.Name(_t[_i].Sym).Trim('_');
        int pos = P;
        Advance();
        if (_warn) WarningAttribute(ref a, n, _i);
        bool has = K == Tok.LParen;
        switch (n)
        {
            case "aligned":
            {
                long v = has ? ParenInt() : 16;
                if (v <= 0 || (v & (v - 1)) != 0) throw Err(pos, $"requested alignment {v} is not a power of 2");
                if (v > 1 << 28) throw Err(pos, $"requested alignment {v} is too large");
                a.Align = Math.Max(a.Align, (int)v);
                return;
            }
            case "nonnull" when Checks != 0:
                if (!has) { a.Nonnull = ulong.MaxValue; return; }
                Advance();
                while (!Accept(Tok.RParen))
                    if (!Accept(Tok.Comma) && ConstInt() is >= 1 and <= 63 and var at) a.Nonnull |= 1UL << (int)at - 1;
                return;
            case "vector_size" when has:
                if (_pat) { SkipBalanced(); a.VectorOfPattern = true; return; }
                a.VectorSize = ParenInt();
                if (a.VectorSize <= 0) throw Err(pos, "the size of a vector must be positive");
                return;
            case "init_priority" when has: a.Priority = (int)ParenInt(); return;
            case "ext_vector_type" when has: a.VectorSize = -ParenInt(); return;
            case "mode" when has: Advance(); a.Mode = _names.Name(_t[_i].Sym).Trim('_'); Advance(); Expect(Tok.RParen); return;
            case "weakref": a.Weak = a.WeakRef = true; if (has) a.Alias = ParenString(); return;
            case "alias" when has: a.Alias = ParenString(); return;
            case "section" when has: a.Section = ParenString(); return;
            case "import_module" when has && !_runtime: a.Host = (a.Host ?? new()) with { Module = ParenString() }; return;
            case "import_name" when has && !_runtime: a.Host = (a.Host ?? new()) with { Name = ParenString() }; return;
            case "export_name" when has && !_runtime: a.Host = (a.Host ?? new()) with { Export = ParenString() }; return;
            case "dllexport" when Target.Current.Os == Os.Windows && !_runtime: a.Host = (a.Host ?? new()) with { Export = "" }; return;
            case "constructor" or "destructor":
            {
                int prio = DefaultPriority;
                if (has) { Advance(); if (K != Tok.RParen) prio = (int)ConstInt(); Expect(Tok.RParen); }
                if (prio is < 0 or > DefaultPriority) throw Err(pos, $"the priority of a {n} is from 0 to 65535");
                if (n[0] == 'c') a.Ctor = prio + 1; else a.Dtor = prio + 1;
                return;
            }
            case "cleanup" when has:
            {
                Advance();
                int at = P;
                if (FunctionNamed(Ident()) is not { } f) throw Err(at, "the argument of 'cleanup' must be a function");
                a.Cleanup = f;
                Expect(Tok.RParen);
                return;
            }
        }
        if (has) SkipBalanced();
        switch (n)
        {
            case "ftl_pack_struct": a.PackStruct = true; break;
            case "packed": a.Packed = true; break;
            case "ms_struct": a.MsStruct = true; break;
            case "noinline" or "noipa": a.NoInline = true; break;
            case "always_inline": a.AlwaysInline = true; break;
            case "gnu_inline": a.GnuInline = true; break;
            case "may_alias": _prog.AnyAlias = true; break;
            case "noreturn": a.NoReturn = true; break;
            case "no_sanitize" or "no_sanitize_undefined": a.NoSanitize = true; break;
            case "returns_nonnull": a.ReturnsNonnull = true; break;
            case "weak": a.Weak = true; break;
            case "transparent_union": a.Transparent = true; break;
            case "naked": a.Naked = true; break;
            case "ifunc" or "scalar_storage_order" or "ms_abi" or "hardbool" or "strub" or "interrupt":
                throw Unsupported(pos, $"attribute '{n}'");
        }
    }

    private long ParenInt()
    {
        Expect(Tok.LParen);
        long v = _cxx ? XStartsType() ? Aligned(TypeId()) : XConstInt() : StartsType() ? TypeName().Align : ConstInt();
        Expect(Tok.RParen);
        return v;
    }

    private string ParenString()
    {
        Expect(Tok.LParen);
        string s = K == Tok.LParen ? ParenString() : StringText();
        Expect(Tok.RParen);
        return s;
    }

    /// <summary>The text of string literals that the compiler itself reads.</summary>
    private string StringText()
    {
        if (K != Tok.Str) throw Err($"expected a string before {Shown()}");
        Expr s = StringLiteral();
        return System.Text.Encoding.Latin1.GetString(s.V!.Data.AsSpan(0, s.V.Data!.Length - 1));
    }

    // ---- types ----

    /// <summary>What vector_size and mode make of a declared type; they apply to what is behind pointers and arrays.</summary>
    // (Apart, since what the lambdas need is allocated at the start of a function.)
    private CType TypeAttributes(CType t, ref Attrs a, int pos) => a.Mode == null && a.VectorSize == 0 ? t : ChangedBy(t, ref a, pos);

    private CType ChangedBy(CType t, ref Attrs a, int pos)
    {
        if (a.Mode is { } m) { t = Inside(t, x => ModeOf(x, m, pos)); a.Mode = null; }
        if (a.VectorSize != 0)
        {
            long size = a.VectorSize;
            t = Inside(t, x =>
            {
                if (!x.IsArith || x.Kind is TypeKind.Bool or TypeKind.LDouble && size > 0) throw Err(pos, $"a vector of '{x}'");
                long n = size < 0 ? -size : size / x.Size;
                if (size > 0 && size % x.Size != 0) throw Err(pos, "the size of a vector must be a multiple of its elements'");
                if (size > 0 && (n & (n - 1)) != 0) throw Err(pos, "the number of elements of a vector must be a power of two");
                if (n * x.Size > 1 << 16) throw Err(pos, "the vector is too large");
                return x.VectorOf(n).With(x.Q);
            });
            a.VectorSize = 0;
        }
        return t;
    }

    private static CType Inside(CType t, Func<CType, CType> f)
    {
        switch (t.Kind)
        {
            case TypeKind.Ptr: return Inside(t.Base!, f).Ptr.With(t.Q);
            case TypeKind.Ref or TypeKind.RRef: return RefTo(Inside(t.Base!, f), t.Kind == TypeKind.RRef);
            case TypeKind.Array: return new CType(TypeKind.Array) { Base = Inside(t.Base!, f), Count = t.Count, VlaCount = t.VlaCount };
            case TypeKind.Func when t.X != null: return FnType(Inside(t.Base!, f), t.Params, t.Variadic, t.X.FnQ, t.X.FnRef, t.X.NoThrow);
            case TypeKind.Func: return CType.Function(Inside(t.Base!, f), t.Params, t.Variadic, t.NoProto);
            default: return f(t);
        }
    }

    private CType ModeOf(CType t, string m, int pos)
    {
        bool cplx = m.EndsWith('C') && m.Length == 2;
        if (m.Length > 2 && m[0] == 'V' && char.IsDigit(m[1]))
        {
            int k = 1;
            while (k < m.Length && char.IsDigit(m[k])) k++;
            return ModeOf(t, m[k..], pos).VectorOf(int.Parse(m.AsSpan(1, k - 1), System.Globalization.CultureInfo.InvariantCulture)).With(t.Q);
        }
        CType? r = m switch
        {
            "HF" or "HC" => CType.Float16, "BF" or "BC" => CType.BFloat16, "SF" or "SC" => CType.Float, "DF" or "DC" => CType.Double,
            "XF" or "XC" => CType.LDouble, "TF" or "TC" => CType.Float128, _ => null,
        };
        if (r != null)
        {
            _prog.LongDoubles |= !_runtime && !_lib && r.Kind == TypeKind.LDouble;
            if (!t.IsFloat && !t.IsComplex) throw Err(pos, $"mode '{m}' on a '{t}'");
            return (cplx || t.IsComplex ? r.Complex : r).With(t.Q);
        }
        int size = m switch
        {
            "QI" or "byte" => 1, "HI" => 2, "SI" => 4, "DI" => 8, "TI" => 16, "word" or "pointer" or "unwind_word" => Target.Current.PtrSize,
            _ => throw Unsupported(pos, $"machine mode '{m}'"),
        };
        if (t.IsPtr && size == t.Size) return t;
        if (!t.IsInteger) throw Err(pos, $"mode '{m}' on a '{t}'");
        bool u = t.IsUnsigned;
        return (size switch
        {
            1 => u ? CType.UChar : CType.SChar, 2 => u ? CType.UShort : CType.Short, 4 => u ? CType.UInt : CType.Int, 8 => u ? CType.ULong : CType.Long,
            _ => u ? CType.UInt128 : CType.Int128,
        }).With(t.Q);
    }

    /// <summary>A typedef's name, which may carry an alignment of its own.</summary>
    private void DeclareTypedef(ref Declared d, CType t)
    {
        if (d.A.Align != 0) t = t.WithAlign(d.A.Align);
        if (d.A.Transparent) t = Transparent(t, d.Pos);
        if (Lookup(d.Name) is { } old && old.Depth == Depth && !_runtime)
        {
            if (old.Kind != SymKind.Typedef) throw Err(d.Pos, $"'{_names.Name(d.Name)}' redeclared as a different kind of symbol");
            if (!CType.Same(old.Ty!, t, true)) throw Err(d.Pos, $"conflicting types for '{_names.Name(d.Name)}' ('{t}', declared before as '{old.Ty}')");
            if (t.IsVariable) throw Err(d.Pos, $"redefinition of typedef '{_names.Name(d.Name)}' with a variably modified type");
        }
        Bind(d.Name, new Symbol { Kind = SymKind.Typedef, Ty = t });
    }

    private CType Transparent(CType t, int pos)
    {
        if (t.Kind != TypeKind.Struct || !t.Struct!.IsUnion) throw Err(pos, "transparent_union on what is no union");
        t.Struct.Transparent = true;
        return t;
    }

    // ---- names of symbols, and symbols that stand for others ----

    /// <summary>asm("name") after a declarator.</summary>
    private void AsmLabel(ref Declared d)
    {
        if (!IsKw(Kw.Asm)) return;
        Advance();
        d.Label = ParenString();
    }

    private int _unit;

    /// <summary>What a function's attributes add to it.</summary>
    private void FunctionAttributes(Func f, in Declared d)
    {
        ref readonly Attrs a = ref d.A;
        f.NoInline |= a.NoInline;
        f.Align = Math.Max(f.Align, a.Align);
        f.AlwaysInline |= a.AlwaysInline;
        f.NoReturn |= a.NoReturn;
        f.NoSanitize |= a.NoSanitize;
        f.ReturnsNonnull |= a.ReturnsNonnull;
        f.Nonnull |= a.Nonnull;
        f.Weak |= a.Weak;
        if (a.Alias != null) { f.AliasName = a.Alias; f.Unit = _unit; }
        f.WeakRef |= a.WeakRef;
        if (a.Ctor != 0 && f.Ctor == 0) { f.Ctor = a.Ctor; _prog.Constructors.Add(f); }
        if (a.Dtor != 0 && f.Dtor == 0) { f.Dtor = a.Dtor; _prog.Destructors.Add(f); }
        if (a.Ctor != 0 || a.Dtor != 0) Refer(f);
        NameOutside(f, a);
    }

    private void NameOutside(Func f, in Attrs a)
    {
        if (a.Host == null || !Backend.HostNames.Exist) return;
        f.OuterNames = f.OuterNames?.With(a.Host) ?? a.Host;
        _prog.HostNamed.Add(f);
        // The host takes no variable arguments: only the fixed ones may be passed.
        if (f is { HasBody: false, Ty.Variadic: true } && (f.OuterNames.Module ?? f.OuterNames.Name) != null) f.Ty = CType.Function(f.Ty.Base!, f.Ty.Params, false, false);
    }

    /// <summary>After all files: what aliases stand for.</summary>
    private void ResolveAliases()
    {
        JoinUnits();
        for (int k = 0; k < _prog.Funcs.Count; k++)     // (Asking for the runtime's adds to the list.)
        {
            Func f = _prog.Funcs[k];
            if (f.AliasName is not { } n || f.HasBody || f.AliasTo != null) continue;
            Func? t = _prog.Funcs.Find(x => x != f && x.LinkName == n && !x.Runtime && (x.HasBody || x.AliasName != null) && (!x.Static || x.Unit == f.Unit));
            // What a weakref names may be missing: then its address is null.
            if (f.WeakRef && t == null && !_prog.Runtime.TryGetValue(n, out t)) continue;
            t = t ?? throw Err(f.Pos, $"'{f.Name}' aliased to undefined symbol '{n}'");
            for (Func? x = t; x != null; x = x.AliasTo) if (x == f) throw Err(f.Pos, $"'{f.Name}' is an alias of itself");
            f.AliasTo = t;
            if (f.Referenced) Refer(t);
        }
        foreach (Var v in _prog.Globals)
        {
            if (v.AliasName is not { } n || v.AliasTo != null) continue;
            v.AliasTo = _prog.Globals.Find(x => x != v && x.LinkName == n && !x.Runtime && (x.Defined || x.AliasName != null) && (!x.Static || x.Unit == v.Unit));
            if (v.WeakRef && v.AliasTo == null) continue;
            v.AliasTo = v.AliasTo ?? throw Err(v.Pos, $"'{v.Name}' aliased to undefined symbol '{n}'");
            if (v.Used) UseVar(v.AliasTo);
        }
    }

    // ---- constructors and destructors ----

    /// <summary>A module without main: its entry does only what comes before main.</summary>
    public void MakeReactor()
    {
        var f = new Func { Name = "_initialize", Ty = CType.Function(CType.Void, [], false, false), NoInline = true, Body = new Stmt(StmtKind.Block, 0) { Items = [] } };
        _prog.Funcs.Add(f);
        _prog.Main = f;
    }

    /// <summary>The program's start when it has constructors or destructors: a main that runs these around the user's.
    /// Destructors run from atexit, registered first so that they come last.</summary>
    public void WrapMain()
    {
        if (_prog.Main is not { } main || (_prog.Constructors.Count == 0 && _prog.Destructors.Count == 0)) return;
        int pos = main.Pos;
        var w = new Func { Name = "main", Ty = main.Ty, Pos = pos, NoInline = true };
        foreach (Var p in main.Params) w.Params.Add(new Var { Name = p.Name, Ty = p.Ty, Pos = pos });
        _fn = w;
        var body = new Stmt(StmtKind.Block, pos) { Items = [] };
        void Do(Expr e) => body.Items!.Add(new Stmt(StmtKind.Expr, pos) { E = e });
        CType handler = CType.Function(CType.Void, [], false, false).Ptr;
        foreach (Func f in _prog.Destructors.OrderBy(f => f.Dtor)) Do(RuntimeCall("atexit", pos, new Expr(ExprKind.Cast, handler, pos) { A = FuncPtr(f, pos) }));
        // Main's arguments go to constructors too, as on Linux.
        foreach (Func f in _prog.Constructors.OrderBy(f => f.Ctor))
            Do(MakeCall(FuncPtr(f, pos), [.. f.Ty.Params.Select((p, k) => k < w.Params.Count ? Cast(VarRef(w.Params[k], pos), p, true) : Cast(IntLit(0, pos), p, true))], pos));
        Expr r = MakeCall(FuncPtr(main, pos), [.. w.Params.Select(p => VarRef(p, pos))], pos);
        body.Items.Add(new Stmt(StmtKind.Return, pos) { E = main.Ty.Base!.Kind == TypeKind.Void ? null : r });
        if (main.Ty.Base!.Kind == TypeKind.Void) body.Items.Insert(body.Items.Count - 1, new Stmt(StmtKind.Expr, pos) { E = r });
        w.Body = body;
        _fn = null;
        _prog.Funcs.Add(w);
        _prog.Main = w;
    }
}
