using Ftlc.Support;

namespace Ftlc.Front;

// -Wperf and -Wrange-loop-copy (src/front/warnings.cpp): copies and lookups that the program does not need.
public sealed partial class Parser
{
    private bool CostlyCopy(CType t) => IsClass(t) && !(!Info(t).User && BareName(Info(t)) is "function" or "shared_ptr" or "weak_ptr" or "any" or "deque") && (IsString(t) || IsVector(t) || (Info(t).Laid && Ability(t.Unq, Synth.CopyCtor).Ok && (t.Size > 64 || !Info(t).TrivialCopy)));

    private static readonly string[] Defaults = [", std::allocator<", ", std::char_traits<", ", std::default_delete<", ", std::less<", ", std::hash<", ", std::equal_to<"];

    /// <summary>A type as a person writes it: without the arguments that a template of the library has by default.</summary>
    private static string Shown(CType t)
    {
        string s = TypeText(t);
        foreach (string d in Defaults)
            for (int at; (at = s.IndexOf(d, StringComparison.Ordinal)) >= 0;)
            {
                int end = at + d.Length;
                for (int n = 1; n > 0 && end < s.Length; end++) n += s[end] == '<' ? 1 : s[end] == '>' ? -1 : 0;
                s = s.Remove(at, end - at);
            }
        return s.Replace("> >", ">>").Replace("> >", ">>").Replace(" >", ">").Replace("long long unsigned int", "unsigned long long").Replace("long unsigned int", "unsigned long").Replace("long long int", "long long").Replace("long int", "long")
            .Replace("short unsigned int", "unsigned short").Replace("short int", "short").Replace("std::basic_string<char>", "std::string").Replace("std::basic_string_view<char>", "std::string_view");
    }

    /// <summary>Whether the call around an argument only reads it.</summary>
    private bool CallReads(int k, bool strict = false)
    {
        int idx = 0, lp = k;
        for (int d = 0; --lp >= 0;)
        {
            Tok t = _t[lp].Kind;
            if (Closes(t)) d++;
            else if (Opens(t) && d-- == 0) break;
            else if (t == Tok.Comma && d == 0) idx++;
            else if (t is Tok.Semi or Tok.LBrace) return true;
        }
        if (lp <= 0 || _t[lp].Kind != Tok.LParen || !PlainNameX(lp - 1)) return !strict;
        string c = NameAt(lp - 1);
        if (c is "move" or "swap" or "forward" or "exchange" or "sort" or "getline") return false;
        if (IsMember(Kind(lp - 2))) return !strict;
        if (Find(_t[lp - 1].Sym) is not { } s) return c.StartsWith("__builtin_", StringComparison.Ordinal);
        if (s.Kind is SK.Type or SK.Tag or SK.Template) return !strict;
        if (s.Kind != SK.Func || s.Tmpls is { Count: > 0 } || s.Fns == null) return false;
        bool any = false;
        foreach (Func f in s.Fns)
        {
            if (idx >= f.Ty.Params.Length) { any |= f.Ty.Variadic; continue; }
            if (f.Ty.Params[idx] is { Kind: TypeKind.Ref } p && !p.Base!.Const) return false;
            any = true;
        }
        return any;
    }

    private bool OnlyRead(int sym, int from, int end)
    {
        for (int k = from; k < end; k++)
        {
            if (_t[k].Kind != Tok.Ident || _t[k].Sym != sym) continue;
            Tok p = Kind(k - 1), n = Kind(k + 1);
            if (p is Tok.Dot or Tok.Arrow or Tok.ColonColon) continue;
            if (Steps(p) || Steps(n) || p is Tok.Amp or Tok.LBracket || Assigns(n) || n == Tok.Shr || (p == Tok.Comma && n is Tok.Comma or Tok.RBracket)) return false;
            if (p is Tok.Colon or Tok.Assign)
            {
                bool amp = false, cst = false;
                for (int j = k - 1; j-- > from && _t[j].Kind is not (Tok.LParen or Tok.Semi or Tok.LBrace or Tok.RBrace);) { amp |= _t[j].Kind is Tok.Amp or Tok.AndAnd; cst |= KwAt(j) == Kw.Const; }
                if (amp && !cst) return false;
            }
            if ((KwAt(k - 1) == Kw.Return && n == Tok.Semi) || (p is Tok.LParen or Tok.Comma && n is Tok.RParen or Tok.Comma && !CallReads(k))) return false;
            if (n == Tok.LBracket)
            {
                if (Kind(Closer(k + 1) + 1) is var a && (Assigns(a) || Steps(a) || a == Tok.Dot)) return false;
            }
            else if (IsMember(n))
            {
                if (Kind(k + 2) != Tok.Ident) return false;
                Tok a = Kind(k + 3);
                bool reads = NameAt(k + 2) is "size" or "empty" or "length" or "c_str" or "find" or "rfind" or "count" or "contains" or "starts_with" or "ends_with" or "substr" or "compare" or "cbegin" or "cend" or "find_first_of"
                    or "find_last_of" or "find_first_not_of" or "str" or "get" or "x" or "y" or "z" or "name" or "id" or "value";
                if (!reads && (a is Tok.LParen or Tok.Dot or Tok.LBracket || Assigns(a) || Steps(a))) return false;
            }
        }
        return true;
    }

    /// <summary>for (auto x : range), over the tokens of the declaration from one place to the ':'.</summary>
    private void RangeCopy(Var v, int from, int name, int end)
    {
        int first = from;
        if (KwAt(first) == Kw.Const) first++;
        if (IsRef(v.Ty) || KwAt(first) != Kw.Auto || !Warns(Warn.Perf) || !CostlyCopy(v.Ty) || !OnlyRead(_t[name].Sym, name + 1, end)) return;
        for (int j = name + 2; Kind(j) is not (Tok.RParen or Tok.Eof); j++) if (Kind(j) is not (Tok.Ident or Tok.Dot or Tok.Arrow)) return;
        Report(Warn.Perf, new Diagnostic(PosOf(name), $"the loop variable '{v.Name}' is a copy of each '{Shown(v.Ty.Unq)}'").Spanned(PosOf(from), SpanOf(from, name)).Labelled("copies each element").Helped($"use 'const auto& {v.Name}'"));
    }

    /// <summary>for (const T&amp; x : range), where the elements only convert to T.</summary>
    private void RangeConverts(CType t, Expr elem, int from, int name)
    {
        if (!IsRef(t) || !IsClass(t.Base!) || !IsClass(elem.Ty) || !Warns(Warn.RangeLoopCopy) || SameUnq(t.Base!, elem.Ty) || DerivedFrom(elem.Ty, t.Base!) || (t.Kind == TypeKind.Ref && !t.Base!.Const)) return;
        if (Kind(name - 1) is not (Tok.Amp or Tok.AndAnd) || RefConv(elem, t, true) is not { FromRvalue: true }) return;
        if (KwAt(from) == Kw.Const) from++;
        int r = name + 2, e = r;
        for (int d = 0; Kind(e) != Tok.Eof && (d > 0 || Kind(e) != Tok.RParen); e++) if (Kind(e) == Tok.LParen) d++; else if (Kind(e) == Tok.RParen) d--;
        string range = TextOf(r, e - 1), n = NameAt(name), et = Shown(elem.Ty.Unq);
        if (range.Length == 0 || TextOf(from, name - 2).Length == 0) return;
        Report(Warn.RangeLoopCopy, Marked(from, name - 2, $"each element of '{range}' is copied: its elements are '{et}'").Labelled("binds a converted temporary")
            .Helped(et.StartsWith("std::pair<const ", StringComparison.Ordinal) ? $"use 'const auto& {n}', or 'const auto& [key, value]'" : $"use 'const auto& {n}'"));
    }

    /// <summary>After 'return'.</summary>
    private void ReturnMove()
    {
        int k = _i;
        if (Named(k, "std") && Kind(k + 1) == Tok.ColonColon) k += 2;
        if (!Named(k, "move") || Kind(k + 1) != Tok.LParen || !PlainNameX(k + 2) || Kind(k + 3) != Tok.RParen || Kind(k + 4) != Tok.Semi || !Warns(Warn.Perf)) return;
        if (Find(_t[k + 2].Sym) is not { Kind: SK.Var, V: { Global: false } v } || v.X?.Owner != _fn || v.X?.Alias != null || IsRef(v.Ty) || !CostlyCopy(v.Ty) || !SameUnq(v.Ty, _fn!.Ty.Base!)) return;
        bool param = _fn.Params.Contains(v);
        Report(Warn.Perf, Marked(_i, k + 3, param ? "redundant 'std::move' in a return statement" : "'std::move' of a local in a return statement prevents copy elision")
            .Labelled(param ? "a parameter is moved from on return anyway" : "this disables the return value optimization").Helped($"write 'return {v.Name};'"));
    }

    /// <summary>A loop that is in no other, from its first token to the one at hand.</summary>
    private void EndlInLoop(int from)
    {
        if (KwAt(from) is not (Kw.For or Kw.While or Kw.Do)) return;
        for (int j = from + 2; j < _i; j++)
            if (Kind(j - 1) == Tok.ColonColon && Named(j, "endl") && Named(j - 2, "std"))
            {
                if (Warns(Warn.Perf))
                    Report(Warn.Perf, Marked(j - 2, j, "'std::endl' in a loop").Labelled("flushes the stream on every iteration").Helped("write '\\n' instead (the stream is flushed at exit, or call std::flush once after the loop)"));
                return;
            }
    }

    /// <summary>Parameters that are copied but only looked at; the function's body begins at a token.</summary>
    private void ValueParams(Func f, int open, int end)
    {
        if (f.X is not { Cls: null } || !Warns(Warn.Perf) || (IsClass(f.Ty.Base!) && BareName(Info(f.Ty.Base!)).Contains("generator", StringComparison.Ordinal))) return;
        int name = open;
        while (name > 0 && _t[name].Pos != f.Pos) name--;
        foreach (Var p in f.Params)
        {
            if (p.Name.Length == 0 || IsRef(p.Ty) || !CostlyCopy(p.Ty)) continue;
            int sym = _names.Intern(p.Name), decl = name;
            while (decl < end && !(_t[decl].Kind == Tok.Ident && _t[decl].Sym == sym)) decl++;
            if (decl == end || Kind(decl - 1) is Tok.Amp or Tok.AndAnd or Tok.Star || !OnlyRead(sym, decl + 1, end)) continue;
            int from = decl;
            while (from > 0 && Kind(from - 1) is not (Tok.LParen or Tok.Comma)) from--;
            string t = TextOf(from, decl - 1);
            if (t.Length == 0) continue;
            Report(Warn.Perf, new Diagnostic(PosOf(decl), $"parameter '{p.Name}' is passed by value ({p.Ty.Size} bytes{(p.Ty.Size <= 64 || IsString(p.Ty) || IsVector(p.Ty) ? " + what it owns" : "")})").Spanned(PosOf(from), SpanOf(from, decl))
                .Labelled("copied on every call, never modified").Helped($"take it as 'const {t}& {p.Name}'"));
        }
    }

    // ---- one statement ----

    private Var? ObjectNamed(int k) => PlainNameX(k) && Kind(k - 1) is not (Tok.Dot or Tok.Arrow or Tok.ColonColon) && Find(_t[k].Sym) is { Kind: SK.Var, V: { } v } ? v : null;

    private void CostlyStatement(int at)
    {
        if (_i < at + 6 || Engine == null) return;
        if (_loops > 0 && Warns(Warn.StringConcatLoop)) ConcatInLoop(at);
        if (Warns(Warn.PointlessMove)) PushTemporary(at);
        if (KwAt(at) == Kw.If && Warns(Warn.DoubleLookup)) DoubleLookup(at);
    }

    /// <summary>s = s + ...;</summary>
    private void ConcatInLoop(int at)
    {
        int end = _i - 1;
        if (Kind(at + 1) != Tok.Assign || Kind(at + 2) != Tok.Ident || _t[at + 2].Sym != _t[at].Sym || Kind(at + 3) != Tok.Plus || Kind(end) != Tok.Semi || ObjectNamed(at) is not { } v || !IsString(NoRef(v.Ty)) || NoRef(v.Ty).Const) return;
        var terms = new List<(int A, int B)>();
        int from = at + 4;
        for (int k = from; k < end; k = TopNext(k))
        {
            Tok q = _t[k].Kind;
            if (q == Tok.Plus) { terms.Add((from, k)); from = k + 1; }
            else if (!Opens(q) && !Closes(q) && q is not (Tok.Ident or Tok.Dot or Tok.Arrow or Tok.ColonColon or Tok.Str or Tok.Char or Tok.Num)) return;
        }
        terms.Add((from, end));
        string rhs = TextOf(at + 4, end - 1), n = v.Name;
        if (rhs.Length == 0 || terms.Exists(t => t.A >= t.B || TextOf(t.A, t.B - 1).Length == 0)) return;
        Diagnostic d = Marked(at + 1, end - 1, $"'{n} = {n} + ...' builds a new string each iteration");
        if (terms.Count == 1)
        {
            d.Helped($"append in place: '{n} += {rhs};'");
            if (!_prog.Funcs.Exists(f => !f.Runtime && f.X is { } x && _names.Name(x.Name) == "operator+" && IsUser(f)) && TextOf(at, end - 1).Length > 0) d.Fixed(Replace(at, end - 1, $"{n} += {rhs}"));
        }
        else
        {
            bool self = false;
            for (int k = at + 4; k < end; k++) self |= _t[k].Kind == Tok.Ident && _t[k].Sym == _t[at].Sym;
            d.Helped(self ? "append in place with '+='" : $"append in place: '{string.Join(" ", terms.Select(t => $"{n} += {TextOf(t.A, t.B - 1)};"))}'");
        }
        Report(Warn.StringConcatLoop, d);
    }

    private bool CopySeen(CType t, int depth = 0)
    {
        t = ElementOf(t);
        if (!IsClass(t) || depth > 8 || !Info(t).User) return false;
        ClassInfo x = Info(t);
        return x.UserDtor || x.Ctors.Exists(m => m.X is { Synth: Synth.None, Defaulted: false } && m.Ty.Params is [{ } p] && IsRef(p) && p.Base!.Struct == t.Struct)
            || x.Bases.Exists(b => CopySeen(b.Ty, depth + 1)) || t.Struct!.Fields.Exists(f => CopySeen(f.Ty, depth + 1));
    }

    /// <summary>v.push_back(T(...));</summary>
    private void PushTemporary(int at)
    {
        if (Kind(at + 1) != Tok.Dot || !(Named(at + 2, "push_back") || Named(at + 2, "emplace_back")) || Kind(at + 3) != Tok.LParen || !PlainNameX(at + 4) || Kind(at + 5) is not (Tok.LParen or Tok.LBrace)) return;
        int c = Closer(at + 5);
        if (c + 3 != _i || Kind(c + 1) != Tok.RParen || ObjectNamed(at) is not { } v || NoRef(v.Ty) is not { Const: false } vt || !IsVector(vt) || Find(_t[at + 4].Sym) is not { Kind: SK.Type or SK.Tag, Ty: { } et }) return;
        CType elem = Info(vt).Args is [{ Ty: { } a }, ..] ? a.Unq : CType.Void;
        if (!IsClass(et) || et.Struct != elem.Struct || Info(et) is not { Tmpl: null, User: true } x) return;
        List<Func> ctors = x.Ctors.FindAll(m => m.X!.Synth == Synth.None);
        if (ctors.Count == 0 || ctors.Exists(m => m.X!.Access != 0) || (Kind(at + 5) == Tok.LBrace && ctors.Exists(m => Array.Exists(m.Ty.Params, p => TypeText(p).Contains("initializer_list", StringComparison.Ordinal))))) return;
        for (int k = at + 6; k < c; k++)
        {
            if (_t[k].Kind == Tok.LBrace || (_t[k].Kind == Tok.Ident && _t[k].Sym == _t[at].Sym)) return;
            if (!(k == at + 6 || Kind(k - 1) == Tok.Comma) || !(k + 1 == c || Kind(k + 1) == Tok.Comma)) continue;
            if ((IntToken(k, out long i, out _) && i == 0 && Kind(k) == Tok.Num) || Named(k, "NULL") || (PlainNameX(k) && Find(_t[k].Sym) is { Kind: SK.Func })) return;
        }
        string args = c > at + 6 ? TextOf(at + 6, c - 1) : "", call = TextOf(at + 2, c + 1), m = NameAt(at + 2);
        if (call.Length == 0 || (c > at + 6 && args.Length == 0)) return;
        string shown = call.Length <= 48 ? call : $"{m}({NameAt(at + 4)}(...))";
        Diagnostic d = Marked(at + 2, c + 1, m == "push_back" ? $"'{shown}' builds a temporary and moves it" : $"'{shown}' builds a temporary and moves it: emplace_back gains nothing").Helped($"'{v.Name}.emplace_back({args});'");
        if (!CopySeen(et)) d.Fixed(Replace(at + 2, c + 1, $"emplace_back({args})"));
        Report(Warn.PointlessMove, d);
    }

    /// <summary>if (m.count(k)) ... m[k]</summary>
    private void DoubleLookup(int at)
    {
        if (Kind(at + 1) != Tok.LParen || Kind(at + 2) != Tok.Ident || Kind(at + 3) != Tok.Dot || Kind(at + 4) != Tok.Ident || Kind(at + 5) != Tok.LParen) return;
        int kc = Closer(at + 5), cond = Closer(at + 1), first = -1, len = kc - (at + 6);
        if (len <= 0 || ObjectNamed(at + 2) is not { } v || !(IsLib(NoRef(v.Ty), "map") || IsLib(NoRef(v.Ty), "unordered_map"))) return;
        for (int k = at + 6; k < kc; k++) if (_t[k].Kind is not (Tok.Ident or Tok.Dot or Tok.Arrow or Tok.ColonColon or Tok.Num)) return;
        string how = NameAt(at + 4), m = v.Name;
        if (how is "count" or "contains" && kc + 1 == cond) first = kc;
        else if (how == "find" && Kind(kc + 1) == Tok.Ne && Kind(kc + 2) == Tok.Ident && _t[kc + 2].Sym == _t[at + 2].Sym && Kind(kc + 3) == Tok.Dot && Named(kc + 4, "end") && Kind(kc + 5) == Tok.LParen && Kind(kc + 6) == Tok.RParen && kc + 7 == cond) first = kc + 6;
        if (first < 0) return;
        for (int k = cond + 1; k + len + 2 < _i; k++)
        {
            if (KwAt(k) == Kw.Else) return;
            if (_t[k].Kind != Tok.Ident) continue;
            if (_t[k].Sym == _t[at + 2].Sym && !IsMember(Kind(k - 1)))
            {
                int ks = Kind(k + 1) == Tok.LBracket ? k + 2 : Kind(k + 1) == Tok.Dot && Named(k + 2, "at") && Kind(k + 3) == Tok.LParen ? k + 4 : -1;
                if (ks < 0) return;
                int ke = Closer(ks - 1);
                if (!SameTokens(ks, ke, at + 6, kc)) return;
                string key = TextOf(at + 6, kc - 1), tail = $"if (auto it = {m}.find({key}); it != {m}.end())";
                if (key.Length == 0 || TextOf(k, ke).Length == 0 || TextOf(at + 2, first).Length == 0) return;
                Report(Warn.DoubleLookup, Marked(k, ke, $"'{m}' is searched twice for '{key}'").Labelled("second lookup").Second(PosOf(at + 2), SpanOf(at + 2, first), "first lookup")
                    .Helped(KwAt(cond + 1) == Kw.Return && Kind(ke + 1) == Tok.Semi && cond + 2 == k ? $"'{tail} return it->second;'" : $"'{tail}', then use 'it->second'"));
                return;
            }
            bool inKey = false;
            for (int i = at + 6; i < kc; i++) inKey |= _t[i].Kind == Tok.Ident && _t[i].Sym == _t[k].Sym;
            if (!inKey) continue;
            Tok a = Kind(k + 1), b = Kind(k - 1);
            if (Assigns(a) || Steps(a) || Steps(b) || b == Tok.Amp || (b is Tok.LParen or Tok.Comma && a is Tok.RParen or Tok.Comma && !CallReads(k))) return;
        }
    }

    /// <summary>std::move(x) of what is copied anyway, at the token after its ')'.</summary>
    private void PointlessMove(int open)
    {
        int m = open - 1, s = m - 2;
        if (s < 1 || !Named(m, "move") || Kind(m - 1) != Tok.ColonColon || !Named(s, "std") || !PlainNameX(m + 2) || Kind(m + 3) != Tok.RParen || !Warns(Warn.PointlessMove)) return;
        Tok after = Kind(m + 4), before = Kind(s - 1);
        bool sink = false;
        if (before == Tok.Assign && after == Tok.Semi)
        {
            sink = true;
            for (int k = s - 1; sink && k-- > 0 && _t[k].Kind is not (Tok.Semi or Tok.LBrace or Tok.RBrace);) sink = _t[k].Kind is not (Tok.Amp or Tok.AndAnd or Tok.LParen) && KwAt(k) != Kw.Decltype;
        }
        else if (KwAt(s - 1) == Kw.Return) sink = after == Tok.Semi && !IsRef(_fn!.Ty.Base!) && _fn.Ty.Base!.Kind != TypeKind.Void;
        else if (before == Tok.LParen && after == Tok.RParen) sink = Kind(s - 2) == Tok.Ident && NameAt(s - 2) is "push_back" or "emplace_back" or "insert" or "push";
        if (!sink || Find(_t[m + 2].Sym) is not { Kind: SK.Var, V: { } v }) return;
        CType d = v.X?.Declared ?? v.Ty, t = NoRef(d);
        if (t.Kind is TypeKind.Array or TypeKind.Func or TypeKind.Void || !(t.Const && !t.IsPtr && IsClass(t) || t.IsArith)) return;
        string ty = Shown(t);
        if (t.Const && !ty.StartsWith("const ", StringComparison.Ordinal)) ty = "const " + ty;
        if (TextOf(s, m + 3).Length > 0)
            Report(Warn.PointlessMove, Marked(s, m + 3, $"'std::move' on '{ty}{(d.Kind == TypeKind.Ref ? "&" : d.Kind == TypeKind.RRef ? "&&" : "")} {v.Name}' copies anyway").Labelled(t.Const ? $"'{v.Name}' is const" : $"'{ty}' is trivially copyable"));
    }
}
