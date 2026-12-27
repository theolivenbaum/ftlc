using Ftlc.Support;

namespace Ftlc.Front;

// Warnings for C++ (src/front/warnings.cpp, lint.cpp). Those of C look at the same tokens and trees (Warnings.cs); here is
// when they are asked, and what only C++ has. Nothing is said about the library, or about instances of templates, where
// what is wrong for one type may be right for another.
public sealed partial class Parser
{
    private bool _warnOn;           // somebody collects warnings, and the code at hand is the user's

    private bool _warnInst;         // the same, but in an instance of a template: only what the tokens say

    private bool Silent => _cxx && (_lib || _sfinae + _unevaluated > 0);
    private bool _warn => _warnOn && !Silent;
    private bool _warnTokens => (_warnOn || _warnInst) && !Silent;

    /// <summary>What the warnings of a function gather while its body is read; bodies are read inside of others.</summary>
    private sealed class WarnState
    {
        public required (Var, int, int)[] Locals, Uninit;
        public required (Var?, long, long, int)[] Loops;
        public required (int, int, int, int, long, Var?)[] Hits;
        public required (int, int, int)[] Divisions;
        public required int Errors;
        public required bool On, Inst;
        public required (int, Expr?, Func?, int)[] Moves;
        public required (int, int, int, int, bool, bool)[] Views;
    }

    private WarnState? EnterWarnings(Func f, bool library)
    {
        if (Engine == null || Engine.Warnings.None) return null;
        var s = new WarnState { Locals = [.. _locals], Uninit = [.. _uninit], Loops = [.. _loopBounds], Hits = [.. _boundsHits], Divisions = [.. _divisions], Errors = _errorsBefore, On = _warnOn, Inst = _warnInst, Moves = [.. _moves], Views = [.. _views] };
        bool inst = IsInstance(f);
        _warnOn = !library && !inst;
        _warnInst = !library && inst;
        if (!library) _readBodies[f] = f.X!.Body;
        BeginFunctionWarnings();
        return s;
    }

    private void LeaveWarnings(WarnState? s)
    {
        if (s == null) return;
        BeginFunctionWarnings();
        _locals.AddRange(s.Locals);
        _uninit.AddRange(s.Uninit);
        _loopBounds.AddRange(s.Loops);
        _boundsHits.AddRange(s.Hits);
        _divisions.AddRange(s.Divisions);
        _moves.AddRange(s.Moves);
        _views.AddRange(s.Views);
        (_errorsBefore, _warnOn, _warnInst) = (s.Errors, s.On, s.Inst);
    }

    /// <summary>Whether a function comes from a template, or is inside of what does.</summary>
    private static bool IsInstance(Func f) => f.X!.Tmpl != null || InTemplate(f.X.Cls != null ? Info(f.X.Cls).Scope : f.X.Scope);

    private static bool InTemplate(Scope? s)
    {
        for (; s != null; s = s.Parent)
            if (s.Kind == ScopeKind.Template || s.Cls?.Struct?.X is { Tmpl: not null } || (s.Fn is { X.Tmpl: not null })) return true;
        return false;
    }

    /// <summary>What a call says about the function that was chosen.</summary>
    private void CallMade(Expr e, List<Expr> given, int open, int pos)
    {
        while (e.Kind is ExprKind.Deref or ExprKind.Guard && e.A != null) e = e.A;
        while (e.Kind == ExprKind.Obj && e.A != null) e = e.A;
        if (e is { Kind: ExprKind.Call, A: { } callee } && _warn) CallWarnings(callee, given, open, pos);
    }

    /// <summary>After a body that began at a token. Of an instance only what the text says is told: what is wrong for one
    /// type may be right for another.</summary>
    private void BodyWarnings(Func f, int open)
    {
        int end = _i;
        if (Engine!.Errors == _errorsBefore)
        {
            if (_moves.Count > 0 && Engine.On(Warn.UseAfterMove)) MoveWarnings(end);
            if (_views.Count > 0) ViewWarnings(open, end);
        }
        if (_warn)
        {
            JoinableThreads(f, open);
            FunctionWarnings(f, open);
            if (Engine.Errors == _errorsBefore) ValueParams(f, open, end);
        }
        else if (Engine.Errors == _errorsBefore && Engine.On(Warn.UnusedVariable)) UnusedLocals(end);
    }

    /// <summary>Whether a call that was made is std::move.</summary>
    private bool Moved(Expr e)
    {
        while (e.Kind is ExprKind.Deref or ExprKind.Cast && e.A != null) e = e.A;
        return Callee(e) is not { } f || (f.X is { Cls: null } && !IsUser(f));
    }

    // ---- statements ----

    private static Expr Bared(Expr e)
    {
        while (e.Kind == ExprKind.Full || (e.Kind == ExprKind.Cast && e.Ty.Kind is TypeKind.Void or TypeKind.Bool)) e = e.A!;
        return e;
    }

    private readonly HashSet<object> _noDiscard = [];

    /// <summary>An expression statement in C++: classes come back through objects, and the library's emptiness test is no emptying.</summary>
    private void DiscardedX(Expr e, int from)
    {
        UnusedGuard(e, from);
        while (e.Kind is ExprKind.Obj or ExprKind.Guard or ExprKind.Full or ExprKind.Deref && e.A != null) e = e.A;
        if (Callee(e) is { X: { Cls: { } c } x } f && _names.Name(x.Name) == "empty" && f.Ty.Params.Length == 0 && !Info(c).User && Warns(Warn.UnusedResult) && TextOf(from, _i - 1) is { Length: > 0 } text)
            Report(Warn.UnusedResult, new Diagnostic(PosOf(from), $"ignoring return value of '{text}', declared with attribute 'nodiscard'").Spanned(PosOf(from), text.Length));
        else if (Callee(e) is { } u && Unchecked(u, from)) { }
        else if (Callee(e) is { } g && g.Ty.Base is { Struct: { } s } && _noDiscard.Contains(s) && Warns(Warn.UnusedResult))
            Report(Warn.UnusedResult, new Diagnostic(PosOf(from), $"ignoring returned value of type '{Shown(g.Ty.Base.Unq)}', declared with attribute 'nodiscard'")
                .Spanned(PosOf(from), SpanOf(from, _i - 1)).Labelled("result discarded").Helped("use it, or cast to '(void)' if dropping it is intended"));
        else Discarded(e, from);
    }

    private static bool IsView(CType t) => IsClass(t) && !Info(t).User && Shown(t.Unq) is var n && (n.StartsWith("std::basic_string_view<", StringComparison.Ordinal) || n == "std::string_view" || n.StartsWith("std::span<", StringComparison.Ordinal));

    private static bool OwnsStorage(CType t) => t.Kind == TypeKind.Array || (IsClass(t) && !Info(t).User && Shown(t.Unq) is var n
        && (n is "std::string" || n.StartsWith("std::basic_string<", StringComparison.Ordinal) || n.StartsWith("std::vector<", StringComparison.Ordinal)));

    /// <summary>The local variable that an lvalue is, or is a part of.</summary>
    private Var? LocalObject(Expr e)
    {
        while (e is { Kind: ExprKind.Member, A: { } a }) e = a;
        return e is { Kind: ExprKind.Var, V: { Global: false, X: { Alias: null } x } v } && !IsRef(v.Ty) && !IsRef(x.Declared ?? v.Ty) && x.Owner == _fn && v.Name.Length > 0
            && (char.IsLetter(v.Name[0]) || v.Name[0] == '_') && !v.Name.StartsWith("__", StringComparison.Ordinal) ? v : null;
    }

    /// <summary>return of a reference to, or a view of, what the function destroys.</summary>
    private void ReturnWarningsX(Expr e, int from)
    {
        if (e.Kind is ExprKind.List or ExprKind.Ovl || !Warns(Warn.ReturnLocalAddr)) return;
        CType rt = _fn!.Ty.Base!;
        bool reference = IsRef(rt);
        if (!reference && !IsView(rt)) { if (rt.IsPtr) ReturnWarnings(e, from); return; }
        if (!reference && !OwnsStorage(e.Ty)) return;
        Var? v = LocalObject(e);
        string what = reference ? "a reference to" : "a view of";
        Diagnostic d;
        if (v != null)
        {
            bool param = _fn.Params.Contains(v), lambda = _fn.X!.Cls is { } c && Info(c).Lambda;
            d = new Diagnostic(PosOf(from), $"returning {what} {(param ? "parameter" : "local variable")} '{v.Name}'")
                .Labelled($"dangles: '{v.Name}' is destroyed when {(lambda ? "the lambda" : $"'{_fn.Name}'")} returns").Second(v.Pos, 0, "declared here");
        }
        else if (e.Kind == ExprKind.Obj || (reference && e.Kind is >= ExprKind.Add and <= ExprKind.LogOr))
            d = new Diagnostic(PosOf(from), $"returning {what} a temporary").Labelled("this temporary is destroyed at the end of the return statement")
                .Helped($"the caller gets a dangling {(reference ? "reference" : "view")}; return by value instead");
        else return;
        Report(Warn.ReturnLocalAddr, d.Spanned(PosOf(from), SpanOf(from, _i - 1)));
    }

    /// <summary>delete of an object of a class with virtual functions, but not a virtual destructor.</summary>
    private void DeleteWarnings(CType el, int from)
    {
        if (!_warn || !Warns(Warn.DeleteNonVirtualDtor) || Info(el) is not { User: true, Polymorphic: true, Final: false, Dtor: { X.Virtual: false } d } x) return;
        string n = _names.Name(x.Name);
        Diagnostic w = new Diagnostic(PosOf(from), $"deleting an object of {(x.Abstract ? "abstract" : "polymorphic")} class type '{n}' which has a non-virtual destructor").Spanned(PosOf(from), SpanOf(from, _i - 1))
            .Labelled(x.Abstract ? $"'{n}' is abstract: this deletes a derived object, whose destructor does not run" : $"if this points to a class derived from '{n}', its destructor does not run");
        if (x.UserDtor) w.Second(d.Pos, 0, $"the destructor of '{n}' is not virtual");
        Report(Warn.DeleteNonVirtualDtor, w.Helped($"declare it virtual in '{n}': 'virtual ~{n}() = default;'"));
    }

    // ---- constructors ----

    /// <summary>Member initializers that run in another order than they are written in.</summary>
    private void ReorderWarnings(ClassInfo c, List<MemInit> all)
    {
        if (!Warns(Warn.Reorder)) return;
        List<Field> fields = c.Ty.Struct!.Fields;
        var l = all.Where(m => m is { F: not null, Packs: null }).Select(m => (Index: fields.IndexOf(m.F!), m.F!.Name, From: m.At.I - 1, Last: Matching(m.At.I))).ToList();
        if (l.Exists(m => m.Index < 0)) return;
        foreach (var m in l)
        {
            // A member that is read before it is there.
            for (int j = m.From + 1; j <= m.Last; j++)
            {
                if (_t[j].Kind == Tok.LBracket && _t[j - 1].Kind is not (Tok.Ident or Tok.RParen or Tok.RBracket)) { j = Matching(j); if (Kind(j + 1) == Tok.LParen) j = Matching(j + 1); if (Kind(j + 1) == Tok.LBrace) j = Matching(j + 1); continue; }
                if (_t[j].Kind != Tok.Ident || _t[j - 1].Kind is Tok.Dot or Tok.Arrow or Tok.Amp or Tok.ColonColon || Word(j - 1, Kw.Sizeof) || Kind(j + 1) is Tok.LParen or Tok.ColonColon) continue;
                var o = l.Find(q => q.Name == _t[j].Sym && q.Index > m.Index);
                if (o.Last == 0 || o.From > m.From || !fields[o.Index].Ty.IsScalar || Find(_t[j].Sym) is not { Kind: SK.Field }) continue;
                string a = _names.Name(m.Name), b = _names.Name(o.Name);
                Report(Warn.Reorder, new Diagnostic(PosOf(m.From), $"'{a}' is initialized from '{b}' before '{b}' is initialized").Spanned(PosOf(m.From), SpanOf(m.From, m.Last))
                    .Labelled($"runs first: members initialize in declaration order ({a}, then {b})").Second(PosOf(o.From), SpanOf(o.From, o.Last), "runs second").Helped("reorder the members, or the initializers to match"));
                return;
            }
        }
        if (!Engine!.Asked(Warn.Reorder)) return;
        for (int i = 0; i + 1 < l.Count; i++)
        {
            var rest = l.Skip(i + 1).Where(q => q.Index < l[i].Index).ToList();
            if (rest.Count == 0) continue;
            string b = _names.Name(rest.MinBy(q => q.Index).Name);
            Report(Warn.Reorder, new Diagnostic(PosOf(l[i].From), $"'{_names.Name(l[i].Name)}' is listed before '{b}' but '{b}' is initialized first").Spanned(PosOf(l[i].From), SpanOf(l[i].From, l[i].Last)));
            return;
        }
    }

    private readonly List<(Func Callee, Func In, int Pos)> _ctorCalls = [];
    private readonly List<CType> _userClasses = [];

    private bool IsVirtualCallInCtor(Func f) => _fn?.X is { } x && (x.Ctor || x.Dtor) && x.Cls != null && f.X is { Virtual: true, Dtor: false } v && (v.Cls!.Struct == x.Cls.Struct || Subobjects(x.Cls).Exists(s => s.T.Struct == v.Cls.Struct));

    private static bool HasBase(CType t, CType b) => Info(t).Laid && (Subobjects(t).Exists(s => s.T.Struct == b.Struct) || Info(t).VBases.Exists(v => v.Ty.Struct == b.Struct));

    /// <summary>What can be said only when all classes are known.</summary>
    private void UnitWarnings()
    {
        if (Engine == null) return;
        foreach (var (f, @in, pos) in _ctorCalls)
        {
            CType cls = @in.X!.Cls!;
            bool pure = f.X!.Pure;
            if (!pure && !_userClasses.Exists(c => c.Struct != cls.Struct && HasBase(c, cls) && OwnVirtuals(c, Info(c)).Any(m => Overrides(m, f)))) continue;
            string n = _names.Name(f.X.Name), c = Shown(cls), where = @in.X.Dtor ? "destructor" : "constructor", owner = Shown(f.X.Cls!);
            if (!Engine!.On(Warn.VirtualInCtor)) break;
            Report(Warn.VirtualInCtor, pure ? new Diagnostic(pos, $"'{n}' is pure virtual: calling it from '{c}'s {where} is undefined behavior")
                : new Diagnostic(pos, $"'{n}' is virtual, but in '{c}'s {where} it calls '{owner}::{n}', never an override")
                    .Helped($"call it after construction, or qualify it as '{owner}::{n}()' if that is intended"));
        }
        _ctorCalls.Clear();
        _userClasses.Clear();
        ResourceClasses();
        if (Engine!.Errors == 0)
        {
            if (Engine.On(Warn.BadComparator)) Comparators();
            ContainerCalls();
            WrittenClasses();
        }
        _readBodies.Clear();
    }

    /// <summary>A class of the user is complete: functions that override without saying so, where others say so.</summary>
    private void ClassWarnings(CType cls, ClassInfo x, int from)
    {
        NoteClass(cls, x, from);
        if (!x.Polymorphic || x.Bases.Count == 0) return;
        _userClasses.Add(cls);
        List<Func> own = [.. OwnVirtuals(cls, x)];
        if (!Warns(Warn.MissingOverride)) return;
        foreach (Sym s in x.Scope.Map!.Values)
            if (s is { Kind: SK.Func, Using: false, Fns: { } fns }) foreach (Func f in fns) Hiding(cls, f, fns);
        if (!own.Exists(f => f.X!.Override)) return;
        foreach (Func f in own)
        {
            if (f.X is { Override: true } or { Final: true } or { Dtor: true } or { Conv: true }) continue;
            CType? over = Subobjects(cls).Skip(1).FirstOrDefault(s => OwnVirtuals(s.T, Info(s.T)).Any(g => Overrides(f, g))).T;
            if (over == null) continue;
            string n = _names.Name(f.X!.Name);
            Report(Warn.MissingOverride, new Diagnostic(f.Pos, $"'{n}' overrides '{Shown(over)}::{n}' but is not marked 'override'").Spanned(f.Pos, n.Length).Helped("mark it 'override'"));
        }
    }

    /// <summary>A member function that is almost, but not quite, an override.</summary>
    private void Hiding(CType cls, Func f, List<Func> all)
    {
        if (f.X is not { Cls: { } own, Virtual: false, Ctor: false, Dtor: false, Conv: false, Static: false, Tmpl: null, Synth: Synth.None } x || own.Struct != cls.Struct) return;
        string n = _names.Name(x.Name);
        if (n.StartsWith("operator", StringComparison.Ordinal) || all.Exists(o => o.X!.Virtual)) return;
        static bool Similar(CType a, CType b)
        {
            (a, b) = (NoRef(a).Unq, NoRef(b).Unq);
            return SameType(a, b) || (a.IsPtr ? b.IsPtr && SameType(a.Base!.Unq, b.Base!.Unq) : (a.IsInteger || a.IsFloat) && (b.IsInteger || b.IsFloat) && a.Enum == null && b.Enum == null);
        }
        foreach (var (b, _) in Subobjects(cls).Skip(1))
            foreach (Func v in OwnVirtuals(b, Info(b)))
            {
                if (v.X!.Name != x.Name || v.X.Dtor || v.X.Conv || v.Ty.Params.Length != f.Ty.Params.Length) continue;
                string? why = null;
                bool similar = true;
                for (int k = 0; k < f.Ty.Params.Length && why == null && similar; k++)
                {
                    CType a = f.Ty.Params[k], c = v.Ty.Params[k];
                    if (SameType(a, c)) continue;
                    similar = Similar(a, c);
                    why = $"parameter {k + 1} is '{Shown(c)}' there, '{Shown(a)}' here";
                }
                if (!similar) continue;
                string o = Shown(b);
                Quals q = v.Ty.X?.FnQ ?? 0, mine = f.Ty.X?.FnQ ?? 0;
                if (why == null && ((q ^ mine) & Quals.Const) != 0) why = $"'{o}::{n}' is {((q & Quals.Const) != 0 ? "" : "not ")}const";
                why ??= (v.Ty.X?.FnRef ?? 0) != (f.Ty.X?.FnRef ?? 0) ? "the ref-qualifiers differ" : null;
                if (why == null) continue;
                Report(Warn.MissingOverride, new Diagnostic(f.Pos, $"'{n}' hides '{o}::{n}' instead of overriding it: {why}").Spanned(f.Pos, n.Length).Second(v.Pos, 0, "the virtual function"));
                return;
            }
    }

    // ---- handlers ----

    /// <summary>At the ')' of a handler that takes a class by value.</summary>
    private void CatchWarnings(CType t, int from, int name)
    {
        if (!Warns(Warn.CatchValue) || !MacroFree(from, _i) || Kind(_i + 1) != Tok.LBrace) return;
        ClassInfo x = Info(t);
        if (x.Lambda || (!x.Polymorphic && !Engine!.Asked(Warn.CatchValue))) return;
        bool rethrows = false, changes = false;
        for (int k = _i + 2, end = Matching(_i + 1); k < end; k++)
        {
            if (Word(k, Kw.Throw) && Kind(k + 1) == Tok.Semi) rethrows = true;
            if (name == 0 || _t[k].Kind != Tok.Ident || _t[k].Sym != name || _t[k - 1].Kind is Tok.Dot or Tok.Arrow or Tok.ColonColon) continue;
            int after = k + 1;
            while (Kind(after) == Tok.Dot && Kind(after + 1) == Tok.Ident) after += 2;
            changes |= Kind(after) == Tok.Assign || Kind(after) is Tok.PlusPlus or Tok.MinusMinus || Kind(k - 1) is Tok.PlusPlus or Tok.MinusMinus;
        }
        if (changes && rethrows) return;
        string shown = Shown(t.Unq), text = TextOf(from, _i - 1 - (name != 0 ? 1 : 0), 80), n = name != 0 ? " " + _names.Name(name) : "";
        if (text.Length == 0) return;
        bool c = changes || (CvOf(t) & Quals.Const) != 0;
        Report(Warn.CatchValue, new Diagnostic(PosOf(from), x.Polymorphic ? $"catching '{shown}' by value slices derived exceptions and copies it" : $"catching '{shown}' by value copies it")
            .Spanned(PosOf(from), SpanOf(from, _i - 1)).Helped(changes ? $"the handler changes '{n.Trim()}': catch by reference: '{text}&{n}'" : $"catch by const reference: '{(c ? "" : "const ")}{text}&{n}'"));
    }

    // ---- threads ----

    /// <summary>A std::thread that is started, and whose scope can end without join() or detach().</summary>
    private void JoinableThreads(Func f, int open)
    {
        if (!Warns(Warn.JoinableThread)) return;
        int end = _i;
        foreach (Var v in f.Locals)
        {
            if (v.Global || !IsClass(v.Ty) || Info(v.Ty).User || Shown(v.Ty.Unq) != "std::thread" || v.Name.Length == 0) continue;
            int d = open;
            while (d < end && (_t[d].Pos != v.Pos || _t[d].Kind != Tok.Ident)) d++;
            if (d + 2 >= end || _names.Name(_t[d].Sym) != v.Name) continue;
            Tok n1 = Kind(d + 1), n2 = Kind(d + 2);
            if (!((n1 == Tok.LParen && n2 != Tok.RParen) || (n1 == Tok.LBrace && n2 != Tok.RBrace) || (n1 == Tok.Assign && n2 != Tok.LBrace)) || Kind(d - 1) is Tok.Amp or Tok.AndAnd) continue;
            int sym = _t[d].Sym, close = -1, join = -1, ret = -1, depth = 0;
            bool lambda = false, escapes = false;
            for (int j = d + 1; j < end; j++)
            {
                Tok k = _t[j].Kind;
                if (k is Tok.LBrace or Tok.LParen or Tok.LBracket) depth++;
                else if (k is Tok.RBrace or Tok.RParen or Tok.RBracket && --depth < 0) { if (k == Tok.RBrace) close = j; break; }
                if (k == Tok.RBracket && Kind(j + 1) is Tok.LParen or Tok.LBrace) lambda |= Kind(Opener(j) - 1) is not (Tok.Ident or Tok.RParen or Tok.RBracket);
                if (Word(j, Kw.Return) && ret < 0 && join < 0 && !lambda) ret = j;
                if (k != Tok.Ident || _t[j].Sym != sym || Kind(j - 1) is Tok.Dot or Tok.Arrow) continue;
                Tok a = Kind(j + 1), b = Kind(j - 1);
                if (a == Tok.Dot && Kind(j + 2) == Tok.Ident)
                {
                    string m = _names.Name(_t[j + 2].Sym);
                    if (m is "join" or "detach") { if (join < 0) join = j; }
                    else escapes |= m == "swap";
                }
                else escapes |= a is Tok.Assign or Tok.RParen or Tok.Comma || b is Tok.Assign or Tok.Amp or Tok.LParen or Tok.Comma or Tok.LBrace || Word(j - 1, Kw.Return);
            }
            if (close < 0 || escapes || (join >= 0 && (ret < 0 || ret > join))) continue;
            var w = new Diagnostic(PosOf(close), $"'{v.Name}' may be destroyed while joinable, which calls std::terminate").Second(v.Pos, v.Name.Length, "started here").Helped("use 'std::jthread', or join on every path");
            if (join >= 0) w.Second(PosOf(ret), 0, "leaves without join() or detach()"); else w.Labelled("its scope ends here without join() or detach()");
            Report(Warn.JoinableThread, w);
        }
    }
}
