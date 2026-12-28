using Ftlc.Support;

namespace Ftlc.Front;

// Errors with more to say than one sentence.
public sealed partial class Parser
{
    private static string Spelling(ExprKind op) => op switch
    {
        ExprKind.Add => "+", ExprKind.Sub => "-", ExprKind.Mul => "*", ExprKind.Div => "/", ExprKind.Rem => "%", ExprKind.Shl => "<<", ExprKind.Shr => ">>",
        ExprKind.BitAnd => "&", ExprKind.BitOr => "|", ExprKind.BitXor => "^", ExprKind.LogAnd => "&&", ExprKind.LogOr => "||", ExprKind.Eq => "==", ExprKind.Ne => "!=",
        ExprKind.Lt => "<", ExprKind.Le => "<=", ExprKind.Gt => ">", ExprKind.Ge => ">=", _ => op.ToString(),
    };

    private CompileError Undeclared(int sym, int pos)
    {
        string name = _names.Name(sym);
        CompileError e = Err(pos, $"use of undeclared identifier '{name}'");
        if (!Recovers) return e;
        var s = new Suggester(name);
        _prog.Runtime.Load?.Invoke(null);
        foreach (string k in SuggestedKeywords) s.Consider(k, 1);
        for (int k = 0; k < _syms.Length; k++) if (_syms[k] is { Kind: not SymKind.Typedef }) s.Consider(_names.Name(k));
        if (!s.Found) foreach (string n in _prog.Runtime.Keys) if (n[0] != '_') s.Consider(n, 1);
        Symbol? best = s.Unique ? Lookup(_names.Intern(s.Best)) : null;
        int at = best?.V is { Runtime: false } v ? v.Pos : best?.F is { Runtime: false } f ? f.Pos : 0;
        Place there = _map.At(at), here = _map.At(pos);
        return Suggested(e, s, name, pos, at != 0 && there.File == here.File && there.Line != here.Line ? $" (line {there.Line})" : "");
    }

    private static readonly string[] SuggestedKeywords = ["return", "while", "for", "if", "else", "struct", "const", "unsigned", "double", "break", "continue",
        "sizeof", "switch", "case", "default", "static", "typedef", "nullptr", "true", "false", "auto", "void", "float", "char", "long", "short", "signed"];

    private CompileError UnknownType()
    {
        CompileError e = Err($"{Shown()} does not name a type");
        if (!Recovers || K != Tok.Ident) return e;
        string name = _names.Name(_t[_i].Sym);
        var s = new Suggester(name);
        for (int k = 0; k < _syms.Length; k++) if (_syms[k] is { Kind: SymKind.Typedef }) s.Consider(_names.Name(k));
        return Suggested(e, s, name, P);
    }

    /// <summary>p.x or s->x for the other.</summary>
    private CompileError WrongAccess(Expr s, bool arrow, int op)
    {
        CompileError e = Err(P, $"member reference type '{s.Ty}' is {(arrow ? "not " : "")}a pointer");
        e.Diagnostic.Labelled(arrow ? "use '.'" : "use '->'").Fixed(new Edit(EditKind.Span, arrow ? "." : "->", op, arrow ? 2 : 1));
        return e.Span(op, arrow ? 2 : 1);
    }

    private CompileError NoMember(CType t, int sym, int pos)
    {
        string name = _names.Name(sym);
        CompileError e = Err(pos, $"no member named '{name}' in '{t.Unq}'");
        if (!Recovers) return e;
        var s = new Suggester(name);
        void Fields(StructDef d)
        {
            foreach (Field f in d.Fields)
                if (f.Name != 0) s.Consider(_names.Name(f.Name));
                else if (f.Ty.Unq.Struct is { } inner) Fields(inner);
        }
        Fields(t.Struct!);
        return Suggested(e, s, name, pos);
    }

    private static CompileError Suggested(CompileError e, Suggester s, string name, int pos, string where = "")
    {
        if (!s.Unique) return e;
        e.Diagnostic.Labelled($"did you mean '{s.Best}'{where}?").Fixed(new Edit(EditKind.Token, s.Best, pos), sure: s.TypoOnly);
        return e;
    }

    private CompileError ArgumentCount(Expr callee, CType ft, int given, int pos)
    {
        Func? f = callee.Kind == ExprKind.FuncRef ? callee.Fn : callee is { Kind: ExprKind.AddrOf, A.Kind: ExprKind.FuncRef } ? callee.A.Fn : null;
        int n = ft.Params.Length;
        CompileError e = Err(pos, f != null ? $"wrong number of arguments to '{f.Name}'" : $"wrong number of arguments to a function of type '{ft}'");
        e.Diagnostic.Labelled($"expected {(ft.Variadic ? "at least " : "")}{n} argument{(n == 1 ? "" : "s")}, got {given}");
        if (f is { Runtime: false } && f.Pos != 0) e.Diagnostic.Noted($"'{f.Name}' is declared here", f.Pos);
        return e;
    }

    private void CheckAssignable(Expr l, string what = "assignment")
    {
        if (!l.IsLvalue) throw Err(l.Pos, what == "assignment" ? "expression is not assignable" : $"lvalue required as {what} operand");
        if (l.Ty.Kind == TypeKind.Array) throw Err(l.Pos, "array type is not assignable");
        if (_runtime || (l.Ty.Q & Quals.Const) == 0) return;
        Expr b = l;
        while (b.Kind == ExprKind.Member && (b.Fld!.Ty.Q & Quals.Const) == 0) b = b.A!;
        string of = b.Kind switch
        {
            ExprKind.Var when b == l => $"variable '{b.V!.Name}'",
            ExprKind.Member when b == l => $"member '{_names.Name(b.Fld!.Name)}'",
            _ when b != l => $"member '{_names.Name(l.Fld!.Name)}' in read-only object",
            _ => "location",
        };
        throw Err(l.Pos, b != l ? $"{what} of {of}" : $"{what} of read-only {of}");
    }

    /// <summary>A pointer made from a number, a number from a pointer: errors since C99.</summary>
    private Expr IntPointer(Expr e, CType to)
    {
        string what = to.IsPtr ? "makes a pointer from an integer without a cast" : "makes an integer from a pointer without a cast";
        var d = new Diagnostic(e.Pos, $"conversion from '{e.Ty}' to '{to}' {what}");
        if (Engine != null && OldC) { Engine.PlainWarning(d); return Cast(e, to.Unq); }
        CompileError bad = Err(d.Pos, d.Message);
        throw bad;
    }
}
