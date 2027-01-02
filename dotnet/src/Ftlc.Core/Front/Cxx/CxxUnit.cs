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
        HashSet<string> wanted = CxxHeaders.Wanted(headers, tokens, _names);
        StartLibrary(wanted);
        _scope = _global = new Scope(ScopeKind.Namespace, _root) { Root = true };
        _roots[_global] = ++_unit;
        _wanted[_global] = wanted;
        _libraryOf = _global;
        _t = tokens;
        _i = 0;
        _lib = _runtime = false;
        _pack = 0;
        _warnOn = !Reported && Engine is { Warnings.None: false };
        _packStack.Clear();
        while (K == Tok.PragmaPack) ApplyPack(_t[_i++].Sym);
        while (K != Tok.Eof)
        {
            if (Accept(Tok.Semi)) continue;
            if (K == Tok.RBrace) throw Err("expected a declaration before '}'");
            GuardedX(null);
        }
        Drain();
        if (Plugins.Plugin.AnyCollects) FindMarks(wanted);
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
        if (_unitHeaders.Count > 0 && MakeTables) Collect();
        LinkUnits();
        SettleAtExit();
        if (_libInits.Count + _inits.Count + _early.Count > 0 && _prog.Main is { } main)
        {
            Func init = InitFn;
            init.Body = new Stmt(StmtKind.Block, main.Pos) { Items = [.. _libInits, .. _early.OrderBy(e => e.Priority).Select(e => e.S).Where(Runs), .. _inits.Where(Runs)] };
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
}
