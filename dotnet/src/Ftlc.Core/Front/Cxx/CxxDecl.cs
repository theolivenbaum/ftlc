using Ftlc.Support;

namespace Ftlc.Front;

// Declarations: specifiers, declarators, namespaces, functions and variables.
public sealed partial class Parser
{
    private struct XSpec
    {
        public CType Ty;
        public bool Typedef, Extern, Static, Inline, Tls, Constexpr, Consteval, Constinit, Virtual, Explicit, Friend, Mutable, Auto, NoType, Defines;
        public Attrs A;
        public Src ExplicitAt;
        public Template? Ctad;              // a class template's name alone: its arguments are deduced
    }

    private sealed class XParam
    {
        public CType Ty = null!;
        public int Name, Pos;
        public Src Default;
        public bool Pack, This, Unused;
    }

    private sealed class XDecl
    {
        public int Name, Pos;
        public NameRef? Id;                 // when the name is qualified or special
        public List<XParam>? Params;        // of the function whose name this is
        public Scope? ParamScope;
        public Src NoexceptAt, ReqAt, Contracts;
        public Quals ThisQ;
        public byte ThisRef;
        public bool Pack, Abstract, NoThrow;
        public Attrs A;
    }

    private bool _pat;                      // reading a template's declaration: its parameters are not known
    private int _patDepth;
    private bool _noGt;                     // inside template arguments: '>' ends them
    private int _autoAt = -1;               // the number of the next 'auto' among a function's parameters

    private Kw XKw => K == Tok.Ident && _t[_i].Sym < (int)Kw.CxxCount ? Keywords.Canonical(_t[_i].Sym) : Kw.CxxCount;
    private bool IsX(Kw k) => K == Tok.Ident && _t[_i].Sym == (int)k;
    private bool AcceptX(Kw k) { if (!IsX(k)) return false; Advance(); return true; }
    private Kw KwAt(int i) => _t[i].Kind == Tok.Ident && _t[i].Sym < (int)Kw.CxxCount ? Keywords.Canonical(_t[i].Sym) : Kw.CxxCount;
    private bool IsName => K == Tok.Ident && _t[_i].Sym >= (int)Kw.CxxCount;
    private bool IsWord(string w) => IsName && _names.Bytes(_t[_i].Sym).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(w));

    // ---- specifiers ----

    private static bool IsTypeKeyword(Kw k) => k is Kw.Char or Kw.Double or Kw.Enum or Kw.Float or Kw.Int or Kw.Long or Kw.Short or Kw.Signed or Kw.Struct
        or Kw.Union or Kw.Unsigned or Kw.Void or Kw.Bool or Kw.Complex or Kw.Typeof or Kw.Int128 or Kw.AutoType or Kw.Class or Kw.Typename or Kw.Decltype
        or Kw.WcharT or Kw.Char8T or Kw.Char16T or Kw.Char32T or Kw.Auto or Kw.Const or Kw.Volatile or Kw.Float128 or Kw.BitInt or Kw.Atomic or Kw.TypeofUnqual;

    /// <summary>Whether a type (or a declaration's specifiers) starts at token <paramref name="at"/> from here.</summary>
    private bool XStartsType(int at = 0, bool declaration = false)
    {
        Token t = _t[_i + at];
        if (t.Kind == Tok.LBracket) return declaration && _t[_i + at + 1].Kind == Tok.LBracket;
        if (t.Kind != Tok.Ident && t.Kind != Tok.ColonColon) return false;
        if (t.Kind == Tok.Ident && t.Sym < (int)Kw.CxxCount)
        {
            Kw k = Keywords.Canonical(t.Sym);
            if (k == Kw.Extension) return XStartsType(at + 1, declaration);
            if (k is Kw.Decltype or Kw.Attribute) return true;
            if (IsTypeKeyword(k)) return true;
            return declaration && k is Kw.Static or Kw.Extern or Kw.Inline or Kw.Constexpr or Kw.Consteval or Kw.Constinit or Kw.Typedef or Kw.Register or Kw.ThreadLocal
                or Kw.Mutable or Kw.Virtual or Kw.Explicit or Kw.Friend or Kw.Alignas or Kw.Attribute;
        }
        if (t.Kind == Tok.ColonColon && KwAt(_i + at + 1) is Kw.New or Kw.Delete) return false;
        if (TypeBuiltin(_i + at) != 0) return true;
        int save = _i;
        _i += at;
        try { return PeekName().IsType; }
        finally { _i = save; }
    }

    private int _nua;

    private XSpec XSpecifiers(bool typeOnly = false, bool member = false, bool onlyAlign = false)
    {
        var s = new XSpec();
        Quals q = Quals.None;
        CType? ty = null;
        int longs = 0, pos = P, first = _i;
        bool uns = false, sgn = false, shrt = false, isInt = false, chr = false, dbl = false, flt = false, cplx = false, i128 = false, any = false;
        while (true)
        {
            Attributes(ref s.A);
            if (K != Tok.Ident && K != Tok.ColonColon) break;
            Kw k = XKw;
            bool have = ty != null || any;
            if (K == Tok.ColonColon || k == Kw.CxxCount)
            {
                if (_lib && !have && _t[_i].Sym == (_nua != 0 ? _nua : _nua = N("__ftl_no_unique_address"))) { s.A.NoUnique = true; Advance(); continue; }
                if (have) break;
                if (TypeBuiltin(_i) is > 0 and int tb) { ty = BuiltinType(tb, pos); continue; }
                if (!typeOnly && IsConstructorName(member)) { s.NoType = true; break; }
                int at = _i;
                NameRef r = ReadTypeName();
                if (r.IsConcept && (XKw == Kw.Auto || XKw == Kw.Decltype))
                {
                    // Concept auto
                    ty = Placeholder(new Src(_t, at));
                    s.Auto = ty.Kind == TypeKind.Auto;
                    continue;
                }
                if (r.CtadOf != null) { s.Ctad = r.CtadOf; ty = new CType(TypeKind.Auto) { X = new CxxType { Tmpl = r.CtadOf } }; s.Auto = true; continue; }
                if (r.Ty == null) { _i = at; break; }
                ty = r.Ty;
                continue;
            }
            switch (k)
            {
                case Kw.Typedef: s.Typedef = true; break;
                case Kw.Extern: s.Extern = true; break;
                case Kw.Static: s.Static = true; break;
                case Kw.Inline: s.Inline = true; break;
                case Kw.ThreadLocal: s.Tls = true; break;
                case Kw.Constexpr: s.Constexpr = true; break;
                case Kw.Consteval: s.Consteval = s.Constexpr = true; break;
                case Kw.Constinit: s.Constinit = true; break;
                case Kw.Virtual: s.Virtual = true; break;
                case Kw.Friend: s.Friend = true; break;
                case Kw.Mutable: s.Mutable = true; break;
                case Kw.Explicit:
                    s.Explicit = true;
                    if (Peek() == Tok.LParen)
                    {
                        Advance();
                        s.ExplicitAt = Here;
                        SkipBalanced();
                        continue;
                    }
                    break;
                case Kw.Register: break;
                case Kw.Const: q |= Quals.Const; break;
                case Kw.Volatile: q |= Quals.Volatile; break;
                case Kw.Restrict: q |= Quals.Restrict; break;
                case Kw.Void: ty = CType.Void; break;
                case Kw.Bool: ty = CType.Bool; break;
                case Kw.Char: chr = any = true; break;
                case Kw.Short: shrt = any = true; break;
                case Kw.Int: isInt = any = true; break;
                case Kw.Long: longs++; any = true; break;
                case Kw.Signed: sgn = any = true; break;
                case Kw.Unsigned: uns = any = true; break;
                case Kw.Float: flt = any = true; break;
                case Kw.Double: dbl = any = true; break;
                case Kw.Complex: cplx = any = true; break;
                case Kw.Int128: i128 = any = true; break;
                case Kw.WcharT: ty = CType.WChar; break;
                case Kw.Char8T: ty = CType.Char8; break;
                case Kw.Char16T: ty = CType.Char16; break;
                case Kw.Char32T: ty = CType.Char32; break;
                case Kw.BitInt: throw Unsupported(P, "_BitInt yet (C# port)");
                case Kw.Float128: ty = CType.Float128; break;
                case Kw.AutoType: ty = AutoTy; s.Auto = true; break;
                case Kw.Auto:
                {
                    if (have) goto done;
                    ty = Placeholder(default);
                    s.Auto = ty.Kind == TypeKind.Auto;
                    continue;
                }
                case Kw.Atomic:
                    if (Peek() == Tok.LParen)
                    {
                        Advance(); Advance();
                        ty = TypeId();
                        if (K != Tok.RParen) Expect(Tok.RParen);
                        break;
                    }
                    break;
                case Kw.Alignas:
                {
                    Advance();
                    if (_pat && K == Tok.LParen) { SkipBalanced(); continue; }
                    Expect(Tok.LParen);
                    foreach (int a in ListOf(Tok.RParen, () => XStartsType() ? Aligned(TypeId()) : (int)XConstInt())) s.A.Align = Math.Max(s.A.Align, a);
                    continue;
                }
                case Kw.Decltype:
                {
                    if (have) goto done;
                    if (Peek() == Tok.LParen && KwAt(_i + 2) == Kw.Auto) { ty = Placeholder(default); s.Auto = ty.Kind == TypeKind.Auto; continue; }
                    NameRef r = ReadName(true);
                    ty = r.Ty ?? throw Err(pos, "decltype does not name a type here");
                    continue;
                }
                case Kw.Typeof or Kw.TypeofUnqual:
                {
                    Advance();
                    Expect(Tok.LParen);
                    if (_pat) { ty = OpaqueTo(Tok.RParen); continue; }
                    if (XStartsType()) ty = TypeId(); else ty = NoRef(DecltypeOf(Unevaluated(XExpression)));
                    if (k == Kw.TypeofUnqual) ty = ty.Unq;
                    if (K != Tok.RParen) Expect(Tok.RParen);
                    break;
                }
                case Kw.Typename:
                {
                    if (have) goto done;
                    Advance();
                    NameRef r = ReadTypeName(typename: true);
                    if (r.CtadOf != null) { s.Ctad = r.CtadOf; ty = new CType(TypeKind.Auto) { X = new CxxType { Tmpl = r.CtadOf } }; s.Auto = true; continue; }
                    ty = r.Ty ?? throw Err(pos, $"no type named '{_names.Name(r.Name)}'" + (r.In != null ? $" in '{ScopeText(r.In).TrimEnd(':')}'" : ""));
                    continue;
                }
                case Kw.Class or Kw.Struct or Kw.Union:
                    if (have) goto done;
                    ty = ClassSpecifier(k == Kw.Union, k == Kw.Class, ref s, out bool def);
                    s.Defines |= def;
                    continue;
                case Kw.Enum:
                    if (have) goto done;
                    ty = XEnum(ref s);
                    continue;
                default: goto done;
            }
            Advance();
        }
    done:
        if (onlyAlign) return s;
        if (ty == null)
        {
            if (cplx && !flt && !dbl && !isInt && !chr && !shrt && !uns && !sgn && !i128 && longs == 0) dbl = true;
            if (flt) ty = CType.Float;
            else if (dbl) ty = longs > 0 ? CType.LDouble : CType.Double;
            else if (i128) ty = uns ? CType.UInt128 : CType.Int128;
            else if (chr) ty = uns ? CType.UChar : sgn ? CType.SChar : CType.Char;
            else if (shrt) ty = uns ? CType.UShort : CType.Short;
            else if (longs >= 2) ty = uns ? CType.ULLong : CType.LLong;
            else if (longs == 1) ty = uns ? CType.ULong : CType.Long;
            else if (isInt || uns || sgn) ty = uns ? CType.UInt : CType.Int;
            else if (s.NoType || (!typeOnly && (K == Tok.Tilde || XKw == Kw.Operator || IsConversionName()))) { s.NoType = true; ty = CType.Void; }
            else throw K == Tok.Ident && _names.Name(_t[_i].Sym) == ImportMark ? Undeclared(ImportMark, pos) : Err(pos, $"unknown type name {Shown()}");
        }
        if (cplx) ty = ty.Complex;
        s.Ty = AddQ(Attributed(ty, ref s.A, pos), q);
        if (_deprecated.Count > 0) DeprecatedUse(s.Ty, first);
        return s;
    }

    private static CType AddQ(CType t, Quals q) => q == 0 || IsRef(t) || t.Kind == TypeKind.Func ? t : t.With(q);

    private static readonly CType AutoTy = new(TypeKind.Auto) { X = new CxxType() }, DeclAutoTy = new(TypeKind.Auto) { X = new CxxType { Decltype = true } };

    /// <summary>auto or decltype(auto), with the type-constraint that stood at <paramref name="concept"/>. Among the
    /// parameters of a function, the invented template parameter.</summary>
    private CType Placeholder(Src concept)
    {
        bool dt = XKw == Kw.Decltype;
        Advance();
        if (dt) { Advance(); Advance(); Expect(Tok.RParen); }
        if (_autoAt >= 0 && !dt && Find(AutoName(_autoAt)) is { } s)
        {
            _autoAt++;
            return s.Kind == SK.Pack ? s.Elems![Math.Max(s.Cur, 0)].Ty! : s.Ty!;
        }
        if (!concept.Has) return dt ? DeclAutoTy : AutoTy;
        return new CType(TypeKind.Auto) { X = new CxxType { Decltype = dt, ConceptAt = concept.I, ConceptT = concept.T } };
    }

    private static int AutoName(int k) => -1000 - k;

    private static int Aligned(CType t) => t.Kind is TypeKind.Void or TypeKind.Func ? 1 : NoRef(t).Align;

    /// <summary>At the name of a constructor: the class's own inside it, or C::C outside.</summary>
    private bool IsConstructorName(bool member)
    {
        if (member && IsName && _scope.Kind == ScopeKind.Class && Info(_scope.Cls!).Name == _t[_i].Sym)
        {
            int j = _i + 1;
            if (_t[j].Kind == Tok.Lt) j = SkipAngles(j);
            return _t[j].Kind == Tok.LParen && !(_t[j + 1].Kind is Tok.Star or Tok.Amp && _t[j + 2].Kind == Tok.Ident && _t[j + 3].Kind == Tok.RParen);
        }
        // A(..) -> A<..>;
        if (K == Tok.Ident && Peek() == Tok.LParen && _scope.Kind != ScopeKind.Block && _t[Past(_i + 1)].Kind == Tok.Arrow) return true;
        // A<..>::A(
        int i = _i, last = 0;
        bool scoped = false;
        if (_t[i].Kind == Tok.ColonColon) i++;
        while (_t[i].Kind == Tok.Ident && _t[i].Sym >= (int)Kw.CxxCount)
        {
            int n = _t[i++].Sym;
            if (scoped && n == last && _t[i].Kind is Tok.LParen or Tok.Lt) return _t[i].Kind == Tok.LParen;
            last = n;
            if (_t[i].Kind == Tok.Lt) { if (_t[i - 1].Kind == Tok.Ident && !scoped && Find(n, true) is not { }) return false; i = SkipAngles(i); }
            if (_t[i].Kind != Tok.ColonColon) return false;
            i++;
            scoped = true;
            if (_t[i].Kind == Tok.Tilde || KwAt(i) == Kw.Operator && IsConversionAt(i)) return true;
        }
        return false;
    }

    private bool IsConversionName()
    {
        int i = _i;
        while (_t[i].Kind is Tok.Ident && _t[i].Sym >= (int)Kw.CxxCount && _t[i + 1].Kind is Tok.ColonColon or Tok.Lt)
        {
            i++;
            if (_t[i].Kind == Tok.Lt) i = SkipAngles(i);
            if (_t[i].Kind != Tok.ColonColon) return false;
            i++;
        }
        return KwAt(i) == Kw.Operator || _t[i].Kind == Tok.Tilde;
    }

    private bool IsConversionAt(int i)
    {
        Token n = _t[i + 1];
        return n.Kind == Tok.ColonColon || (n.Kind == Tok.Ident && KwAt(i + 1) is not (Kw.New or Kw.Delete or Kw.CoAwait));
    }

    /// <summary>Past the bracket that closes the one at <paramref name="i"/>.</summary>
    private int Past(int i)
    {
        int d = 0;
        for (; ; i++)
        {
            Tok k = _t[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) d++;
            else if (k is Tok.RParen or Tok.RBrace or Tok.RBracket) { if (--d == 0) return i + 1; }
            else if (k == Tok.Eof) return i;
        }
    }

    /// <summary>Past the '>' that closes the '&lt;' at <paramref name="i"/>.</summary>
    private int SkipAngles(int i)
    {
        int d = 0;
        while (true)
        {
            Tok k = _t[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) { i = Matching(i) + 1; continue; }
            if (k is Tok.Eof or Tok.Semi or Tok.RParen or Tok.RBrace) return i;
            if (k == Tok.Lt) d++;
            else if (k == Tok.Gt) d--;
            i++;
            if (d <= 0) return i;
        }
    }

    /// <summary>The partner of the opening bracket at <paramref name="i"/>.</summary>
    private int Matching(int i)
    {
        int d = 0, from = i;
        for (; ; i++)
        {
            Tok k = _t[i].Kind;
            if (k is Tok.LParen or Tok.LBrace or Tok.LBracket) d++;
            else if (k is Tok.RParen or Tok.RBrace or Tok.RBracket) { if (--d == 0) return i; }
            else if (k == Tok.Eof) throw Err(_t[from].Pos, "unbalanced brackets");
        }
    }

    // ---- type-ids and declarators ----

    private CType TypeId()
    {
        XSpec s = XSpecifiers(typeOnly: true);
        if (K is Tok.Gt or Tok.Comma or Tok.RParen or Tok.Ellipsis or Tok.Semi) return s.Ty;        // (Nearly always.)
        var d = new XDecl { Abstract = true };
        Scope at = _scope;
        CType t = XDeclarator(s.Ty, d);
        _scope = at;
        if (d.Name != 0) throw Err("unexpected name in a type");
        return t;
    }

    private CType PtrTo(CType t, int pos)
    {
        if (IsRef(t)) throw Err(pos, $"forming a pointer to the reference type '{TypeText(t)}'");
        return t.Ptr;
    }

    private Quals CvSeq(ref Attrs a)
    {
        Quals q = Quals.None;
        while (true)
        {
            if (AcceptKwX(Kw.Const)) q |= Quals.Const;
            else if (AcceptKwX(Kw.Volatile)) q |= Quals.Volatile;
            else if (XKw == Kw.Restrict) { Advance(); q |= Quals.Restrict; }
            else if (XKw == Kw.Attribute || (K == Tok.LBracket && Peek() == Tok.LBracket)) Attributes(ref a);
            else return q;
        }
    }

    private bool AcceptKwX(Kw k) { if (XKw != k) return false; Advance(); return true; }

    private CType XDeclarator(CType t, XDecl d)
    {
        while (true)
        {
            Attributes(ref d.A);
            int pos = P;
            if (K == Tok.Star) { Advance(); t = AddQ(PtrTo(t, pos), CvSeq(ref d.A)); }
            else if (K is Tok.Amp or Tok.AndAnd)
            {
                bool rv = K == Tok.AndAnd;
                Advance();
                Attributes(ref d.A);
                if (t.Kind != TypeKind.Void) t = RefTo(t, rv);
                else if (!_lib || _sfinae > 0) throw Err(pos, "forming a reference to void");
            }
            else if (IsMemberPointer(out int star))
            {
                int end = star;
                CType? c = null;
                {
                    NameRef r = ReadName(true, upTo: star - 1);
                    c = r.Ty;
                }
                if (c == null) throw Err(pos, "expected a class before '::*'");
                _i = end;
                Advance();
                if (!IsClass(c) && !IsDependent(c)) throw Err(pos, $"'{TypeText(c)}' is not a class");
                t = AddQ(MemPtrTo(c, t), CvSeq(ref d.A));
            }
            else break;
        }
        if (!d.Abstract && Accept(Tok.Ellipsis)) d.Pack = true;
        if (K == Tok.LParen && ParenDeclarator(d))
        {
            int inside = _i + 1;
            int close = Matching(_i);
            // (name)(parameters) declares the same as name(parameters).
            int k = inside;
            while (_t[k].Kind == Tok.LParen) k++;
            bool plain = _t[k].Kind == Tok.Ident && (_t[k].Sym >= (int)Kw.CxxCount && _t[k + 1].Kind == Tok.RParen
                || KwAt(k) == Kw.Operator && _t[k + 1].Kind is not (Tok.LParen or Tok.Ident) && Matching(k - 1) <= k + 4);
            _i = close;
            Advance();
            t = XSuffix(t, plain ? d : new XDecl(), plain);
            int after = _i;
            _i = inside;
            var inner = new XDecl();
            t = XDeclarator(t, plain ? inner : d);
            if (plain) (d.Name, d.Pos, d.Id) = (inner.Name, inner.Pos, inner.Id);
            if (K != Tok.RParen) Expect(Tok.RParen);
            _i = after;
            return t;
        }
        bool named = false;
        if (!d.Abstract && (IsName || K is Tok.Tilde or Tok.ColonColon || XKw is Kw.Operator or Kw.Decltype))
        {
            d.Pos = P;
            if (IsName && Peek() is not (Tok.ColonColon or Tok.Lt)) { d.Name = _t[_i].Sym; Advance(); }
            else if (IsName && Peek() == Tok.Lt && !IsTemplateHere(_t[_i].Sym)) { d.Name = _t[_i].Sym; Advance(); }
            else
            {
                NameRef r = ReadName(false, declarator: true);
                d.Id = r;
                d.Name = r.Name;
                if (r.In != null) _scope = Under(_scope, r.In);
            }
            named = true;
            Attributes(ref d.A);
        }
        return XSuffix(t, d, named || (!d.Abstract && d.Params == null && false));
    }

    /// <summary>The scope of what a qualified name declares, with the template parameters around at hand.</summary>
    private static Scope Under(Scope at, Scope home)
    {
        if (at.Kind != ScopeKind.Template) return home;
        for (Scope? s = home; s != null; s = s.Parent) if (s == at) return home;
        return new Scope(ScopeKind.Template, Under(at.Parent!, home)) { Map = at.Map };
    }

    private bool IsTemplateHere(int name) => Find(name) is { } s && (s.Kind == SK.Template || s.Tmpls != null || (s.Kind == SK.Type && s.T != null));

    /// <summary>C::* or A&lt;..&gt;::B::*.</summary>
    private bool IsMemberPointer(out int star)
    {
        star = 0;
        int i = _i;
        if (_t[i].Kind == Tok.ColonColon) i++;
        if (_t[i].Kind != Tok.Ident || _t[i].Sym < (int)Kw.CxxCount) return false;
        while (true)
        {
            if (_t[i].Kind != Tok.Ident) return false;
            i++;
            if (_t[i].Kind == Tok.Lt) { int e = SkipAngles(i); if (_t[e].Kind != Tok.ColonColon) return false; i = e; }
            if (_t[i].Kind != Tok.ColonColon) return false;
            i++;
            if (KwAt(i) == Kw.Template) i++;
            if (_t[i].Kind == Tok.Star) { star = i; return true; }
        }
    }

    private bool ParenDeclarator(XDecl d)
    {
        Token n = _t[_i + 1];
        if (n.Kind is Tok.Star or Tok.Amp or Tok.AndAnd) return true;
        if (n.Kind == Tok.LParen) { int s = _i; _i++; bool r = ParenDeclarator(d); _i = s; return r; }
        if (n.Kind == Tok.LBracket && _t[_i + 2].Kind == Tok.LBracket) return false;
        if (n.Kind is Tok.RParen or Tok.Ellipsis) return false;
        if (n.Kind == Tok.Ident && KwAt(_i + 1) == Kw.Attribute) return true;
        {
            int s = _i;
            _i++;
            bool m = IsMemberPointer(out _);
            _i = s;
            if (m) return true;
        }
        if (d.Abstract) return false;
        if (n.Kind is Tok.Ident or Tok.ColonColon) return !XStartsType(1) && n.Sym >= (int)Kw.CxxCount || KwAt(_i + 1) == Kw.Operator;
        return false;
    }

    private CType XSuffix(CType t, XDecl d, bool named)
    {
        if (K == Tok.LBracket && Peek() != Tok.LBracket)
        {
            Advance();
            long n = -1;
            int pos = P;
            CType? dep = null;
            Var? vla = null;
            if (K != Tok.RBracket)
            {
                if (_pat && DependentUntil(Tok.RBracket, out dep)) { }
                else
                {
                    Expr e = XConditional();
                    if (IsClass(e.Ty)) e = ImplicitTo(e, CType.ULong, pos);
                    e = XRvalue(e);
                    if (!e.Ty.IsInteger) throw Err(pos, "the size of an array must be an integer");
                    if (ConstEval(e, out Const c))
                    {
                        n = c.I;
                        if (n < 0 && !e.Ty.IsUnsigned) throw Err(pos, "the size of an array is negative");
                        if (n == 0 && _sfinae > 0) throw Err(pos, "an array of zero size");
                    }
                    else
                    {
                        if (_fn == null) throw Err(pos, "the size of an array must be a constant");
                        vla = new Var { Name = "vla.n", Ty = CType.Long, Pos = pos };
                        _fn.Locals.Add(vla);
                        (_pendingVla ??= []).Add(new Stmt(StmtKind.Expr, pos) { E = MakeAssign(VarRef(vla, pos), e, pos) });
                    }
                }
            }
            Expect(Tok.RBracket);
            CType elem = XSuffix(t, new XDecl(), false);
            if (IsRef(elem) || elem.Kind is TypeKind.Func or TypeKind.Void) throw Err(pos, $"an array of '{TypeText(elem)}'");
            if (vla == null && dep == null && n >= 0 && !IsDependent(elem) && elem.Kind != TypeKind.Auto)
            {
                Complete(elem, soft: true);
                if (IsClass(elem) && Info(elem).Abstract) throw Err(pos, $"an array of the abstract type '{TypeText(elem)}'");
                if (elem.Size > 0 && n > (1L << 46) / elem.Size) throw Err(pos, "the array is too large");
            }
            return new CType(TypeKind.Array) { Base = elem, Count = n, VlaCount = vla, X = dep != null ? new CxxType { Class = dep } : null };
        }
        if (K == Tok.LParen && (named || d.Abstract || d.Params == null))
        {
            if (named && !d.Abstract && !LooksLikeParameters(d.Id?.In != null)) return t;
            bool owns = named;
            var ps = new List<XParam>();
            bool variadic = false;
            Scope outer = _scope;
            Scope ps_scope = Push(ScopeKind.Params);
            int autos = _autoAt;
            Advance();
            if (XKw == Kw.Void && Peek() == Tok.RParen) Advance();
            else Parameters(ps, ref variadic);
            Expect(Tok.RParen);
            var q = new Attrs();
            Quals fq = owns ? CvSeq(ref d.A) : CvSeq(ref q);
            byte rq = 0;
            if (K == Tok.Amp) { rq = 1; Advance(); } else if (K == Tok.AndAnd) { rq = 2; Advance(); }
            bool nt = false;
            CType? nxPat = null;
            Src nx = default;
            if (IsX(Kw.Noexcept))
            {
                nx = Here;
                Advance();
                if (K == Tok.LParen)
                {
                    if (!owns && _pat && Peek() == Tok.Ident && Peek(2) == Tok.RParen && Find(_t[_i + 1].Sym) is { Kind: SK.Value, Ty.Kind: TypeKind.TParam } np) nxPat = np.Ty;
                    if (owns || _pat) { SkipBalanced(); nt = false; }
                    else { Advance(); nt = ConstTrue(XConditional()); Expect(Tok.RParen); }
                }
                else nt = true;
            }
            else if (IsX(Kw.Throw) && Peek() == Tok.LParen) { bool none = Peek(2) == Tok.RParen; Advance(); SkipBalanced(); nt = none; if (none) nx = default; d.NoThrow = none; }
            var fa = new Attrs();
            if (owns) Attributes(ref d.A); else Attributes(ref fa);
            CType ret;
            if (K == Tok.Arrow)
            {
                Advance();
                int a = _autoAt;
                _autoAt = -1;
                if (owns && t.Kind == TypeKind.Auto && _this == null && Outermost(outer) is { Kind: ScopeKind.Class, Cls: { } self }) ret = WithThis(self, fq, TypeId);
                else ret = TypeId();
                _autoAt = a;
            }
            else ret = t;
            _scope = outer;
            if (K == Tok.LBracket && Peek() != Tok.LBracket) ret = XSuffix(ret, new XDecl(), false);
            if (K == Tok.LParen && !owns && !d.Abstract) ret = XSuffix(ret, new XDecl(), false);
            if (ret.Kind is TypeKind.Array or TypeKind.Func) throw Err($"a function cannot return '{TypeText(ret)}'");
            if (owns)
            {
                d.Params = ps;
                d.ParamScope = ps_scope;
                (d.ThisQ, d.ThisRef, d.NoexceptAt) = (fq, rq, nx);
                if (IsX(Kw.Requires)) { d.ReqAt = new Src(_t, _i + 1); SkipConstraint(); }
                ContractSpecs(d);
            }
            else _autoAt = autos;
            CType[] pt = [.. ps.Select(p => p.Pack && _pat ? new CType(TypeKind.Expand) { Base = p.Ty } : p.Ty.Unq)];
            CType made = FnType(ret, pt, variadic, fq, rq, nt);
            if (nxPat != null) (made.X ??= new CxxType()).Class = nxPat;
            return made;
        }
        return t;
    }

    /// <summary>At the '(' after a declared name: parameters, not an initializer.</summary>
    private bool LooksLikeParameters(bool ofClass = false)
    {
        if (_scope.Kind == ScopeKind.Class && !ofClass) return true;
        Tok n = Peek();
        if (_fn != null && !_pat && K == Tok.LParen && Matching(_i) is var close && _t[close - 1].Kind == Tok.Ellipsis && n != Tok.Ellipsis && PacksIn(_i + 1, close - 1) is { Count: > 0 } packs && packs.TrueForAll(p => p.Cur < 0))
        {
            // T x(f(args)...): what the first element makes of it.
            if (packs[0].PackSize == 0) return Peek(2) == Tok.Ellipsis && n == Tok.Ident && Find(_t[_i + 1].Sym) is { Kind: SK.Pack, Types: true };
            foreach (Sym p in packs) p.Cur = 0;
            try { return LooksLikeParameters(); }
            finally { foreach (Sym p in packs) p.Cur = -1; }
        }
        bool call = _scope.Kind == ScopeKind.Template && n == Tok.Ident && Peek(2) == Tok.LParen && _t[_i + 1].Sym >= (int)Kw.CxxCount && !XStartsType(1);
        if (_fn == null && !call && !ofClass && _scope.Kind != ScopeKind.Namespace && _scope.Kind != ScopeKind.Block) return true;
        if (_pat && !(n == Tok.Ident && Peek(2) == Tok.LParen && _t[_i + 1].Sym >= (int)Kw.CxxCount && !XStartsType(1))) return true;
        if (n is Tok.RParen or Tok.Ellipsis) return true;
        if (n == Tok.LBracket) return Peek(2) == Tok.LBracket;
        if (n is not (Tok.Ident or Tok.ColonColon) || !XStartsType(1)) return false;
        // T(...) or T{...} may also start an expression: look at what follows the type.
        int save = _i;
        _i++;
        int end = SkipTypeWords();
        _i = save;
        Token t = _t[end];
        if (t.Kind == Tok.LBrace || t.Kind == Tok.ColonColon || t.Kind == Tok.Dot) return false;
        if (t.Kind != Tok.LParen) return true;
        // T(*x)(..), T(&x)[..]: a declarator; T(a) or T(1): a value, unless T(name) and a function's body follows.
        Token u = _t[end + 1];
        if (KwAt(end + 1) == Kw.Attribute) return true;
        if (u.Kind == Tok.Ident && u.Sym >= (int)Kw.CxxCount && _t[end + 2].Kind == Tok.RParen && _t[end + 3].Kind is Tok.RParen or Tok.Comma)
        {
            // T(a), U b declares a function; T(a), b has an argument.
            if (_t[end + 3].Kind == Tok.RParen || _t[end + 4].Kind == Tok.Ellipsis) return true;
            int save3 = _i;
            _i = end + 3;
            bool next = LooksLikeParameters();
            _i = save3;
            return next;
        }
        if (IsMemberPointerAt(end + 1)) return true;
        if (u.Kind is Tok.Star or Tok.Amp or Tok.AndAnd) { int m = Matching(end); return _t[m + 1].Kind is Tok.LParen or Tok.LBracket; }
        if (u.Kind == Tok.RParen)
        {
            if (_t[end + 2].Kind != Tok.Comma || _t[end + 3].Kind == Tok.Ellipsis) return _t[end + 2].Kind is Tok.RParen or Tok.Comma;
            int save4 = _i;
            _i = end + 2;
            bool next = LooksLikeParameters();
            _i = save4;
            return next;
        }
        int save2 = _i;
        _i = end;
        bool r = XStartsType(1) && LooksLikeParameters(ofClass);
        _i = save2;
        return r && _t[Matching(end) + 1].Kind is Tok.RParen or Tok.Comma && _t[Matching(_i) + 1].Kind != Tok.Semi;
    }

    /// <summary>The token after the type specifiers at hand, without reading declarators.</summary>
    private int SkipTypeWords()
    {
        int save = _i;
        bool named = false;
        while (true)
        {
            Kw k = KwAt(_i);
            if (K == Tok.ColonColon || (K == Tok.Ident && _t[_i].Sym >= (int)Kw.CxxCount))
            {
                if (named) break;
                NameRef r = PeekName();
                if (!r.IsType) break;
                _i = r.End;
                named = true;
                continue;
            }
            if (k is Kw.Decltype or Kw.Typeof or Kw.TypeofUnqual) { _i = Matching(_i + 1) + 1; if (K == Tok.ColonColon) { _i = save; NameRef r = PeekName(); _i = Math.Max(r.End, _i + 1); } named = true; continue; }
            if (k is Kw.Typename) { _i++; NameRef r = PeekName(true); _i = r.End; named = true; continue; }
            if (k is Kw.Class or Kw.Struct or Kw.Union or Kw.Enum) { _i++; while (K == Tok.LBracket) _i = Matching(_i) + 1; if (K == Tok.Ident) { _i++; if (K == Tok.Lt) _i = SkipAngles(_i); } named = true; continue; }
            if (k == Kw.Auto || (IsTypeKeyword(k) && k is not (Kw.Const or Kw.Volatile))) { _i++; named = true; continue; }
            if (k is Kw.Const or Kw.Volatile or Kw.Static or Kw.Constexpr or Kw.Register or Kw.Extern or Kw.Inline or Kw.Extension or Kw.ThreadLocal or Kw.Constinit) { _i++; continue; }
            break;
        }
        int e = _i;
        _i = save;
        return e;
    }

    private void Parameters(List<XParam> ps, ref bool variadic)
    {
        while (K != Tok.RParen)
        {
            if (Accept(Tok.Ellipsis)) { variadic = true; break; }
            if (K is not (Tok.Ident or Tok.ColonColon or Tok.LBracket)) throw Err($"expected a parameter's type before {Shown()}");
            // In an instantiation a pack is as many parameters as it has elements.
            int start = _i, end = ElementEnd(_i, false);
            int dots = -1;
            for (int k = start, dp = 0; k < end; k++)
            {
                Tok q = _t[k].Kind;
                if (q is Tok.LParen or Tok.LBrace or Tok.LBracket) dp++;
                else if (q is Tok.RParen or Tok.RBrace or Tok.RBracket) dp--;
                else if (q == Tok.Lt && k > start) { k = SkipAngles(k) - 1; }
                else if (q == Tok.Assign && dp == 0) break;
                else if (q == Tok.Ellipsis && (dp == 0 || (dp == 1 && _t[k - 1].Kind is Tok.Amp or Tok.AndAnd or Tok.Star or Tok.LParen))) { dots = k; break; }
            }
            List<Sym>? packs = dots > start ? PacksIn(start, dots) : null;
            int autos0 = _autoAt;
            if (!_pat && packs == null && dots > start && _autoAt >= 0 && Find(AutoName(_autoAt)) is { Kind: SK.Pack } ap) packs = [ap];
            if (packs is { Count: > 0 })
            {
                int n = packs[0].PackSize, name = 0;
                var vs = new List<XParam>();
                foreach (Sym y in packs) if (y.PackSize != n) throw Err("parameter packs of different lengths");
                for (int k = 0; k < n; k++)
                {
                    foreach (Sym y in packs) y.Cur = k;
                    _i = start;
                    _autoAt = autos0;
                    XParam p = Parameter(ps);
                    p.Pack = !_pat;         // in a pattern, one of an outer template's bound elements
                    name = p.Name;
                    vs.Add(p);
                    ps.Add(p);
                }
                foreach (Sym y in packs) y.Cur = -1;
                if (n == 0)
                {
                    if (autos0 >= 0 && packs[0].Name == AutoName(autos0)) _autoAt = autos0 + 1;
                    // The name, for sizeof... and expansions of nothing.
                    _i = dots + 1;
                    if (IsName) name = _t[_i].Sym;
                    _i = end;
                }
                if (name != 0)
                {
                    Sym y = Declare(name, SK.Pack);
                    y.VElems = [.. vs.Select(p => new Var { Name = _names.Name(name), Ty = p.Ty, Pos = p.Pos })];
                }
            }
            else
            {
                XParam p = Parameter(ps);
                ps.Add(p);
                // f(const char* ...): no pack, but the ellipsis without its comma.
                if (p.Pack && p.Name == 0 && K == Tok.RParen && packs == null && !HasAuto(p.Ty) && !IsDependent(p.Ty)) { p.Pack = false; variadic = true; }
                if (p.Name != 0)
                {
                    Sym y = Declare(p.Name, SK.Var);
                    y.V = new Var { Name = _names.Name(p.Name), Ty = p.Ty, Pos = p.Pos };
                    if (_pat) y.V.X = new VarInfo { };
                }
            }
            if (!Accept(Tok.Comma)) { if (Accept(Tok.Ellipsis)) variadic = true; break; }
        }
    }

    private XParam Parameter(List<XParam> before)
    {
        var p = new XParam { Pos = P };
        if (IsX(Kw.This)) { Advance(); p.This = true; }
        XSpec s = XSpecifiers(typeOnly: true);
        var d = new XDecl { A = s.A };
        Scope at = _scope;
        int autos = _autoAt;
        CType t = XDeclarator(s.Ty, d);
        _scope = at;
        Attributes(ref d.A);
        t = Attributed(t, ref d.A, p.Pos);
        if (t.Kind == TypeKind.Void) throw Err(p.Pos, "a parameter of type void");
        if (t.Kind == TypeKind.Array) t = t.Base!.Ptr;
        else if (t.Kind == TypeKind.Func) t = t.Ptr;
        p.Ty = t;
        p.Name = d.Name;
        p.Pack = d.Pack;
        p.Unused = d.A.Unused || s.A.Unused;
        if (d.Pos != 0) p.Pos = d.Pos;
        if (K == Tok.Assign)
        {
            Advance();
            p.Default = Here;
            _i = ElementEnd(_i, true);
        }
        return p;
    }

    /// <summary>The end of a list's element that starts at <paramref name="i"/>: the ',' or closing bracket after it. A '&lt;'
    /// opens a bracket when it follows a template's name, or (in <paramref name="expr"/>essions) when in doubt.</summary>
    private int ElementEnd(int i, bool expr)
    {
        int d = 0;
        for (; ; i++)
        {
            Tok k = _t[i].Kind;
            switch (k)
            {
                case Tok.LParen or Tok.LBrace or Tok.LBracket: d++; break;
                case Tok.RParen or Tok.RBrace or Tok.RBracket: if (d-- == 0) return i; break;
                case Tok.Comma when d == 0: return i;
                case Tok.Semi when d == 0: return i;
                case Tok.Eof: return i;
                case Tok.Gt when d == 0 && _noGt: return i;
                case Tok.Lt when d == 0 && OpensAngle(i): i = SkipAngles(i) - 1; break;
            }
        }
    }

    private bool OpensAngle(int i)
    {
        if (i == 0) return false;
        Token b = _t[i - 1];
        if (b.Kind == Tok.RBracket) return true;    // a lambda's
        if (b.Kind != Tok.Ident) return false;
        Kw k = KwAt(i - 1);
        if (k is Kw.StaticCast or Kw.DynamicCast or Kw.ConstCast or Kw.ReinterpretCast or Kw.Template) return true;
        if (k != Kw.CxxCount) return false;
        if (KwAt(i - 2) == Kw.Template) return true;
        if (_t[i - 2].Kind is Tok.ColonColon or Tok.Dot or Tok.Arrow)
        {
            // A member's name says nothing: brackets when they close before the element ends, and what follows can.
            int e = SkipAngles(i);
            return _t[e - 1].Kind == Tok.Gt && _t[e].Kind is Tok.LParen or Tok.ColonColon or Tok.Comma or Tok.RParen or Tok.LBrace or Tok.Gt or Tok.Semi or Tok.Ellipsis or Tok.Amp or Tok.AndAnd or Tok.Star or Tok.OrOr or Tok.RBrace or Tok.Ident or Tok.Ge;
        }
        Sym? s = Find(b.Sym);
        if (!_lib && s is null or { Kind: SK.Func, Tmpls: null })
        {
            // f<A>(a): a template that only the arguments' namespaces know.
            int e = SkipAngles(i);
            return _t[e - 1].Kind == Tok.Gt && _t[e].Kind == Tok.LParen;
        }
        return s != null && (s.Kind == SK.Template || s.Tmpls != null || (s.Kind == SK.Type && s.T != null) || (s.Kind == SK.Pack && s.Elems is [{ T: not null }, ..]));
    }

    // ---- packs ----

    /// <summary>The packs a pattern names that no expansion inside it uses up.</summary>
    private List<Sym>? PacksIn(int from, int to)
    {
        List<Sym>? l = null;
        void Walk(int a, int b)
        {
            // Elements between commas: one that ends with '...' is an expansion of its own.
            int start = a;
            for (int k = a; k <= b; k++)
            {
                if (k < b && _t[k].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket) { int m = Matching(k); if (m >= b) return; k = m; continue; }
                if (k < b && _t[k].Kind == Tok.Lt && OpensAngle(k)) { k = SkipAngles(k) - 1; continue; }
                if (k == b || _t[k].Kind is Tok.Comma or Tok.Semi)
                {
                    if (k > start && _t[k - 1].Kind != Tok.Ellipsis) Element(start, k);
                    start = k + 1;
                }
            }
        }
        void Element(int a, int b)
        {
            for (int k = a; k < b; k++)
            {
                Token t = _t[k];
                if (t.Kind is Tok.LParen or Tok.LBrace or Tok.LBracket)
                {
                    int m = Matching(k);
                    if (t.Kind == Tok.LParen && IsFold(k + 1, m)) { k = m; continue; }
                    if (t.Kind == Tok.LBrace && k > a) Statements(k + 1, m); else Walk(k + 1, m);
                    k = m;
                    continue;
                }
                if (t.Kind == Tok.Lt && k > a && OpensAngle(k)) { int e = SkipAngles(k); Walk(k + 1, e - 1); k = e - 1; continue; }
                if (t.Kind != Tok.Ident) continue;
                if (t.Sym == (int)Kw.Sizeof && _t[k + 1].Kind == Tok.Ellipsis) { k = Matching(k + 2); continue; }
                if (t.Sym < (int)Kw.CxxCount)
                {
                    continue;
                }
                if (k > 0 && _t[k - 1].Kind is Tok.Dot or Tok.Arrow or Tok.ColonColon) continue;
                if (Find(t.Sym) is { Kind: SK.Pack } s && s.Cur < 0) { l ??= []; if (!l.Contains(s)) l.Add(s); }
            }
        }
        void Statements(int a, int b) => Walk(a, b);
        Element(from, to);
        return l;
    }

    private bool IsFold(int a, int b)
    {
        for (int k = a; k < b; k++)
        {
            Tok t = _t[k].Kind;
            if (t is Tok.LParen or Tok.LBrace or Tok.LBracket) { k = Matching(k); continue; }
            if (t == Tok.Lt && k > a && _t[k - 1].Kind == Tok.Ident && OpensAngle(k) && SkipAngles(k) - 1 is var close && close > k && close < b) { k = close; continue; }
            if (t == Tok.Comma && !(k + 1 < b && _t[k + 1].Kind == Tok.Ellipsis) && _t[k - 1].Kind != Tok.Ellipsis) return false;
            if (t == Tok.Ellipsis) return (k == a || IsFoldOp(_t[k - 1].Kind)) && k + 1 < b && IsFoldOp(_t[k + 1].Kind) && k == a || (k > a && IsFoldOp(_t[k - 1].Kind) && (k + 1 == b || IsFoldOp(_t[k + 1].Kind)));
        }
        return false;
    }

    private static bool IsFoldOp(Tok k) => k is Tok.Plus or Tok.Minus or Tok.Star or Tok.Slash or Tok.Percent or Tok.Caret or Tok.Amp or Tok.Pipe or Tok.Assign or Tok.Lt or Tok.Gt
        or Tok.Shl or Tok.PlusEq or Tok.MinusEq or Tok.StarEq or Tok.SlashEq or Tok.PercentEq or Tok.CaretEq or Tok.AmpEq or Tok.PipeEq or Tok.ShlEq or Tok.ShrEq or Tok.EqEq or Tok.Ne
        or Tok.Le or Tok.Ge or Tok.Spaceship or Tok.AndAnd or Tok.OrOr or Tok.Comma or Tok.Dot or Tok.Arrow;

    /// <summary>A comma-separated list up to <paramref name="close"/>, which is read too; expansions give an element each.</summary>
    private List<T> ListOf<T>(Tok close, Func<T> one)
    {
        var l = new List<T>();
        while (K != close)
        {
            Element(l, one);
            if (!Accept(Tok.Comma)) break;
        }
        Expect(close);
        return l;
    }

    /// <summary>Whether anything around could be a pack: else no element needs a look ahead.</summary>
    private bool PacksAround()
    {
        for (Scope? s = _scope; s != null && s.Kind != ScopeKind.Namespace; s = s.Parent) if (s.Kind == ScopeKind.Template || (s.Kind == ScopeKind.Params && s.Fn?.X?.Tmpl != null)) return true;
        return false;
    }

    private void Element<T>(List<T> to, Func<T> one)
    {
        int start = _i;
        if (PacksAround())
        {
            int end = ElementEnd(start, true);
            if (end > start && _t[end - 1].Kind == Tok.Ellipsis && _t[end - 2].Kind != Tok.Comma && PacksIn(start, end - 1) is { } packs)
            {
                Expand(packs, () =>
                {
                    _i = start;
                    var had = _pat ? Unexpanded(packs) : null;
                    T e = one();
                    if (had != null) { for (int k = 0; k < had.Length; k++) packs[k].Elems = had[k]; e = Expanded(e); }
                    to.Add(e);
                    if (_i != end - 1) throw Err("expected '...' after the pattern");
                });
                _i = end - 1;
                Advance();
                return;
            }
        }
        T x = one();
        if (_pat && K == Tok.Ellipsis) { Advance(); x = Expanded(x); }
        to.Add(x);
    }

    /// <summary>In a pattern an element of a pack can itself be an expansion, Ts...: the pattern goes inside it. Gives the
    /// packs as they were when there is such an element.</summary>
    private static TArg[]?[]? Unexpanded(List<Sym> packs)
    {
        static bool Is(TArg a) => a.Ty is { Kind: TypeKind.Expand } || a.Pat is { Kind: TypeKind.Expand };
        if (!packs.Exists(y => y.Elems != null && Is(y.Elems[y.Cur]))) return null;
        var had = new TArg[]?[packs.Count];
        for (int k = 0; k < had.Length; k++)
        {
            Sym y = packs[k];
            had[k] = y.Elems;
            if (y.Elems == null || !Is(y.Elems[y.Cur])) continue;
            y.Elems = (TArg[])y.Elems.Clone();
            TArg a = y.Elems[y.Cur];
            y.Elems[y.Cur] = a.Ty is { Base: { Kind: TypeKind.TParam, X.Tmpl: { } t } } ? new TArg { T = t } : a.Ty != null ? TArg.Of(a.Ty.Base!) : new TArg { Pat = a.Pat!.Base, VTy = a.VTy };
        }
        return had;
    }

    private static T Expanded<T>(T x) => x switch
    {
        TArg a => (T)(object)(a.Ty != null ? TArg.Of(new CType(TypeKind.Expand) { Base = a.Ty }) : a.Pat != null ? new TArg { Pat = new CType(TypeKind.Expand) { Base = a.Pat }, VTy = a.VTy }
            : a.T is { Kind: TK.Param, ParamType: { } p } ? TArg.Of(new CType(TypeKind.Expand) { Base = p }) : a),
        _ => x,
    };

    private void Expand(List<Sym> packs, Action each)
    {
        int n = packs[0].PackSize;
        foreach (Sym y in packs) if (y.PackSize != n) throw Err($"mismatched argument pack lengths: {n} and {y.PackSize}");
        try
        {
            for (int k = 0; k < n; k++)
            {
                foreach (Sym y in packs) y.Cur = k;
                each();
            }
        }
        finally { foreach (Sym y in packs) y.Cur = -1; }
    }

    // ---- dependent things in patterns ----

    /// <summary>Whether the tokens name anything that depends on a template parameter.</summary>
    private bool Dependent(int from, int to)
    {
        for (int k = from; k < to; k++)
        {
            Token t = _t[k];
            if (t.Kind != Tok.Ident) continue;
            if (t.Sym < (int)Kw.CxxCount) { if (t.Sym == (int)Kw.This) return true; continue; }
            if (k > 0 && _t[k - 1].Kind is Tok.Dot or Tok.Arrow) return true;
            if (Find(t.Sym) is not { } s) continue;
            if (IsDependentSym(s)) return true;
        }
        return false;
    }

    private static bool IsDependentSym(Sym s) => s.Kind switch
    {
        SK.Type => IsDependent(s.Ty!) || (s.Ty!.Kind == TypeKind.Auto),
        SK.Value => s.Val == null,
        SK.Template => s.T!.Kind == TK.Param,
        SK.Var => s.V!.X is { } && (IsDependent(s.V.Ty) || s.V.Ty.Kind == TypeKind.Auto),
        SK.Pack => true,
        _ => false,
    };

    private int CloseOf(Tok close)
    {
        int d = 0;
        for (int k = _i; ; k++)
        {
            Tok t = _t[k].Kind;
            if (d == 0 && t == close) return k;
            if (t is Tok.LParen or Tok.LBrace or Tok.LBracket) d++;
            else if (t is Tok.RParen or Tok.RBrace or Tok.RBracket) d--;
            else if (t == Tok.Eof) throw Err("unexpected end of file");
        }
    }

    /// <summary>In a pattern: a value up to <paramref name="close"/> that depends on parameters, as a type that stands for it.</summary>
    private bool DependentUntil(Tok close, out CType? dep)
    {
        int end = CloseOf(close);
        dep = null;
        if (!Dependent(_i, end)) return false;
        dep = ValuePattern(_i, end);
        _i = end;
        return true;
    }

    private CType ValuePattern(int from, int to)
    {
        if (to == from + 1 && _t[from].Kind == Tok.Ident && Find(_t[from].Sym) is { } y && (y.Kind == SK.Pack && y.Cur >= 0 ? Element(y) : y) is { Kind: SK.Value, Val: null, Ty: { } p }) return p;
        return new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = Key(from, to) } };
    }

    /// <summary>What dependent tokens are spelled like, with parameters by number.</summary>
    private string Key(int from, int to)
    {
        var s = new System.Text.StringBuilder();
        for (int k = from; k < to; k++)
        {
            Token t = _t[k];
            if (t.Kind == Tok.Ident)
            {
                if (t.Sym >= (int)Kw.CxxCount && Find(t.Sym) is { } y && y.Kind is SK.Type or SK.Value && y.Ty is { } p && IsDependent(p)) _ = p.Kind == TypeKind.TParam ? s.Append('$').Append(p.X!.Index) : s.Append(TypeText(p));
                else if (t.Sym >= (int)Kw.CxxCount && Find(t.Sym) is { Kind: SK.Template, T: { Kind: TK.Param, ParamType.X: { } m } }) s.Append('$').Append(m.Index);      // in an alias, what the parameter is bound to
                // An argument of an alias or of the class around: it differs where the name does not, enable_if_t<D, U> and enable_if_t<!D, U>.
                else if (t.Sym >= (int)Kw.CxxCount && !(k > from && _t[k - 1].Kind is Tok.ColonColon or Tok.Dot or Tok.Arrow) && Find(t.Sym) is { Kind: SK.Type or SK.Value, Owner.Kind: ScopeKind.Template } z)
                    s.Append(z.Kind == SK.Type ? TypeText(z.Ty!) : z.Val is { Kind: ExprKind.Int } n ? n.I.ToString() : _names.Name(t.Sym));
                else s.Append(_names.Name(t.Sym));
                s.Append(' ');
            }
            else if (t.Kind is Tok.Num or Tok.Str or Tok.Char) s.Append(_names.Name(t.Sym)).Append(' ');
            else s.Append(System.Text.Encoding.UTF8.GetString(Lexer.Spelling(t.Kind)));
        }
        return s.ToString();
    }

    private CType OpaqueTo(Tok close)
    {
        int end = CloseOf(close);
        var t = new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = "(" + Key(_i, end) + ")" } };
        _i = end;
        Advance();
        return t;
    }

    /// <summary>Past a requires-clause's constraint, from the word 'requires' on.</summary>
    private void SkipConstraint()
    {
        Advance();
        while (true)
        {
            while (K == Tok.Bang) Advance();
            if (IsX(Kw.Requires))
            {
                Advance();
                if (K == Tok.LParen) SkipBalanced();
                if (K != Tok.LBrace) throw Err("expected '{' in a requires-expression");
                SkipBalanced();
            }
            else if (K == Tok.LParen) SkipBalanced();
            else
            {
                if (K is not (Tok.Ident or Tok.Num or Tok.ColonColon)) throw Err($"expected a constraint before {Shown()}");
                if (K != Tok.ColonColon) Advance();
                while (true)
                {
                    if (K == Tok.ColonColon) { Advance(); if (IsX(Kw.Template)) Advance(); Advance(); }
                    else if (K == Tok.Lt) { _i = SkipAngles(_i) - 1; Advance(); }
                    else break;
                }
            }
            if (K is Tok.AndAnd or Tok.OrOr) { Advance(); continue; }
            return;
        }
    }

    // ---- enumerations ----

    private CType XEnum(ref XSpec s)
    {
        Advance();
        bool scoped = AcceptX(Kw.Class) || AcceptKwX(Kw.Struct);
        var a = new Attrs();
        Attributes(ref a);
        int name = 0, pos = P;
        Scope home = _scope;
        if (IsName || K == Tok.ColonColon)
        {
            if (Peek() == Tok.ColonColon || K == Tok.ColonColon)
            {
                NameRef r = ReadName(true, declarator: true);
                name = r.Name;
                if (r.In != null) home = r.In;
                if (K is not (Tok.LBrace or Tok.Colon) && r.Ty != null) return r.Ty;
            }
            else { name = _t[_i].Sym; Advance(); }
        }
        CType? fixedTy = null;
        if (K == Tok.Colon && !(_t[_i + 1].Kind != Tok.Ident && _t[_i + 1].Kind != Tok.ColonColon))
        {
            Advance();
            fixedTy = _pat && Dependent(_i, _i + 1) ? CType.Int : XSpecifiers(typeOnly: true).Ty.Unq;
        }
        Sym? old = name != 0 ? home.Find(name) : null;
        CType? had = old == null ? null : old.Kind is SK.Tag or SK.Type ? old.Ty : old.Tag;
        if (K != Tok.LBrace && (fixedTy == null && !scoped))
        {
            if (Find(name, true) is { } f && (f.Tag ?? f.Ty) is { Enum: not null } ft) return ft;
            throw Err(pos, $"use of enum '{_names.Name(name)}' without previous declaration");
        }
        CType t;
        EnumDef e;
        if (had?.Enum is { } oe) { t = had; e = oe; }
        else
        {
            CType u = fixedTy ?? (scoped ? CType.Int : CType.UInt);
            e = new EnumDef { Name = name == 0 ? "<unnamed enum>" : _names.Name(name), Under = u, Scoped = scoped, Outer = home, Fixed = fixedTy != null || scoped };
            t = new CType(u.Kind, (int)u.Size, u.Align) { Enum = e };
            e.Members = new Scope(ScopeKind.Enum, home);
            _prog.Enums.Add(e);
            if (name != 0) Name(home, name, t);
        }
        if (K != Tok.LBrace) { s.Defines = true; return t; }
        if (e.Complete) throw Err(pos, $"redefinition of '{e.Name}'");
        s.Defines = true;
        e.Complete = true;
        Advance();
        long v = -1, min = 0;
        ulong max = 0;
        CType last = e.Fixed ? e.Under : CType.Int;
        Const? wide = null;
        var made = new List<Sym>();
        Scope outer = _scope;
        _scope = e.Members!;
        while (K != Tok.RBrace)
        {
            int n = IsName ? _t[_i].Sym : throw Err($"expected an enumerator before {Shown()}");
            Advance();
            Attributes(ref a);
            v = unchecked(v + 1);
            CType vt = last;
            if (wide != null && K != Tok.Assign) throw Unsupported(P, "an enumerator without a value after one of more than 64 bits");
            wide = null;
            if (Accept(Tok.Assign))
            {
                Expr x = XRvalue(XConditional());
                if (IsClass(x.Ty)) x = XRvalue(ImplicitTo(x, e.Under, pos));
                if (!ConstEval(x, out Const c)) throw Err(x.Pos, "an enumerator's value must be a constant");
                v = c.I;
                if (x.Ty.Is128 && c.Hi != (x.Ty.IsUnsigned ? 0 : v >> 63)) wide = c;
                vt = x.Ty.Enum != null ? x.Ty.Enum.Under : x.Ty.Unq;
            }
            bool negative = v < 0 && !vt.IsUnsigned;
            if (negative) min = Math.Min(min, v); else max = Math.Max(max, (ulong)v);
            CType et = e.Fixed ? e.Under : negative ? (v >= int.MinValue ? CType.Int : CType.Long)
                : (ulong)v <= int.MaxValue ? CType.Int : (ulong)v <= uint.MaxValue ? CType.UInt : (ulong)v <= long.MaxValue ? CType.Long : CType.ULong;
            last = et;
            var y = new Sym { Kind = SK.Value, Ty = et, Val = wide is { } w ? Literal(w, et, pos) : IntLit(v, pos, et), User = !_lib };
            made.Add(y);
            e.Members!.Put(n, y);
            if (!Accept(Tok.Comma)) break;
        }
        Expect(Tok.RBrace);
        _scope = outer;
        Attributes(ref a);
        if (!e.Fixed)
        {
            CType u = min < 0 ? (min < int.MinValue || max > int.MaxValue ? CType.Long : CType.Int) : max > uint.MaxValue ? CType.ULong : CType.UInt;
            if (a.Packed) u = min < 0 ? (min >= sbyte.MinValue && max <= 127 ? CType.SChar : CType.Int) : max <= 255 ? CType.UChar : max <= 65535 ? CType.UShort : u;
            if (u.Kind != e.Under.Kind)
            {
                // The type was made with a guess: make it again under the same name.
                var t2 = new CType(u.Kind, (int)u.Size, u.Align) { Enum = e };
                if (name != 0) Name(home, name, t2);
                t = t2;
            }
            e.Under = u;
            e.Promo = min < 0 || max <= int.MaxValue ? (u.Size > 4 ? CType.Long : CType.Int) : max <= uint.MaxValue ? CType.UInt : max <= long.MaxValue ? CType.Long : CType.ULong;
        }
        else e.Promo = e.Under.Size < 4 ? CType.Int : e.Under;
        foreach (Sym y in made)
        {
            y.Ty = t;
            y.Val = y.Val!.Kind == ExprKind.Quad ? Literal(new Const { I = y.Val.I, Hi = (long)y.Val.L.M }, t, pos) : IntLit(Wrap(y.Val.I, e.Under), pos, t);
            e.Values.Add((_names.Name(y.Name), y.Val.I));
            if (!e.Scoped)
            {
                Sym z = home.Put(y.Name, new Sym { Kind = SK.Value, Ty = t, Val = y.Val, User = y.User, Access = _access });
                e.Members!.Put(y.Name, new Sym { Kind = SK.Value, Ty = t, Val = y.Val, User = y.User });
            }
        }
        return t;
    }

    /// <summary>Gives a type its name in a scope; a function or variable of the same name hides it.</summary>
    /// <summary>What the program defines in std takes the place of a name of the library whose header is not included.</summary>
    private void Displace(Scope at, int name)
    {
        if (!_lib && at.Lazy != null && at.Map is { } m && m.TryGetValue(name, out Sym? y) && y is { Soft: true, User: false }) m.Remove(name);
    }

    private Sym Name(Scope home, int name, CType t)
    {
        if (home.Find(name) is { } o && o.Kind is SK.Func or SK.Var or SK.Value or SK.Field) { o.Tag = t; return o; }
        return home.Put(name, new Sym { Kind = SK.Tag, Ty = t, User = !_lib, Access = _access });
    }

    // ---- namespaces ----

    private void TopDecl()
    {
        if (Accept(Tok.Semi)) return;
        if (K == Tok.LBracket)
        {
            var none = new Attrs();
            int at = _i;
            Attributes(ref none);
            if (Accept(Tok.Semi)) return;
            if (XKw != Kw.Template) _i = at;
        }
        switch (XKw)
        {
            case Kw.Extension: Advance(); TopDecl(); return;
            case Kw.StaticAssert: XStaticAssert(); return;
            case Kw.Asm: throw Unsupported(P, "file-scope asm yet (C# port)");
            case Kw.Namespace: NamespaceDecl(false); return;
            case Kw.Inline when KwAt(_i + 1) == Kw.Namespace: Advance(); NamespaceDecl(true); return;
            case Kw.Using: UsingDecl(); return;
            case Kw.Template: TemplateDecl(); return;
            case Kw.Extern when KwAt(_i + 1) == Kw.Template: Advance(); ExplicitInstantiation(false); return;
            case Kw.Extern when Peek() == Tok.Str:
            {
                bool c = _names.Name(_t[_i + 1].Sym) == "\"C\"";
                bool outer = _cLinkage;
                Advance();
                Advance();
                _cLinkage = c;
                if (Accept(Tok.LBrace))
                {
                    while (K != Tok.RBrace) { if (K == Tok.Eof) throw Err("expected '}'"); GuardedX(null); }
                    Advance();
                }
                else { _externBlock = true; TopDecl(); _externBlock = false; }
                _cLinkage = outer;
                return;
            }
        }
        if (!_lib && AtImportMark) { Advance(); return; }
        if (!_lib && IsName && ModuleLine()) return;
        SimpleDecl(null);
    }

    private bool _cLinkage, _externBlock;

    private void NamespaceDecl(bool inline)
    {
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        Scope at = _scope;
        int name = 0;
        if (IsName)
        {
            name = _t[_i].Sym;
            Advance();
            Attributes(ref a);
            if (Accept(Tok.Assign))
            {
                NameRef r = ReadName(true);
                if (r.S is not { Kind: SK.Namespace } n) throw Err("expected a namespace's name");
                at.Put(name, new Sym { Kind = SK.Namespace, Ns = n.Ns, User = !_lib });
                Expect(Tok.Semi);
                return;
            }
        }
        Scope s = at == _global && InSpace(_root, name) is { Kind: SK.Namespace } lib && name != 0 ? lib.Ns! : name == 0 ? Anonymous(at) : NewSpace(at, name, inline);
        if (name != 0 && s.Parent != at && at.Find(name) == null && s.Parent == _root) at.Put(name, new Sym { Kind = SK.Namespace, Ns = s, User = true });
        if (s.Lazy != null || s == _std) foreach (Sym y in at.Map?.Values.Where(v => v.Ns == s) ?? []) y.Hidden = false;
        _scope = s;
        while (Accept(Tok.ColonColon))
        {
            bool inl = AcceptKwX(Kw.Inline);
            if (!IsName) throw Err("expected a namespace's name");
            _scope = NewSpace(_scope, _t[_i].Sym, inl);
            Advance();
        }
        Expect(Tok.LBrace);
        while (K != Tok.RBrace) { if (K == Tok.Eof) throw Err("expected '}'"); GuardedX(null); }
        Advance();
        _scope = at;
    }

    private Scope Anonymous(Scope at)
    {
        const int id = -1;
        if (at.Find(id) is { } old) return old.Ns!;
        var s = new Scope(ScopeKind.Namespace, at) { Name = "" };
        at.Put(id, new Sym { Kind = SK.Namespace, Ns = s, User = !_lib });
        (at.Used ??= []).Add(s);
        return s;
    }

    private void UsingDecl()
    {
        int pos = P;
        Advance();
        if (AcceptX(Kw.Namespace))
        {
            NameRef r = ReadName(true);
            if (r.S is not { Kind: SK.Namespace } n) throw Err(pos, $"'{_names.Name(r.Name)}' is not a namespace");
            if (_scope.Used?.Contains(n.Ns!) != true) (_scope.Used ??= []).Add(n.Ns!);
            var a = new Attrs();
            Attributes(ref a);
            Expect(Tok.Semi);
            return;
        }
        if (AcceptX(Kw.Enum) || IsKw(Kw.Enum))
        {
            if (IsKw(Kw.Enum)) Advance();
            NameRef r = ReadName(true);
            if (r.Ty?.Enum is not { } e) throw Err(pos, "expected an enumeration after 'using enum'");
            foreach (var (n, y) in e.Members!.Map ?? []) _scope.Put(n, new Sym { Kind = SK.Value, Ty = y.Ty, Val = y.Val, User = !_lib });
            Expect(Tok.Semi);
            return;
        }
        // using name = type;
        if (IsName && (Peek() == Tok.Assign || (Peek() == Tok.LBracket && Peek(2) == Tok.LBracket) || KwAt(_i + 1) == Kw.Attribute))
        {
            int name = _t[_i].Sym;
            Advance();
            var a = new Attrs();
            Attributes(ref a);
            Expect(Tok.Assign);
            CType t = TypeId();
            Attributes(ref a);
            t = Attributed(t, ref a, pos);
            if (a.Align != 0) t = t.WithAlign(a.Align);
            Typedef(name, t, pos);
            Expect(Tok.Semi);
            return;
        }
        do
        {
            AcceptX(Kw.Typename);
            int start = _i, end = ElementEnd(_i, false);
            if (!_pat && _t[end - 1].Kind == Tok.Ellipsis && PacksIn(start, end - 1) is { } packs)
            {
                Expand(packs, () => { _i = start; AcceptX(Kw.Typename); UsingName(pos); });
                _i = end - 1;
                Advance();
            }
            else UsingName(pos);
        } while (Accept(Tok.Comma));
        Expect(Tok.Semi);
    }

    private void Typedef(int name, CType t, int pos)
    {
        if (_scope.Find(name) is { } o)
        {
            if (o.Kind == SK.Type && o.Ty is { } ot && !SameType(ot, t) && _scope.Kind != ScopeKind.Class) throw Err(pos, $"conflicting declaration of '{_names.Name(name)}': '{TypeText(t)}' after '{TypeText(ot)}'");
            if (o.Kind == SK.Tag && SameType(o.Ty!, t)) return;
            if (_lib && o.User) return;
        }
        // An unnamed class takes the name of its typedef.
        if (IsClass(t) && t.Q == 0 && Info(t).Name == 0 && t.Struct!.Name.StartsWith('<')) { t.Struct.Name = _names.Name(name); }
        else if (t.Enum is { } e && e.Name.StartsWith('<')) e.Name = _names.Name(name);
        _scope.Put(name, new Sym { Kind = SK.Type, Ty = t, User = !_lib, Access = _access });
    }

    private void UsingName(int pos)
    {
        NameRef r = ReadName(true, declarator: true, usingDecl: true);
        if (r.Dep) return;
        if (_scope.Kind == ScopeKind.Class)
        {
            // using Alias::Alias and using Param<T>::Param name the constructors too.
            int k = _i - 3;
            if (r.S == null && r.In?.Cls is { } from && k > 0 && _t[k + 1].Kind == Tok.ColonColon)
            {
                for (int d = 0; ; k--) if (_t[k].Kind == Tok.Gt) d++; else if ((_t[k].Kind == Tok.Lt && --d == 0) || d == 0) break;
                if (_t[k].Kind == Tok.Lt) k--;
                if (_t[k].Kind == Tok.Ident && _t[k].Sym == r.Name) r.Name = Info(from).Name;
            }
            UsingMember(r, pos);
            return;
        }
        if (r.S == null && _lib) return;       // of a header that is not included
        if (r.S == null) throw Err(pos, $"'{_names.Name(r.Name)}' has not been declared" + (r.In != null ? $" in '{ScopeText(r.In).TrimEnd(':')}'" : ""));
        Sym s = r.S;
        Sym? here = _scope.Find(r.Name);
        if (s.Kind == SK.Func)
        {
            if (here is { Kind: SK.Func })
            {
                if (s.Fns != null) foreach (Func f in s.Fns) if (!(here.Fns ??= []).Contains(f)) here.Fns.Add(f);
                if (s.Tmpls != null) foreach (Template t in s.Tmpls) if (!(here.Tmpls ??= []).Contains(t)) here.Tmpls.Add(t);
                return;
            }
            _scope.Put(r.Name, new Sym { Kind = SK.Func, Fns = s.Fns == null ? null : [.. s.Fns], Tmpls = s.Tmpls == null ? null : [.. s.Tmpls], Using = true, User = !_lib });
            return;
        }
        _scope.Put(r.Name, new Sym { Kind = s.Kind, V = s.V, Ty = s.Ty, Val = s.Val, T = s.T, Ns = s.Ns, Tag = s.Tag, Using = true, User = !_lib });
    }

    private void XStaticAssert()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        if (_pat) { _i = CloseOf(Tok.RParen); Advance(); Expect(Tok.Semi); return; }
        int lives = _lives;
        Expr e = Whole(XConditional(), lives);
        bool ok = ConstTrue(e);
        string m = "";
        if (Accept(Tok.Comma))
        {
            while (K == Tok.Str) { m += _names.Name(_t[_i].Sym); Advance(); }
            if (K != Tok.RParen) { if (ok) _i = CloseOf(Tok.RParen); else XExpression(); }
        }
        Expect(Tok.RParen);
        Expect(Tok.Semi);
        if (!ok) throw Err(pos, m.Length > 0 ? "static assertion failed: " + m : "static assertion failed");
    }

    // ---- functions and variables ----

    /// <summary>A declaration that is not of a template. <paramref name="into"/>: the block it is in, if any.</summary>
    private void SimpleDecl(Stmt? into)
    {
        Scope at = _scope;
        if (into == null) (_late, _lateScope) = ([], at);
        int first = _i;
        XSpec s;
        try { s = XSpecifiers(); }
        catch { _late = null; throw; }
        if (_late is { Count: 0 }) _late = null;
        List<(CType Owner, byte Access, int Pos, string Name)>? late = _late;
        _late = null;
        if (late != null && K == Tok.Semi) { _late = late; LateAccess(new XDecl()); }
        FlushVlaTo(into);
        if (K == Tok.Semi && s.Defines && IsClass(s.Ty) && s.Ty.Struct!.IsUnion && Info(s.Ty).Name == 0)
        {
            // An anonymous union's members are names of the scope.
            var u = new XDecl { A = s.A, Name = N("union#" + P), Pos = P };
            DeclareVar(s, u, s.Ty, at, into);
            Var v = at.Find(u.Name)!.V!;
            foreach (var (name, y) in Info(s.Ty).Scope.Map ?? [])
                if (y.Kind == SK.Field) at.Put(name, new Sym { Kind = SK.Value, Val = Descend(NameVar(v, P), y.Fld!, P), Ty = y.Fld!.Ty, User = true });
            Advance();
            return;
        }
        if (Accept(Tok.Semi)) return;
        if (s.Auto && K is Tok.LBracket or Tok.Amp or Tok.AndAnd && IsBinding()) { StructuredBinding(s, into); return; }
        if (_warn && K == Tok.LParen && into != null) GuardDeclared(s.Ty, first);
        while (true)
        {
            var d = new XDecl { A = s.A };
            if (IsAbbreviated(s)) { AbbreviatedTemplate(s, at); _scope = at; return; }
            CType t = XDeclarator(s.Ty, d);
            int tpos = P;
            if (late != null) { _late = late; LateAccess(d); }
            FlushVlaTo(into);
            if (d.Name == 0 && d.Id == null) throw Err($"expected a name in the declaration before {Shown()}");
            Attributes(ref d.A);
            if (IsKw(Kw.Asm)) { Advance(); SkipBalanced(); Attributes(ref d.A); }
            t = Attributed(t, ref d.A, tpos);
            while (XKw == Kw.Alignas) { XSpec al = XSpecifiers(typeOnly: true, onlyAlign: true); d.A.Align = Math.Max(d.A.Align, al.A.Align); }
            if (ContractMode != 0) ContractRules(d, t, s.Typedef);
            if (s.Typedef) { _scope = at; Typedef(d.Name, d.A.Align != 0 ? t.WithAlign(d.A.Align) : t, d.Pos); }
            else if (t.Kind == TypeKind.Func)
            {
                if (d.Params == null) { d.Params = []; foreach (CType p in t.Params) d.Params.Add(new XParam { Ty = p, Pos = d.Pos }); d.ParamScope = new Scope(ScopeKind.Params, _scope); d.ThisQ = t.X?.FnQ ?? 0; d.ThisRef = t.X?.FnRef ?? 0; d.NoThrow = t.X?.NoThrow ?? false; }
                Func f = DeclareFn(s, d, t, at, into != null);
                bool body = FunctionTail(f, d, into != null);
                _scope = at;
                if (body) return;
            }
            else DeclareVar(s, d, t, at, into);
            _scope = at;
            if (Accept(Tok.Comma)) continue;
            Expect(Tok.Semi);
            return;
        }
    }

    private void FlushVlaTo(Stmt? into)
    {
        if (_pendingVla == null) return;
        if (into != null) into.Items!.AddRange(_pendingVla);
        _pendingVla = null;
    }

    /// <summary>What follows a function's declarator: '= default', '= delete', '= 0', a body, or nothing. True: a body.</summary>
    private bool FunctionTail(Func f, XDecl d, bool local)
    {
        FuncInfo x = f.X!;
        if (K == Tok.Assign)
        {
            Advance();
            if (AcceptKwX(Kw.Default)) { x.Defaulted = true; if (x.InClass || !x.Defaulted) { } SynthesizeDefault(f, d.Pos); }
            else if (AcceptX(Kw.Delete)) { x.Deleted = true; if (K == Tok.LParen) SkipBalanced(); }
            else if (K == Tok.Num) { x.Pure = true; Advance(); }
            else throw Err($"expected 'default', 'delete' or 0 before {Shown()}");
            return false;
        }
        if (K is not (Tok.LBrace or Tok.Colon) && !IsX(Kw.Try)) return false;
        if (local) throw Err(P, "a function definition is not allowed here");
        if (_lib && x.Body.Has) { SkipBody(); return true; }         // the port's own stands
        if (f.HasBody || x.Body.Has) throw Err(d.Pos, $"redefinition of '{Pretty(f)}'");
        TakeBody(f, d);
        SkipBody();
        if (!_lib && !x.InClass) NeedBody(f);
        return true;
    }

    /// <summary>The body starts here: the parameters' names are this declarator's.</summary>
    private void TakeBody(Func f, XDecl d)
    {
        FuncInfo x = f.X!;
        x.Body = Here;
        if (!_lib && x.Sees == 0 && x.Tmpl == null && (x.Cls == null || Info(x.Cls) is { Lambda: false, Tmpl: null })) x.Sees = _templateSeq - 1;
        x.ParamScope = d.ParamScope;
        x.Scope = d.ParamScope!.Parent!;
        d.ParamScope.Fn = f;
        f.Params = MakeParams(f, d);
        TakeContracts(f, d, false);
    }

    private void SkipBody()
    {
        if (IsX(Kw.Try)) Advance();
        if (K == Tok.Colon)
        {
            Advance();
            while (true)
            {
                while (K is not (Tok.LParen or Tok.LBrace))
                {
                    if (K == Tok.Eof) throw Err("expected a function body");
                    if (K == Tok.Lt) { _i = SkipAngles(_i) - 1; }
                    Advance();
                }
                SkipBalanced();
                Accept(Tok.Ellipsis);
                if (!Accept(Tok.Comma)) break;
            }
        }
        if (K != Tok.LBrace) throw Err($"expected a function body before {Shown()}");
        SkipBalanced();
        while (IsX(Kw.Catch)) { Advance(); SkipBalanced(); SkipBalanced(); }
    }

    /// <summary>The variables of the parameters, in the scope their declarator made.</summary>
    private List<Var> MakeParams(Func f, XDecl d)
    {
        var l = new List<Var>();
        SymMap? map = d.ParamScope!.Map;
        var at = new Dictionary<int, int>();
        foreach (XParam p in d.Params!)
        {
            Var v;
            if (p.Name != 0 && map != null && map.TryGetValue(p.Name, out Sym? s))
            {
                if (s.Kind == SK.Pack) { int k = at.GetValueOrDefault(p.Name); at[p.Name] = k + 1; v = s.VElems![k]; }
                else v = s.V!;
            }
            else v = new Var { Name = "", Ty = p.Ty, Pos = p.Pos };
            v.Ty = p.Ty;
            v.MaybeUnused = p.Unused;
            v.X ??= new VarInfo();
            v.X.Owner = f;
            l.Add(v);
        }
        if (f.X!.This != null) l.Insert(0, f.X.This);
        return l;
    }

    private Func NewFn(int name, CType t, int pos, XSpec s, Scope scope, CType? cls)
    {
        var f = new Func
        {
            Name = _names.Name(name), Ty = t, Pos = pos, Inline = s.Inline || s.Constexpr || cls != null, Static = s.Static && cls == null,
            NoInline = s.A.NoInline, AlwaysInline = s.A.AlwaysInline, NoReturn = s.A.NoReturn, Align = s.A.Align,
            X = new FuncInfo { Name = name, Scope = scope, Cls = cls, Constexpr = s.Constexpr || _lib, Lib = _lib, Consteval = s.Consteval, Explicit = s.Explicit, ExplicitAt = s.ExplicitAt, Access = cls != null ? _access : (byte)0 },
        };
        _prog.Funcs.Add(f);
        NameOutside(f, s.A);
        return f;
    }

    /// <summary>A declaration of a function: the one that is there already, or a new one of the set.</summary>
    private Func DeclareFn(XSpec s, XDecl d, CType t, Scope at, bool local)
    {
        if (s.Friend) return FriendFunction(s, d, t, at);
        if (d.Id is { In: { } home } id) return OutOfClass(s, d, t, home);
        Scope to = _scope;
        if (at.Kind == ScopeKind.Class) return Method(s, d, t);
        if (local) to = at.Space;
        if (d.Id?.Args != null || _specializing) return SpecializeFunction(s, d, t, to);
        return DeclareIn(to, s, d, t, local ? at : null);
    }

    private Func DeclareIn(Scope to, XSpec s, XDecl d, CType t, Scope? visible)
    {
        to.Lazy?.Load(this, to, d.Name);
        Sym? y = to.Find(d.Name);
        if (s.NoType && y is { Kind: SK.Template, T: { Kind: TK.Class } of })
        {
            Func guide = NewFn(d.Name, t, d.Pos, s, _scope, null);
            Finish(guide, d);
            (of.PlainGuides ??= []).Add(guide);
            return guide;
        }
        if (y != null && y.Kind is SK.Tag or SK.Type) { Sym n = new() { Kind = SK.Func, Fns = [], Tag = y.Ty, User = !_lib }; y = to.Put(d.Name, n); }
        if (y != null && y.Kind != SK.Func) throw Err(d.Pos, $"'{_names.Name(d.Name)}' redeclared as a different kind of symbol");
        bool c = _cLinkage || _externBlock && _cLinkage;
        if (y?.Fns != null)
            foreach (Func o in y.Fns)
                if (SameSig(o.Ty, t, false) && (SameReq(o, d) || o.X!.CLinkage))
                {
                    if (!_lib && y.Soft && (o.HasBody || o.X!.Body.Has)) { y.Fns = [.. y.Fns.Where(f => f != o)]; break; }
                    if (!SameType(o.Ty.Base!, t.Base!) && o.Ty.Base!.Kind != TypeKind.Auto && !o.X!.AutoRet) throw Err(d.Pos, $"ambiguating new declaration of '{_names.Name(d.Name)}'");
                    Redeclare(o, s, d);
                    return o;
                }
        foreach (Func o in _hiddenFriends.GetValueOrDefault((to, d.Name)) ?? [])
            if (SameSig(o.Ty, t, false) && SameReq(o, d) && !o.HasBody && !o.X!.Body.Has)
            {
                // The friend of a class is declared at last.
                y ??= to.Put(d.Name, new Sym { Kind = SK.Func, Fns = [], User = !_lib });
                (y.Fns ??= []).Add(o);
                if (!_lib) { y.User = true; y.Hidden = false; }
                visible?.Put(d.Name, y);
                o.X.Friend = false;
                o.X.Scope = _scope;
                o.Inline = s.Inline || s.Constexpr;
                o.Static = s.Static;
                Redeclare(o, s, d);
                if (!s.Static && !InAnonymous(to)) o.X.PrettyIn = to;
                return o;
            }
        Func f = NewFn(d.Name, t, d.Pos, s, _scope, null);
        FuncInfo x = f.X!;
        x.CLinkage = c;
        x.Seq = _lib ? 0 : _templateSeq++;      // the library is read when it is needed, but it was there
        x.AutoRet = t.Base!.Kind == TypeKind.Auto || HasAuto(t.Base);
        Finish(f, d);
        if (s.Constexpr || s.Inline) f.Inline = true;
        if (y == null) y = to.Put(d.Name, new Sym { Kind = SK.Func, Fns = [], User = !_lib });
        (y.Fns ??= []).Add(f);
        if (!_lib) { y.User = true; y.Hidden = false; }
        visible?.Put(d.Name, y);
        if (c || to.Root || _lib) { if (_prog.Runtime.TryGetValue(f.Name, out Func? r) && !s.Static) { if (c || SameC(r.Ty, t)) f.Fallback = r; if (f.Fallback is { NoReturn: true }) f.NoReturn = true; } }
        if (!s.Static && !InAnonymous(to)) x.PrettyIn = to;
        if (to.Root && !_lib && f.Name == "main") x.PrettyIn = null;
        return f;
    }

    private static bool InAnonymous(Scope? s) { for (; s != null; s = s.Parent) if (s.Kind == ScopeKind.Namespace && !s.Root && s.Name.Length == 0) return true; return false; }

    /// <summary>With its scope and parameters, if another file could name it.</summary>
    public static string PrettyName(Func f) => f.X is not { PrettyIn: { } to } x || x.CLinkage ? f.Name
        : ScopeText(to) + f.Name + "(" + string.Join(",", f.Ty.Params.Select(TypeText)) + (f.Ty.Variadic ? "..." : "") + ")" + (x.Args != null ? ArgsText(x.Args) : "");

    /// <summary>The same function as far as C tells: wchar_t is an int there.</summary>
    private static bool SameC(CType a, CType b)
    {
        if (a.Params.Length != b.Params.Length) return a.NoProto;
        return SameCType(a.Base!, b.Base!) && a.Params.Zip(b.Params).All(p => SameCType(p.First, p.Second));
    }

    private static bool SameCType(CType a, CType b)
    {
        if (a.Kind == TypeKind.Ptr && b.Kind == TypeKind.Ptr) return a.Base!.Kind == TypeKind.Void || b.Base!.Kind == TypeKind.Void || a.Base.Kind == TypeKind.Struct || SameCType(a.Base!, b.Base!);
        return a.Kind == b.Kind || (a.IsInteger && b.IsInteger && a.Size == b.Size) || NumberOf(a)?.Kind == b.Kind; // (the runtime's struct for _Float128)
    }

    private bool SameReq(Func o, XDecl d)
    {
        Src a = o.X!.ReqAt, b = d.ReqAt;
        if (!a.Has && !b.Has) return true;
        if (a.Has != b.Has) return false;
        return ReqKey(a) == ReqKey(b);
    }

    private string ReqKey(Src a) => At(a, _scope, () => { int from = _i; _i--; SkipConstraint(); return Key(from, _i); });

    private void Redeclare(Func o, in XSpec s, XDecl d)
    {
        o.Inline |= s.Inline;
        NameOutside(o, s.A);
        FunctionAttributes(o, new Declared { A = d.A });
        MoreDefaults(o, d);
        TakeContracts(o, d, false);
        if (o.X!.AutoRet || HasAuto(d.ParamScope == null ? o.Ty.Base! : o.Ty.Base!)) { }
    }

    private void MoreDefaults(Func o, XDecl d)
    {
        for (int k = 0, n = 0; k < d.Params!.Count; k++)
        {
            if (d.Params[k].Default.Has) (o.X!.Defaults ??= new Src[d.Params.Count])[n] = d.Params[k].Default;
            n++;
        }
    }

    private static bool HasAuto(CType t) => t.Kind == TypeKind.Auto || (t.Kind is TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef && HasAuto(t.Base!)) || (t is { Kind: TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef or TypeKind.MemPtr, Base.Kind: TypeKind.Func } && HasAuto(t.Base.Base!)) || (t.Kind == TypeKind.MemPtr && HasAuto(t.Base!));

    /// <summary>What a new function takes from its declarator.</summary>
    private void Finish(Func f, XDecl d)
    {
        FuncInfo x = f.X!;
        if (_warn) NoteFunction(f, d.A);
        MoreDefaults(f, d);
        // The parameters' names, unless only a body could ask for them: that brings its own (TakeBody).
        bool named = d.NoexceptAt.Has || d.ReqAt.Has || d.Contracts.Has || x.ExplicitAt.Has || x.Defaults != null;
        if (named) x.ParamScope = d.ParamScope;
        if (d.ParamScope != null) { d.ParamScope.Fn = f; x.Scope = d.ParamScope.Parent!; }
        x.NoexceptAt = d.NoexceptAt;
        x.ReqAt = d.ReqAt;
        x.AutoRet = HasAuto(f.Ty.Base!);
        x.Xobj = d.Params!.Count > 0 && d.Params[0].This;
        FunctionAttributes(f, new Declared { A = d.A });
        if (x.Cls != null && !x.Static && !x.Xobj)
        {
            CType c = Info(x.Cls).Ty.With(d.ThisQ);
            x.This = new Var { Name = "this", Ty = c.Ptr, Pos = d.Pos, X = new VarInfo { Owner = f } };
        }
        if (named) f.Params = MakeParams(f, d);
        TakeContracts(f, d, true);
        if (d.NoThrow) { x.NoexceptAt = default; x.NoThrowKnown = true; f.Ty.X ??= new CxxType(); f.Ty.X.NoThrow = true; }
        else if (!d.NoexceptAt.Has) x.NoThrowKnown = true;
    }

    /// <summary>Whether a function is noexcept; read when it is first asked, for the class to be complete.</summary>
    private bool IsNoThrow(Func f)
    {
        FuncInfo x = f.X!;
        if (x.NoThrowKnown) return f.Ty.X?.NoThrow ?? false;
        x.NoThrowKnown = true;
        bool synth = !x.NoexceptAt.Has && (x.Dtor || x.Synth is >= Synth.DefaultCtor and <= Synth.Dtor or Synth.InheritCtor);
        if (!x.NoexceptAt.Has && !synth) return f.Ty.X?.NoThrow ?? false;
        bool r = synth ? SynthNoThrow(f) : At(x.NoexceptAt, x.ParamScope ?? x.Scope, () =>
        {
            Spot p = Save();
            _pat = false; _fn = null; _state = null;
            _this = x.This != null ? new Expr(ExprKind.Var, x.This.Ty, f.Pos) { V = x.This } : null;
            Advance();
            if (K != Tok.LParen) return true;
            Advance();
            return Unevaluated(() => ConstTrue(XConditional()));
        });
        if (r)
        {
            CType t = f.Ty;
            f.Ty = FnType(t.Base!, t.Params, t.Variadic, t.X?.FnQ ?? 0, t.X?.FnRef ?? 0, true);
        }
        return r;
    }

    /// <summary>The scope around a template's parameters.</summary>
    private static Scope Outermost(Scope s) { while (s.Kind == ScopeKind.Template && s.Parent != null) s = s.Parent; return s; }

    private CType WithThis(CType cls, Quals q, Func<CType> read)
    {
        Expr? old = _this;
        var v = new Var { Name = "this", Ty = Info(cls).Ty.With(q).Ptr };
        _this = new Expr(ExprKind.Var, v.Ty, P) { V = v };
        try { return read(); }
        finally { _this = old; }
    }

    private void DeclareVar(in XSpec s, XDecl d, CType t, Scope at, Stmt? into)
    {
        if (into != null && !s.Static && !s.Extern && !s.Tls) { LocalVar(s, d, t, at, into); return; }
        int pos = d.Pos;
        string name = _names.Name(d.Name);
        Var? v = null;
        Scope home = d.Id?.In ?? _scope;
        // extern "C" in front of a single declaration is an extern as well.
        bool declared = s.Extern || _externBlock && into == null && !s.Static, isExtern = declared && K is not (Tok.Assign or Tok.LParen or Tok.LBrace);
        if (t.Kind == TypeKind.Void) throw Err(pos, $"'{name}' declared void");
        if (d.Id is { Args: { } sa, T: { Kind: TK.Var } vt })
        {
            // template <> int v<int> = 1;
            TArg[] args = FixArgs(vt, sa, pos);
            if (vt.Insts.ContainsKey(args)) throw Err(pos, $"specialization of '{name}' after instantiation");
            v = new Var { Name = name, Ty = s.Constexpr && t.Kind != TypeKind.Auto ? AddQ(t, Quals.Const) : t, Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Inline = true, Constexpr = s.Constexpr, Tmpl = vt, Args = args, Cls = vt.Owner } };
            _prog.Globals.Add(v);
            vt.Insts[args] = v;
            GlobalInit(v, s, d, null, at);
            return;
        }
        if (into == null || s.Extern)
        {
            Scope where = into != null ? at.Space : home;
            Displace(where, d.Name);
            Sym? y = where.Find(d.Name);
            if (y is { Kind: SK.Var }) v = y.V;
            else if (y != null && y.Kind is not (SK.Tag or SK.Type)) throw Err(pos, $"'{name}' redeclared as a different kind of symbol");
            if (d.Id?.In is { Kind: ScopeKind.Class } && v == null) throw Err(pos, $"'{ScopeText(home)}{name}' is not a static data member");
            if (v != null)
            {
                if (s.Constexpr && t.Kind != TypeKind.Auto) t = AddQ(t, Quals.Const);
                if (v.X!.Cls == null && v.Defined && !isExtern && !v.X.Inline) throw Err(pos, $"redefinition of '{name}'");
                if (!SameType(v.Ty, t) && !(v.Ty.Kind == TypeKind.Array && t.Kind == TypeKind.Array && SameType(v.Ty.Base!, t.Base!)) && t.Kind != TypeKind.Auto) throw Err(pos, $"conflicting declaration '{TypeText(t)} {name}' after '{TypeText(v.Ty)}'");
                if (v.Ty.Kind == TypeKind.Array && v.Ty.Count < 0) v.Ty = t;
                if (into != null) at.Put(d.Name, y!);
            }
            else
            {
                v = new Var { Name = name, Ty = t, Pos = pos, Global = true, Static = s.Static, Tls = s.Tls, X = new VarInfo { Inline = s.Inline, Home = where } };
                _prog.Globals.Add(v);
                Sym n = where.Put(d.Name, new Sym { Kind = SK.Var, V = v, User = !_lib });
                if (y != null) n.Tag = y.Ty;
                if (into != null) at.Put(d.Name, n);
                if (!s.Static && !InAnonymous(where) && ((CvOf(t) & (Quals.Const | Quals.Volatile)) != Quals.Const && !s.Constexpr || declared || s.Inline)) v.X.Decl = new Spec2 { Ty = t };
                if (where.Root || _cLinkage || (_lib && declared))
                    if (Lookup(d.Name) is { Kind: SymKind.Var, V.Runtime: true } r && declared) v.Fallback = r.V;
            }
        }
        else
        {
            v = new Var { Name = name, Ty = t, Pos = pos, Global = true, Static = true, Tls = s.Tls, X = new VarInfo { Owner = _fn } };
            _prog.Globals.Add(v);
            at.Put(d.Name, new Sym { Kind = SK.Var, V = v, User = !_lib });
        }
        if (_lib) (v.Runtime, v.Library) = (false, true);
        v.Align = Math.Max(v.Align, d.A.Align);
        v.X!.Constexpr |= s.Constexpr;
        v.Tls |= s.Tls;
        if (isExtern) return;
        if (s.Constexpr && t.Kind != TypeKind.Auto) { t = v.Ty = AddQ(v.Ty, Quals.Const); }
        v.Defined = true;
        GlobalInit(v, s, d, into, at);
    }
}
