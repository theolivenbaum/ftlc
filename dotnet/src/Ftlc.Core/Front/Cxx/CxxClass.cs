using Ftlc.Support;

namespace Ftlc.Front;

// Classes: definitions, members, layout. What the compiler adds to them is in CxxSpecial.cs.
public sealed partial class Parser
{
    private byte _access;               // of the members being declared

    /// <summary>class, struct or union in a declaration's specifiers: a definition, a declaration, or a use.</summary>
    private CType ClassSpecifier(bool union, bool isClass, ref XSpec s, out bool defines)
    {
        defines = false;
        bool used = _i > 0 && (_t[_i - 1].Kind == Tok.Assign || _t[_i - 1].Kind == Tok.Ident && _t[_i - 1].Sym == (int)Kw.New);      // using S = struct s; declares no class
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        while (XKw == Kw.Alignas)
        {
            Advance();
            Expect(Tok.LParen);
            foreach (int n in ListOf(Tok.RParen, () => XStartsType() ? Aligned(TypeId()) : (int)XConstInt())) a.Align = Math.Max(a.Align, n);
            Attributes(ref a);
        }
        int pos = P, name = 0;
        Scope home = _scope;
        while (home.Kind is ScopeKind.Template or ScopeKind.Params) home = home.Parent!;
        CType? t = null;
        if (IsName || K == Tok.ColonColon)
        {
            if (IsName && Peek() is not (Tok.ColonColon or Tok.Lt))
            {
                name = _t[_i].Sym;
                Advance();
                bool body = K is Tok.LBrace or Tok.Colon || (IsWord("final") && Peek() is Tok.LBrace or Tok.Colon);
                if (body) Displace(home, name);
                Sym? here = home.Find(name);
                CType? had = here == null ? null : here.Kind is SK.Tag or SK.Type ? here.Ty : here.Tag;
                if (had != null && IsClass(had) && (Info(had).Name == name || !body)) t = had;
                else if (!body && (K != Tok.Semi || s.Friend || used))
                {
                    // Mentioned: the one that is visible, else a new one of the nearest namespace.
                    if (Find(name, true) is { } y && (y.Tag ?? (y.Kind is SK.Type or SK.Tag ? y.Ty : null)) is { } f && f.Kind is TypeKind.Struct or TypeKind.TParam) { defines = false; return f; }
                    if (Find(name) is { Kind: SK.Template, T: { Kind: TK.Class } ct }) return DeclaredCtad(ref s, ct);
                    home = home.Space;
                    if (home.Find(name) is { } z && (z.Tag ?? z.Ty) is { } zt && IsClass(zt)) return zt;
                }
            }
            else
            {
                NameRef r = ReadName(true, declarator: true);
                if (r.Ty == null) throw Err(pos, $"'{_names.Name(r.Name)}' does not name a class");
                t = r.Ty;
                name = r.Name;
                if (!IsClass(t)) return t;
            }
        }
        if (IsWord("final") && Peek() is Tok.LBrace or Tok.Colon) { Advance(); a.Final = true; }
        if (t == null)
        {
            t = NewClass(name, home, union);
            ClassInfo x = Info(t);
            x.Local = home.Kind == ScopeKind.Block;
            x.Outer = home.Kind == ScopeKind.Class ? home.Cls : null;
            x.LambdaIn = _fn;
            if (name != 0)
            {
                Sym y = Name(home, name, t);
                if (s.Friend) y.Hidden = false;
                x.Scope.Put(name, new Sym { Kind = SK.Type, Ty = t, User = true });
            }
        }
        if (K is not (Tok.LBrace or Tok.Colon)) return t;
        ClassInfo ci = Info(t);
        if (ci.Laid || ci.Completing) throw Err(pos, $"redefinition of '{TypeText(t)}'");
        t.Struct!.IsUnion = ci.Union = union;
        ci.Final = a.Final;
        defines = true;
        if (!_pat && name != 0 && _fn == null && !s.Typedef && (_lib && _scope.Kind == ScopeKind.Namespace || _scope.Kind == ScopeKind.Class && Instantiated(_scope.Cls!)))
        {
            // The library's classes, and those in an instance of a template, are read when something needs more than their name.
            int k = _i;
            while (_t[k].Kind != Tok.LBrace) k = _t[k].Kind == Tok.Lt ? SkipAngles(k) : _t[k].Kind == Tok.LParen ? Matching(k) + 1 : k + 1;
            k = Matching(k) + 1;
            if (_t[k].Kind == Tok.Semi)
            {
                (ci.Body, ci.ArgScope, ci.PrivateFirst, ci.LazyAttrs) = (Here, _scope, isClass, a);
                _i = k;
                return t;
            }
        }
        Scope outer = _scope;
        if (ci.Scope.Parent is { Kind: ScopeKind.Namespace or ScopeKind.Class } inside) _scope = inside;     // struct N::A : B
        DefineClass(t, isClass, a);
        _scope = outer;
        return t;
    }

    /// <summary>A class template's instance, or a class in one.</summary>
    private static bool Instantiated(CType? c)
    {
        for (; c != null; c = Info(c).Outer) if (Info(c).Tmpl != null) return true;
        return false;
    }

    private CType DeclaredCtad(ref XSpec s, Template t) { s.Ctad = t; s.Auto = true; return new CType(TypeKind.Auto) { X = new CxxType { Tmpl = t } }; }

    /// <summary>Whether a class has all its members: a template's instance gets them now.</summary>
    private void Complete(CType t, bool soft = false)
    {
        while (t.Kind == TypeKind.Array) t = t.Base!;
        if (t.Kind != TypeKind.Struct) return;
        ClassInfo x = Info(t);
        if (x.Laid && x.FromC && x.Dtor == null) DeclareSpecials(x.Ty);     // a struct of the C runtime
        if (x.Completing) _soon++;
        if (x.Laid || x.Completing) return;
        if (x.Broken != null) throw x.Broken;
        t = x.Ty;
        if (x.Tmpl != null && !x.Explicit)
        {
            if (x.Spec == null) { if (x.Tmpl.Lib) x.Tmpl.Scope.Space.Lazy?.LoadAll(this, x.Tmpl.Scope.Space, x.Tmpl.Name);
                if (x.Laid || x.Completing) return;
                if (x.Explicit) { Complete(t, soft); return; }
                 SelectSpec(t);
                if (!x.Body.Has && x.Tmpl.Owner is { } owner) { BodyOutside(x, owner); if (x.Body.Has) goto Later; } }
            if (!x.Body.Has) { x.Spec = null; if (soft) return; throw Err(P, $"invalid use of incomplete type '{TypeText(t)}'"); }
            Spot p = Save();
            byte access = _access;
            int sf = _sfinae;
            if (++_nest > 900) throw Err("templates nested too deeply");
            try
            {
                GoTo(x.Body, x.ArgScope!);
                _pat = false; _noGt = false; _fn = null; _state = null; _this = null; _autoAt = -1; _unevaluated = 0; _cLinkage = false;
                if (IsWord("final")) { x.Final = true; Advance(); }
                DefineClass(t, x.PrivateFirst, x.Spec!.ClassAttrs is { } at ? new Attrs { Align = at.Align, Packed = at.Packed } : ClassAttributes(x.Spec));
            }
            catch (CompileError e) { x.Broken = e; x.Completing = false; throw; }
            finally { Restore(p); _access = access; _nest--; _sfinae = sf; }
            return;
        }
        if (x is { Tmpl: null, Body.Has: false, Outer: { } outer }) BodyOutside(x, outer);
    Later:
        if (x is { Body.Has: true, LazyAttrs: { } la })
        {
            Spot p = Save();
            byte access = _access;
            int sf = _sfinae;
            if (++_nest > 900) throw Err("templates nested too deeply");
            try
            {
                GoTo(x.Body, x.ArgScope!);
                _pat = false; _noGt = false; _fn = null; _state = null; _this = null; _autoAt = -1; _unevaluated = 0; _cLinkage = false; _runtime = false;
                x.LazyAttrs = null;
                DefineClass(t, x.PrivateFirst, la);
            }
            catch (CompileError e) { x.Broken = e; x.Completing = false; throw; }
            finally { Restore(p); _access = access; _nest--; _sfinae = sf; }
            return;
        }
        if (_lib && x.Scope?.Space is { Lazy: { } lazy } home && lazy.LoadAll(this, home, N(t.Struct!.Name)) && (x.Laid || x.Completing)) return;
        if (!soft) throw Err(P, $"invalid use of incomplete type '{TypeText(t)}'");
    }

    /// <summary>The templates that have the definitions outside of a class of its members, and its name there: 0, or a nested class's in A&lt;T&gt;.</summary>
    private static IEnumerable<(Template T, TArg[] Args, int In)> OutsideOf(ClassInfo x)
    {
        int name = 0;
        if (x.Tmpl == null) { name = x.Name; while (x.Tmpl == null) { if (x.Outer == null) yield break; x = Info(x.Outer); } }
        TArg[] args = x.SpecArgs ?? x.Args;
        if (x.Spec?.OutDefs != null) yield return (x.Spec, args, name);
        if (x.Tmpl != x.Spec && x.Tmpl.OutDefs != null) yield return (x.Tmpl, args, name);
    }

    /// <summary>
    /// template &lt;class T&gt; struct A&lt;T&gt;::B { ... }, for a B that A only declares; template &lt;class T&gt; template &lt;class U&gt; struct
    /// A&lt;T&gt;::B { ... } likewise.
    /// </summary>
    private void BodyOutside(ClassInfo x, CType outer)
    {
        foreach (var (t, args, at) in OutsideOf(Info(outer)))
            foreach (Template o in t.OutDefs!)
            {
                if (o.Name != x.Name || (o.IsExtern ? o.Depth : 0) != at) continue;
                Spot p = Save();
                try
                {
                    // The names of the definition's own parameters, in A<T>.
                    Scope names = Bind(o, args);
                    names.Parent = x.Scope.Parent;
                    GoTo(o.Decl, names);
                    if (x.Tmpl != null != IsX(Kw.Template)) continue;
                    if (x.Tmpl != null)
                    {
                        Advance();
                        TParam[] ps = TemplateHead(out _);
                        if (ps.Length != x.Tmpl.Params.Length) continue;
                        names = Bind(new Template { Name = x.Name, Params = ps, Scope = names }, x.Args);
                    }
                    if (XKw is not (Kw.Struct or Kw.Class or Kw.Union)) continue;
                    int k = _i;
                    while (_t[k].Kind is not (Tok.LBrace or Tok.Colon or Tok.Semi)) k = _t[k].Kind == Tok.Lt ? SkipAngles(k) : _t[k].Kind == Tok.LParen ? Matching(k) + 1 : k + 1;
                    if (_t[k].Kind == Tok.Semi) continue;
                    (x.Final, x.PrivateFirst, x.LazyAttrs) = (_names.Name(_t[k - 1].Sym) == "final", XKw == Kw.Class, ClassAttributes(new Template { Decl = Here }));
                    (x.Body, x.ArgScope, x.Scope.Parent) = (new Src(_t, k), names, names);
                    return;
                }
                finally { Restore(p); }
            }
    }

    /// <summary>alignas and packed on a class template.</summary>
    private Attrs ClassAttributes(Template t)
    {
        if (!t.Decl.Has || t.Decl.T![t.Decl.I + 1].Kind == Tok.Ident && t.Decl.T[t.Decl.I + 1].Sym >= (int)Kw.CxxCount) return default;
        return At(t.Decl, _scope, () =>
        {
            var a = new Attrs();
            Advance();
            while (true)
            {
                Attributes(ref a);
                if (XKw != Kw.Alignas) return a;
                Advance();
                Expect(Tok.LParen);
                foreach (int n in ListOf(Tok.RParen, () => XStartsType() ? Aligned(TypeId()) : (int)XConstInt())) a.Align = Math.Max(a.Align, n);
            }
        });
    }

    /// <summary>At ':' or '{': the bases and members.</summary>
    private void DefineClass(CType cls, bool isClass, Attrs attrs)
    {
        ClassInfo x = Info(cls);
        x.Completing = true;
        x.Pos = P;
        Scope outer = _scope;
        byte access = _access;
        bool nogt = _noGt, linkage = _cLinkage;
        int autos = _autoAt;
        _autoAt = -1;
        _noGt = false;
        _cLinkage = false;
        // Names of bases are looked up from inside, too: a template's own name.
        if (Accept(Tok.Colon)) do BaseClause(x, isClass); while (Accept(Tok.Comma));
        if (x.Bases.Count > 0) x.Aggregate = !x.Bases.Exists(b => b.Access != 0 || b.Virtual || Info(b.Ty).VBases.Count > 0);
        _scope = x.Scope;
        _access = (byte)(isClass ? 2 : 0);
        Expect(Tok.LBrace);
        int first = _i;
        var aligns = new List<(int Align, bool Packed)>();
        while (K != Tok.RBrace)
        {
            if (K == Tok.Eof) throw Err("expected '}' at the end of a class");
            if (XKw is Kw.Public or Kw.Private or Kw.Protected && Peek() == Tok.Colon)
            {
                _access = XKw switch { Kw.Public => 0, Kw.Protected => 1, _ => 2 };
                Advance(); Advance();
                continue;
            }
            if (_lib && x.Args.Length > 0) LibMember(cls, x, aligns);
            else MemberDecl(cls, x, aligns);
        }
        Advance();
        Attributes(ref attrs);
        LayoutClass(cls, x, aligns, attrs);
        x.Laid = true;
        x.Completing = false;
        cls.Struct!.Complete = true;
        DeclareSpecials(cls);
        if (_warn && attrs.NoDiscard != null) _noDiscard.Add(cls.Struct);
        if (_warn && attrs.Deprecated != null) _deprecated[cls.Struct] = attrs.Deprecated;
        if (_warn && x.Tmpl == null) ClassWarnings(cls, x, first);
        _scope = outer;
        _access = access;
        _noGt = nogt;
        _cLinkage = linkage;
        _autoAt = autos;
    }

    /// <summary>Functions that are read even when nothing uses them: friends that a class defines, and lambdas; not members, as in the original.</summary>
    private readonly List<Func> _checkLater = [];

    private CType? _based;      // the class whose bases are being read: its name stands for it there already

    private void BaseClause(ClassInfo x, bool isClass)
    {
        int start = _i, end = _i;
        while (_t[end].Kind is not (Tok.Comma or Tok.LBrace)) end = _t[end].Kind == Tok.Lt ? SkipAngles(end) : _t[end].Kind == Tok.LParen ? Matching(end) + 1 : end + 1;
        if (_t[end - 1].Kind == Tok.Ellipsis && PacksIn(start, end - 1) is { } packs)
        {
            Expand(packs, () => { _i = start; One(); });
            _i = end - 1;
            Advance();
            return;
        }
        One();
        void One()
        {
            var a = new Attrs();
            Attributes(ref a);
            bool virt = false;
            byte access = (byte)(isClass ? 2 : 0);
            while (true)
            {
                if (AcceptX(Kw.Virtual)) virt = true;
                else if (AcceptX(Kw.Public)) access = 0;
                else if (AcceptX(Kw.Protected)) access = 1;
                else if (AcceptX(Kw.Private)) access = 2;
                else break;
            }
            int pos = P;
            CType? based = _based;
            _based = x.Ty;
            NameRef r;
            try { r = ReadName(true, IsX(Kw.Typename) && AcceptX(Kw.Typename)); }
            finally { _based = based; }
            if (r.Ty == null || !IsClass(r.Ty)) throw Err(pos, $"base type '{(r.Ty != null ? TypeText(r.Ty) : _names.Name(r.Name))}' is not a class");
            CType b = Info(r.Ty).Ty;
            Complete(b);
            if (!Info(b).Laid) throw Err(pos, $"invalid use of incomplete type '{TypeText(b)}'");
            if (Info(b).Final) throw Err(pos, $"cannot derive from 'final' base '{TypeText(b)}'");
            if (x.Bases.Exists(o => o.Ty.Struct == b.Struct)) throw Err(pos, $"duplicate base type '{TypeText(b)}'");
            bool dep = false;
            if (!_lib) for (int k = start; k < _i && !dep; k++) dep = _t[k].Kind == Tok.Ident && _t[k].Sym >= (int)Kw.CxxCount && Bound(_t[k].Sym);
            x.Bases.Add(new BaseInfo { Ty = b, Virtual = virt, Access = access, Dependent = dep });
        }
    }

    // ---- members ----

    /// <summary>A member of the library's own templates whose types make no sense where its constraint does not hold is left out.</summary>
    private void LibMember(CType cls, ClassInfo x, List<(int, bool)> aligns)
    {
        int start = _i, declStart = _declStart;
        Scope at = _scope;
        try { MemberDecl(cls, x, aligns); }
        catch (CompileError e) when (!e.Fatal && Constraining(start))
        {
            _i = start;
            _scope = at;
            _declStart = declStart;
            SkipMember();
        }
    }

    private bool Constraining(int i)
    {
        for (; _t[i].Kind is not (Tok.Semi or Tok.LBrace or Tok.RBrace); i++) if (KwAt(i) == Kw.Requires) return KwAt(i - 1) != Kw.Requires;
        return false;
    }

    private void MemberDecl(CType cls, ClassInfo x, List<(int, bool)> aligns)
    {
        if (Accept(Tok.Semi)) return;
        switch (XKw)
        {
            case Kw.StaticAssert: XStaticAssert(); return;
            case Kw.Using: UsingDecl(); return;
            case Kw.Template: TemplateDecl(); return;
            case Kw.Extension: Advance(); return;
        }
        if (_lib && Peek() == Tok.Ellipsis && _t[_i + 2].Kind == Tok.Ident && _t[_i + 3].Kind == Tok.Semi) { MemberPack(cls, x, aligns); return; }
        Scope at = _scope;
        int declStart = _declStart;
        _declStart = _i;
        XSpec s = XSpecifiers(member: true);
        if (s.Friend && K == Tok.Semi)
        {
            Advance();
            if (IsClass(s.Ty)) (x.Friends ??= []).Add(s.Ty.Struct!);
            else if (s.Ctad != null) (x.Friends ??= []).Add(s.Ctad);
            _declStart = declStart;
            return;
        }
        if (Accept(Tok.Semi))
        {
            _declStart = declStart;
            if (s.Defines && IsClass(s.Ty) && Info(s.Ty).Name == 0) Anonymous(cls, x, s.Ty, aligns);
            return;
        }
        while (true)
        {
            var d = new XDecl { A = s.A };
            if (K == Tok.Colon)
            {
                // An unnamed bit-field.
                Advance();
                long w = XConstInt();
                cls.Struct!.Fields.Add(new Field { Ty = s.Ty, BitWidth = w == 0 ? -1 : (int)w });
                aligns.Add((0, false));
            }
            else
            {
                if (IsAbbreviated(s)) { AbbreviatedTemplate(s, at); _scope = at; _declStart = declStart; return; }
                CType t = XDeclarator(s.Ty, d);
                Attributes(ref d.A);
                t = Attributed(t, ref d.A, d.Pos);
                if (IsKw(Kw.Asm)) { Advance(); SkipBalanced(); }
                if (ContractMode != 0) ContractRules(d, t, s.Typedef);
                if (s.Typedef) { _scope = at; Typedef(d.Name, d.A.Align != 0 ? t.WithAlign(d.A.Align) : t, d.Pos); }
                else if (t.Kind == TypeKind.Func)
                {
                    if (d.Params == null) { d.Params = [.. t.Params.Select(p => new XParam { Ty = p, Pos = d.Pos })]; d.ParamScope = new Scope(ScopeKind.Params, _scope); d.ThisQ = t.X?.FnQ ?? 0; d.ThisRef = t.X?.FnRef ?? 0; d.NoThrow = t.X?.NoThrow ?? false; }
                    Func f = DeclareFn(s, d, t, at, false);
                    FuncInfo fx = f.X!;
                    while (IsName)
                    {
                        if (IsWord("override")) { fx.Override = true; Advance(); }
                        else if (IsWord("final")) { fx.Final = true; Advance(); }
                        else break;
                    }
                    Attributes(ref d.A);
                    if (!s.Friend) CheckOverride(cls, f, d.Pos);
                    fx.InClass = true;
                    bool body = FunctionTail(f, d, false);
                    if (body && !s.Friend) x.Bodies.Add(f);
                    if (body && s.Friend && !_lib && !InTemplate(at)) _checkLater.Add(f);
                    _scope = at;
                    if (body) { _declStart = declStart; return; }
                }
                else if (s.Static || (s.Constexpr && false)) StaticMember(cls, s, d, t);
                else if (s.Friend) throw Err(d.Pos, "a friend must be a function or a class");
                else FieldDecl(cls, x, s, d, t, aligns);
            }
            _scope = at;
            if (Accept(Tok.Comma)) continue;
            Expect(Tok.Semi);
            _declStart = declStart;
            return;
        }
    }

    /// <summary>Ts... name; which the library writes for a member of each type.</summary>
    private void MemberPack(CType cls, ClassInfo x, List<(int, bool)> aligns)
    {
        if (Find(_t[_i].Sym) is not { Kind: SK.Pack, Elems: { } types }) throw Err("expected a parameter pack");
        int name = _t[_i + 2].Sym, pos = _t[_i + 2].Pos;
        _i += 2;
        Advance();
        var l = new List<Sym>();
        foreach (TArg a in types)
        {
            FieldDecl(cls, x, new XSpec { Ty = a.Ty! }, new XDecl { Name = name, Pos = pos }, a.Ty!, aligns);
            l.Add(x.Scope.Find(name)!);
            x.Scope.Map!.Remove(name);
        }
        x.Scope.Put(name, new Sym { Kind = SK.Pack, SElems = [.. l], User = true, Name = name });
        Expect(Tok.Semi);
    }

    private void FieldDecl(CType cls, ClassInfo x, in XSpec s, XDecl d, CType t, List<(int, bool)> aligns)
    {
        if (d.Name == 0) throw Err(d.Pos, "expected a member's name");
        if (t.Kind == TypeKind.Auto || HasAuto(t)) throw Err(d.Pos, "non-static data member declared with placeholder 'auto'");
        if (t.Kind == TypeKind.Void) throw Err(d.Pos, $"field '{_names.Name(d.Name)}' has incomplete type 'void'");
        if (x.Scope.Find(d.Name) is { Kind: SK.Field or SK.Func or SK.Var }) throw Err(d.Pos, $"redeclaration of '{TypeText(cls)}::{_names.Name(d.Name)}'");
        var f = new Field { Name = d.Name, Ty = t, X = new FieldInfo { Access = _access, Mutable = s.Mutable, Pos = d.Pos, NoUnique = d.A.NoUnique } };
        if (Accept(Tok.Colon))
        {
            long w = XConstInt();
            if (!t.IsInteger || w <= 0) throw Err(d.Pos, "an invalid bit-field");
            f.BitWidth = (int)Math.Min(w, t.Size * 8);
            if (w > t.Size * 8) f.X!.Wide = w;
        }
        if (K is Tok.Assign or Tok.LBrace)
        {
            f.X.Init = Here;
            if (K == Tok.Assign) Advance();
            if (t.Kind == TypeKind.Array && t.Count < 0) throw Err(d.Pos, "an array member needs its size");
            _i = ElementEnd(_i, true);
        }
        CType e = t;
        while (e.Kind == TypeKind.Array) e = e.Base!;
        if (IsClass(e)) { Complete(e); if (!Info(e).Laid) throw Err(d.Pos, $"field '{_names.Name(d.Name)}' has incomplete type '{TypeText(e)}'"); if (Info(e).Abstract) throw Err(d.Pos, $"a member of the abstract type '{TypeText(e)}'"); }
        cls.Struct!.Fields.Add(f);
        aligns.Add((d.A.Align, d.A.Packed));
        x.Scope.Put(d.Name, new Sym { Kind = SK.Field, Fld = f, InClass = cls, Access = _access, User = true });
        if (_access != 0) x.Aggregate = false;
    }

    /// <summary>An anonymous union's members are the class's.</summary>
    private void Anonymous(CType cls, ClassInfo x, CType a, List<(int, bool)> aligns)
    {
        var f = new Field { Ty = a, X = new FieldInfo { Access = _access } };
        cls.Struct!.Fields.Add(f);
        aligns.Add((0, false));
        foreach (var (name, y) in Info(a).Scope.Map ?? [])
        {
            if (y.Kind != SK.Field) continue;
            x.Scope.Put(name, new Sym { Kind = SK.Field, Fld = y.Fld, InClass = y.InClass, Access = _access, User = true });
            (x.AnonNames ??= []).Add((name, f, a));
        }
    }

    private void StaticMember(CType cls, in XSpec s, XDecl d, CType t)
    {
        ClassInfo x = Info(cls);
        if (x.Scope.Find(d.Name) != null) throw Err(d.Pos, $"redeclaration of '{TypeText(cls)}::{_names.Name(d.Name)}'");
        if (s.Constexpr && t.Kind != TypeKind.Auto) t = AddQ(t, Quals.Const);
        var v = new Var { Name = _names.Name(d.Name), Ty = t, Pos = d.Pos, Global = true, Tls = s.Tls, Align = d.A.Align, X = new VarInfo { Cls = cls, Inline = s.Inline || s.Constexpr, Constexpr = s.Constexpr } };
        v.Static = x.Tmpl != null || x.Local || _lib;
        _prog.Globals.Add(v);
        x.Scope.Put(d.Name, new Sym { Kind = SK.Var, V = v, Access = _access, User = true });
        if (K is Tok.Assign or Tok.LBrace)
        {
            v.X.Init = Here;
            v.X.Scope = _scope;
            v.X.LazyInit = true;
            v.X.CtadOf = s.Ctad;
            if (K == Tok.Assign) Advance();
            _i = ElementEnd(_i, true);
        }
        else if (v.X.Inline) { v.X.Scope = _scope; v.X.LazyInit = true; }
        if (v.X.Inline || (x.Tmpl != null)) v.Defined = v.X.Inline;
    }

    /// <summary>A member function: declared in its class, found by its name.</summary>
    private Func Method(in XSpec s, XDecl d, CType t)
    {
        CType cls = _scopeClass(d);
        ClassInfo x = Info(cls);
        string n = _names.Name(d.Name);
        bool ctor = s.NoType && d.Id?.ConvTy == null && d.Name == x.Name && d.Id is not { Dtor: true }, dtor = d.Id is { Dtor: true }, conv = d.Id is { Dtor: false, ConvTy: not null };
        if (s.NoType && !ctor && !dtor && !conv) throw Err(d.Pos, $"ISO C++ forbids declaration of '{n}' with no type");
        if (ctor || dtor) t = FnType(CType.Void, t.Params, t.Variadic, 0, 0, t.X?.NoThrow ?? false);
        if (conv) t = FnType(d.Id!.ConvTy!, t.Params, false, d.ThisQ, d.ThisRef, t.X?.NoThrow ?? false);
        List<Func>? same = ctor ? x.Ctors : conv ? x.Convs : dtor ? null : x.Scope.Find(d.Name) is { Kind: SK.Func } y0 ? y0.Fns : null;
        if (!ctor && !conv && !dtor && x.Scope.Find(d.Name) is { Kind: not (SK.Func or SK.Tag or SK.Type) }) throw Err(d.Pos, $"'{n}' conflicts with a previous declaration");
        bool isStatic = s.Static || n is "operator new" or "operator delete" or "operator new[]" or "operator delete[]";
        if (same != null)
            foreach (Func o in same)
                if (o.X!.Cls == cls && SameSig(o.Ty, t, conv) && o.X.Synth != Synth.InheritCtor && SameReq(o, d) && o.X.Xobj == d.Params is [{ This: true }, ..]) throw Err(d.Pos, $"'{Pretty(o)}' cannot be overloaded");
        Func f = NewFn(d.Name, t, d.Pos, s, _scope, cls);
        FuncInfo x2 = f.X!;
        (x2.Ctor, x2.Dtor, x2.Conv, x2.Static, x2.Virtual) = (ctor, dtor, conv, isStatic, s.Virtual);
        x2.Consteval = s.Consteval;
        f.Static = x.Tmpl != null || _lib || x.Local;
        Finish(f, d);
        if (ctor)
        {
            // Constructors taken over from a base give way to the class's own.
            x.Ctors.RemoveAll(o => o.X!.Synth == Synth.InheritCtor && SameSig(o.Ty, t));
            x.Ctors.Add(f);
            x.UserCtor = true;
            if (_access != 0) { }
            x.Aggregate = false;
            if (t.Params.Length >= 1 && NoRef(t.Params[0]).Struct == cls.Struct && cls.Struct != null && (t.Params.Length == 1 || d.Params!.Skip(1).All(p => p.Default.Has)))
            {
                if (t.Params[0].Kind == TypeKind.Ref) x.UserCopy = true;
                else if (t.Params[0].Kind == TypeKind.RRef) x.UserMove = true;
                else throw Err(d.Pos, $"invalid constructor; you probably meant '{TypeText(cls)} (const {TypeText(cls)}&)'");
            }
        }
        else if (dtor)
        {
            // Of several the one whose constraints hold.
            if (x2.ReqAt.Has && !ReqOk(f)) { if (x.Dtor == null) x.Dtor = f; return f; }
            if (x.Dtor != null && (x2.ReqAt.Has || x.Dtor.X!.ReqAt.Has)) { if (!x2.ReqAt.Has && x.Dtor.X!.ReqAt.Has && x.Dtor.X.ReqOk) return f; }
            else if (x.Dtor != null) throw Err(d.Pos, $"'{Pretty(x.Dtor)}' cannot be overloaded");
            x.Dtor = f;
            x.UserDtor = true;
            if (!x2.NoexceptAt.Has) x2.NoThrowKnown = false;     // as its members' and bases'
        }
        else if (conv) { x.Convs.Add(f); }
        else
        {
            Sym? y = x.Scope.Find(d.Name);
            if (y is not { Kind: SK.Func }) y = x.Scope.Put(d.Name, new Sym { Kind = SK.Func, Tag = y?.Ty, User = true });
            (y.Fns ??= []).RemoveAll(o => o.X!.Cls != cls && SameSig(o.Ty, t, false));      // hides one that 'using' brought
            y.Fns.Add(f);
            if (n == "operator=" && f.Ty.Params.Length == 1 && NoRef(f.Ty.Params[0]).Struct == cls.Struct) { if (f.Ty.Params[0].Kind == TypeKind.RRef) x.UserMoveAssign = true; else x.UserCopyAssign = true; }
        }
        if (x2.Virtual) { x.Polymorphic = true; x.Aggregate = false; }
        return f;
    }

    private CType _scopeClass(XDecl d)
    {
        for (Scope? s = _scope; s != null; s = s.Parent) if (s.Kind == ScopeKind.Class) return s.Cls!;
        throw Err(d.Pos, "expected a class");
    }

    /// <summary>A virtual function of a base with the same signature.</summary>
    private Func? Overridden(CType cls, Func f)
    {
        foreach (BaseInfo b in Info(cls).Bases)
        {
            ClassInfo y = Info(b.Ty);
            if (!y.Polymorphic) continue;
            if (f.X!.Dtor) { if (y.Dtor is { X.Virtual: true } bd) return bd; }
            else if (f.X.Conv) { foreach (Func g in y.Convs) if (g.X!.Virtual && SameSig(g.Ty, f.Ty)) return g; }
            else if (y.Scope.Find(f.X.Name) is { Kind: SK.Func, Fns: { } l })
                foreach (Func g in l) if (g.X!.Virtual && g.X.Cls!.Struct == b.Ty.Struct && SameSig(g.Ty, f.Ty, false)) return g;
            if (Overridden(b.Ty, f) is { } deep) return deep;
        }
        return null;
    }

    private void CheckOverride(CType cls, Func f, int pos)
    {
        FuncInfo x = f.X!;
        if (x.Cls == null) return;
        Func? o = x.Static || x.Ctor ? null : Overridden(cls, f);
        if (o != null)
        {
            if (o.X!.Final) throw Err(pos, $"virtual function '{Pretty(f)}' overriding final function");
            x.Virtual = true;
            ClassInfo c = Info(cls);
            c.Polymorphic = true;
            c.Aggregate = false;
            if (o.X.Consteval != x.Consteval) throw Err(pos, $"'consteval' does not match in '{Pretty(f)}'");
        }
        else if (x.Override) throw Err(pos, $"'{Pretty(f)}' marked 'override', but does not override");
        if (x.Final && !x.Virtual) throw Err(pos, $"'{Pretty(f)}' marked 'final', but is not virtual");
    }

    private Func FriendFunction(in XSpec s, XDecl d, CType t, Scope at)
    {
        Scope own = at;
        while (own.Kind != ScopeKind.Class) own = own.Parent ?? throw Err(d.Pos, "expected a class");
        ClassInfo x = Info(own.Cls!);
        if (d.Id is { In: { Kind: ScopeKind.Class } h })
        {
            // A member of another class.
            foreach (Func m in d.Id.S?.Fns ?? [.. Info(h.Cls!).Ctors]) if (SameSig(m.Ty, t, false)) { (x.Friends ??= []).Add(m); return m; }
            if (d.Id.Dtor && Info(h.Cls!).Dtor is { } dt) { (x.Friends ??= []).Add(dt); return dt; }
            throw Err(d.Pos, $"no declaration matches '{TypeText(h.Cls!)}::{_names.Name(d.Name)}'");
        }
        Scope ns = d.Id?.In ?? at.Space;
        if (d.Id?.Args != null)
        {
            // friend void f<>(A&): an instance of a template.
            foreach (Template q in ns.Find(d.Name)?.Tmpls ?? []) (x.Friends ??= []).Add(q);
            return new Func { Name = _names.Name(d.Name), Ty = t, X = new FuncInfo { Scope = _scope, Name = d.Name } };
        }
        // One defined here is nobody else's; others can be declared around the class.
        if (K is not (Tok.LBrace or Tok.Assign)) ns.Lazy?.Load(this, ns, d.Name);
        if (ns.Find(d.Name)?.Fns is { } fns)
            foreach (Func o in fns) if (SameSig(o.Ty, t, false) && SameReq(o, d)) { MoreDefaults(o, d); (x.Friends ??= []).Add(o); return o; }
        foreach (Func o in _hiddenFriends.GetValueOrDefault((ns, d.Name)) ?? [])
            if (SameSig(o.Ty, t, false) && (o.X!.Scope == _scope || K is not (Tok.LBrace or Tok.Assign) || !WillHaveBody(o))) { (x.Friends ??= []).Add(o); return o; }
        // Declared for argument-dependent lookup only, until the namespace declares it too.
        Func f = NewFn(d.Name, t, d.Pos, s, _scope, null);
        f.X!.Friend = true;
        f.Inline = true;
        Finish(f, d);
        f.X.CLinkage = _cLinkage;
        f.Static = x.Tmpl != null || _lib;
        (x.Friends ??= []).Add(f);
        if (!_hiddenFriends.TryGetValue((ns, d.Name), out var l)) _hiddenFriends[(ns, d.Name)] = l = [];
        l.Add(f);
        return f;
    }

    private readonly Dictionary<(Scope, int), List<Func>> _hiddenFriends = [];

    private void UsingMember(NameRef r, int pos)
    {
        CType cls = _scope.Cls!;
        ClassInfo x = Info(cls);
        CType? from = r.In?.Cls;
        if (from == null)
        {
            if (r.Ty != null) { x.Scope.Put(r.Name, new Sym { Kind = SK.Type, Ty = r.Ty, User = true, Access = _access }); return; }
            throw Err(pos, "a using-declaration in a class must name a base's member");
        }
        if (r.Name == Info(from).Name && r.ConvTy == null && !r.Dtor)
        {
            // using Base::Base
            foreach (Func f in Info(from).Ctors)
            {
                FuncInfo y = f.X!;
                CType[] ps = f.Ty.Params;
                if (ps.Length > 0 && NoRef(ps[0]).Struct == from.Struct && ps[0].Struct == null && (ps.Length == 1 || HasDefaultAt(f, 1))) continue;
                if (x.Ctors.Exists(o => SameSig(o.Ty, f.Ty))) continue;
                x.Ctors.Add(InheritCtor(cls, f));
            }
            foreach (Template m in Info(from).CtorTmpls)
            {
                var t = new Template
                {
                    Kind = TK.Func, Name = x.Name, Pos = m.Pos, Scope = m.Scope, Params = m.Params, HeadReq = m.HeadReq, Decl = m.Decl, Body = m.Body, Owner = cls, Ctor = true, Lib = m.Lib, User = m.User,
                    Access = m.Access, ParamPats = m.ParamPats, Variadic = m.Variadic, PackLast = m.PackLast, TrailReq = m.TrailReq, MinArgs = m.MinArgs, HasDefault = m.HasDefault, Proto = m.Proto, InheritedFrom = m, InheritOf = from,
                };
                x.CtorTmpls.Add(t);
            }
            x.Aggregate = false;
            return;
        }
        if (r.S == null) { if (r.ConvTy != null) return; throw Err(pos, $"'{TypeText(from)}' has no member '{_names.Name(r.Name)}'"); }
        Sym s = r.S;
        if (s.Kind == SK.Func)
        {
            Sym? y = x.Scope.Find(r.Name);
            if (y is not { Kind: SK.Func }) y = x.Scope.Put(r.Name, new Sym { Kind = SK.Func, User = true, Using = true });
            foreach (Func f in s.Fns ?? []) if (!(y.Fns ??= []).Exists(o => o == f || (SameSig(o.Ty, f.Ty, false) && !(o.X!.ReqAt.Has || f.X!.ReqAt.Has)))) { y.Fns.Add(f); if (_access < f.X!.Access) (x.Opened ??= []).Add(f); }
            foreach (Template t in s.Tmpls ?? []) if (!(y.Tmpls ??= []).Exists(o => o == t || (o.Owner?.Struct == x.Ty.Struct && SameHidden(o, t)))) { y.Tmpls.Add(t); if (_access < t.Access) (x.Opened ??= []).Add(t); }
            return;
        }
        x.Scope.Put(r.Name, new Sym { Kind = s.Kind, V = s.V, Ty = s.Ty, Val = s.Val, T = s.T, Fld = s.Fld, InClass = s.InClass ?? from, Access = _access, User = true, Using = true });
    }

    private Func InheritCtor(CType cls, Func from)
    {
        var f = new Func
        {
            Name = _names.Name(Info(cls).Name), Ty = from.Ty, Pos = from.Pos, Inline = true, Static = true,
            X = new FuncInfo { Name = Info(cls).Name, Scope = Info(cls).Scope, Cls = cls, Ctor = true, Synth = Synth.InheritCtor, Of = from, Constexpr = from.X!.Constexpr, Explicit = from.X.Explicit, ExplicitAt = from.X.ExplicitAt, Access = from.X.Access,
                Defaults = from.X.Defaults, DefaultScope = from.X.DefaultScope ?? from.X.ParamScope ?? from.X.Scope, ReqAt = from.X.ReqAt, ParamScope = from.X.ParamScope, Deleted = from.X.Deleted },
        };
        f.Ty = FnType(CType.Void, from.Ty.Params, from.Ty.Variadic);
        f.X.This = new Var { Name = "this", Ty = Info(cls).Ty.Ptr, Pos = f.Pos, X = new VarInfo { Owner = f } };
        f.Params = [f.X.This, .. from.Ty.Params.Select(p => new Var { Name = "", Ty = p, Pos = f.Pos, X = new VarInfo { Owner = f } })];
        f.X.Make = SynthBody;
        _prog.Funcs.Add(f);
        return f;
    }

    private Func InheritedCtor(Template t, TArg[] args)
    {
        Func g = InstFunc(t.InheritedFrom!, args, t.Pos);
        Func f = InheritCtor(t.Owner!, g);
        f.X!.Tmpl = t;
        f.X.Args = args;
        t.Insts[args] = f;
        return f;
    }

    /// <summary>A member defined outside its class: void C::f() ...</summary>
    /// <summary>The namespace that has the declaration which 'N::name' declares again: N, or one of its inline namespaces.</summary>
    private Scope? HomeOf(Scope ns, int name, Func<Sym, bool> has)
    {
        if (ns.InlineKids == null) return ns;
        ns.Lazy?.Load(this, ns, name);
        if (ns.Find(name) is { } y && has(y)) return ns;
        foreach (Scope k in ns.InlineKids) if (HomeOf(k, name, has) is { } h && (h != k || h.Find(name) is { } z && has(z))) return h;
        return null;
    }

    private Func OutOfClass(in XSpec s, XDecl d, CType t, Scope home)
    {
        if (home.Kind != ScopeKind.Class)
        {
            if (d.Id!.Args != null || _specializing) return SpecializeFunction(s, d, t, home);
            return DeclareIn(HomeOf(home, d.Name, y => y.Fns?.Exists(f => SameSig(f.Ty, t, false) && SameReq(f, d)) == true) ?? home, s, d, t, null);
        }
        CType cls = home.Cls!;
        ClassInfo x = Info(cls);
        NameRef id = d.Id!;
        if (id.Args != null || (_specializing && Info(cls).Args.Length > 0 && x.Explicit == false && !x.Laid)) { }
        List<Func> l;
        if (id.Dtor) l = x.Dtor != null ? [x.Dtor] : [];
        else if (id.ConvTy != null) { l = x.Convs; t = FnType(id.ConvTy, t.Params, false, d.ThisQ, d.ThisRef); }
        else if (id.Name == x.Name && s.NoType) l = x.Ctors;
        else l = x.Scope.Find(id.Name)?.Fns ?? [];
        if (_specializing && l.Count > 1) l = [.. l.Where(f => !f.X!.ReqAt.Has || ReqOk(f)).OrderByDescending(f => l.Count(g => g != f && MoreConstrainedFn(f, g)))];
        foreach (Func f in l)
        {
            if (f.X!.Synth == Synth.InheritCtor || f.X.Cls != cls) continue;
            if (!SameSig(f.Ty, t, id.ConvTy != null) && !id.Dtor) continue;
            if (f.X.ReqAt.Has && d.ReqAt.Has && !SameReq(f, d)) continue;
            if (_specializing && f.X.Body.Has) f.X.Body = default;      // the member of one instance of a template
            Redeclare(f, s, d);
            if (f.X.AutoRet) f.X.Scope = _scope;
            if (d.Params!.Count > 0 || f.Params.Count > 0) { }
            f.X.InClass = false;
            return f;
        }
        if (_specializing || id.Args != null) return SpecializeFunction(s, d, t, home);
        throw Err(d.Pos, $"no declaration matches '{TypeText(cls)}::{_names.Name(d.Name)}({string.Join(", ", t.Params.Select(TypeText))})'");
    }

    // ---- layout ----

    private void LayoutClass(CType cls, ClassInfo x, List<(int Align, bool Packed)> aligns, Attrs a)
    {
        StructDef d = cls.Struct!;
        // Virtual functions first: they decide whether there is a table.
        BaseInfo? primary = null;
        foreach (BaseInfo b in x.Bases)
        {
            ClassInfo y = Info(b.Ty);
            if (y.Polymorphic) { x.Polymorphic = true; if (!b.Virtual && y.HasVptr) primary ??= b; }
            foreach (BaseInfo v in y.VBases) if (!x.VBases.Exists(o => o.Ty.Struct == v.Ty.Struct)) x.VBases.Add(new BaseInfo { Ty = v.Ty, Virtual = true });
            if (b.Virtual && !x.VBases.Exists(o => o.Ty.Struct == b.Ty.Struct)) x.VBases.Add(new BaseInfo { Ty = b.Ty, Virtual = true });
        }
        long size = 0;
        int align = 1;
        var empties = new HashSet<(StructDef, long)>();
        bool packedAll = a.Packed;
        int pack = _lib ? 0 : _pack;
        if (x.Polymorphic && primary == null)
        {
            x.Vptr = new Field { Ty = CType.Void.Ptr, X = new FieldInfo { IsVptr = true } };
            size = 8;
            align = 8;
        }
        x.HasVptr = x.Polymorphic;
        x.Primary = primary;
        bool empty = !x.Polymorphic && x.VBases.Count == 0;
        void Base(BaseInfo b)
        {
            ClassInfo y = Info(b.Ty);
            if (y.Empty)
            {
                long at = 0;
                if (Clashes(b.Ty, 0, empties)) { at = (size + y.NvAlign - 1) / y.NvAlign * y.NvAlign; while (Clashes(b.Ty, at, empties)) at += y.NvAlign; }
                b.Offset = at;
                AddEmpties(b.Ty, at, empties);
                if (at + b.Ty.Size > size && at > 0) size = at + (at == 0 ? 0 : 1);
                x.EmptyTail = Math.Max(x.EmptyTail, at + 1);
                align = Math.Max(align, y.NvAlign);
                return;
            }
            empty = false;
            long o = (size + y.NvAlign - 1) / y.NvAlign * y.NvAlign;
            while (Clashes(b.Ty, o, empties)) o += y.NvAlign;
            b.Offset = o;
            AddEmpties(b.Ty, o, empties);
            size = o + y.NvSize;
            align = Math.Max(align, y.NvAlign);
        }
        if (primary != null) Base(primary);
        foreach (BaseInfo b in x.Bases) if (!b.Virtual && b != primary) Base(b);
        // Members, with C's rules for bit-fields.
        long bits = size * 8, max = size;
        for (int k = 0; k < d.Fields.Count; k++)
        {
            Field f = d.Fields[k];
            bool packed = packedAll || aligns[k].Packed;
            CType ft = f.Ty;
            if (IsRef(ft)) x.HasRef = true;
            int al = packed ? 1 : ft.Align;
            if (pack > 0) al = Math.Min(al, pack);
            al = Math.Max(al, aligns[k].Align);
            if (d.IsUnion) bits = 0;
            if (f.BitWidth != 0)
            {
                long unit = ft.Size * 8;
                if (f.BitWidth < 0) { bits = (bits + unit - 1) / unit * unit; continue; }
                empty = false;
                if (f.X is { Wide: > 0 and var wide })
                {
                    // Aligned as the largest integer that is not wider; the value is at the start and the rest is padding.
                    int by = packed ? 1 : wide >= 128 ? 16 : wide >= 64 ? 8 : wide >= 32 ? 4 : wide >= 16 ? 2 : 1;
                    if (pack > 0) by = Math.Min(by, pack);
                    f.Offset = bits = (bits + by * 8 - 1) / (by * 8) * (by * 8);
                    bits += wide;
                    align = Math.Max(align, by);
                    max = Math.Max(max, (bits + 7) / 8);
                    continue;
                }
                if (!packed && pack == 0) { if (bits / unit != (bits + f.BitWidth - 1) / unit) bits = (bits + unit - 1) / unit * unit; }
                f.Offset = bits;
                bits += f.BitWidth;
                if (f.Name != 0) align = Math.Max(align, al);
                max = Math.Max(max, (bits + 7) / 8);
                continue;
            }
            CType el = ft;
            while (el.Kind == TypeKind.Array) el = el.Base!;
            bool isEmpty = IsClass(ft) && Info(ft).Empty;
            if (isEmpty && f.X is { NoUnique: true })
            {
                long at = 0;
                while (Clashes(ft, at, empties)) at += Math.Max(1, al);
                f.Offset = at;
                AddEmpties(ft, at, empties);
                x.EmptyTail = Math.Max(x.EmptyTail, at + 1);
                align = Math.Max(align, al);
                continue;
            }
            empty = false;
            long o = (bits + al * 8 - 1) / (al * 8) * al;
            if (IsClass(el)) { while (Clashes(el, o, empties)) o += al; AddEmpties(el, o, empties); }
            f.Offset = o;
            bool tail = f.X is { NoUnique: true } && IsClass(ft);
            bits = (o + (tail ? Info(ft).NvSize : ft.Size)) * 8;
            align = Math.Max(align, al);
            max = Math.Max(max, bits / 8);
        }
        size = max;
        // The hidden pointers to virtual bases.
        foreach (BaseInfo b in x.Bases)
        {
            if (!b.Virtual) continue;
            size = (size + 7) / 8 * 8;
            b.Ptr = new Field { Ty = CType.Void.Ptr, Offset = size };
            size += 8;
            align = Math.Max(align, 8);
        }
        align = Math.Max(align, a.Align);
        x.Empty = empty;
        x.NvSize = size;
        x.NvAlign = align;
        foreach (BaseInfo v in x.VBases)
        {
            ClassInfo y = Info(v.Ty);
            long o = y.Empty && !Clashes(v.Ty, 0, empties) ? 0 : (size + y.NvAlign - 1) / y.NvAlign * y.NvAlign;
            v.Offset = o;
            AddEmpties(v.Ty, o, empties);
            if (!y.Empty) size = o + y.NvSize;
            align = Math.Max(align, y.NvAlign);
        }
        if (Math.Max(size, x.EmptyTail) == 0) size = 1;
        size = Math.Max(size, x.EmptyTail);
        d.Size = (size + align - 1) / align * align;
        d.Align = align;
        string? unnamed = null;
        foreach (Field f in d.Fields) if (f.Name == 0 && f.BitWidth != 0) unnamed += f.BitWidth + ","; else if (unnamed != null) { (f.X ??= new FieldInfo()).Unnamed = unnamed; unnamed = null; }
        d.Fields.RemoveAll(f => f.BitWidth < 0);
        foreach (Field f in d.Fields)
        {
            if (f.BitWidth == 0) continue;
            long at = f.Offset, unit = f.Ty.Size, off = at / 8 / unit * unit;
            if (at + f.BitWidth > (off + unit) * 8 || off + unit > d.Size)
            {
                off = at / 8;
                for (unit = 1; at + f.BitWidth > (off + unit) * 8; unit *= 2) { }
                if (off + unit > d.Size && unit <= Math.Min(d.Size, 8)) off = d.Size - unit;
                else if (off + unit > d.Size || unit > 8) unit = (at + f.BitWidth + 7) / 8 - off;
            }
            f.Offset = off;
            f.BitOffset = (int)(at - off * 8);
            f.UnitSize = (int)unit;
        }
        d.Fields.RemoveAll(f => f.Name == 0 && f.BitWidth > 0);
        x.StdLayout = IsStandard(cls, x);
        BuildSlots(cls, x);
    }

    private static bool IsStandard(CType cls, ClassInfo x)
    {
        if (x.Polymorphic || x.VBases.Count > 0) return false;
        List<Field> own = Members(cls);
        int holders = own.Count > 0 || cls.Struct!.Fields.Exists(f => f.X?.Unnamed != null) ? 1 : 0;
        foreach (BaseInfo b in x.Bases)
        {
            if (!Info(b.Ty).StdLayout) return false;
            if (Members(Holder(b.Ty)).Count > 0) holders++;
            if (own.Count > 0 && HasFirst(own[0].Ty, b.Ty)) return false;
        }
        if (holders > 1) return false;
        foreach (Field f in own)
        {
            CType e = ElementOf(f.Ty);
            if (IsRef(f.Ty) || f.X?.Access != own[0].X?.Access || (IsClass(e) && !Info(e).StdLayout)) return false;
        }
        return true;
    }

    /// <summary>Whether an object of type t begins with one of the class b, at the same address.</summary>
    private static bool HasFirst(CType t, CType b)
    {
        t = ElementOf(t);
        if (!IsClass(t)) return false;
        if (t.Struct == b.Struct) return true;
        List<Field> m = Members(t);
        return m.Count > 0 && (t.Struct!.IsUnion ? m.Exists(f => HasFirst(f.Ty, b)) : HasFirst(m[0].Ty, b));
    }

    private static bool Clashes(CType t, long at, HashSet<(StructDef, long)> set)
    {
        ClassInfo x = Info(t);
        if (set.Count == 0) return false;
        if (x.Empty && set.Contains((t.Struct!, at))) return true;
        foreach (BaseInfo b in x.Bases) if (!b.Virtual && Clashes(b.Ty, at + b.Offset, set)) return true;
        foreach (Field f in t.Struct!.Fields) if (f.Ty.Kind == TypeKind.Struct && f.BitWidth == 0 && Clashes(f.Ty, at + f.Offset, set)) return true;
        return false;
    }

    private static void AddEmpties(CType t, long at, HashSet<(StructDef, long)> set)
    {
        ClassInfo x = Info(t);
        if (x.Empty) set.Add((t.Struct!, at));
        foreach (BaseInfo b in x.Bases) if (!b.Virtual) AddEmpties(b.Ty, at + b.Offset, set);
        foreach (Field f in t.Struct!.Fields) if (f.Ty.Kind == TypeKind.Struct && f.BitWidth == 0) AddEmpties(f.Ty, at + f.Offset, set);
    }

    // ---- structs of C ----

    /// <summary>A struct of the C runtime, as a class.</summary>
    private static ClassInfo Adopt(CType t)
    {
        StructDef d = t.Struct!;
        CType u = t.Unq;
        var x = new ClassInfo { Ty = u, Union = d.IsUnion, Laid = d.Complete, FromC = true, Empty = d.Size == 0, NvSize = d.Size, NvAlign = d.Align };
        x.Scope = new Scope(ScopeKind.Class, null) { Cls = u };
        d.X = x;
        if (d.Name.Length > 0 && Shared != null) x.Name = Shared.Intern(d.Name);
        void Add(CType s, Field? outer)
        {
            foreach (Field f in s.Struct!.Fields)
            {
                f.X ??= new FieldInfo();
                if (f.Name == 0 && f.Ty.Kind == TypeKind.Struct) { Add(f.Ty, outer ?? f); continue; }
                x.Scope.Put(f.Name, new Sym { Kind = SK.Field, Fld = f, InClass = s, User = true });
                if (outer != null) (x.AnonNames ??= []).Add((f.Name, outer, outer.Ty));
            }
        }
        Add(t, null);
        return x;
    }
}
