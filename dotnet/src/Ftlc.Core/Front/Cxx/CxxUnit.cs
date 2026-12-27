using Ftlc.Support;

namespace Ftlc.Front;

// A C++ source file from end to end, and what is made after the last one.
public sealed partial class Parser
{
    /// <summary>One source file of the user.</summary>
    public void ParseUserCxx(Token[] tokens, HashSet<string> headers)
    {
        tokens = ForCxx(tokens, _names);
        _cxx = true;
        _shared = _names;
        if (_root == null!)
        {
            _root = new Scope(ScopeKind.Namespace, null) { Root = true };
            _nStd = N("std");
            _std = new Scope(ScopeKind.Namespace, _root) { Name = "std" };
            _root.Put(_nStd, new Sym { Kind = SK.Namespace, Ns = _std });
            _scope = _root;
        }
        StartLibrary(CxxHeaders.Wanted(headers, tokens, _names));
        _scope = _global = new Scope(ScopeKind.Namespace, _root) { Root = true };
        _unit++;
        _t = tokens;
        _i = 0;
        _lib = _runtime = false;
        _pack = 0;
        _warnOn = Engine is { Warnings.None: false };
        _packStack.Clear();
        while (K == Tok.PragmaPack) ApplyPack(_t[_i++].Sym);
        while (K != Tok.Eof)
        {
            if (Accept(Tok.Semi)) continue;
            if (K == Tok.RBrace) throw Err("expected a declaration before '}'");
            GuardedX(null);
        }
        Drain();
        UnitWarnings();
        _warnOn = false;
        _poison.Clear();
        _cxx = false;
    }

    /// <summary>Everything that waits: bodies, and what they need.</summary>
    private void Drain()
    {
        do
        {
            foreach (Func f in _checkLater) if (f.X!.Body.Has) NeedBody(f);
            _checkLater.Clear();
        } while (ReadBodies());
    }

    /// <summary>After all files: binds the units to each other, and puts the dynamic initialization before main.</summary>
    public void FinishCxx()
    {
        if (_root == null!) return;
        _cxx = true;
        LinkUnits();
        SettleAtExit();
        if (_libInits.Count + _inits.Count + _early.Count > 0 && _prog.Main is { } main)
        {
            Func init = InitFn;
            init.Body = new Stmt(StmtKind.Block, main.Pos) { Items = [.. _libInits, .. _early.OrderBy(e => e.Priority).Select(e => e.S), .. _inits] };
            init.Referenced = true;
            main.Body = new Stmt(StmtKind.Block, main.Pos)
            {
                Items = [new Stmt(StmtKind.Expr, main.Pos) { E = new Expr(ExprKind.Call, CType.Void, main.Pos) { A = FuncPtr(init, main.Pos), Args = [] } }, main.Body!],
            };
        }
        _cxx = false;
    }

    /// <summary>A variable of the library that generated code uses.</summary>
    public Var LibraryVariable(string name)
    {
        _lib = _cxx = true;
        Sym? s = InSpace(_std, N(name));
        _lib = _cxx = false;
        return s?.V ?? throw new CompileError($"error: the library has no '{name}'");
    }

    public Func LibraryFunction(string name)
    {
        _cxx = true;
        Func f = LibFunc(name, 0);
        _cxx = false;
        return f;
    }

    /// <summary>Functions and variables that one file declares and another defines.</summary>
    private void LinkUnits()
    {
        var defs = new Dictionary<string, Func>();
        foreach (Func f in _prog.Funcs)
            if (!f.Runtime && !f.Static && WillHaveBody(f)) defs.TryAdd(LinkOf(f), f);
        foreach (Func f in _prog.Funcs)
            if (!f.Runtime && f.Referenced && !WillHaveBody(f) && defs.TryGetValue(LinkOf(f), out Func? d) && d != f)
            {
                f.Fallback = d;
                Refer(d);
            }
        var vars = new Dictionary<string, Var>();
        foreach (Var v in _prog.Globals) if (!v.Runtime && !v.Static && v.Defined) vars.TryAdd(LinkOf(v), v);
        foreach (Var v in _prog.Globals) if (!v.Runtime && !v.Defined && vars.TryGetValue(LinkOf(v), out Var? d) && d != v) v.Fallback = d;
        LinkContracts();
        Drain();
    }

    private string LinkOf(Func f) => f.X is not { CLinkage: false } x ? f.Name : x.Cls != null ? LinkName(f, Info(x.Cls).Scope, false) + ArgsText(x.Args ?? []) : x.Pretty ?? f.Name;

    private string LinkOf(Var v) => v.X is not { } x ? v.Name : (x.Cls != null ? ScopeText(Info(x.Cls).Scope) : x.Scope is { Space: { Root: false } s } ? ScopeText(s) : "") + v.Name;
}
