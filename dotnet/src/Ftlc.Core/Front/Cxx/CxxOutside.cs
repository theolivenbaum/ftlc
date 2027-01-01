using Ftlc.Support;

namespace Ftlc.Front;

// Members of class templates that are defined outside of them, also those of classes nested in them: A<T>::B<U>::f.
public sealed partial class Parser
{
    /// <summary>A definition of a member of the class that was asked about: what its heads' parameters stand for, and its template's other definitions.</summary>
    private readonly record struct Outside(Template T, TArg[] Args, List<ClassInfo>? Inner, List<Template> All);

    /// <summary>The definitions outside that may be of members of the class: of its template, and of those of the classes around it.</summary>
    private List<Outside> OutsideOf(CType cls)
    {
        var r = new List<Outside>();
        var path = new List<int>();
        List<ClassInfo>? inner = null;
        for (CType? c = cls; c != null; c = Info(c).Outer)
        {
            ClassInfo x = Info(c);
            if (x.Tmpl != null)
            {
                foreach (Template? t in new[] { x.Spec, x.Tmpl })
                {
                    if (t?.OutDefs is { } all)
                        foreach (Template o in all.ToArray()) if (o.Path.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(path))) r.Add(new Outside(o, x.SpecArgs ?? x.Args, inner, all));
                    if (t == x.Tmpl) break;
                }
                inner = [x, .. inner ?? []];
            }
            if (x.Explicit) break;
            path.Insert(0, x.Name);
        }
        return r;
    }

    /// <summary>After the head of the outermost template: past those of the classes in it that are templates as well, with their arguments.</summary>
    private bool InnerHeads(Outside o)
    {
        foreach (ClassInfo x in o.Inner ?? [])
        {
            if (!IsX(Kw.Template)) return false;
            Advance();
            TParam[] ps = TemplateHead(out _);
            TArg[] a = x.SpecArgs ?? x.Args;
            if (ps.Length != a.Length) return false;
            _scope = Bind(new Template { Kind = TK.Class, Name = x.Name, Params = ps, Scope = _scope }, a);
        }
        return true;
    }

    /// <summary>A class in an instance of a template, which has only declared it: its definition, if there is one.</summary>
    private bool ClassOutside(ClassInfo x)
    {
        foreach (Outside o in OutsideOf(x.Outer!))
        {
            if (o.T.Kind != TK.Class || o.T.Name != x.Name) continue;
            // Its parameters have the names of the definition's head; then come the members of the class it is in.
            var m = new Template { Kind = TK.Class, Name = x.Name, Params = o.T.Params, Scope = Info(x.Outer!).Scope };
            bool ok = At(o.T.Decl, Bind(m, o.Args), () =>
            {
                if (!InnerHeads(o) || IsX(Kw.Template)) return false;
                x.Ty.Struct!.IsUnion = x.Union = XKw == Kw.Union;
                Attrs a = ToClassBody(out bool isClass);
                if (K == Tok.Ident) { x.Final = true; Advance(); }
                (x.Body, x.ArgScope, x.PrivateFirst, x.LazyAttrs) = (Here, _scope, isClass, a);
                x.Scope.Parent = _scope;
                return true;
            });
            if (ok) return true;
        }
        return false;
    }

    /// <summary>The same for a member that is a class template.</summary>
    private Template? ClassOutside(Template t)
    {
        if (t.Owner == null) return null;
        Template? r = null;
        foreach (Outside o in OutsideOf(t.Owner))
        {
            if (o.T.Kind != TK.Class || o.T.Name != t.Name) continue;
            var m = new Template { Kind = TK.Class, Name = t.Name, Params = o.T.Params, Scope = Info(t.Owner).Scope };
            At(o.T.Decl, Bind(m, o.Args), () =>
            {
                if (!InnerHeads(o) || !IsX(Kw.Template)) return 0;
                Advance();
                TParam[] ps = TemplateHead(out Src req);
                bool union = XKw == Kw.Union;
                Src decl = Here;
                Attrs a = ToClassBody(out bool isClass);
                if (_t[_i - 1].Kind == Tok.Gt) throw Err("FTLC does not support partial specializations of member templates outside their class yet (C# port)");
                r = new Template { Kind = TK.Class, Name = t.Name, Params = ps, HeadReq = req, Scope = _scope, Decl = decl, Body = Here, Static = isClass, Union = union, Owner = t.Owner, User = t.User, Lib = t.Lib, Pos = o.T.Pos, Seq = o.T.Seq, ClassAttrs = new ClassAttrs(a.Align, a.Packed) };
                return 0;
            });
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>From 'class' to the ':' or '{' of the definition, or 'final' before it.</summary>
    private Attrs ToClassBody(out bool isClass)
    {
        isClass = XKw == Kw.Class;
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
        while (K is not (Tok.LBrace or Tok.Colon) && !(IsWord("final") && Peek() is Tok.LBrace or Tok.Colon)) { if (K == Tok.Eof) throw Err("expected a class"); if (K == Tok.Lt) _i = SkipAngles(_i) - 1; Advance(); }
        return a;
    }
}
