using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>A function's pre(...) and post(...), as its first declaration has them.</summary>
public sealed class Contracts
{
    public required Src At;             // the first specifier
    public required Scope Outer;        // around the declaration's parameters
    public required List<(int Name, int From, int Count, bool Pack)> Names;
    public required bool[] ByValue;     // parameters that a postcondition cannot name
}

// C++26 contract assertions. Preconditions are statements before a function's body; postconditions run where a return has
// destroyed the function's variables (FuncInfo.Post), with the result in FuncInfo.Result.
public sealed partial class Parser
{
    /// <summary>The evaluation semantic, 0 when contracts are off: 1 ignore, 2 observe, 3 enforce, 4 quick_enforce.</summary>
    public int ContractMode { get; set { field = value; (_nPre, _nPost, _nAssert) = (N("pre"), N("post"), N("contract_assert")); } }
    public bool Cxx26 => StdCxx >= 2026;
    public int StdCxx { get; set; } = 2023;

    private enum Ck { Pre = 1, Post, Assert }

    /// <summary>The contract being read: names from outside of it are const.</summary>
    private sealed class ContractScope
    {
        public required Func F;
        public required Scope Inside;
        public required Ck Kind;
        public int From, To, Mode;
        public required Src At;
    }

    private ContractScope? _contract;
    private int _nPre, _nPost, _nAssert;

    private bool ContractSpec(int i)
    {
        if (_t[i].Kind != Tok.Ident || _t[i + 1].Kind != Tok.LParen) return false;
        return _t[i].Sym == _nPre || _t[i].Sym == _nPost;
    }

    /// <summary>After a function's declarator.</summary>
    private void ContractSpecs(XDecl d)
    {
        if (_lib || !ContractSpec(_i)) return;
        if (ContractMode == 0) throw Err("contract assertions are a C++26 feature: compile with -std=c++26 or -fcontracts");
        d.Contracts = Here;
        while (ContractSpec(_i)) { Advance(); SkipBalanced(); }
    }

    /// <summary>What a declaration may not do with contracts.</summary>
    private void ContractRules(XDecl d, CType t, bool typedef)
    {
        if (d.Name == _nAssert && !_lib) throw Err(d.Pos, "'contract_assert' is a keyword and cannot be used as a name");
        if (!d.Contracts.Has) return;
        Token[] tokens = d.Contracts.T!;
        if (typedef || t.Kind != TypeKind.Func) throw Err(tokens[d.Contracts.I].Pos, "only a function's declaration can have contract specifiers");
        if (K != Tok.Semi || !HasAuto(t.Base!)) return;
        for (int i = d.Contracts.I; ContractSpec(i); i = Matching(i + 1) + 1)
            if (_t[i].Sym == _nPost && _t[i + 2].Kind == Tok.Ident && _t[i + 3].Kind == Tok.Colon) throw Err(_t[i + 2].Pos, "a deduced result can be named only where the function is defined");
    }

    /// <summary>What a declaration says about contracts: the first says all, others can only repeat it.</summary>
    private void TakeContracts(Func f, XDecl d, bool first)
    {
        if (!d.Contracts.Has) return;
        FuncInfo x = f.X!;
        if (x.Contracts is { } had && had.At == d.Contracts) return;
        int pos = _t[d.Contracts.I].Pos;
        if (K == Tok.Assign && (KwAt(_i + 1) is Kw.Default or Kw.Delete)) throw Err(pos, $"a {(KwAt(_i + 1) == Kw.Delete ? "deleted" : "defaulted")} function cannot have contract specifiers");
        var names = new List<(int, int, int, bool)>();
        int self = x.This != null ? 1 : 0;
        for (int k = 0; k < d.Params!.Count; k++)
        {
            int n = d.Params[k].Name;
            if (n == 0) continue;
            bool pack = d.ParamScope!.Find(n) is { Kind: SK.Pack };
            int e = names.FindIndex(q => q.Item1 == n);
            if (e < 0) names.Add((n, self + k, 1, pack)); else names[e] = (n, names[e].Item2, names[e].Item3 + 1, true);
        }
        if (d.ParamScope!.Map != null) foreach (var (n, s) in d.ParamScope.Map) if (s is { Kind: SK.Pack, VElems.Length: 0 }) names.Add((n, 0, 0, true));
        var c = new Contracts
        {
            At = d.Contracts, Outer = d.ParamScope.Parent!, Names = names,
            ByValue = [.. Enumerable.Repeat(false, self), .. d.Params.Select(p => !IsRef(p.Ty) && (p.Ty.Q & Quals.Const) == 0)],
        };
        if (first) { x.Contracts = c; return; }
        if (x.Contracts is not { } o) throw Err(pos, $"a redeclaration of '{Signature(f)}' cannot add contract specifiers");
        if (!SameContracts(o, c)) throw Err(pos, $"the contract specifiers of '{Signature(f)}' differ from its first declaration's");
        for (int k = 0; k < c.ByValue.Length && k < o.ByValue.Length; k++) c.ByValue[k] |= o.ByValue[k];
        x.Contracts = c;
    }

    private bool SameContracts(Contracts a, Contracts b)
    {
        Token[] s = a.At.T!, t = b.At.T!;
        int i = a.At.I, j = b.At.I;
        Token[] tokens = _t;
        static int Index(Contracts c, Token[] t, int spec, int at)
        {
            if (t[at - 1].Kind is Tok.Dot or Tok.Arrow or Tok.ColonColon) return 0;
            if (t[spec + 3].Kind == Tok.Colon && t[spec + 2].Kind == Tok.Ident && t[spec + 2].Sym == t[at].Sym) return 1;
            return 2 + c.Names.FindIndex(n => n.Name == t[at].Sym) is > 1 and var k ? c.Names[k - 2].From + 2 : 0;
        }
        try
        {
            while (true)
            {
                _t = s;
                bool more = ContractSpec(i);
                int end = more ? Matching(i + 1) : i;
                _t = t;
                if (more != ContractSpec(j)) return false;
                if (!more) return true;
                for (int si = i, sj = j; i <= end; i++, j++)
                {
                    if (s[i].Kind != t[j].Kind) return false;
                    if (s[i].Kind is Tok.Ident && i > si)
                    {
                        int n = Index(a, s, si, i);
                        if (n != Index(b, t, sj, j) || (n == 0 && s[i].Sym != t[j].Sym)) return false;
                    }
                    else if (s[i].Sym != t[j].Sym) return false;
                }
            }
        }
        finally { _t = tokens; }
    }

    /// <summary>A function from a template whose definition is another declaration than the one with the contracts.</summary>
    private void ContractsOf(Func f, Template t, TArg[] args)
    {
        if (ContractMode == 0 || t.Lib || f.X!.Contracts != null) return;
        At(t.Decl, Bind(t, args), () =>
        {
            _pat = false; _fn = null; _state = null; _this = null; _unevaluated = 0;
            XSpec s = t.Owner != null && t.Ctor ? ClassSpecs(t.Owner.Struct!.X!.Scope) : XSpecifiers();
            var d = new XDecl { A = s.A };
            XDeclarator(s.Ty, d);
            TakeContracts(f, d, true);
            return 0;
        });
    }

    private Stmt ContractAssert()
    {
        Src at = Here;
        Advance();
        if (K != Tok.LParen) throw Err("expected '(' after 'contract_assert'");
        SkipBalanced();
        var b = new Stmt(StmtKind.Block, _t[at.I].Pos) { Items = [] };
        Check(Ck.Assert, at, _scope, b);
        Expect(Tok.Semi);
        return b;
    }

    /// <summary>The checks of one kind at the beginning or end of the function being read.</summary>
    private void ContractChecks(Func f, Ck kind, Stmt into)
    {
        if (f.X!.Contracts is not { } c) return;
        if (f.X is { Virtual: true, Dtor: false }) throw Err(c.At.T![c.At.I].Pos, "a virtual function cannot have contract specifiers");
        var names = new Scope(ScopeKind.Params, c.Outer) { Fn = f };
        foreach (var (name, from, count, pack) in c.Names)
            names.Put(name, pack ? new Sym { Kind = SK.Pack, VElems = [.. f.Params.GetRange(from, count)], User = true } : new Sym { Kind = SK.Var, V = f.Params[from], User = true });
        Spot p = Save();
        try
        {
            GoTo(c.At, names);
            while (ContractSpec(_i))
            {
                Src at = Here;
                Advance();
                SkipBalanced();
                if (_t[at.I].Sym == (kind == Ck.Pre ? _nPre : _nPost)) Check(kind, at, names, into);
            }
        }
        finally { Restore(p); }
    }

    private void Check(Ck kind, Src at, Scope around, Stmt into)
    {
        Func f = _fn!;
        int from = at.I + 2, to = Matching(at.I + 1);
        if (kind == Ck.Post && _t[from].Kind == Tok.Ident && _t[from + 1].Kind == Tok.Colon)
        {
            int name = _t[from].Sym, pos = _t[from].Pos;
            if (f.Ty.Base!.Kind == TypeKind.Void) throw Err(pos, "a function returning 'void' has no result to name");
            if (f.X!.Contracts!.Names.Exists(n => n.Name == name)) throw Err(pos, $"the result name '{_names.Name(name)}' is already the name of a parameter");
            around = new Scope(ScopeKind.Block, around);
            around.Put(name, new Sym { Kind = SK.Var, V = f.X.Result, User = true });
            from += 2;
        }
        var inside = new Scope(ScopeKind.Block, around);
        ContractScope? outer = _contract;
        Expr? self = _this;
        _contract = new ContractScope { F = f, Inside = inside, Kind = kind, At = at, From = from, To = to, Mode = ContractMode };
        if (_this is { } t && t.Ty.IsPtr) { _this = CopyLvalue(t, t.Pos); _this.Ty = AddQ(t.Ty.Base!, Quals.Const).Ptr; }
        try
        {
            bool throws = Unevaluated(() => MayThrow(Predicate()));
            if (ContractMode != 1) Text(throws ? "__ftl_contract_try" : "__ftl_contract_plain", new Scope(ScopeKind.Template, _scope) { Used = [_std] }, into);
        }
        finally { _contract = outer; _this = self; }
    }

    private Expr Predicate()
    {
        ContractScope c = _contract!;
        return At(new Src(c.At.T, c.From), c.Inside, () =>
        {
            if (_t[_i].Kind == Tok.RParen) throw Err("expected a predicate");
            Expr e = Truthy(XConditional(), P);
            if (_i != c.To) throw Err("expected ')' after the predicate");
            return e;
        });
    }

    private Expr ContractBuiltin(string n, int pos)
    {
        ContractScope c = _contract ?? throw Err(pos, "only the library's contract checks use this");
        Advance();
        List<Expr> args = ArgsOf();
        if (n == "contract") return Predicate();
        Func f = c.F;
        int at = c.At.T![c.At.I].Pos;
        Place l = _map.At(at);
        Expr e = LibCall("__ftl_contract_stop", [], pos);
        Expr Chars(string s) => new(ExprKind.Decay, CType.Char.With(Quals.Const).Ptr, pos) { A = CString(s, pos) };
        long bits = (int)c.Kind + (c.Mode << 4) + (args[0].I << 8);
        if (c.Mode != 4)
        {
            Expr told = LibCall("__ftl_contract_violation", [Chars(ContractText(c)), Chars(l.File), Chars(Signature(f)), IntLit(l.Line, pos), IntLit(l.Column, pos), IntLit(bits, pos)], pos);
            e = c.Mode == 2 ? told : new Expr(ExprKind.Comma, CType.Void, pos) { A = told, B = e };
        }
        return e;
    }

    private Expr LibCall(string name, List<Expr> args, int pos) => CallExprX(new Expr(ExprKind.Ovl, OvlTy, pos) { X = new ExprInfo { Fns = LibSym(name, pos).Fns, NoAdl = true, Name = N(name) } }, args, pos);

    /// <summary>The predicate as it is written, on one line.</summary>
    private string ContractText(ContractScope c)
    {
        var s = new StringBuilder();
        Token[] t = c.At.T!;
        int end = 0;
        SourceFile? file = null;
        for (int k = c.From; k < c.To; k++)
        {
            string w = t[k].Kind is Tok.Ident or Tok.Num or Tok.Str or Tok.Char ? _names.Name(t[k].Sym) : Encoding.UTF8.GetString(Lexer.Spelling(t[k].Kind));
            bool space = k > c.From && (t[k].Flags & TokFlags.Space) != 0 || t[k].LineStart;
            if (k > c.From && file != null && t[k].Pos >= end && t[k].Pos <= file.Base + file.Text.Length)
            {
                ReadOnlySpan<byte> gap = file.Text.AsSpan(end - file.Base, t[k].Pos - end);
                if (gap.IndexOf((byte)'\n') < 0 && gap.IndexOfAnyExcept((byte)' ') < 0) { s.Append(' ', gap.Length); space = false; }
            }
            if (space && s.Length > 0) s.Append(' ');
            s.Append(w);
            file = _map.Find(t[k].Pos);
            end = t[k].Pos + Encoding.UTF8.GetByteCount(w);
        }
        return s.ToString();
    }

    /// <summary>A variable as a contract sees it.</summary>
    private Expr ContractVar(Var v, int pos)
    {
        Expr e = NameVar(v, pos);
        ContractScope c = _contract!;
        if (c.F != _fn) return e;
        for (Scope? s = _scope; s != null && s != c.Inside.Parent; s = s.Parent) if (s.Map != null) foreach (Sym y in s.Map.Values) if (y.V == v) return e;
        if (c.Kind == Ck.Post && _unevaluated == 0 && c.F.Params.IndexOf(v) is >= 0 and var k && (c.F.X!.Contracts!.ByValue[k] || !IsRef(v.Ty) && (v.Ty.Q & Quals.Const) == 0) && v != c.F.X.This)
            throw Err(pos, $"parameter '{v.Name}' must be const to be used in a postcondition");
        if (e.Ty.Kind != TypeKind.Func) e.Ty = AddQ(e.Ty, Quals.Const);
        return e;
    }

    /// <summary>Before the body: preconditions, and room for the result that postconditions name.</summary>
    private void BeginContracts(Func f, Stmt into)
    {
        if (f.X!.Contracts == null) return;
        ContractChecks(f, Ck.Pre, into);
    }

    /// <summary>After the body, when the result's type is known.</summary>
    private void EndContracts(Func f)
    {
        FuncInfo x = f.X!;
        if (x.Contracts is not { } c) return;
        Token[] tokens = _t;
        _t = c.At.T!;
        bool any = false;
        for (int i = c.At.I; ContractSpec(i); i = Matching(i + 1) + 1) any |= _t[i].Sym == _nPost;
        _t = tokens;
        if (!any) return;
        CType r = f.Ty.Base!;
        if (r.Kind != TypeKind.Void)
        {
            x.Result = NewTemp(IsRef(r) ? r : r.Unq, f.Pos);
            x.Result.X ??= new VarInfo { Owner = f };
            x.Result.AddrTaken = true;
            if (IsClass(r)) x.Result.Place = DerefOf(new Expr(ExprKind.RetSlot, r.Unq.Ptr, f.Pos), f.Pos);
        }
        var post = new Stmt(StmtKind.Block, f.Pos) { Items = [] };
        ContractChecks(f, Ck.Post, post);
        x.Post = post;
    }

    /// <summary>The program's own ::handle_contract_violation takes the place of the library's.</summary>
    private void LinkContracts()
    {
        if (ContractMode == 0 || InSpace(_std, N("handle_contract_violation"))?.Fns is not [{ Referenced: true } lib]) return;
        Func? own = _prog.Funcs.Find(f => f is { Name: "handle_contract_violation", X: { Cls: null, Scope: { } s } } && f != lib && s.Space.Root && WillHaveBody(f) && f.Params.Count == 1);
        if (own == null) return;
        if (lib.Body == null) BodyNow(lib);
        Expr arg = new(ExprKind.Var, lib.Params[0].Ty.Base!.Ptr, own.Pos) { V = lib.Params[0] };
        lib.Body = new Stmt(StmtKind.Block, own.Pos) { Items = [new Stmt(StmtKind.Expr, own.Pos) { E = new Expr(ExprKind.Call, CType.Void, own.Pos) { A = FuncPtr(own, own.Pos), Args = [arg], Throws = true } }] };
        Refer(own);
    }
}
