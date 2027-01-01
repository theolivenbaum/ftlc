using Ftlc.Support;

namespace Ftlc.Front;

// Templates: declarations, arguments, instantiation. A template is its tokens; instantiating it reads them again with
// the parameters bound to the arguments.
public sealed partial class Parser
{
    private int _sfinae;                    // errors are caught: something else is tried
    private int _templateSeq = 2;

    // ---- template <...> ----

    private TParam[] TemplateHead(out Src req)
    {
        // At '<'. Leaves the scope of the parameters, as patterns, entered.
        Scope s = Push(ScopeKind.Template);
        Advance();
        var ps = new List<TParam>();
        while (K != Tok.Gt)
        {
            var p = new TParam();
            int index = ps.Count;
            if (IsX(Kw.Template))
            {
                Advance();
                Scope outer = _scope;
                p.Inner = TemplateHead(out _);
                _scope = outer;
                p.Kind = 2;
                if (!AcceptX(Kw.Class) && !AcceptX(Kw.Typename)) throw Err("expected 'class' or 'typename'");
            }
            else if ((IsX(Kw.Typename) || IsX(Kw.Class)) && (Peek() is Tok.Comma or Tok.Gt or Tok.Assign or Tok.Ellipsis || (Peek() == Tok.Ident && Peek(2) is Tok.Comma or Tok.Gt or Tok.Assign))) Advance();
            else if (K is Tok.Ident or Tok.ColonColon && ConceptHere(out int end))
            {
                p.ConceptAt = Here;
                _i = end;
            }
            else
            {
                p.Kind = 1;
                p.TypeAt = Here;
            }
            CType? vt = null;
            if (p.Kind == 1)
            {
                bool pat = _pat;
                _pat = true;
                XSpec sp = XSpecifiers(typeOnly: true);
                var d = new XDecl();
                Scope at = _scope;
                vt = XDeclarator(sp.Ty, d);
                _scope = at;
                _pat = pat;
                p.Name = d.Name;
                p.Pack = d.Pack;
            }
            else
            {
                if (Accept(Tok.Ellipsis)) p.Pack = true;
                if (IsName) { p.Name = _t[_i].Sym; Advance(); }
            }
            if (Accept(Tok.Assign))
            {
                p.Default = Here;
                bool g = _noGt;
                _noGt = true;
                _i = ElementEnd(_i, true);
                _noGt = g;
            }
            ps.Add(p);
            if (p.Name != 0) BindPattern(s, p, index, vt);
            if (!Accept(Tok.Comma)) break;
        }
        Expect(Tok.Gt);
        req = default;
        if (IsX(Kw.Requires)) { req = new Src(_t, _i + 1); SkipConstraint(); }
        return [.. ps];
    }

    /// <summary>At a type-constraint of a template parameter: C or C&lt;args&gt; and then the parameter, not 'auto'.</summary>
    private bool ConceptHere(out int end)
    {
        end = 0;
        int i = _i;
        if (_t[i].Kind == Tok.ColonColon) i++;
        Scope? at = null;
        while (true)
        {
            if (_t[i].Kind != Tok.Ident || _t[i].Sym < (int)Kw.CxxCount) return false;
            Sym? s = at == null ? Find(_t[i].Sym) : InScope(at, _t[i].Sym);
            i++;
            if (s is { Kind: SK.Namespace } && _t[i].Kind == Tok.ColonColon) { at = s.Ns; i++; continue; }
            if (s is not { Kind: SK.Template, T.Kind: TK.Concept }) return false;
            if (_t[i].Kind == Tok.Lt) i = SkipAngles(i);
            end = i;
            if (KwAt(i) is Kw.Auto or Kw.Decltype) return false;
            return true;
        }
    }

    private static void BindPattern(Scope s, TParam p, int index, CType? valueType)
    {
        var t = new CType(TypeKind.TParam, 1, 1) { X = new CxxType { Index = index, Pack = p.Pack } };
        switch (p.Kind)
        {
            case 0: s.Put(p.Name, new Sym { Kind = SK.Type, Ty = t, User = true }); break;
            case 1:
                t.X.Class = null;
                t.X.Args = valueType != null ? [TArg.Of(valueType)] : [];
                s.Put(p.Name, new Sym { Kind = SK.Value, Ty = t, User = true });
                break;
            default:
            {
                var pt = new Template { Kind = TK.Param, Name = p.Name, Scope = s, Params = p.Inner!, Depth = index, ParamType = t };
                t.X.Tmpl = pt;
                s.Put(p.Name, new Sym { Kind = SK.Template, T = pt, User = true });
                break;
            }
        }
    }

    /// <summary>The scope in which a template's parameters stand for themselves.</summary>
    private Scope PatternScope(Template t)
    {
        var s = new Scope(ScopeKind.Template, t.Scope);
        for (int k = 0; k < t.Params.Length; k++)
        {
            TParam p = t.Params[k];
            if (p.Name == 0) continue;
            CType? vt = null;
            if (p.Kind == 1) vt = At(p.TypeAt, s, () => { _pat = true; XSpec q = XSpecifiers(typeOnly: true); return XDeclarator(q.Ty, new XDecl()); });
            BindPattern(s, p, k, vt);
        }
        return s;
    }

    private void TemplateDecl()
    {
        if (Peek() != Tok.Lt) { Advance(); ExplicitInstantiation(true); return; }
        int pos = P;
        Scope outer = _scope;
        byte access = _access;
        Advance();
        if (Peek() == Tok.Gt)
        {
            // template <>: an explicit specialization is an ordinary declaration of one instance.
            Advance(); Advance();
            _specializing = true;
            try
            {
                if (IsX(Kw.Template)) { TemplateDecl(); return; }
                SpecializationDecl();
            }
            finally { _specializing = false; }
            _scope = outer;
            return;
        }
        TParam[] ps = TemplateHead(out Src req);
        var t = new Template { Params = ps, HeadReq = req, Pos = pos, Scope = outer, Decl = Here, Access = access, Lib = _lib, User = !_lib, Seq = _templateSeq++ };
        if (outer.Kind == ScopeKind.Class) t.Owner = outer.Cls;
        try
        {
            if (IsX(Kw.Template)) { NestedMember(t, outer); return; }
            Declare(t, outer);
        }
        finally { _scope = outer; }
    }

    private bool _specializing;

    /// <summary>template &lt;class T&gt; template &lt;class U&gt; void A&lt;T&gt;::f(U) ...</summary>
    private void NestedMember(Template t, Scope outer)
    {
        Src at = Here;
        while (IsX(Kw.Template)) { Advance(); if (Peek() == Tok.Gt) { Advance(); Advance(); } else { TemplateHead(out _); } }
        t.Kind = XKw is Kw.Class or Kw.Struct or Kw.Union && HeadOfClass() ? TK.Class : TK.Func;
        if (!MemberOutside(out int name, out Template? cls, out TArg[]? args)) throw Err("expected a member of a class template");
        AddOutside(t, cls!, args!, name, at);
        if (t.Kind == TK.Class) SkipClass(); else SkipDeclaration();
        _ = outer;
    }

    /// <summary>At 'class': whether it defines one, rather than beginning the type of something else.</summary>
    private bool HeadOfClass()
    {
        int i = _i + 1;
        while (_t[i].Kind is not (Tok.LBrace or Tok.Colon or Tok.Semi or Tok.LParen or Tok.Assign or Tok.Star or Tok.Amp or Tok.AndAnd or Tok.Eof)) i = _t[i].Kind == Tok.Lt ? SkipAngles(i) : _t[i].Kind == Tok.LBracket || KwAt(i) is Kw.Attribute or Kw.Alignas && _t[i + 1].Kind == Tok.LParen ? Matching(_t[i].Kind == Tok.LBracket ? i : i + 1) + 1 : i + 1;
        return _t[i].Kind is Tok.LBrace or Tok.Colon;
    }

    /// <summary>struct A&lt;T&gt;::B : C { ... };</summary>
    private void SkipClass()
    {
        while (K is not (Tok.LBrace or Tok.Semi)) { if (K == Tok.Eof) throw Err("expected ';'"); _i = K == Tok.Lt ? SkipAngles(_i) : K == Tok.LParen ? Matching(_i) + 1 : _i + 1; }
        if (K == Tok.LBrace) SkipBalanced();
        Expect(Tok.Semi);
    }

    private void AddOutside(Template t, Template cls, TArg[] args, int name, Src at)
    {
        t.Name = name;
        t.Decl = at;
        t.Path = _outsideOf;
        Template to = cls;
        foreach (Template p in cls.Partials) if (p.Pattern != null && TArgs.Same(p.Pattern, args)) { to = p; break; }
        (to.OutDefs ??= []).Add(t);
    }

    /// <summary>Whether what is declared here is a member of a class template, defined outside of it: A&lt;T&gt;::f.</summary>
    private bool MemberOutside(out int name, out Template? cls, out TArg[]? args)
    {
        name = 0; cls = null; args = null;
        int prev = -1;
        for (int i = _i; ; i++)
        {
            Token k = _t[i];
            if (k.Kind is Tok.Semi or Tok.Eof or Tok.LBrace or Tok.Assign) break;
            if (k.Kind == Tok.Colon && prev >= 0) break;
            if (k.Kind == Tok.RParen) break;
            if (k.Kind == Tok.LParen)
            {
                // int (*A<T>::p)(int)
                if (_t[i + 1].Kind is Tok.Star or Tok.Amp && _t[i + 2].Kind == Tok.Ident && _t[i + 3].Kind is Tok.Lt or Tok.ColonColon) { prev = -1; i++; continue; }
                if (prev < 0 || KwAt(i - 1) is Kw.Decltype or Kw.Alignas or Kw.Attribute or Kw.Noexcept or Kw.Explicit) { i = Matching(i); continue; }
                break;
            }
            if (k.Kind == Tok.LBracket) { if (_t[i + 1].Kind == Tok.LBracket) { i = Matching(i); continue; } break; }
            if (k.Kind == Tok.Lt) { i = SkipAngles(i) - 1; continue; }
            if (KwAt(i) == Kw.Requires) break;
            if (KwAt(i) == Kw.Operator) { prev = i; break; }
            if (k.Kind == Tok.Ident && k.Sym >= (int)Kw.CxxCount) prev = i;
        }
        if (prev < 1) return false;
        int at = prev;
        if (_t[at - 1].Kind == Tok.Tilde) at--;
        if (_t[at - 1].Kind != Tok.ColonColon) return false;
        // To the first component of the chain.
        int s = at;
        while (_t[s - 1].Kind == Tok.ColonColon)
        {
            int e = s - 2;
            if (KwAt(e) == Kw.Template) e--;
            if (_t[e].Kind == Tok.Gt)
            {
                int d = 0;
                do { if (_t[e].Kind == Tok.Gt) d++; else if (_t[e].Kind == Tok.Lt) d--; e--; } while (d > 0);
            }
            if (_t[e].Kind != Tok.Ident || _t[e].Sym < (int)Kw.CxxCount) break;
            s = e;
            if (_t[s - 1].Kind != Tok.ColonColon && s <= _i) break;
        }
        int save = _i;
        _i = s;
        bool pat = _pat;
        _pat = true;
        NameRef r;
        try { r = ReadName(true, declarator: true, upTo: at - 1); }
        finally { _i = save; _pat = pat; }
        if (r.InT == null && r.T is { Kind: TK.Class } && r.Args != null) { r.InT = r.T; r.InArgs = r.Args; }
        if (r.InT == null) return false;
        // template <> template <class U> A<int>::f: a member of one instance.
        if (!Array.Exists(r.InArgs!, IsDependent)) return false;
        cls = r.InT;
        args = FixPattern(cls, r.InArgs!);
        name = KwAt(prev) == Kw.Operator ? OperatorAt(prev) : _t[at].Kind == Tok.Tilde ? N("~") : _t[prev].Sym;
        _outsideOf = PathOf(s, at, cls);
        return true;
    }

    private int[] _outsideOf = [];      // A<T>::B<U>::f: the classes between the template and the member

    private int[] PathOf(int i, int end, Template cls)
    {
        List<int>? l = null;
        for (bool after = false; i < end; i++)
        {
            if (_t[i].Kind != Tok.Ident || KwAt(i) == Kw.Template) continue;
            if (after) (l ??= []).Add(_t[i].Sym);
            bool args = _t[i + 1].Kind == Tok.Lt;
            if (args && _t[i].Sym == cls.Name) after = true;
            if (args) i = SkipAngles(i + 1) - 1;
        }
        return l != null ? [.. l] : [];
    }

    private int OperatorAt(int i)
    {
        int save = _i;
        _i = i + 1;
        bool pat = _pat;
        _pat = true;
        try { return OperatorId(new NameRef(), null, K is Tok.Ident && XKw is not (Kw.New or Kw.Delete)); }
        finally { _i = save; _pat = pat; }
    }

    /// <summary>Past one declaration, without reading it.</summary>
    private void SkipDeclaration()
    {
        bool cls = XKw is Kw.Class or Kw.Struct or Kw.Union, init = false;
        while (true)
        {
            switch (K)
            {
                case Tok.Semi: Advance(); return;
                case Tok.Eof: throw Err("unexpected end of file");
                case Tok.Assign: init |= KwAt(_i - 1) != Kw.Operator; Advance(); continue;
                case Tok.LParen or Tok.LBracket: SkipBalanced(); continue;
                case Tok.Lt when OpensAngle(_i): _i = SkipAngles(_i) - 1; Advance(); continue;
                case Tok.Colon when !cls && !init: { int s = _i; SkipBody(); if (_i == s) Advance(); return; }
                case Tok.LBrace:
                    SkipBalanced();
                    if (cls || init) continue;
                    while (IsX(Kw.Catch)) { Advance(); SkipBalanced(); SkipBalanced(); }
                    return;
            }
            if (IsX(Kw.Requires)) { SkipConstraint(); continue; }
            Advance();
        }
    }

    private void Declare(Template t, Scope outer)
    {
        if (IsX(Kw.Concept))
        {
            Advance();
            t.Kind = TK.Concept;
            t.Name = _t[_i].Sym;
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            Expect(Tok.Assign);
            t.Body = Here;
            _i--;
            SkipConstraint2();
            Expect(Tok.Semi);
            outer.Put(t.Name, new Sym { Kind = SK.Template, T = t, User = !_lib });
            return;
        }
        if (IsX(Kw.Using))
        {
            Advance();
            t.Kind = TK.Alias;
            t.Name = _t[_i].Sym;
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            Expect(Tok.Assign);
            t.Body = Here;
            while (K != Tok.Semi) { if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else Advance(); }
            Advance();
            outer.Put(t.Name, new Sym { Kind = SK.Template, T = t, User = !_lib, Access = _access });
            return;
        }
        bool isFriend = false;
        if (IsX(Kw.Friend) && KwAt(_i + 1) is Kw.Class or Kw.Struct or Kw.Union) { Advance(); isFriend = true; }
        if (XKw is Kw.Class or Kw.Struct or Kw.Union && ClassTemplate(t, outer, isFriend)) return;
        if (outer.Kind == ScopeKind.Namespace && MemberOutside(out int member, out Template? cls, out TArg[]? args))
        {
            t.Kind = TK.Func;
            AddOutside(t, cls!, args!, member, Here);
            SkipDeclaration();
            return;
        }
        FunctionOrVariable(t, outer);
    }

    private void SkipConstraint2()
    {
        // From the token before the expression to the ';'.
        Advance();
        while (K != Tok.Semi) { if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else if (K == Tok.Eof) throw Err("expected ';'"); else Advance(); }
    }

    private bool ClassTemplate(Template t, Scope outer, bool isFriend)
    {
        int save = _i;
        t.Union = XKw == Kw.Union;
        bool isClass = XKw == Kw.Class;
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        while (XKw == Kw.Alignas) { Advance(); SkipBalanced(); }
        if (K != Tok.Ident && K != Tok.ColonColon) { _i = save; return false; }
        Scope at = outer;
        Src pattern = default;
        int pos = P;
        // A<..>::B, ns::A, or A with the arguments of a specialization.
        while (Peek() == Tok.ColonColon || K == Tok.ColonColon || (Peek() == Tok.Lt && _t[SkipAngles(_i + 1)].Kind == Tok.ColonColon))
        {
            if (K == Tok.ColonColon) { at = _global; Advance(); continue; }
            Sym? s = at == outer ? Find(_t[_i].Sym, true) : InScope(at, _t[_i].Sym);
            if (s is { Kind: SK.Template, T.Kind: TK.Class })
            {
                // A member class of a class template, defined outside.
                _i = save;
                if (!MemberOutside2(out int nm, out Template? cls, out TArg[]? args)) throw Err(pos, "unsupported declaration of a member class");
                t.Kind = TK.Class;
                AddOutside(t, cls!, args!, nm, new Src(_t, save));
                _i = save;
                SkipClass();
                return true;
            }
            if (s == null) throw Err($"'{_names.Name(_t[_i].Sym)}' has not been declared");
            at = s.Kind == SK.Namespace ? s.Ns! : Info(s.Ty!).Scope;
            Advance();
            Advance();
        }
        int name = _t[_i].Sym;
        Advance();
        if (K == Tok.Lt) { pattern = Here; _i = SkipAngles(_i) - 1; Advance(); }
        if (IsWord("final") && Peek() is Tok.LBrace or Tok.Colon) Advance();
        if (K is not (Tok.LBrace or Tok.Colon or Tok.Semi)) { _i = save; return false; }
        t.Kind = TK.Class;
        t.Name = name;
        t.Static = isClass;     // its members are private at first
        if (K is Tok.LBrace or Tok.Colon) t.Body = Here;
        t.Decl = new Src(_t, save);
        if (at != outer) t.Scope = at;
        at.Lazy?.Load(this, at, name);
        if (t.Body.Has && !pattern.Has) Displace(at, name);
        Sym? old = isFriend ? (at.Kind == ScopeKind.Class ? at.Space : at).Find(name) : at.Find(name);
        // A qualified name also finds what is in an inline namespace.
        if (old == null && (at != outer || pattern.Has) && at.Kind == ScopeKind.Namespace && InSpace(at, name) is { Kind: SK.Template } inner) { old = inner; t.Scope = at = inner.T!.Scope; }
        if (old is { Kind: SK.Type, T: not null } && at.Kind == ScopeKind.Class && old.T!.Kind == TK.Class) old = null;
        if (pattern.Has)
        {
            if (old is not { Kind: SK.Template, T: { } prim }) throw Err(pos, $"'{_names.Name(name)}' is not a class template");
            t.Primary = prim;
            t.Pattern = At(pattern, _scope, () => { _pat = true; return FixPattern(prim, ReadArgs()); });
            foreach (Template p in prim.Partials)
                if (TArgs.Same(p.Pattern!, t.Pattern) && p.Params.Length == t.Params.Length && SameHeads(p, t))
                {
                    if (t.Body.Has) (p.Body, p.Params, p.HeadReq, p.Seq) = (t.Body, t.Params, t.HeadReq, t.Seq);
                    goto end;
                }
            prim.Partials.Add(t);
        }
        else if (isFriend)
        {
            Template f = old is { Kind: SK.Template } ? old.T! : t;
            if (old == null) { t.Scope = at.Space; at.Space.Put(name, new Sym { Kind = SK.Template, T = t, User = !_lib }); }
            (Info(outer.Cls!).Friends ??= []).Add(f);
        }
        else if (old is { Kind: SK.Template, T: { Kind: TK.Class } prev })
        {
            // Again: keep the defaults of the earlier declarations.
            for (int k = 0; k < prev.Params.Length && k < t.Params.Length; k++)
                if (!t.Params[k].Default.Has && prev.Params[k].Default.Has) { t.Params[k].Default = prev.Params[k].Default; t.Params[k].DefaultScope = prev.Params[k].DefaultScope ?? PatternNames(prev); }
            if (t.Body.Has)
            {
                if (prev.Body.Has && _lib) goto end;        // the port's own stands
                if (prev.Body.Has) throw Err(pos, $"redefinition of '{_names.Name(name)}'");
                (prev.Body, prev.Params, prev.HeadReq, prev.Static, prev.Union, prev.Decl, prev.Seq) = (t.Body, t.Params, t.HeadReq, t.Static, t.Union, t.Decl, t.Seq);
            }
            else for (int k = 0; k < prev.Params.Length && k < t.Params.Length; k++) if (!prev.Params[k].Default.Has && t.Params[k].Default.Has) { prev.Params[k].Default = t.Params[k].Default; prev.Params[k].DefaultScope = PatternNames(t); }
        }
        else
        {
            if (old != null && old.Kind is not (SK.Func or SK.Var)) throw Err(pos, $"'{_names.Name(name)}' redeclared as a class template");
            at.Put(name, new Sym { Kind = SK.Template, T = t, User = !_lib, Access = _access });
        }
    end:
        while (K != Tok.Semi) { if (K is Tok.LBrace or Tok.LParen or Tok.LBracket) SkipBalanced(); else Advance(); }
        Advance();
        return true;
    }

    /// <summary>A scope whose parameter names tell the numbers, for defaults taken over from another declaration.</summary>
    private static Scope PatternNames(Template t)
    {
        var s = new Scope(ScopeKind.Template, t.Scope);
        for (int k = 0; k < t.Params.Length; k++) if (t.Params[k].Name != 0) s.Put(t.Params[k].Name, new Sym { Cur = k });
        return s;
    }

    private bool SameHeads(Template a, Template b)
    {
        if (a.HeadReq.Has != b.HeadReq.Has) return false;
        for (int k = 0; k < a.Params.Length; k++) if (a.Params[k].ConceptAt.Has != b.Params[k].ConceptAt.Has) return false;
        if (a.HeadReq.Has) return At(a.HeadReq, PatternScope(a), () => { _pat = true; int f = _i--; SkipConstraint(); return Key(f, _i); }) == At(b.HeadReq, PatternScope(b), () => { _pat = true; int f = _i--; SkipConstraint(); return Key(f, _i); });
        for (int k = 0; k < a.Params.Length; k++)
            if (a.Params[k].ConceptAt.Has && _t == a.Params[k].ConceptAt.T && a.Params[k].ConceptAt.I != b.Params[k].ConceptAt.I && a.Params[k].ConceptAt.T![a.Params[k].ConceptAt.I].Sym != b.Params[k].ConceptAt.T![b.Params[k].ConceptAt.I].Sym) return false;
        return true;
    }

    private bool MemberOutside2(out int name, out Template? cls, out TArg[]? args)
    {
        // struct A<T>::B { ... }
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        NameRef r = At(Here, _scope, () => { _pat = true; return ReadName(true, declarator: true); });
        name = r.Name;
        cls = r.InT;
        if (cls == null) { args = null; return false; }
        args = FixPattern(cls, r.InArgs!);
        int end = _i;
        while (_t[end].Kind is not (Tok.LBrace or Tok.Semi or Tok.Eof)) { if (_t[end].Kind == Tok.Colon) break; end = _t[end].Kind == Tok.Lt ? SkipAngles(end) : end + 1; }
        if (_t[end].Kind != Tok.Semi && _t[end - 1].Kind == Tok.Ident && _t[end - 1].Sym != name) end--;       // final
        _outsideOf = PathOf(_i, end - 1, cls);
        return true;
    }

    private void FunctionOrVariable(Template t, Scope outer)
    {
        // What it is shows when its declarator is read, with the parameters standing for themselves.
        Src decl = Here;
        var auto = AutoParams(decl.I);
        if (auto.Count > 0) t.Params = [.. t.Params, .. auto];
        ReadSignature(t, outer, _scope, out XSpec s, out XDecl d, out CType ty);
        if (d.Name == 0 && d.Id?.ConvTy == null && !s.NoType) throw Err("expected a name in the template's declaration");
        if (ty.Kind != TypeKind.Func)
        {
            t.Kind = TK.Var;
            t.Name = d.Name;
            t.Static = s.Static;
            if (d.Id?.Args is { } pa)
            {
                if (d.Id.T is not { } prim) throw Err(d.Pos, "not a variable template");
                t.Primary = prim;
                t.Pattern = FixPattern(prim, pa);
                prim.Partials.Add(t);
            }
            else
            {
                Sym? old = outer.Find(t.Name);
                if (old is { Kind: SK.Template, T: { Kind: TK.Var } o }) { if (K is Tok.Assign or Tok.LBrace) o.Decl = t.Decl; }
                else outer.Put(t.Name, new Sym { Kind = SK.Template, T = t, User = !_lib, Access = _access });
            }
            while (K != Tok.Semi) { if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) SkipBalanced(); else Advance(); }
            Advance();
            return;
        }
        t.Kind = TK.Func;
        t.Friend = s.Friend;
        t.Name = d.Name;
        bool body = false;
        if (K == Tok.Assign)
        {
            Advance();
            if (AcceptX(Kw.Delete)) { t.Deleted = true; if (K == Tok.LParen) SkipBalanced(); } else Advance();
            Expect(Tok.Semi);
        }
        else if (K is Tok.LBrace or Tok.Colon || IsX(Kw.Try)) { body = true; t.Body = Here; SkipBody(); }
        else Expect(Tok.Semi);
        AddTemplate(t, outer, s, d, body);
    }

    private void AddTemplate(Template t, Scope outer, in XSpec s, XDecl d, bool body)
    {
        if (outer.Kind == ScopeKind.Class && !s.Friend)
        {
            ClassInfo c = Info(outer.Cls!);
            t.Static = s.Static;
            if (s.NoType && d.Id?.ConvTy == null && t.Name == c.Name) { t.Ctor = true; c.CtorTmpls.Add(t); return; }
            if (d.Id?.ConvTy != null) { t.Conv = true; c.ConvTmpls.Add(t); return; }
        }
        if (s.Friend && d.Id?.In is { Kind: ScopeKind.Class } other)
        {
            // Of another class's member template.
            foreach (Template o in other.Find(t.Name)?.Tmpls ?? []) if (o.ParamPats.Length == t.ParamPats.Length && o.Params.Length == t.Params.Length) (Info(outer.Cls!).Friends ??= []).Add(o);
            return;
        }
        Scope to = s.Friend ? d.Id?.In is { Kind: ScopeKind.Namespace } named ? named : outer.Space : d.Id?.In is { } home && !s.Friend ? home : outer;
        if (d.Id?.In == to && to.Kind == ScopeKind.Namespace) t.Scope = to = HomeOf(to, t.Name, q => q.Tmpls?.Exists(o => { t.Scope = o.Scope; return SameTemplate(o, t); }) == true) ?? to;
        to.Lazy?.Load(this, to, t.Name);
        if (to.Kind == ScopeKind.Class && s.NoType && !s.Friend)
        {
            // template <class T> A::A(T) { } and A::operator T() { }: they are not among the class's names.
            ClassInfo c = Info(to.Cls!);
            bool conv = d.Id?.ConvTy != null;
            if (DeclaredBy(conv ? c.ConvTmpls : c.CtorTmpls, t) is not { } o) throw Err(d.Pos, $"no declaration matches '{TypeText(to.Cls!)}::{_names.Name(t.Name)}'");
            if (!body) return;
            if (o.Body.Has) throw Err(d.Pos, $"redefinition of '{_names.Name(t.Name)}'");
            t.Ctor = o.Ctor;
            t.Conv = o.Conv;
            (o.Def, o.Body, t.HasDefault) = (t, t.Body, o.HasDefault);
            return;
        }
        Sym? y = to.Find(t.Name);
        if (y != null && (y.Kind is SK.Tag or SK.Type) && y.T == null) y = to.Put(t.Name, new Sym { Kind = SK.Func, Tag = y.Ty, User = !_lib });
        if (y is { Kind: SK.Template, T.Kind: TK.Class } && s.NoType) { (y.T!.OutGuides ??= []).Add(t); return; }
        if (y != null && y.Kind != SK.Func) { if (y.Using || _lib) y = null; else throw Err(d.Pos, $"'{_names.Name(t.Name)}' redeclared as a different kind of symbol"); }
        if (y?.Tmpls != null)
            foreach (Template o in y.Tmpls)
            {
                if (to.Kind == ScopeKind.Class && d.Id?.In == to ? o != DeclaredBy(y.Tmpls, t) : !SameTemplate(o, t)) continue;
                if (body)
                {
                    if (o.Body.Has && _lib) return;      // the port's own stands
                    if (o.Body.Has && !_lib && y.Soft) { y.Tmpls = [.. y.Tmpls.Where(q => q != o)]; break; }
                    if (o.Body.Has && !_specializing) throw Err(d.Pos, $"redefinition of '{_names.Name(t.Name)}'");
                    o.Def = t;
                    o.Body = t.Body;
                    t.HasDefault = o.HasDefault;
                }
                for (int k = 0; k < o.Params.Length; k++) if (!o.Params[k].Default.Has && t.Params[k].Default.Has) { o.Params[k].Default = t.Params[k].Default; o.Params[k].DefaultScope = PatternNames(t); }
                if (o.Def == null || !body)
                    if (t.Proto?.Defaults != null && o.Proto?.Defaults == null) { o.Proto!.Defaults = t.Proto.Defaults; o.HasDefault = t.HasDefault; o.MinArgs = t.MinArgs; o.Proto.Args = null; o.DefaultsFrom = t; }
                if (s.Friend) { (Info(outer.Cls!).Friends ??= []).Add(o); }
                return;
            }
        if (s.Friend)
        {
            (Info(outer.Cls!).Friends ??= []).Add(t);
            _friendTemplates.Add((to, t));      // visible to argument-dependent lookup only
            return;
        }
        else foreach (var (space, f) in _friendTemplates) if (space == to && f.Name == t.Name && f.Def == null && SameTemplate(f, t)) f.Def = t;
        if (y == null) y = to.Put(t.Name, new Sym { Kind = SK.Func, User = !_lib, Access = _access });
        if (outer.Kind == ScopeKind.Class && y.Tmpls != null) y.Tmpls.RemoveAll(o => o.Owner != null && o.Owner.Struct != outer.Cls!.Struct && SameHidden(o, t));      // hides one that 'using' brought
        (y.Tmpls ??= []).Add(t);
        if (!_lib) { y.User = true; y.Hidden = false; }
    }

    private readonly List<(Scope In, Template T)> _friendTemplates = [];

    private bool _loosely;

    /// <summary>The member that a definition outside the class is of: its head may spell a type otherwise, with other qualifiers or parentheses.</summary>
    private Template? DeclaredBy(List<Template> of, Template t)
    {
        if (of.Count == 0) return null;
        Scope at = t.Scope;
        t.Scope = of[0].Scope;      // it may stand in a namespace around the class's
        Template? same = of.Find(o => SameTemplate(o, t));
        _loosely = true;
        List<Template> like = same != null ? [same] : of.FindAll(o => SameTemplate(o, t));
        _loosely = false;
        t.Scope = at;
        return like.Count == 1 ? like[0] : null;
    }

    private bool SameTemplate(Template a, Template b)
    {
        if (a.Params.Length != b.Params.Length || a.ParamPats.Length != b.ParamPats.Length || a.Variadic != b.Variadic) return false;
        if (a.Scope != b.Scope && !(a.Scope.Space == b.Scope.Space) && !a.Friend && !b.Friend) return false;
        if (a.Owner != b.Owner && (a.Owner != null && b.Owner != null)) return false;
        if (a.ThisQ != b.ThisQ || a.ThisRef != b.ThisRef) return false;
        for (int k = 0; k < a.Params.Length; k++) if (a.Params[k].Kind != b.Params[k].Kind || a.Params[k].Pack != b.Params[k].Pack || a.Params[k].ConceptAt.Has != b.Params[k].ConceptAt.Has || !SameInner(a.Params[k].Inner, b.Params[k].Inner)) return false;
        for (int k = 0; k < a.ParamPats.Length; k++) if (!SameType(a.ParamPats[k], b.ParamPats[k])) return false;
        for (int k = 0; k < a.Params.Length; k++) if (a.Params[k] is { Kind: 1, TypeAt.Has: true } && b.Params[k].TypeAt.Has && ValueTypeKey(a.Params, k) != ValueTypeKey(b.Params, k) && (ValueType(a, k) is var x && (IsDependent(x) || !SameType(x, ValueType(b, k))))) return false;
        if (a.RetPat != null && b.RetPat != null && !SameType(a.RetPat, b.RetPat)) return false;
        if (a.HeadReq.Has != b.HeadReq.Has || a.TrailReq.Has != b.TrailReq.Has) return false;
        return Constraints(a) == Constraints(b);
    }

    /// <summary>The type of a value parameter, as a pattern.</summary>
    private CType ValueType(Template t, int k) => At(t.Params[k].TypeAt, PatternScope(t), () => { _pat = true; XSpec q = XSpecifiers(typeOnly: true); return XDeclarator(q.Ty, new XDecl()); });

    /// <summary>The text of that type, with the template's parameters by number.</summary>
    private string ValueTypeKey(TParam[] ps, int of)
    {
        (Token[]? t, int i) = (ps[of].TypeAt.T, ps[of].TypeAt.I);
        var b = new System.Text.StringBuilder();
        for (int depth = 0, inner = 0; ; i++)
        {
            Token x = t![i];
            if (x.Kind is Tok.LParen or Tok.LBrace or Tok.LBracket) { inner++; depth++; }
            else if (x.Kind is Tok.RParen or Tok.RBrace or Tok.RBracket && inner > 0) { inner--; depth--; }
            else if (inner > 0) { }     // a '<' in parentheses compares
            else if (x.Kind == Tok.Eof) return b.ToString();
            else if (x.Kind == Tok.Lt) { if (t[i - 1].Kind == Tok.Ident) depth++; }     // after ) or 4 it compares
            else if (depth == 0 && x.Kind is Tok.Comma or Tok.Gt or Tok.Shr or Tok.Assign or Tok.Eof) return b.ToString();
            else if (x.Kind is Tok.RParen or Tok.RBrace or Tok.RBracket or Tok.Gt) depth--;
            else if (x.Kind == Tok.Shr) { if (depth == 1) return b.ToString(); depth -= 2; }
            if (_loosely && x.Kind is Tok.LParen or Tok.RParen or Tok.ColonColon) continue;
            if (x.Kind != Tok.Ident) { b.Append(x.Kind is Tok.Num or Tok.Str or Tok.Char ? _names.Name(x.Sym) : System.Text.Encoding.UTF8.GetString(Lexer.Spelling(x.Kind))).Append(' '); continue; }
            if (x.Sym == ps[of].Name && depth == 0) continue;
            int n = Array.FindIndex(ps, p => p.Name == x.Sym);
            if (_loosely && n < 0 && t[i + 1].Kind == Tok.ColonColon) { i++; continue; }
            b.Append(n >= 0 ? "$" + n : _names.Name(x.Sym)).Append(' ');
        }
    }

    private bool SameHidden(Template a, Template b)
    {
        if (!SameInner(a.Params, b.Params) || a.ParamPats.Length != b.ParamPats.Length || a.ThisQ != b.ThisQ || a.ThisRef != b.ThisRef) return false;
        for (int k = 0; k < a.ParamPats.Length; k++) if (!SameType(a.ParamPats[k], b.ParamPats[k])) return false;
        return a.HeadReq.Has == b.HeadReq.Has && a.TrailReq.Has == b.TrailReq.Has && Constraints(a) == Constraints(b);
    }

    private static bool SameInner(TParam[]? a, TParam[]? b)
    {
        if (a == null || b == null) return a == b;
        if (a.Length != b.Length) return false;
        for (int k = 0; k < a.Length; k++) if (a[k].Kind != b[k].Kind || a[k].Pack != b[k].Pack || !SameInner(a[k].Inner, b[k].Inner)) return false;
        return true;
    }

    /// <summary>Whether a template may stand for a template parameter: the arguments the parameter is given fit it.</summary>
    private static bool Fits(TParam[] of, TParam[] want)
    {
        int k = 0;
        foreach (TParam w in want)
        {
            if (k >= of.Length) return false;
            if (of[k].Kind != w.Kind && !(of[k].Kind == 1 && w.Kind == 1)) return false;
            if (w.Kind == 2 && w.Inner != null && of[k].Inner is { } i && !Fits(i, w.Inner)) return false;
            if (w.Pack) { for (; k < of.Length; k++) if (of[k].Kind != w.Kind) return false; return true; }
            if (!of[k].Pack) k++;
        }
        for (; k < of.Length; k++) if (!of[k].Pack && !of[k].Default.Has) return false;
        return true;
    }

    private string Constraints(Template t)
    {
        if (!t.HeadReq.Has && !t.TrailReq.Has && !Array.Exists(t.Params, p => p.ConceptAt.Has)) return "";
        Scope s = PatternScope(t);
        string r = "";
        string One(Src a) => At(a, s, () => { _pat = true; int f = _i--; SkipConstraint(); return Key(f, _i); });
        foreach (TParam p in t.Params) if (p.ConceptAt.Has) r += At(p.ConceptAt, s, () => { _pat = true; int f = _i; ConceptHere(out int e); return Key(f, e); }) + ";";
        if (t.HeadReq.Has) r += One(t.HeadReq);
        r += "|";
        if (t.TrailReq.Has) r += One(t.TrailReq);
        return r;
    }

    /// <summary>The template parameters that 'auto' among the parameters of the function declared at <paramref name="i"/> stands for.</summary>
    private List<TParam> AutoParams(int i)
    {
        var l = new List<TParam>();
        // The parameter list: the first '(' that follows a name.
        for (; ; i++)
        {
            Token t = _t[i];
            if (t.Kind is Tok.Semi or Tok.LBrace or Tok.Assign or Tok.Eof) return l;
            if (t.Kind == Tok.LBracket) { i = Matching(i); continue; }
            if (t.Kind == Tok.Lt && OpensAngle(i)) { i = SkipAngles(i) - 1; continue; }
            if (KwAt(i) == Kw.Operator) { i++; while (_t[i].Kind != Tok.LParen) i++; if (_t[i + 1].Kind == Tok.RParen && _t[i + 2].Kind == Tok.LParen) i += 2; break; }
            if (t.Kind != Tok.LParen) continue;
            if (i > 0 && _t[i - 1].Kind == Tok.Ident && KwAt(i - 1) == Kw.CxxCount) break;
            if (KwAt(i - 1) is Kw.Decltype or Kw.Noexcept or Kw.Explicit or Kw.Alignas or Kw.Attribute) { i = Matching(i); continue; }
            return l;
        }
        CollectAutos(i, l);
        return l;
    }

    /// <summary>The 'auto's of the parameter list at the '(' <paramref name="i"/>.</summary>
    private void CollectAutos(int i, List<TParam> l)
    {
        int end = Matching(i);
        int start = i + 1;
        for (int k = i + 1; k < end; k++)
        {
            Tok q = _t[k].Kind;
            if (q == Tok.Comma) { start = k + 1; continue; }
            if (q == Tok.Assign) { while (k < end && _t[k].Kind != Tok.Comma) { if (_t[k].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket) k = Matching(k); k++; } k--; continue; }
            if (q is Tok.LParen or Tok.LBracket or Tok.LBrace) { if (KwAt(k - 1) == Kw.Decltype || q != Tok.LParen) k = Matching(k); continue; }
            if (KwAt(k) == Kw.Decltype && _t[k + 1].Kind == Tok.LParen) { k = Matching(k + 1); continue; }
            if (q == Tok.Lt && OpensAngle(k)) { k = SkipAngles(k) - 1; continue; }
            if (KwAt(k) != Kw.Auto) continue;
            var p = new TParam { Name = AutoName(l.Count) };
            int c = start;
            while (c < k && (_t[c].Kind == Tok.Ident && KwAt(c) is Kw.Const or Kw.Volatile or Kw.This)) c++;
            if (c < k) p.ConceptAt = new Src(_t, c);
            for (int e = k + 1; e < end && _t[e].Kind is Tok.Amp or Tok.AndAnd or Tok.Star or Tok.Ellipsis or Tok.Ident; e++) if (_t[e].Kind == Tok.Ellipsis) p.Pack = true;
            l.Add(p);
        }
    }

    private bool IsAbbreviated(in XSpec s)
    {
        if (s.Typedef || K is Tok.Assign) return false;
        // The common case first: no 'auto' before the declarator's end.
        for (int i = _i, n = 0; n < 400; i++, n++)
        {
            Token t = _t[i];
            if (t.Kind is Tok.Semi or Tok.LBrace or Tok.Eof or Tok.Assign) return false;
            if (KwAt(i) == Kw.Auto) return AutoParams(_i).Count > 0;
        }
        return false;
    }

    /// <summary>void f(auto x): a template without its head. The declarator is at hand, the specifiers before it.</summary>
    private void AbbreviatedTemplate(in XSpec s, Scope outer)
    {
        int i = _i;
        // Back to the start of the declaration.
        while (i > 0 && _t[i - 1].Kind is not (Tok.Semi or Tok.RBrace or Tok.LBrace or Tok.Colon) ) { i--; if (_t[i].Kind == Tok.RParen) { int d = 0; do { if (_t[i].Kind == Tok.RParen) d++; else if (_t[i].Kind == Tok.LParen) d--; if (d == 0) break; i--; } while (true); } }
        if (_declStart > 0) i = _declStart;
        _i = i;
        var t = new Template { Pos = P, Scope = outer, Decl = Here, Access = _access, Lib = _lib, User = !_lib, Seq = _templateSeq++ };
        if (outer.Kind == ScopeKind.Class) t.Owner = outer.Cls;
        _scope = new Scope(ScopeKind.Template, outer);
        FunctionOrVariable(t, outer);
        _ = s;
    }

    private int _declStart;

    /// <summary>Reads the declaration as a pattern and keeps what deduction needs of it.</summary>
    private void ReadSignature(Template t, Scope outer, Scope pattern, out XSpec s, out XDecl d, out CType ty)
    {
        bool pat = _pat;
        int autos = _autoAt;
        _pat = true;
        _patDepth++;
        for (int k = 0; k < t.Params.Length; k++) if (t.Params[k].Name <= AutoName(0) && pattern.Find(t.Params[k].Name) == null) BindPattern(pattern, t.Params[k], k, null);
        _scope = pattern;
        _autoAt = Array.Exists(t.Params, p => p.Name <= AutoName(0)) ? 0 : -1;
        int fa = _autoAt;
        _autoAt = -1;
        // A constructor template's name is its class's.
        s = outer.Kind == ScopeKind.Class ? ClassSpecs(outer) : XSpecifiers();
        _autoAt = fa;
        d = new XDecl { A = s.A };
        ty = XDeclarator(s.Ty, d);
        _autoAt = -1;
        Attributes(ref d.A);
        ty = Attributed(ty, ref d.A, d.Pos);
        if (IsX(Kw.Requires)) { d.ReqAt = new Src(_t, _i + 1); SkipConstraint(); }
        _scope = pattern;
        if (ty.Kind == TypeKind.Func && d.Params != null)
        {
            t.ParamPats = ty.Params;
            t.Variadic = ty.Variadic;
            t.RetPat = ty.Base;
            t.ThisQ = d.ThisQ;
            t.ThisRef = d.ThisRef;
            t.TrailReq = d.ReqAt;
            t.Xobj = d.Params.Count > 0 && d.Params[0].This;
            if (t.Xobj) t.ParamPats = [.. d.Params.Select(p => p.Pack ? new CType(TypeKind.Expand) { Base = p.Ty } : p.Ty.Unq)];
            t.HasDefault = [.. d.Params.Select(p => p.Default.Has)];
            t.Proto = new FuncInfo { Defaults = Array.Exists(t.HasDefault, x => x) ? [.. d.Params.Select(p => p.Default)] : null, ExplicitAt = s.ExplicitAt, Explicit = s.Explicit, Lib = _lib, ParamScope = d.ParamScope };
            t.PackLast = d.Params.Count > 0 && d.Params[^1].Pack;
            t.MinArgs = d.Params.Count(p => !p.Default.Has && !p.Pack);
            if (d.Id?.ConvTy is { } cv) t.RetPat = cv;
            t.Constexpr = s.Constexpr;
        }
        _pat = pat;
        _patDepth--;
        _autoAt = autos;
    }

    private XSpec ClassSpecs(Scope cls)
    {
        Scope at = _scope;
        // IsConstructorName looks at the class around: the template's parameters are in between.
        int name = Info(cls.Cls!).Name;
        int i = _i;
        while (KwAt(i) is Kw.Explicit or Kw.Constexpr or Kw.Consteval or Kw.Inline or Kw.Inline2 or Kw.Inline3 or Kw.Extension or Kw.Friend or Kw.Attribute or Kw.Attribute2 || _t[i].Kind == Tok.LBracket)
        {
            i = _t[i].Kind == Tok.LBracket ? Matching(i) + 1 : KwAt(i) is Kw.Attribute or Kw.Attribute2 ? Matching(i + 1) + 1 : i + 1;
            if (_t[i].Kind == Tok.LParen && KwAt(i - 1) == Kw.Explicit) i = Matching(i) + 1;
        }
        if (_t[i].Kind == Tok.Ident && _t[i].Sym == name && (_t[i + 1].Kind == Tok.LParen || (_t[i + 1].Kind == Tok.Lt && _t[SkipAngles(i + 1)].Kind == Tok.LParen)))
        {
            var s = new XSpec { NoType = true, Ty = CType.Void };
            while (_i < i)
            {
                switch (XKw)
                {
                    case Kw.Explicit: s.Explicit = true; if (Peek() == Tok.LParen) { Advance(); s.ExplicitAt = Here; SkipBalanced(); continue; } break;
                    case Kw.Constexpr: s.Constexpr = true; break;
                    case Kw.Consteval: s.Constexpr = s.Consteval = true; break;
                    default: if (K == Tok.LBracket || XKw is Kw.Attribute or Kw.Attribute2) { Attributes(ref s.A); continue; } break;
                }
                Advance();
            }
            return s;
        }
        _scope = at;
        return XSpecifiers();
    }

    // ---- arguments ----

    /// <summary>At '&lt;': the arguments as written, with packs expanded.</summary>
    private TArg[] ReadArgs()
    {
        bool g = _noGt;
        int autos = _autoAt;
        _autoAt = -1;
        _noGt = true;
        try
        {
            Advance();
            var l = new List<TArg>();
            while (K != Tok.Gt)
            {
                Element(l, Argument);
                if (!Accept(Tok.Comma)) break;
            }
            if (K != Tok.Gt) throw Err($"expected '>' before {Shown()}");
            _noGt = g;
            Advance();
            return [.. l];
        }
        finally { _noGt = g; _autoAt = autos; }
    }

    /// <summary>What stands after T::name says that it is a value: T::den / 2.</summary>
    private bool Computes(int end) => end > 0 && (_t[end].Kind is Tok.Slash or Tok.Plus or Tok.Minus or Tok.Percent or Tok.EqEq or Tok.Ne or Tok.Le or Tok.OrOr or Tok.Question
        || (_t[end].Kind == Tok.LParen && _t[end + 1].Kind == Tok.RParen && KwAt(_i) != Kw.Typename && _t[end - 2].Kind == Tok.ColonColon)
        || (_t[end].Kind == Tok.Star && _t[end + 1].Kind is Tok.Num or Tok.LParen or Tok.Ident && KwAt(end + 1) == Kw.CxxCount));

    private TArg Argument()
    {
        int start = _i, pos = P;
        bool member = false;            // a dependent T::x without 'typename' and more after it: a value
        if (K is Tok.Ident or Tok.ColonColon && XKw != Kw.This)
        {
            // A template's name alone.
            if (IsName || K == Tok.ColonColon || IsX(Kw.Template))
            {
                int save = _i;
                if (_pat && IsName && Peek() is Tok.Comma or Tok.Gt or Tok.Ellipsis && Find(_t[_i].Sym) is { Kind: SK.Value, Val: null } v) { Advance(); return new TArg { Pat = v.Ty, VTy = CType.Int }; }
                NameRef r = PeekName();
                if (r.End > 0 && _t[r.End].Kind is Tok.Comma or Tok.Gt or Tok.Ellipsis)
                {
                    if (r.CtadOf != null || (r.T != null && r.Args == null && r.T.Kind is TK.Class or TK.Alias or TK.Param && r.S?.Kind != SK.Type)) { _i = r.End; return new TArg { T = r.CtadOf ?? r.T }; }
                }
                member = _pat && r is { Dep: true, Qualified: true, Ty.Kind: TypeKind.Dep } && _t[r.End].Kind is not (Tok.Comma or Tok.Gt or Tok.Ellipsis);
                _i = save;
            }
            if (!member && XStartsType())
            {
                int save = _i;
                bool type = true;
                if (KwAt(_i) == Kw.Decltype && _t[_i + 1].Kind == Tok.LParen && _t[Matching(_i + 1) + 1].Kind == Tok.ColonColon) type = PeekName().IsType;
                else if (KwAt(_i) is not Kw.CxxCount and not Kw.Decltype && (!IsTypeKeyword(KwAt(_i)) || KwAt(_i) == Kw.Typeof)) { }
                else
                {
                    // T(...) or T{...} may be a value; T alone, T*, T& and T(args) with types are not.
                    int e = SkipTypeWords();
                    if (_t[e].Kind == Tok.LBrace) type = false;
                    else if (_t[e].Kind == Tok.LParen && !(_t[e + 1].Kind is Tok.RParen or Tok.Star or Tok.Amp or Tok.AndAnd or Tok.Ellipsis)) {
                        // bool(int(x) & 1): what is in the parentheses must go on as a parameter does.
                        _i = e + 1;
                        type = IsName && Find(_t[_i].Sym) is { Kind: SK.Pack } pack ? IsTypeSym(pack) : XStartsType() && !(_pat && (IsName || K == Tok.ColonColon) && PeekName() is { Dep: true, Qualified: true });
                        if (type && SkipTypeWords() is var q && _t[q].Kind is Tok.LParen or Tok.LBrace) type = _t[q].Kind == Tok.LParen && _t[q + 1].Kind is not (Tok.Num or Tok.Str or Tok.Minus or Tok.Bang) && _t[Matching(q) + 1].Kind is Tok.Comma or Tok.RParen or Tok.LParen or Tok.LBracket;
                        _i = save;
                        if (!type && IsMemberPointerAt(e + 1)) type = true; }
                    else if (_t[e].Kind == Tok.ColonColon && _t[e + 1].Kind != Tok.Star) type = false;
                }
                if (type)
                {
                    if (_pat && IsName) { int e = ElementEnd(_i, true); type = _t[e - 1].Kind is not Tok.Num && !Computes(PeekName().End); }
                    if (type) return TArg.Of(TypeId());
                }
            }
        }
        if (_pat)
        {
            int e = ElementEnd(start, true);
            if (_t[e - 1].Kind == Tok.Ellipsis) e--;
            if (Dependent(start, e)) { var p = new TArg { Pat = ValuePattern(start, e), VTy = CType.Int }; _i = e; return p; }
        }
        if (K == Tok.LBrace)
        {
            Expr l = BracedList();
            return new TArg { Pat = null, VTy = null, Raw = l };
        }
        Expr x = _pat ? AsConcrete(XConditional) : XConditional();
        return new TArg { VTy = x.Ty, Raw = x, C = new Const { I = pos } };
    }

    private bool IsMemberPointerAt(int i) { int s = _i; _i = i; bool r = IsMemberPointer(out _); _i = s; return r; }

    private Expr AsConcrete(Func<Expr> read)
    {
        bool p = _pat;
        _pat = false;
        try { return read(); }
        finally { _pat = p; }
    }

    private TArg[] FixPattern(Template t, TArg[] given) => FixArgs(t, given, P, true)!;

    private static bool IsPackParam(Template t, int k) => t.Params[k].Pack;

    /// <summary>Arguments by parameter: packs gathered, defaults filled in, values converted to their parameter's type.</summary>
    private TArg[] FixArgs(Template t, TArg[] given, int pos, bool pattern = false)
    {
        TParam[] ps = t.Params;
        var r = new TArg[ps.Length];
        int at = 0;
        Scope? bound = null;
        // A pack expansion among the arguments of a pattern can stand for any number of them.
        for (int k = 0; k < ps.Length; k++)
        {
            TParam p = ps[k];
            if (p.Pack)
            {
                int after = 0;
                for (int j = k + 1; j < ps.Length; j++) if (!ps[j].Default.Has && !ps[j].Pack) after++;
                int n = Math.Max(0, given.Length - at - after);
                var pack = new TArg[n];
                for (int j = 0; j < n; j++) pack[j] = Fix(t, k, given[at + j], pos, ref bound, r, pattern);
                at += n;
                r[k] = new TArg { Pack = pack };
                continue;
            }
            if (at < given.Length)
            {
                TArg g = given[at];
                if (g.Ty is { Kind: TypeKind.Expand } || g.Pat is { Kind: TypeKind.Expand })
                {
                    // Args... for single parameters: opaque.
                    if (pattern || _pat) { r[k] = p.Kind == 1 ? new TArg { Pat = g.Pat ?? g.Ty, VTy = CType.Int } : TArg.Of(new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = "pack " + k } }); if (k == ps.Length - 1 || at < given.Length - 1) at++; continue; }
                }
                at++;
                r[k] = g.Pack != null ? throw Err(pos, "a pack where one argument is needed") : Fix(t, k, g, pos, ref bound, r, pattern);
                continue;
            }
            if (!p.Default.Has) throw Err(pos, $"wrong number of template arguments ({given.Length}) for '{_names.Name(t.Name)}'");
            r[k] = DefaultArg(t, k, r, pattern);
        }
        if (at < given.Length && !(given[at].Ty is { Kind: TypeKind.Expand })) throw Err(pos, $"wrong number of template arguments ({given.Length}) for '{_names.Name(t.Name)}'");
        return r;
    }

    private TArg DefaultArg(Template t, int k, TArg[] r, bool pattern)
    {
        TParam p = t.Params[k];
        Scope s = BindFirst(t, r, k, p.DefaultScope);
        bool dep = false;
        for (int j = 0; j < k; j++) dep |= r[j] != null && IsDependent(r[j]);
        return At(p.Default, s, () =>
        {
            _fn = null; _state = null;
            _noGt = true;
            _pat = dep;
            if (p.Kind == 0) return TArg.Of(TypeId());
            if (p.Kind == 2) return Argument();
            TArg a = Argument();
            Scope? b = null;
            return Fix(t, k, a, P, ref b, r, pattern && dep);
        });
    }

    private Scope BindFirst(Template t, TArg?[] r, int n, Scope? names = null)
    {
        var s = new Scope(ScopeKind.Template, (names ?? t.Scope).Kind == ScopeKind.Template && names != null ? names.Parent : t.Scope);
        if (names?.Map != null) { foreach (var (name, y) in names.Map) if (y.Cur < n && r[y.Cur] is { } a) Bind(name, a, y.Cur); }
        else for (int k = 0; k < n && k < t.Params.Length; k++) if (r[k] is { } a && t.Params[k].Name != 0) Bind(t.Params[k].Name, a, k);
        return s;
        void Bind(int name, TArg a, int k) { Sym y = ArgSym(a); y.Types = y.Elems != null && t.Params[k].Kind == 0; if (t.Params[k] is { Kind: 2, Pack: false, Inner: { } head }) y.Head = head; s.Put(name, y); }
    }

    private Scope Bind(Template t, TArg[] args) => BindFirst(t, args, t.Params.Length);

    /// <summary>Not a type (0), a value (1) or a template (2), as the parameter wants; <see cref="Fix"/> has the errors.</summary>
    private bool WrongKind(Template t, int kind, TArg a) => kind switch
    {
        0 => a.Ty == null && !(a.T != null && _based != null && Info(_based).Tmpl is { } own && (own == a.T || own.Def == a.T || a.T.Def == own)),
        2 => a.T == null && a.Ty is not { Kind: TypeKind.Dep or TypeKind.Expand },
        _ => a.Pat == null && a.VTy == null && a.Ty is not ({ Kind: TypeKind.Dep } or { Kind: TypeKind.Expand }),
    };

    private TArg Fix(Template t, int k, TArg a, int pos, ref Scope? bound, TArg[] r, bool pattern)
    {
        TParam p = t.Params[k];
        if (p.Kind == 0)
        {
            if (a.Ty == null && a.T != null && _based != null && Info(_based).Tmpl is { } own && (own == a.T || own.Def == a.T || a.T.Def == own)) return TArg.Of(_based);
            if (a.Ty == null) throw Err(pos, $"template argument {k + 1} of '{_names.Name(t.Name)}' must be a type");
            return a;
        }
        if (p.Kind == 2)
        {
            if (a.T == null && a.Ty is not { Kind: TypeKind.Dep or TypeKind.Expand }) throw Err(pos, $"template argument {k + 1} of '{_names.Name(t.Name)}' must be a template");
            if (a.T is { Kind: TK.Class or TK.Alias, Params: { } have } && p.Inner is { } inner && !Fits(have, inner)) throw Err(pos, $"template argument {k + 1} of '{_names.Name(t.Name)}' has other parameters");
            return a;
        }
        if (a.Pat != null) return a;
        if (a.Ty is { Kind: TypeKind.Dep } or { Kind: TypeKind.Expand, Base.Kind: TypeKind.Dep } && pattern) return new TArg { Pat = a.Ty, VTy = CType.Int };
        if (a.VTy == null) throw Err(pos, $"template argument {k + 1} of '{_names.Name(t.Name)}' must be a value");
        // The parameter's type may depend on the arguments before it.
        CType want;
        if (p.TypeAt.T == null) want = AutoTy;
        else
        {
            Scope s = BindFirst(t, r, k);
            bool dep = false;
            for (int j = 0; j < k; j++) dep |= r[j] != null && IsDependent(r[j]);
            want = At(p.TypeAt, s, () => { _pat = dep; _fn = null; XSpec q = XSpecifiers(typeOnly: true); return XDeclarator(q.Ty, new XDecl()); });
            if (dep && IsDependent(want)) return a.Raw == null ? a : new TArg { VTy = a.VTy, C = ValueOf(a.Raw, a.VTy.Unq, pos).C };
        }
        if (want.Kind == TypeKind.Func) want = want.Ptr;
        if (want.Kind == TypeKind.Array) want = want.Base!.Ptr;
        if (want.Kind == TypeKind.Auto)
        {
            if (want.X!.Tmpl != null) { Expr made = Construct(want, a.Raw != null ? [a.Raw] : [ArgValue(a, pos)], pos); return ValueOf(made, made.Ty, pos); }
            Expr v = a.Raw ?? ArgValue(a, pos);
            if (want.X.ConceptAt >= 0 && !CheckConcept(new Src(want.X.ConceptT, want.X.ConceptAt), TArg.Of(XRvalue(v).Ty.Unq), _scope)) throw Err(pos, "the constraint on a template argument is not satisfied");
            CType vt = want.X.Decltype ? DecltypeOf(v) : XRvalue(v).Ty.Unq;
            return ValueOf(v, vt, pos);
        }
        if (HasAuto(want)) want = DeduceAuto(want, a.Raw ?? ArgValue(a, pos), pos);
        if (a.Raw == null) { if (SameType(a.VTy.Unq, want.Unq) || pattern && a.C.Base == null && a.C.Fn == null && want.IsInteger && a.VTy.IsInteger) return new TArg { VTy = want.Unq, C = a.C }; return ValueOf(ArgValue(a, pos), want.Unq, pos); }
        return ValueOf(a.Raw, want.Unq, pos);
    }

    /// <summary>A constant expression as a template argument of type <paramref name="t"/>.</summary>
    private TArg ValueOf(Expr e, CType t, int pos)
    {
        if (IsRef(t))
        {
            if (e.Kind == ExprKind.Ovl) e = Resolve(e, t.Base!, pos);
            Expr p = Coerce(e, t, pos, false);
            if (!ConstEval(p, out Const rc) || !rc.IsAddress) throw Err(pos, "a template argument that must refer to a static object");
            return new TArg { VTy = t, C = rc };
        }
        if (t.Kind == TypeKind.Struct)
        {
            if (!IsClass(e.Ty) || e.Ty.Struct != t.Struct) e = Coerce(e, t.Unq, pos, false);
            Var v = ConstObject(e, t, pos);
            return new TArg { VTy = t, C = new Const { Base = v } };
        }
        Expr x = e.Kind == ExprKind.Int && SameType(e.Ty.Unq, t.Unq) ? e : Coerce(e, t.Unq, pos, false);
        if (!ConstEval(x, out Const c)) throw Err(pos, $"a template argument must be a constant expression");
        if (_narrowCheck && t.IsInteger && e.Ty.IsInteger && !e.Ty.Is128 && ConstEval(XRvalue(e), out Const o) && !t.Is128 && t.Kind != TypeKind.Bool && (o.I != c.I || (o.I < 0 && c.I < 0 && e.Ty.IsUnsigned != t.IsUnsigned && e.Ty.Size == 8)))
            throw Err(pos, $"narrowing conversion of a template argument to '{TypeText(t)}'");
        return new TArg { VTy = t.Unq, C = c };
    }

    private readonly bool _narrowCheck = true;

    // ---- class templates ----

    private CType InstOf(Template t, TArg[] args) => new(TypeKind.TInst, 1, 1) { X = new CxxType { Tmpl = t, Args = args } };

    /// <summary>The class a template gives for these arguments: declared, not defined until something needs it to be.</summary>
    private CType InstClass(Template t, TArg[] given, int pos)
    {
        if (t.Kind == TK.Alias) return InstAlias(t, given, pos);
        if (t.Kind == TK.Param) return InstOf(t, given);
        if (_pat && Array.Exists(given, a => a.Ty is { Kind: TypeKind.Expand } || a.Pat is { Kind: TypeKind.Expand }) && !Array.Exists(t.Params, p => p.Pack)) return InstOf(t, given);
        TArg[] args = FixArgs(t, given, pos, _pat);
        if (Array.Exists(args, IsDependent)) return InstOf(t, args);
        if (t.Insts.TryGetValue(args, out object? o)) return (CType)o;
        if (t.HeadReq.Has || Array.Exists(t.Params, p => p.ConceptAt.Has))
            if (!Constrained(t, args)) throw Err(pos, $"the constraints of '{_names.Name(t.Name)}{ArgsText(args)}' are not satisfied");
        return MakeInst(t, args);
    }

    private CType MakeInst(Template t, TArg[] args)
    {
        CType c = NewClass(t.Name, t.Scope, t.Union);
        ClassInfo x = Info(c);
        x.Tmpl = t;
        x.Args = args;
        x.User = t.User;
        x.Outer = t.Scope.Kind == ScopeKind.Class ? t.Scope.Cls : null;
        x.Scope.Put(t.Name, new Sym { Kind = SK.Type, Ty = c, T = t, User = true });
        t.Insts[args] = c;
        return c;
    }

    private CType NewClass(int name, Scope outer, bool union)
    {
        var c = new CType(TypeKind.Struct) { Struct = new StructDef { Name = name == 0 ? "<unnamed struct>" : _names.Name(name), IsUnion = union } };
        var x = new ClassInfo { Ty = c, Name = name, Union = union, User = !_lib };
        x.Scope = new Scope(ScopeKind.Class, outer) { Cls = c };
        c.Struct.X = x;
        _prog.Classes.Add(c.Struct);
        return c;
    }

    /// <summary>Picks the specialization a class is made from.</summary>
    private void SelectSpec(CType cls)
    {
        ClassInfo x = Info(cls);
        Template t = x.Tmpl!;
        Template? best = null;
        TArg[]? bestArgs = null;
        List<(Template T, TArg[] A)>? all = null;
        foreach (Template p in t.Partials)
        {
            TArg[]? a = MatchPartial(p, x.Args);
            if (a == null) continue;
            (all ??= []).Add((p, a));
        }
        if (all != null)
        {
            (best, bestArgs) = all[0];
            foreach (var (p, a) in all) if (p != best && MorePartial(p, best)) (best, bestArgs) = (p, a);
            foreach (var (p, _) in all) if (p != best && !MorePartial(best, p)) throw Err(P, $"ambiguous partial specializations for '{TypeText(cls)}'");
        }
        best ??= t.Body.Has ? t : (t.Def ??= ClassOutside(t)) ?? t;
        bestArgs ??= x.Args;
        x.Spec = best;
        x.ArgScope = Bind(best, bestArgs);
        x.Scope.Parent = x.ArgScope;
        x.Body = best.Body;
        x.SpecArgs = bestArgs;
        cls.Struct!.IsUnion = x.Union = best.Union;
        x.PrivateFirst = best.Static;
    }

    private TArg[]? MatchPartial(Template p, TArg[] args)
    {
        var d = new Deduction(this, p);
        if (!d.Args(p.Pattern!, args)) return null;
        TArg[]? r = d.Finish(P);
        if (r == null) return null;
        // What is not deduced must agree after substitution.
        if (p.PatternAt.Has || Array.Exists(p.Pattern!, HasOpaque))
        {
            Scope s = Bind(p, r);
            try
            {
                _sfinae++;
                TArg[] again = At(new Src(p.Decl.T, PatternStart(p)), s, () => { _pat = false; _fn = null; return FixArgs(p.Primary!, ReadArgs(), P); });
                if (!TArgs.Same(again, args)) return null;
            }
            catch (CompileError) { return null; }
            finally { _sfinae--; }
        }
        return Constrained(p, r) ? r : null;
    }

    private static bool HasOpaque(TArg a) => a.Pack != null ? Array.Exists(a.Pack, HasOpaque) : (a.Ty != null && HasOpaque(a.Ty)) || (a.Pat != null && HasOpaque(a.Pat));

    private static bool HasOpaque(CType t) => t.Kind switch
    {
        TypeKind.Dep => true,
        TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef or TypeKind.Expand => HasOpaque(t.Base!),
        TypeKind.Array => HasOpaque(t.Base!) || (t.X?.Class != null && HasOpaque(t.X.Class)),
        TypeKind.MemPtr => HasOpaque(t.Base!) || HasOpaque(t.X!.Class!),
        TypeKind.Func => HasOpaque(t.Base!) || Array.Exists(t.Params, HasOpaque),
        TypeKind.TInst => Array.Exists(t.X!.Args, HasOpaque),
        _ => false,
    };

    private int PatternStart(Template p)
    {
        Token[] t = p.Decl.T!;
        int i = p.Decl.I;
        while (!(t[i].Kind == Tok.Ident && t[i].Sym == p.Name && t[i + 1].Kind == Tok.Lt)) i++;
        return i + 1;
    }

    private bool MorePartial(Template a, Template b)
    {
        bool ab = new Deduction(this, b) { Ordering = true }.Args(b.Pattern!, a.Pattern!), ba = new Deduction(this, a) { Ordering = true }.Args(a.Pattern!, b.Pattern!);
        if (ab != ba) return ab;
        return ab && MoreConstrained(a, b);
    }

    private CType InstAlias(Template t, TArg[] given, int pos)
    {
        if (_pat && Array.Exists(given, a => a.Ty is { Kind: TypeKind.Expand } || a.Pat is { Kind: TypeKind.Expand }) && !Array.Exists(t.Params, p => p.Pack))
            return new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = _names.Name(t.Name) + ArgsText(given) } };
        TArg[] args = FixArgs(t, given, pos, _pat);
        if (t.Insts.TryGetValue(args, out object? o)) return (CType)o;
        bool dep = Array.Exists(args, IsDependent);
        if (!dep && (t.HeadReq.Has || Array.Exists(t.Params, p => p.ConceptAt.Has)) && !Constrained(t, args)) throw Err(pos, $"the constraints of '{_names.Name(t.Name)}' are not satisfied");
        CType r = At(t.Body, Bind(t, args), () => { _pat = dep; _fn = null; _state = null; _autoAt = -1; return TypeId(); });
        if (dep && !UsesAll(r)) r = r.Kind == TypeKind.Dep ? r : new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = _names.Name(t.Name) + ArgsText(args) } };
        t.Insts[args] = r;
        return r;
    }

    /// <summary>An alias that drops its arguments (void_t) still depends on them.</summary>
    private static bool UsesAll(CType r) => IsDependent(r);

    // ---- variable templates ----

    private Var InstVar(Template t, TArg[] given, int pos)
    {
        TArg[] args = FixArgs(t, given, pos);
        if (t.Insts.TryGetValue(args, out object? o)) return (Var)o;
        if ((t.HeadReq.Has || Array.Exists(t.Params, p => p.ConceptAt.Has)) && !Constrained(t, args)) throw Err(pos, $"the constraints of '{_names.Name(t.Name)}' are not satisfied");
        Template best = t;
        TArg[] ba = args;
        foreach (Template p in t.Partials)
            if (MatchPartial(p, args) is { } a && (best == t || MorePartial(p, best))) (best, ba) = (p, a);
        return At(best.Decl, Bind(best, ba), () =>
        {
            _pat = false; _fn = null; _state = null; _this = null; _unevaluated = 0; _access = 0;
            XSpec s = XSpecifiers();
            var d = new XDecl { A = s.A };
            Scope at = _scope;
            CType ty = XDeclarator(s.Ty, d);
            _scope = at;
            var v = new Var { Name = _names.Name(t.Name), Ty = ty, Pos = d.Pos, Global = true, Static = true, X = new VarInfo { Inline = true, Constexpr = s.Constexpr, Tmpl = t, Args = args, Cls = t.Owner } };
            _prog.Globals.Add(v);
            t.Insts[args] = v;
            if (s.Constexpr && ty.Kind != TypeKind.Auto) v.Ty = AddQ(ty, Quals.Const);
            v.Defined = true;
            GlobalInit(v, s, d, null, at);
            return v;
        });
    }

    // ---- function templates ----

    /// <summary>The function a template gives for these arguments: its declaration read again. Its body waits.</summary>
    private Func InstFunc(Template t, TArg[] args, int pos)
    {
        if (t.Insts.TryGetValue(args, out object? o)) return (Func)o;
        Template src = t.Def ?? t;
        if (src.InheritedFrom != null) return InheritedCtor(t, args);
        Func f = At(src.Decl, Bind(src, args), () =>
        {
            _pat = false; _fn = null; _state = null; _this = null; _unevaluated = 0;
            Scope at = _scope;
            _access = t.Access;
            _autoAt = Array.Exists(src.Params, p => p.Name <= AutoName(0)) ? 0 : -1;
            int fa = _autoAt;
            _autoAt = -1;
            XSpec s = t.Owner != null && t.Ctor ? ClassSpecs(t.Owner.Struct!.X!.Scope) : XSpecifiers();
            _autoAt = fa;
            var d = new XDecl { A = s.A };
            CType ty = XDeclarator(s.Ty, d);
            _autoAt = -1;
            Attributes(ref d.A);
            ty = Attributed(ty, ref d.A, d.Pos);
            if (IsX(Kw.Requires)) { d.ReqAt = new Src(_t, _i + 1); SkipConstraint(); }
            _scope = at;
            CType? cls = t.Friend ? null : t.Owner;
            CType ft = ty;
            if (t.Ctor) ft = FnType(CType.Void, ty.Params, ty.Variadic);
            if (t.Conv) ft = FnType(d.Id!.ConvTy!, ty.Params, false, d.ThisQ, d.ThisRef);
            Func g = NewFn(t.Name, ft, d.Pos, s, d.ParamScope!.Parent!, cls);
            FuncInfo x = g.X!;
            x.Access = t.Access;
            x.Ctor = t.Ctor;
            x.Conv = t.Conv;
            x.Static = s.Static || t.Static || (cls != null && _names.Name(t.Name) is "operator new" or "operator delete" or "operator new[]" or "operator delete[]");
            x.Tmpl = t;
            x.Args = args;
            x.Deleted = t.Deleted;
            x.InClass = true;
            Finish(g, d);
            if (src != t)
            {
                ContractsOf(g, t, args);
                // 'explicit' stands in the class only.
                if (t.Proto is { Explicit: true } first) x.Explicit = !first.ExplicitAt.Has || At(first.ExplicitAt, Bind(t, args), () => { Advance(); return ConstTrue(XConditional()); });
            }
            if (x.Ctor) x.AutoRet = false;
            x.ReqAt = default;      // checked with the template's
            if (t.DefaultsFrom != null || src != t) TakeDefaults(g, t, args);
            t.Insts[args] = g;
            if (K == Tok.Assign) { Advance(); if (AcceptX(Kw.Delete)) x.Deleted = true; else if (AcceptKwX(Kw.Default)) x.Defaulted = true; }
            else if (K is Tok.LBrace or Tok.Colon || IsX(Kw.Try)) { TakeBody(g, d); }
            else if (cls != null && !src.Body.Has) OutsideBody(g, t);
            g.Inline = true;
            return g;
        });
        return f;
    }

    /// <summary>Default arguments that another declaration of the template has.</summary>
    private void TakeDefaults(Func g, Template t, TArg[] args)
    {
        Template from = t.DefaultsFrom ?? t;
        if (from.Proto?.Defaults is not { } d) return;
        if (g.X!.Defaults != null) return;
        g.X.Defaults = d;
        g.X.DefaultScope = Bind(from, args);
    }

    /// <summary>template class A&lt;int&gt;; template void f&lt;int&gt;(int);</summary>
    private void ExplicitInstantiation(bool define)
    {
        if (!define) Advance();
        if (XKw is Kw.Class or Kw.Struct or Kw.Union)
        {
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            NameRef r = ReadName(true);
            Expect(Tok.Semi);
            if (!define || r.Ty == null || !IsClass(r.Ty)) return;
            Complete(r.Ty);
            if (MoreUnits && !_lib) { NeedMembers(r.Ty); return; }
            foreach (Func f in Info(r.Ty).Bodies.ToArray()) if (f.X!.Body.Has && !f.X.ReqAt.Has && !_lib) NeedBody(f);
            return;
        }
        // A function's or variable's instance is made when something uses it.
        if (define && MoreUnits && !_lib) { NeedInstance(); Expect(Tok.Semi); return; }
        while (K != Tok.Semi) { if (K is Tok.LParen or Tok.LBracket or Tok.LBrace) SkipBalanced(); else Advance(); }
        Advance();
    }

    // ---- explicit specializations ----

    private void SpecializationDecl()
    {
        if (XKw is Kw.Class or Kw.Struct or Kw.Union)
        {
            int save = _i;
            var a = new Attrs();
            bool isClass = XKw == Kw.Class, union = XKw == Kw.Union;
            Advance();
            Attributes(ref a);
            NameRef r = ReadName(true, declarator: true);
            if (r.Ty != null && IsClass(r.Ty) && (K is Tok.LBrace or Tok.Colon or Tok.Semi || IsWord("final")))
            {
                ClassInfo x = Info(r.Ty);
                // std::char_traits<char> declared by a program: the library may have no specialization, but the template does it.
                if (Accept(Tok.Semi)) { if (_lib || x.Tmpl?.Scope.Space.Name != "std") x.Explicit = true; return; }
                if (x.Laid || x.Completing) throw Err(r.Pos, $"specialization of '{TypeText(r.Ty)}' after instantiation");
                x.Explicit = true;
                x.User = !_lib;
                r.Ty.Struct!.IsUnion = x.Union = union;
                if (IsWord("final")) { x.Final = true; Advance(); }
                Scope outer = _scope;
                if (r.In != null) _scope = r.In;        // of N::A<int> : what is in N is visible in all of it
                x.Scope.Parent = _scope;
                if (_lib && _scope.Kind == ScopeKind.Namespace)
                {
                    (x.Body, x.ArgScope, x.PrivateFirst, x.LazyAttrs) = (Here, _scope, isClass, a);
                    while (K != Tok.LBrace) _i = K == Tok.Lt ? SkipAngles(_i) : K == Tok.LParen ? Matching(_i) + 1 : _i + 1;
                    _i = Matching(_i) + 1;
                }
                else DefineClass(r.Ty, isClass, a);
                _scope = outer;
                Attributes(ref a);
                Expect(Tok.Semi);
                return;
            }
            _i = save;
        }
        SimpleDecl(null);
    }

    /// <summary>template &lt;&gt; int f&lt;int&gt;(int), or f(int) with the arguments deduced.</summary>
    private Func SpecializeFunction(in XSpec s, XDecl d, CType t, Scope home)
    {
        if (d.Id?.ConvTy is { } conv) t = FnType(conv, t.Params, false, d.ThisQ, d.ThisRef);
        if (Specialized(d, t, home, out TArg[] args) is not { } best) throw Err(d.Pos, $"'{_names.Name(d.Name)}' does not match any template declaration");
        Func f = NewFn(d.Name, t, d.Pos, s, _scope, best.Owner);
        FuncInfo x = f.X!;
        x.Tmpl = best;
        x.Args = args;
        x.Static = best.Static;
        x.Conv = d.Id?.ConvTy != null;
        x.Access = best.Access;
        if (best.Owner == null) { f.Inline = s.Inline; x.PrettyIn = home; }
        Finish(f, d);
        best.Insts[args] = f;
        return f;
    }

    /// <summary>The template that a declaration with these arguments and this type is an instance of.</summary>
    private Template? Specialized(XDecl d, CType t, Scope home, out TArg[] args)
    {
        Sym? y = home.Kind == ScopeKind.Class ? MemberOf(home.Cls!, d.Name) : InSpace(home, d.Name);
        TArg[]? given = d.Id?.Args;
        Template? best = null;
        args = [];
        CType? conv = d.Id?.ConvTy;
        foreach (Template q in conv != null && home.Cls != null ? Info(home.Cls).ConvTmpls : d.Id?.Dtor != true && home.Kind == ScopeKind.Class && d.Name == Info(home.Cls!).Name ? Info(home.Cls!).CtorTmpls : y?.Tmpls ?? [])
        {
            var dd = new Deduction(this, q);
            if (given != null && !dd.Explicit(given)) continue;
            if (q.ParamPats.Length != t.Params.Length && !Array.Exists(q.ParamPats, p => p.Kind == TypeKind.Expand)) continue;
            if (!dd.Types(q.ParamPats, t.Params) || (!q.Ctor && q.RetPat is { Kind: not TypeKind.Auto } rp && !dd.Unify(rp, t.Base!))) continue;
            if (dd.Finish(d.Pos) is not { } a || !Constrained(q, a)) continue;
            if (best == null || MoreSpecialized(q, best, t.Params.Length + (q.Owner != null && !q.Static && !q.Ctor ? 1 : 0))) (best, args) = (q, a);
        }
        return best;
    }
}
