using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// Warnings (src/front/warnings.cpp, lint.cpp): hooks that the parser calls when _warn is set, that is for the user's code
// when somebody collects diagnostics. They look at tokens and at the trees made from them, and change nothing.
public sealed partial class Parser
{
    private bool Warns(Warn w) => _warn && Engine!.On(w);
    private void Report(Warn w, Diagnostic d) => Engine!.Warning(w, d);

    // ---- the source text of tokens ----

    private Tok Kind(int i) => (uint)i < (uint)_t.Length ? _t[i].Kind : Tok.Eof;
    private int PosOf(int i) => _t[Math.Min(i, _t.Length - 1)].Pos;
    private int SpanOf(int from, int last) => Engine!.SpanLength(PosOf(from), PosOf(last));

    /// <summary>From one token to the end of another, when that is on one line and not of a macro.</summary>
    private string TextOf(int from, int last, int max = 1000)
    {
        int n = last < from ? 0 : SpanOf(from, last);
        if (n == 0 || n > max || _map.Find(PosOf(from)) is not { } f) return "";
        return Encoding.UTF8.GetString(f.Text, f.Offset(PosOf(from)), n);
    }

    private bool SourceIs(int pos, string text)
    {
        if (_map.Find(pos) is not { } f) return false;
        ReadOnlySpan<byte> s = f.Text.AsSpan(f.Offset(pos));
        for (int k = 0; k < text.Length; k++) if (k >= s.Length || s[k] != text[k]) return false;
        return true;
    }

    private bool InMacro(int pos) => Engine!.Macros?.UseAt(pos) != null;

    /// <summary>Whether the tokens are written one after another in the source, none by a macro.</summary>
    private bool MacroFree(int from, int end)
    {
        if (end <= from || end > _t.Length) return false;
        for (int k = from; k < end; k++)
            if ((k > from && !_map.Before(_t[k - 1].Pos, _t[k].Pos)) || InMacro(_t[k].Pos)) return false;
        return true;
    }

    private bool SameTokens(int a0, int a1, int b0, int b1)
    {
        if (a1 - a0 != b1 - b0 || a1 <= a0) return false;
        for (int k = 0; k < a1 - a0; k++) if (_t[a0 + k].Kind != _t[b0 + k].Kind || _t[a0 + k].Sym != _t[b0 + k].Sym) return false;
        return true;
    }

    /// <summary>The token that closes the bracket at <paramref name="i"/>.</summary>
    private int Closer(int i)
    {
        for (int d = 0; i < _t.Length && _t[i].Kind != Tok.Eof; i++)
        {
            if (_t[i].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace) d++;
            else if (_t[i].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace && --d == 0) return i;
        }
        return _t.Length - 1;
    }

    private int Opener(int i)
    {
        for (int d = 0; i >= 0; i--)
        {
            if (_t[i].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace) d++;
            else if (_t[i].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace && --d == 0) return i;
        }
        return -1;
    }

    /// <summary>The token of a variable's name in its declaration; -1 when it is not near.</summary>
    private int DeclToken(Var v)
    {
        for (int j = Math.Min(_i, _t.Length - 1); j > 0 && j + 8192 > _i; j--) if (_t[j].Pos == v.Pos && _t[j].Kind == Tok.Ident) return j;
        return -1;
    }

    private bool IsSignedWord(int i) => Word(i, Kw.Int) || Word(i, Kw.Long) || Word(i, Kw.Short) || Word(i, Kw.Signed);
    private bool IsNumberWord(int i) => IsSignedWord(i) || Word(i, Kw.Unsigned) || Word(i, Kw.Char);

    private bool IntToken(int i, out long v, out bool plain)
    {
        v = 0;
        plain = false;
        if (Kind(i) == Tok.Char) { v = Literals.CharValue(_names.Bytes(_t[i].Sym), out _); plain = true; return true; }
        if (Kind(i) != Tok.Num || Literals.ParseNumber(_names.Bytes(_t[i].Sym)) is not { Real: null, Imaginary: false } n || n.Int > long.MaxValue) return false;
        v = (long)n.Int;
        plain = n is { Unsigned: false, Longs: 0 };
        return true;
    }

    private static CType Bare(CType t) => t.Unq;

    // ---- trees ----

    /// <summary>The expressions directly in another.</summary>
    private static IEnumerable<Expr> Parts(Expr e)
    {
        if (e.A != null) yield return e.A;
        if (e.B != null) yield return e.B;
        if (e.C != null) yield return e.C;
        foreach (Expr a in e.Args) yield return a;
        if (e.Items != null) foreach (InitItem i in e.Items) yield return i.Value;
    }

    private static bool Any(Expr? e, Func<Expr, bool> f)
    {
        if (e == null) return false;
        if (f(e)) return true;
        if (Any(e.A, f) || Any(e.B, f) || Any(e.C, f)) return true;
        foreach (Expr a in e.Args) if (Any(a, f)) return true;
        if (e.Items != null) foreach (InitItem i in e.Items) if (Any(i.Value, f)) return true;
        return false;
    }

    /// <summary>With its class, and as people write it.</summary>
    private string ShownName(Func f) => f.X is not { Cls: { } c } x ? f.X is { CLinkage: false, Scope: { } s } && f.Name != "main" ? ScopeText(s.Space).Replace("{anonymous}::", "") + f.Name : f.Name : $"{Shown(c)}::{(x.Dtor ? "~" + _names.Name(Info(c).Name) : f.Name)}";

    private static Func? Callee(Expr e) => e is { Kind: ExprKind.Call, A: { Kind: ExprKind.FuncRef } a } ? a.Fn : null;

    private static readonly string[] EndsProgram = ["exit", "abort", "terminate", "throw", "unreachable", "assert", "fail", "longjmp", "trap", "panic", "Exit"];

    private static bool MayNotReturn(Expr? e) => Any(e, x =>
    {
        if (x.Kind == ExprKind.Builtin) return Array.Exists(EndsProgram, x.Name.Contains);
        if (x.Kind == ExprKind.Unwind || x.X is { IsThrow: true }) return true;
        if (x.Kind != ExprKind.Call) return false;
        if (Callee(x) is not { } f) return true;
        return f.NoReturn || ((f.Runtime || f.Fallback != null) && Array.Exists(EndsProgram, f.Name.Contains));
    });

    private static IEnumerable<Stmt> Inner(Stmt s)
    {
        if (s.Init != null) yield return s.Init;
        if (s.Body != null) yield return s.Body;
        if (s.Else != null) yield return s.Else;
        if (s.Items != null) foreach (Stmt x in s.Items) yield return x;
    }

    private static bool JumpsOut(Stmt? s, bool brk, bool cont)
    {
        if (s == null) return false;
        switch (s.Kind)
        {
            case StmtKind.Break: return brk;
            case StmtKind.Continue: return cont;
            case StmtKind.While or StmtKind.DoWhile or StmtKind.For: return false;
            case StmtKind.Switch: return cont && JumpsOut(s.Body, false, cont);
            case StmtKind.If:
                if (s.E is { Kind: ExprKind.Int } c) return JumpsOut(c.I != 0 ? s.Body : s.Else, brk, cont);
                return JumpsOut(s.Body, brk, cont) || JumpsOut(s.Else, brk, cont);
            case StmtKind.Block:
            {
                bool reach = true;
                foreach (Stmt x in s.Items!)
                {
                    bool label = x.Kind is StmtKind.Label or StmtKind.Case or StmtKind.Default;
                    if (!reach && !label) continue;
                    if (JumpsOut(x, brk, cont)) return true;
                    reach = FallsThrough(label ? x.Body : x);
                }
                return false;
            }
            default: return JumpsOut(s.Body, brk, cont);
        }
    }

    /// <summary>Whether control surely can get past the statement; in doubt it cannot.</summary>
    private static bool FallsThrough(Stmt? s)
    {
        if (s == null) return true;
        static bool Stops(Stmt x) => x.Kind is >= StmtKind.Return and not (StmtKind.Empty or StmtKind.Asm);
        switch (s.Kind)
        {
            case StmtKind.Empty or StmtKind.Asm: return true;
            case StmtKind.Expr or StmtKind.Decl: return !MayNotReturn(s.E);
            case StmtKind.Block:
            {
                List<Stmt> l = s.Items!;
                for (int i = l.Count - 1; i >= 0; i--) if (Stops(l[i]) || !FallsThrough(l[i])) return false;
                return true;
            }
            case StmtKind.If:
                if (MayNotReturn(s.E)) return false;
                if (s.E is { Kind: ExprKind.Int } c) return FallsThrough(c.I != 0 ? s.Body : s.Else);
                return s.Else == null || FallsThrough(s.Body) || FallsThrough(s.Else);
            case StmtKind.While or StmtKind.For:
                if (s.Init != null && !FallsThrough(s.Init)) return false;
                if (s.E == null || s.E is { Kind: ExprKind.Int, I: not 0 }) return JumpsOut(s.Body, true, false);
                return !MayNotReturn(s.E);
            case StmtKind.DoWhile:
            {
                bool ends = s.E is not ({ Kind: ExprKind.Int, I: not 0 } or { Kind: ExprKind.StmtExpr }) && !MayNotReturn(s.E);
                return (ends && FallsThrough(s.Body)) || JumpsOut(s.Body, true, ends);
            }
            default: return false;
        }
    }

    // ---- attributes that ask for warnings ----

    private sealed record FuncNotes { public string? Deprecated, NoDiscard; public int Format; }

    private readonly Dictionary<Func, FuncNotes> _notes = [];

    /// <summary>What an attribute says to warn about; its arguments, if any, begin at a token.</summary>
    private void WarningAttribute(ref Attrs a, string name, int open)
    {
        string Text() => Kind(open) == Tok.LParen && Kind(open + 1) == Tok.Str ? _names.Name(_t[open + 1].Sym).Trim('"') : "";
        switch (name)
        {
            case "unused" or "maybe_unused": a.Unused = true; break;
            case "deprecated": a.Deprecated = Text(); break;
            case "nodiscard": a.NoDiscard = Text(); break;
            case "warn_unused_result": a.NoDiscard = ""; break;
            case "format" when Kind(open) == Tok.LParen && Kind(open + 1) == Tok.Ident && Kind(open + 2) == Tok.Comma && Kind(open + 4) == Tok.Comma:
                string kind = _names.Name(_t[open + 1].Sym).Trim('_');
                if (IntToken(open + 3, out long n, out _) && IntToken(open + 5, out long m, out _) && n is > 0 and < 256 && m is >= 0 and < 256 && (m == 0 || m > n)
                    && kind is "printf" or "gnu_printf" or "scanf" or "gnu_scanf")
                    a.Format = (kind.EndsWith("scanf", StringComparison.Ordinal) ? 1 << 16 : 0) | (int)n << 8 | (int)m;
                break;
        }
    }

    private void NoteFunction(Func f, in Attrs a)
    {
        if (a.Deprecated == null && a.NoDiscard == null && a.Format == 0) return;
        if (!_notes.TryGetValue(f, out FuncNotes? n)) _notes[f] = n = new FuncNotes();
        n.Deprecated ??= a.Deprecated;
        n.NoDiscard ??= a.NoDiscard;
        if (a.Format != 0) n.Format = a.Format;
    }

    // ---- functions ----

    private readonly List<(Var V, int Sym, int From)> _locals = [], _uninit = [];

    /// <summary>A local variable was declared; the token at hand is the one after its initializer.</summary>
    private void NoteLocal(Var v, in Declared d, bool initialized)
    {
        if (!v.Ty.IsScalar || d.Name == 0) return;
        if (!d.A.Unused && !v.Name.StartsWith('_')) _locals.Add((v, d.Name, _i));
        if (!initialized) _uninit.Add((v, d.Name, _i));
    }

    /// <summary>For the tokens from <paramref name="from"/> to the end of the function: the last with each of the names.</summary>
    private Dictionary<int, (int First, int Last)> Seen(IEnumerable<int> names, int from, int end)
    {
        var seen = new Dictionary<int, (int First, int Last)>();
        foreach (int n in names) seen[n] = (-1, -1);
        for (int k = from; k < end && seen.Count > 0; k++)
            if (_t[k].Kind == Tok.Ident && seen.TryGetValue(_t[k].Sym, out var s)) seen[_t[k].Sym] = (s.First < 0 ? k : s.First, k);
        return seen;
    }

    private int _errorsBefore;

    private void BeginFunctionWarnings()
    {
        _locals.Clear();
        _uninit.Clear();
        _loopBounds.Clear();
        _boundsHits.Clear();
        _divisions.Clear();
        _moves.Clear();
        _views.Clear();
        _ifs.Clear();
        _caseTokens.Clear();
        _errorsBefore = Engine!.Errors;
    }

    /// <summary>After the body, which began at a token.</summary>
    private void FunctionWarnings(Func f, int open)
    {
        if (Engine!.Errors != _errorsBefore) return;
        int end = _i;
        if (Warns(Warn.InfiniteRecursion)) InfiniteRecursion(f);
        if (_uninit.Count > 0 && Warns(Warn.Uninitialized)) Uninitialized(f, end);
        if (Warns(Warn.UnusedVariable)) UnusedLocals(end);
        if ((f.X == null || (f.X.Cls == null && !OddName(f))) && Warns(Warn.UnusedParameter))
        {
            int name = open;
            while (name > 0 && _t[name].Pos != f.Pos) name--;
            var seen = Seen(f.Params.Where(p => p.Name.Length > 0 && p.Name[0] != '_' && p.Name != "this").Select(p => _names.Intern(p.Name)), name, end);
            foreach (Var p in f.Params)
                if (p.Name.Length > 0 && p.Name[0] != '_' && p.Name != "this" && !p.MaybeUnused && seen[_names.Intern(p.Name)] is var (first, last) && first >= 0 && first == last)
                    Report(Warn.UnusedParameter, new Diagnostic(PosOf(first), $"unused parameter '{p.Name}'"));
        }
        if (f.Ty.Base!.Kind != TypeKind.Void && f.Name != "main" && !f.Name.StartsWith("__", StringComparison.Ordinal) && !OddName(f) && Warns(Warn.ReturnType) && FallsThrough(f.Body))
        {
            int last = end - 1;
            while (last > open && _t[last].Kind != Tok.RBrace) last--;
            Report(Warn.ReturnType, new Diagnostic(PosOf(last), $"non-void function '{ShownName(f)}' does not return a value on every path")
                .Labelled("control can reach the end without a return"));
        }
    }

    /// <summary>Operators, lambdas and instances: the original says nothing about a missing return there.</summary>
    private bool OddName(Func f) => f.X is { } x && (x.Tmpl != null || (x.Cls != null && (Info(x.Cls).Tmpl != null || Info(x.Cls).Name == 0)) || _names.Name(x.Name).StartsWith("operator", StringComparison.Ordinal));

    private void UnusedLocals(int end)
    {
        if (_locals.Count == 0) return;
        var seen = Seen(_locals.Select(l => l.Sym), _locals[0].From, end);
        foreach (var (v, sym, from) in _locals)
            if (seen[sym].Last < from) Report(Warn.UnusedVariable, new Diagnostic(v.Pos, $"unused variable '{v.Name}'"));
    }

    // ---- infinite recursion ----

    private static Expr? SelfCall(Func f, Expr? e)
    {
        if (e == null) return null;
        switch (e.Kind)
        {
            case ExprKind.LogAnd or ExprKind.LogOr: return SelfCall(f, e.A);
            case ExprKind.Cond:
                if (SelfCall(f, e.A) is { } c) return c;
                return SelfCall(f, e.B) is { } x && SelfCall(f, e.C) != null ? x : null;
            case ExprKind.StmtExpr: return null;
        }
        if (SelfCall(f, e.A) is { } inA) return inA;
        if (SelfCall(f, e.B) is { } inB) return inB;
        if (SelfCall(f, e.C) is { } inC) return inC;
        foreach (Expr a in e.Args) if (SelfCall(f, a) is { } c) return c;
        if (e.Items != null) foreach (InitItem i in e.Items) if (SelfCall(f, i.Value) is { } c) return c;
        return Callee(e) == f ? e : null;
    }

    private enum Paths { ReachEnd, Call, Unsure }

    private static Paths Recursion(Func f, Stmt? s, ref Expr? call)
    {
        if (s == null) return Paths.ReachEnd;
        Paths Of(Expr? e, ref Expr? call)
        {
            if (SelfCall(f, e) is { } c) { call = c; return Paths.Call; }
            return MayNotReturn(e) ? Paths.Unsure : Paths.ReachEnd;
        }
        Expr? other = null;
        switch (s.Kind)
        {
            case StmtKind.Empty: return Paths.ReachEnd;
            case StmtKind.Expr or StmtKind.Decl: return Of(s.E, ref call);
            case StmtKind.Return: return Of(s.E, ref call) == Paths.Call ? Paths.Call : Paths.Unsure;
            case StmtKind.Block:
                foreach (Stmt x in s.Items!) if (Recursion(f, x, ref call) is var r and not Paths.ReachEnd) return r;
                return Paths.ReachEnd;
            case StmtKind.If:
            {
                if (Of(s.E, ref call) is var r and not Paths.ReachEnd) return r;
                if (s.E!.Kind == ExprKind.Int) return Paths.Unsure;
                Paths t = Recursion(f, s.Body, ref other), e = Recursion(f, s.Else, ref call);
                return t == Paths.Unsure || e == Paths.Unsure ? Paths.Unsure : t == Paths.Call && e == Paths.Call ? Paths.Call : Paths.ReachEnd;
            }
            case StmtKind.While or StmtKind.For:
            {
                if (Recursion(f, s.Init, ref call) is var r and not Paths.ReachEnd) return r;
                if (s.E == null) return Paths.Unsure;
                if (Of(s.E, ref call) is var c and not Paths.ReachEnd) return c;
                return Recursion(f, s.Body, ref other) == Paths.Unsure ? Paths.Unsure : Paths.ReachEnd;
            }
            case StmtKind.DoWhile: return Recursion(f, s.Body, ref call) is var b and not Paths.ReachEnd ? b : Of(s.E, ref call);
            default: return Paths.Unsure;
        }
    }

    private void InfiniteRecursion(Func f)
    {
        Expr? call = null;
        if (Recursion(f, f.Body, ref call) != Paths.Call || call == null) return;
        var d = new Diagnostic(f.Pos, $"'{ShownName(f)}' calls itself on every path and never returns").Helped("add a base case that returns without recursing");
        int at = call.A!.Pos;
        if (SourceIs(at, f.Name)) d.Spanned(at, f.Name.Length).Labelled("always reached");
        else d.Noted("always reached", at);
        Report(Warn.InfiniteRecursion, d);
    }

    // ---- reads before any write ----

    private static bool Mentions(Expr? e, Var v) => Any(e, x => x.Kind == ExprKind.StmtExpr || x.V == v || x is { Kind: ExprKind.Builtin, Name: "asm_unknown" });

    private static bool Mentions(Stmt s, Var v) => s.Kind is StmtKind.Label or StmtKind.Case or StmtKind.Default or StmtKind.Goto or StmtKind.Asm
        || Mentions(s.E, v) || Mentions(s.Step, v) || Inner(s).Any(x => Mentions(x, v));

    private enum Use { None, Read, Write, Unsure }

    private static Use FirstUse(Expr? e, Var v, ref Expr? read)
    {
        if (e == null) return Use.None;
        Use r;
        switch (e.Kind)
        {
            case ExprKind.Var:
                if (e.V != v) return Use.None;
                read = e;
                return Use.Read;
            case ExprKind.Assign:
                if ((r = FirstUse(e.B, v, ref read)) != Use.None) return r;
                return e.A!.Kind == ExprKind.Var && e.A.V == v ? Use.Write : FirstUse(e.A, v, ref read);
            case ExprKind.AddrOf: return Mentions(e.A, v) ? Use.Unsure : Use.None;
            case ExprKind.LogAnd or ExprKind.LogOr or ExprKind.Cond:
                if (e.Kind == ExprKind.Cond && e.A!.Kind == ExprKind.Int) return FirstUse(e.A.I != 0 ? e.B : e.C, v, ref read);
                if ((r = FirstUse(e.A, v, ref read)) != Use.None) return r;
                return Mentions(e.B, v) || Mentions(e.C, v) ? Use.Unsure : Use.None;
            case ExprKind.StmtExpr: return Use.Unsure;
            case ExprKind.Builtin when e.Name.StartsWith("asm", StringComparison.Ordinal): return Mentions(e, v) ? Use.Unsure : Use.None;
            case ExprKind.Call:
                foreach (Expr a in e.Args) if ((r = FirstUse(a, v, ref read)) != Use.None) return r;
                return Callee(e) == null && FirstUse(e.A, v, ref read) != Use.None ? Use.Unsure : Use.None;
        }
        foreach (Expr p in Parts(e)) if ((r = FirstUse(p, v, ref read)) != Use.None) return r;
        return Use.None;
    }

    private void Uninitialized(Func f, int end)
    {
        var vs = new HashSet<Var>();
        foreach (var (v, sym, from) in _uninit)
        {
            // Only when the first mention is in a plain statement, and does not assign or take the address.
            int j = from, limit = Math.Min(end, from + 64);
            while (j < limit && !(_t[j].Kind == Tok.Ident && _t[j].Sym == sym)) j++;
            if (j >= limit || Kind(j + 1) == Tok.Assign || Kind(j - 1) is Tok.Amp or Tok.Dot or Tok.Arrow) continue;
            int k = j;
            for (int d = 0; k > from; k--)
            {
                Tok t = _t[k - 1].Kind;
                if (t is Tok.RParen or Tok.RBracket) d++;
                else if (t is Tok.LParen or Tok.LBracket && d > 0) d--;
                else if (d == 0 && t is Tok.Semi or Tok.LBrace or Tok.RBrace) break;
            }
            if (k > from && _t[k - 1].Kind == Tok.LBrace) continue;
            if (_t[k].Kind == Tok.Ident && _t[k].Sym < (int)Kw.Count
                && Keywords.Canonical(_t[k].Sym) is Kw.If or Kw.For or Kw.While or Kw.Do or Kw.Else or Kw.Switch or Kw.Case or Kw.Default or Kw.Goto) continue;
            vs.Add(v);
        }
        if (vs.Count > 0) UninitIn(f.Body!, vs);
    }

    private void UninitIn(Stmt s, HashSet<Var> vs)
    {
        if (s.Kind == StmtKind.Block)
            for (int i = 0; i < s.Items!.Count; i++)
                if (s.Items[i] is { Kind: StmtKind.Decl, E: null } d && vs.Contains(d.V!)) UninitAfter(d.V!, s.Items.Skip(i + 1));
        foreach (Stmt x in Inner(s)) UninitIn(x, vs);
    }

    private void UninitAfter(Var v, IEnumerable<Stmt> rest)
    {
        foreach (Stmt s in rest)
        {
            if (!Mentions(s, v)) continue;
            if (s.Kind == StmtKind.Block)
            {
                if (s.Items!.TrueForAll(x => x.Kind is StmtKind.Expr or StmtKind.Decl or StmtKind.Return or StmtKind.Empty)) UninitAfter(v, s.Items);
                return;
            }
            if (s.Kind is not (StmtKind.Expr or StmtKind.Decl or StmtKind.Return)) return;
            if (s.E is { Kind: ExprKind.Cast, Ty.Kind: TypeKind.Void, A: { Kind: ExprKind.Var } u } && u.V == v) continue;
            Expr? read = null;
            if (FirstUse(s.E, v, ref read) != Use.Read || read!.Pos == v.Pos || v.Name.StartsWith("__", StringComparison.Ordinal) || !SourceIs(read.Pos, v.Name)) return;
            CType t = Bare(v.Ty);
            var d = new Diagnostic(read.Pos, $"'{v.Name}' is read before it is ever assigned").Spanned(read.Pos, v.Name.Length).Labelled("read here")
                .Second(v.Pos, v.Name.Length, "declared without a value");
            if (t.IsPtr || (t.IsArith && t.Enum == null)) d.Helped($"initialize it: '{t} {v.Name} = {(t.IsPtr ? _cxx ? "nullptr" : "NULL" : "0")};'");
            Report(Warn.Uninitialized, d);
            return;
        }
    }

    // ---- statements ----

    /// <summary>At the '(' of an if or while: "if (a = b)".</summary>
    private void AssignInCondition()
    {
        if (K != Tok.LParen || !Warns(Warn.Parentheses)) return;
        int start = _i + 1;
        for (int i = start; ; i++)
        {
            Tok k = _t[i].Kind;
            if (k is Tok.RParen or Tok.Eof) return;
            if (k is Tok.LParen or Tok.LBracket or Tok.LBrace) { i = Closer(i); if (_t[i].Kind == Tok.Eof) return; }
            else if (k is Tok.Semi or Tok.Comma) start = i + 1;
            else if (k == Tok.Assign)
            {
                bool more = false;
                for (int q = i + 1, end = Closer(_i); q < end && !more; q++)
                    if (_t[q].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace) q = Closer(q);
                    else more = _t[q].Kind is Tok.Semi or Tok.Comma;
                if (more) continue;
                int j = start;
                if (_cxx ? !PlainNameX(j) || Find(_t[j].Sym) is not { Kind: SK.Var } : !PlainName(j) || Lookup(_t[j].Sym) is not { Kind: SymKind.Var }) return;
                for (j++; j < i;)
                    if (_t[j].Kind is Tok.Dot or Tok.Arrow && _t[j + 1].Kind == Tok.Ident) j += 2;
                    else if (_t[j].Kind == Tok.LBracket) j = Closer(j) + 1;
                    else return;
                if (j != i) return;
                Report(Warn.Parentheses, new Diagnostic(PosOf(i), "assignment used as a condition").Labelled("this assigns")
                    .Helped("to compare, use '=='; if the assignment is intended, wrap it in parentheses")
                    .Fixed(new Edit(EditKind.At, "==", PosOf(i), 1), sure: false));
                return;
            }
        }
    }

    /// <summary>After the statement that began at a token: what follows a jump.</summary>
    private void UnreachableAfter(int at)
    {
        if (!Warns(Warn.UnreachableCode) || at >= _i) return;
        for (int guard = 0; guard < 16 && at < _i; guard++)
        {
            if (Word(at, Kw.Case) || Word(at, Kw.Default))
            {
                while (at < _i && _t[at].Kind != Tok.Colon) at++;
                at++;
            }
            else if (_t[at].Kind == Tok.Ident && Kind(at + 1) == Tok.Colon) at += 2;
            else break;
        }
        if (at >= _i) return;
        string? word = Word(at, Kw.Return) ? "return" : Word(at, Kw.Break) ? "break" : Word(at, Kw.Continue) ? "continue" : Word(at, Kw.Goto) ? "goto" : _cxx && KwAt(at) == Kw.Throw ? "throw" : null;
        if (word == null || (word == "goto" && Kind(at + 1) == Tok.Star) || InMacro(PosOf(at))) return;
        int n = _i;
        while (Kind(n) == Tok.Semi) n++;
        if (Kind(n) is Tok.RBrace or Tok.LBrace or Tok.LBracket or Tok.Eof or Tok.PragmaPack || Word(n, Kw.Case) || Word(n, Kw.Default) || (PlainName(n) && Kind(n + 1) == Tok.Colon)) return;
        if ((Word(n, Kw.Break) && word != "break") || (Word(n, Kw.Return) && _fn?.X is { AutoRet: true })) return;
        if (PlainName(n) && _names.Name(_t[n].Sym).Contains("unreachable", StringComparison.OrdinalIgnoreCase)) return;
        if (!_map.Before(PosOf(at), PosOf(n))) return;
        int stop = SkipErroneous(n, false);
        if (Word(n, Kw.For) || Word(n, Kw.While) || Word(n, Kw.Do) || Word(n, Kw.If) || Word(n, Kw.Switch))
            for (int j = n + 1; j < stop; j++)      // a label in it can be jumped to
                if (Word(j, Kw.Case) || Word(j, Kw.Default) || (PlainName(j) && Kind(j + 1) == Tok.Colon && (Kind(j - 1) is Tok.Semi or Tok.LBrace or Tok.RBrace or Tok.Colon || Word(j - 1, Kw.Else)))) return;
        int semi = n;
        for (int d = 0; semi < stop; semi++)
        {
            if (_t[semi].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace) d++;
            else if (_t[semi].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace) d--;
            else if (_t[semi].Kind == Tok.Semi && d == 0) break;
        }
        Report(Warn.UnreachableCode, new Diagnostic(PosOf(n), "code will never be executed").Spanned(PosOf(n), semi < stop ? SpanOf(n, semi) : 0)
            .Second(PosOf(at), 0, $"it follows this '{word}'"));
    }

    private readonly Dictionary<Stmt, (Expr Cond, int C0, int C1, int B0, int B1, int E0, int E1)> _ifs = [];

    /// <summary>After an if statement: branches that are the same, conditions tested twice in its chain.</summary>
    private void IfWarnings(Stmt s, Expr cond, int c0, int c1, int b0, int b1, int e0, int e1)
    {
        bool dup = Warns(Warn.DuplicatedCond);
        if (e0 > 0 && !Word(e0, Kw.If) && Warns(Warn.DuplicatedBranches)) SameBranches(b0, b1, e0, e1, false);
        if (!dup) return;
        _ifs[s] = (cond, c0, c1, b0, b1, e0, e1);
        int word = c0 - 2;
        if (word > 0 && Word(word - 1, Kw.Else)) return;        // the first of the chain does it
        var chain = new List<Stmt>();
        for (Stmt? x = s; x != null && _ifs.ContainsKey(x); x = x.Else is { Kind: StmtKind.If } i ? i : null)
        {
            var (e, x0, x1, _, _, _, _) = _ifs[x];
            chain.Add(x);
            for (int k = 0; k + 1 < chain.Count; k++)
            {
                var (d, d0, d1, _, _, _, _) = _ifs[chain[k]];
                if (!SameTokens(d0, d1, x0, x1) || !chain.Skip(k).All(q => Pure(_ifs[q].Cond))) continue;
                if (!MacroFree(d0, d1) || !MacroFree(x0, x1)) break;
                Report(Warn.DuplicatedCond, new Diagnostic(PosOf(x0), $"line {_map.At(PosOf(d0)).Line} tests the same condition, so this branch never runs")
                    .Spanned(PosOf(x0), SpanOf(x0, x1 - 1)).Second(PosOf(d0), SpanOf(d0, d1 - 1), "first tested here"));
                break;
            }
        }
    }

    private void SameBranches(int t0, int t1, int e0, int e1, bool conditional)
    {
        if (!SameTokens(t0, t1, e0, e1) || !MacroFree(t0, t1) || !MacroFree(e0, e1)) return;
        bool empty = true;
        for (int k = t0; k < t1; k++)
        {
            empty &= _t[k].Kind is Tok.Semi or Tok.LBrace or Tok.RBrace;
            if (Word(k, Kw.Static) || Word(k, Kw.ThreadLocal)) return;
        }
        if (empty) return;
        Report(Warn.DuplicatedBranches, new Diagnostic(PosOf(e0), conditional ? "both branches of '?:' are the same" : "both branches of this 'if' do the same thing")
            .Spanned(PosOf(e0), SpanOf(e0, e1 - 1)).Second(PosOf(t0), SpanOf(t0, t1 - 1), "the same as this")
            .Helped(conditional ? "the condition makes no difference: use one operand" : "the condition makes no difference: keep one branch"));
    }

    // ---- switch ----

    private readonly Dictionary<Stmt, (int At, int Colon)> _caseTokens = [];

    private void SwitchWarnings(Stmt s, CType type, int c0, int c1)
    {
        if (type.Enum is { Values.Count: > 0 } && (Warns(Warn.Switch) || Warns(Warn.SwitchEnum))) EnumSwitch(s, type.Enum, c0, c1);
        if (Warns(Warn.ImplicitFallthrough)) Fallthrough(s);
    }

    private static string List(List<string> xs, string before, string after)
    {
        int shown = xs.Count > 4 ? 3 : xs.Count;
        var o = new StringBuilder();
        for (int k = 0; k < shown; k++)
        {
            if (k > 0) o.Append(k + 1 == shown && shown == xs.Count ? " and " : ", ");
            o.Append('\'').Append(before).Append(xs[k]).Append(after).Append('\'');
        }
        return shown < xs.Count ? o.Append($" and {xs.Count - shown} more").ToString() : o.ToString();
    }

    private void EnumSwitch(Stmt s, EnumDef e, int c0, int c1)
    {
        bool other = s.Cases!.Exists(c => c.Kind == StmtKind.Default);
        bool Handled(long v) => s.Cases!.Exists(c => c.Kind == StmtKind.Case && v >= c.Lo && v <= c.Hi);
        if (!other || Warns(Warn.SwitchEnum))
        {
            List<string> missing = [], handled = [];
            foreach (var (name, v) in e.Values.DistinctBy(x => x.Value)) (Handled(v) ? handled : missing).Add(name);
            if (missing.Count > 0)
            {
                string has = other ? "has its own case" : "is handled", have = other ? "have their own case" : "are handled";
                Report(!other && Warns(Warn.Switch) ? Warn.Switch : Warn.SwitchEnum,
                    new Diagnostic(PosOf(c0), $"enumeration value{(missing.Count == 1 ? "" : "s")} {List(missing, "", "")} not handled in switch").Spanned(PosOf(c0), SpanOf(c0, c1 - 1))
                    .Labelled(handled.Count == 0 ? "no enumerator " + has : handled.Count <= 3 ? $"only {List(handled, "", "")} {(handled.Count == 1 ? has : have)}"
                        : $"{handled.Count} of {missing.Count + handled.Count} {(other ? have : "handled")}")
                    .Helped($"add {List(missing, "case ", ":")}{(other ? "" : ", or a 'default:'")}"));
            }
        }
        if (!Warns(Warn.Switch)) return;
        foreach (Stmt c in s.Cases!)
            if (c.Kind == StmtKind.Case && c.Lo == c.Hi && !e.Values.Exists(x => x.Value == c.Lo))
                Report(Warn.Switch, new Diagnostic(c.Pos, $"case value '{c.Lo}' not in enumerated type '{(_cxx ? "" : "enum ")}{e.Name}'"));
    }

    private static bool Reaches(Stmt? s)
    {
        if (s == null) return true;
        switch (s.Kind)
        {
            case StmtKind.Block:
                for (int k = s.Items!.Count - 1; k >= 0; k--)
                    if (s.Items[k].Kind is StmtKind.Label or StmtKind.Case or StmtKind.Default || !Reaches(s.Items[k])) return false;
                return true;
            case StmtKind.If:
                if (s.Else == null || MayNotReturn(s.E) || s.E!.Kind == ExprKind.Int) return FallsThrough(s);
                return Reaches(s.Body) || Reaches(s.Else);
            case StmtKind.DoWhile: return s.E is not { Kind: ExprKind.Int, I: not 0 } && !MayNotReturn(s.E) && Reaches(s.Body);
            default: return FallsThrough(s);
        }
    }

    private void Fallthrough(Stmt sw)
    {
        var items = new List<(Stmt? Label, Stmt? S)>();
        foreach (Stmt x in sw.Body is { Kind: StmtKind.Block } b ? b.Items! : [sw.Body!])
        {
            Stmt? s = x;
            for (; s is { Kind: StmtKind.Case or StmtKind.Default }; s = s.Body) items.Add((s, null));
            if (s is not (null or { Kind: StmtKind.Empty })) items.Add((null, s));
        }
        Stmt? prev = null;
        bool any = false, falls = true;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].S is { } st) { any = true; falls = falls && Reaches(st); continue; }
            Stmt? from = prev;
            Stmt label = items[i].Label!;
            bool reach = any && falls;
            (prev, any, falls) = (label, false, true);
            if (from == null || !reach) continue;
            int next = items.FindIndex(i, x => x.S != null);
            if (next < 0 || items[next].S!.Kind == StmtKind.Break) continue;
            if (!_caseTokens.TryGetValue(from, out var p) || !_caseTokens.TryGetValue(label, out var c) || p.Colon >= c.At) continue;
            if (!MacroFree(p.At, p.Colon + 1) || !MacroFree(c.At, c.Colon + 1)) continue;
            int last = c.At - 1;
            while (last > p.Colon + 1 && _t[last].Kind is Tok.Semi or Tok.RBrace) last--;
            if (Kind(last) == Tok.RBracket && Kind(last - 1) == Tok.RBracket) last = Opener(last);     // [[fallthrough]]
            if (Kind(last) == Tok.RParen && Kind(Opener(last) - 1) == Tok.Ident && _names.Name(_t[Opener(last) - 1].Sym) == "__attribute__") last = Opener(last);
            if (MarkedFallthrough(last, c.At)) continue;
            string pn = TextOf(p.At, p.Colon - 1, 60), cn = TextOf(c.At, c.Colon - 1, 60);
            if (pn.Length == 0 || cn.Length == 0) continue;
            bool far = _map.At(PosOf(c.At)).Line - _map.At(PosOf(p.At)).Line > 4;
            Report(Warn.ImplicitFallthrough, new Diagnostic(PosOf(c.At), $"'{pn}' falls through to '{cn}'").Spanned(PosOf(c.At), SpanOf(c.At, c.Colon - 1))
                .Labelled("reached from the case above, which has no 'break'").Second(PosOf(p.At), SpanOf(p.At, p.Colon - 1), far ? "the case that falls through" : "")
                .Helped("add 'break;' if unintended, or a '/* fallthrough */' comment if intended"));
        }
    }

    /// <summary>An attribute or a comment such as "fall through" between two tokens.</summary>
    private bool MarkedFallthrough(int prev, int label)
    {
        for (int k = prev; k < label; k++) if (_t[k].Kind == Tok.Ident && _names.Name(_t[k].Sym).Trim('_') == "fallthrough") return true;
        if (_map.Find(PosOf(prev)) is not { } f || _map.Find(PosOf(label)) != f) return true;
        int a = f.Offset(PosOf(prev)), b = f.Offset(PosOf(label));
        if (b < a) return true;
        ReadOnlySpan<byte> s = f.Text.AsSpan(a, b - a);
        for (int i = 0; i + 7 <= s.Length; i++)
        {
            static bool At(ReadOnlySpan<byte> s, ReadOnlySpan<byte> word)
            {
                for (int k = 0; k < word.Length; k++) if (k >= s.Length || (s[k] | 0x20) != word[k]) return false;
                return true;
            }
            if ((i > 0 && (char.IsAsciiLetterOrDigit((char)s[i - 1]) || s[i - 1] == '_')) || !At(s[i..], "fall"u8)) continue;
            ReadOnlySpan<byte> r = s[(i + 4)..];
            if (r.Length > 0 && (r[0] | 0x20) == 's') r = r[1..];
            if (r.Length > 0 && r[0] is (byte)' ' or (byte)'-' or (byte)'_') r = r[1..];
            if (At(r, "thr"u8)) return true;
        }
        return false;
    }

    /// <summary>return &amp;local;</summary>
    private void ReturnWarnings(Expr e, int from)
    {
        if (!Warns(Warn.ReturnLocalAddr) || _unevaluated > 0) return;
        Expr r = e;
        while (r.Kind == ExprKind.Cast && r.Ty.IsPtr) r = r.A!;
        Var? v = r is { Kind: ExprKind.AddrOf, A: { Kind: ExprKind.Var } a } ? a.V : r is { Kind: ExprKind.Var, Ty.Kind: TypeKind.Array } ? r.V : null;
        if (v == null || v.Global || v.Name.StartsWith("__", StringComparison.Ordinal) || !_fn!.Locals.Contains(v) && !_fn.Params.Contains(v)) return;
        Report(Warn.ReturnLocalAddr, new Diagnostic(PosOf(from), $"returning a pointer to {(_fn.Params.Contains(v) ? "parameter" : "local variable")} '{v.Name}'")
            .Spanned(PosOf(from), SpanOf(from, _i - 1)).Labelled($"dangles: '{v.Name}' is destroyed when '{_fn.Name}' returns").Second(v.Pos, 0, "declared here"));
    }

    /// <summary>An expression whose value nobody takes, from a token to the ';' at hand.</summary>
    private void Discarded(Expr e, int from)
    {
        if (_notes.Count == 0 || !Warns(Warn.UnusedResult)) return;
        if (Peek() == Tok.RBrace && Peek(2) == Tok.RParen) return;      // the value of ({ ... })
        while (e.Kind == ExprKind.Comma) e = e.B!;
        if (Callee(e) is not { } f || !_notes.TryGetValue(f, out FuncNotes? n) || n.NoDiscard == null || f.Ty.Base!.Kind == TypeKind.Void) return;
        Report(Warn.UnusedResult, new Diagnostic(PosOf(from), $"ignoring return value of '{ShownName(f)}', declared with attribute 'nodiscard'{(n.NoDiscard.Length > 0 ? $": '{n.NoDiscard}'" : "")}")
            .Spanned(PosOf(from), SpanOf(from, _i - 1)).Labelled("result discarded").Helped("use it, or cast to '(void)' if dropping it is intended"));
    }
}
