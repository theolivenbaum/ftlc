using Ftlc.Support;

namespace Ftlc.Front;

// Template argument deduction, partial ordering, constraints.
public sealed partial class Parser
{
    /// <summary>The arguments of one template, as far as they are known.</summary>
    private sealed class Deduction(Parser p, Template t)
    {
        private readonly Parser _p = p;
        private readonly Template _t = t;
        private readonly TArg?[] _r = new TArg?[t.Params.Length];
        private TArg[]? _prefix;        // the explicit part of a pack
        private int _prefixOf = -1, _given;
        private bool _loose;            // of a call: qualifiers may be added, a class may be a derived one
        public bool Ordering;
        public int NoForward = -1;      // the parameters before this one are a class's: T&& is no forwarding reference

        public TArg?[] Raw => _r;

        // ---- one pattern against one type ----

        public bool Unify(CType p, CType a)
        {
            switch (p.Kind)
            {
                case TypeKind.TParam:
                {
                    if (a.Kind is TypeKind.Expand) return false;
                    Quals pq = p.Q & (Quals.Const | Quals.Volatile), aq = CvOf(a);
                    if ((pq & ~aq) != 0 && !_loose) return false;
                    CType v = (pq & aq) != 0 ? Without(a, pq & aq) : a;
                    if (p.X!.Tmpl != null) return a is { Kind: TypeKind.TParam, X.Tmpl: { } at } && Bind(p.X.Index, new TArg { T = at });
                    return Bind(p.X.Index, TArg.Of(v));
                }
                case TypeKind.Ptr:
                    if (a.Kind != TypeKind.Ptr || !Cv(p, a)) return false;
                    return Unify(p.Base!, a.Base!);
                case TypeKind.Ref or TypeKind.RRef:
                    return a.Kind == p.Kind && Unify(p.Base!, a.Base!);
                case TypeKind.Array:
                    if (a.Kind != TypeKind.Array) return false;
                    if (p.X?.Class is { } n) { if (a.Count < 0 && a.X?.Class == null) return false; if (!UnifyValue(n, a.X?.Class != null ? new TArg { Pat = a.X.Class, VTy = CType.ULong } : TArg.Value(CType.ULong, a.Count))) return false; }
                    else if (p.Count != a.Count || a.X?.Class != null) return false;
                    return Unify(p.Base!, a.Base!);
                case TypeKind.Func:
                    if (a.Kind != TypeKind.Func || p.Variadic != a.Variadic || !SameFnX(p, a)) return false;
                    // noexcept(N)
                    if (p.X?.Class is { } nx) { if (!UnifyValue(nx, TArg.Value(CType.Bool, (a.X?.NoThrow ?? false) ? 1 : 0))) return false; }
                    else if ((p.X?.NoThrow ?? false) && !(a.X?.NoThrow ?? false)) return false;
                    else if (!_loose && !Ordering && (a.X?.NoThrow ?? false) && !(p.X?.NoThrow ?? false)) return false;
                    return Unify(p.Base!, a.Base!) && Types(p.Params, a.Params);
                case TypeKind.MemPtr:
                    return a.Kind == TypeKind.MemPtr && Cv(p, a) && Unify(p.X!.Class!, a.X!.Class!) && Unify(p.Base!, a.Base!);
                case TypeKind.TInst: return Instance(p, a);
                case TypeKind.Dep: return true;
                case TypeKind.Expand: return a.Kind == TypeKind.Expand && Unify(p.Base!, a.Base!);
                case TypeKind.Auto: return true;
                default: return SameType(p, a) || (_loose && SameUnq(p, a));
            }
        }

        private bool Cv(CType p, CType a) => _loose || p.Q == a.Q || (p.Q & ~Quals.Restrict) == (a.Q & ~Quals.Restrict);

        private static CType Without(CType a, Quals q)
        {
            if (a.Kind == TypeKind.Array) return new CType(TypeKind.Array) { Base = Without(a.Base!, q), Count = a.Count, X = a.X };
            Quals left = a.Q & ~q;
            return left == 0 ? a.Unq : a.Unq.With(left);
        }

        private bool Instance(CType p, CType a)
        {
            Quals pq = p.Q & (Quals.Const | Quals.Volatile);
            if (!_loose && (a.Q & (Quals.Const | Quals.Volatile)) != pq) return false;
            Template pt = p.X!.Tmpl!;
            if (a.Kind == TypeKind.TInst) return a.X!.Tmpl == pt ? Args(p.X.Args, a.X.Args) : pt.Kind == TK.Param && Bind(pt.Depth, new TArg { T = a.X.Tmpl }) && Args(Flat(p.X.Args), Flat(a.X.Args));
            if (!IsClass(a)) return false;
            ClassInfo x = Info(a);
            if (x.Tmpl != null)
            {
                if (pt.Kind == TK.Param)
                {
                    if (Attempt(() => Bind(pt.Depth, new TArg { T = x.Tmpl }) && Args(Flat(p.X.Args), Flat(x.Args)))) return true;
                    // The arguments that are the template's defaults do not count.
                }
                else if (x.Tmpl == pt) return Args(p.X.Args, x.Args);
            }
            if (!_loose) return false;
            // A base class that fits, when there is only one.
            _p.Complete(a, soft: true);
            TArg?[]? found = null;
            var start = (TArg?[])_r.Clone();
            foreach (BaseInfo b in x.Bases)
            {
                Array.Copy(start, _r, _r.Length);
                if (!Instance(p, b.Ty)) continue;
                if (found != null && !SameAll(found, _r)) { Array.Copy(start, _r, _r.Length); return false; }
                found = (TArg?[])_r.Clone();
            }
            Array.Copy(found ?? start, _r, _r.Length);
            return found != null;
        }

        private static bool SameAll(TArg?[] a, TArg?[] b)
        {
            for (int k = 0; k < a.Length; k++) { if (a[k] == null != (b[k] == null)) return false; if (a[k] != null && !TArgs.Same(a[k]!, b[k]!)) return false; }
            return true;
        }

        private bool Attempt(Func<bool> f)
        {
            var start = (TArg?[])_r.Clone();
            if (f()) return true;
            Array.Copy(start, _r, _r.Length);
            return false;
        }

        public static TArg[] Flat(TArg[] a) => Array.Exists(a, x => x.Pack != null) ? [.. a.SelectMany(x => x.Pack ?? [x])] : a;

        private bool Bind(int i, TArg v)
        {
            if (i >= _r.Length) return false;
            if (_r[i] is { } o)
            {
                if (o.Pack != null) return v.Pack != null && TArgs.Same(o, v);
                if (o.IsValue && v.IsValue && o.Pat == null && v.Pat == null) return o.C.I == v.C.I && o.C.Base == v.C.Base && o.C.Fn == v.C.Fn && o.C.F.Equals(v.C.F);
                return TArgs.Same(o, v);
            }
            _r[i] = v;
            return true;
        }

        public bool UnifyValue(CType p, TArg a)
        {
            if (Ordering && p.Kind == TypeKind.Dep && a.Pat is { Kind: TypeKind.TParam }) return false;       // -N is not every M
            if (p.Kind == TypeKind.TParam)
            {
                if (a.VTy == null && a.Pat == null) return false;
                if (p.X!.Args is [{ Ty: { } vt }] && a.VTy != null && a.Pat == null && IsDependent(vt) && vt.Kind != TypeKind.Dep)
                {
                    bool l = _loose;
                    _loose = true;
                    bool fresh = !(vt.Kind == TypeKind.TParam && _r[vt.X!.Index] != null);
                    if (fresh && !Unify(vt, a.VTy)) { _loose = l; return false; }
                    _loose = l;
                }
                return Bind(p.X.Index, a);
            }
            return true;
        }

        private bool One(TArg p, TArg a)
        {
            if (p.Pack != null || a.Pack != null) return p.Pack != null && a.Pack != null && List(p.Pack, a.Pack);
            if (p.Ty != null) return a.Ty != null && Unify(p.Ty, a.Ty);
            if (p.T != null)
            {
                if (a.T == null) return false;
                return p.T.Kind == TK.Param ? Bind(p.T.Depth, a) : p.T == a.T;
            }
            if (p.Pat != null) return UnifyValue(p.Pat, a);
            return a.IsValue && TArgs.Same(p, a);
        }

        public bool Args(TArg[] p, TArg[] a)
        {
            if (p.Length == a.Length && !Array.Exists(p, x => x.Ty is { Kind: TypeKind.Expand } || x.Pat is { Kind: TypeKind.Expand }))
            {
                for (int k = 0; k < p.Length; k++) if (!One(p[k], a[k])) return false;
                return true;
            }
            return List(Flat(p), Flat(a));
        }

        private bool List(TArg[] p, TArg[] a)
        {
            for (int k = 0; k < p.Length; k++)
            {
                CType? x = p[k].Ty is { Kind: TypeKind.Expand } t ? t : p[k].Pat is { Kind: TypeKind.Expand } v ? v : null;
                if (x == null)
                {
                    if (k >= a.Length || !One(p[k], a[k])) return false;
                    continue;
                }
                if (k != p.Length - 1) return true;     // not deduced
                bool type = p[k].Ty != null;
                int from = k;
                return Spread(x.Base!, a.Length - from, j =>
                {
                    TArg e = a[from + j];
                    if ((e.Ty ?? e.Pat) is { Kind: TypeKind.Expand } ax) return type ? Unify(x.Base!, ax.Base!) : UnifyValue(x.Base!, new TArg { Pat = ax.Base, VTy = CType.Int });
                    if (type && x.Base is { Kind: TypeKind.TParam, X.Tmpl: { } tt }) return e.T != null && Bind(tt.Depth, e);
                    return type ? e.Ty != null && Unify(x.Base!, e.Ty) : UnifyValue(x.Base!, e);
                });
            }
            return a.Length == p.Length;
        }

        public bool Types(CType[] p, CType[] a)
        {
            for (int k = 0; k < p.Length; k++)
            {
                if (p[k].Kind != TypeKind.Expand)
                {
                    if (k >= a.Length || !Unify(p[k], a[k])) return false;
                    continue;
                }
                if (k != p.Length - 1) return true;
                int from = k;
                CType x = p[k].Base!;
                return Spread(x, a.Length - from, j => Unify(x, a[from + j].Kind == TypeKind.Expand ? a[from + j].Base! : a[from + j]));
            }
            return a.Length == p.Length;
        }

        private static void PacksOf(CType t, List<int> to)
        {
            switch (t.Kind)
            {
                case TypeKind.TParam: if (t.X!.Pack && !to.Contains(t.X.Index)) to.Add(t.X.Index); break;
                case TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef: PacksOf(t.Base!, to); break;
                case TypeKind.Array: PacksOf(t.Base!, to); if (t.X?.Class != null) PacksOf(t.X.Class, to); break;
                case TypeKind.MemPtr: PacksOf(t.Base!, to); PacksOf(t.X!.Class!, to); break;
                case TypeKind.Func: PacksOf(t.Base!, to); foreach (CType q in t.Params) PacksOf(q, to); break;
                case TypeKind.TInst: if (t.X!.Tmpl!.Kind == TK.Param) PacksOf(t.X.Tmpl.ParamType!, to); foreach (TArg q in t.X.Args) PacksOf(q, to); break;
            }
        }

        private static void PacksOf(TArg a, List<int> to)
        {
            if (a.Pack != null) foreach (TArg x in a.Pack) PacksOf(x, to);
            else if (a.Ty != null) PacksOf(a.Ty, to);
            else if (a.Pat != null) PacksOf(a.Pat, to);
            else if (a.T is { Kind: TK.Param, ParamType: { } p }) PacksOf(p, to);
        }

        /// <summary>The pattern of an expansion against n things: each gives an element of its packs.</summary>
        private bool Spread(CType pattern, int n, Func<int, bool> one)
        {
            var packs = new List<int>();
            PacksOf(pattern, packs);
            var had = packs.Select(i => _r[i]).ToArray();
            var got = packs.Select(_ => new List<TArg>()).ToArray();
            for (int j = 0; j < n; j++)
            {
                for (int k = 0; k < packs.Count; k++) _r[packs[k]] = packs[k] == _prefixOf && j < _prefix!.Length ? _prefix[j] : null;
                if (!one(j)) return false;
                for (int k = 0; k < packs.Count; k++) { if (_r[packs[k]] is { } v) got[k].Add(v); }
            }
            for (int k = 0; k < packs.Count; k++)
            {
                int i = packs[k];
                if (n > 0 && got[k].Count != n) { _r[i] = had[k]; continue; }
                var made = new TArg { Pack = [.. got[k]] };
                if (had[k] is { } o && !TArgs.Same(o, made)) return false;
                _r[i] = made;
            }
            return true;
        }

        // ---- calls ----

        public bool Explicit(TArg[] given)
        {
            TParam[] ps = _t.Params;
            int at = 0;
            Scope? bound = null;
            // The usual reason (of std::get<0> and std::get<T>, one never fits): said without an exception, which takes as long as reading a function.
            for (int k = 0; k < given.Length && (k < ps.Length || ps.Length > 0 && ps[^1].Pack); k++)
            {
                int p = Math.Min(k, ps.Length - 1);
                if (_p.WrongKind(_t, ps[p].Kind, given[k])) return false;
                if (ps[p].Pack) break;
            }
            for (int k = 0; k < ps.Length && at < given.Length; k++)
            {
                try
                {
                    _p._sfinae++;
                    if (ps[k].Pack)
                    {
                        var l = new List<TArg>();
                        while (at < given.Length) l.Add(_p.Fix(_t, k, given[at++], _p.P, ref bound, _r!, false));
                        (_prefix, _prefixOf) = ([.. l], k);
                        break;
                    }
                    _r[k] = _p.Fix(_t, k, given[at++], _p.P, ref bound, _r!, false);
                    _given = k + 1;
                }
                catch (CompileError e) when (!e.Fatal) { return false; }
                finally { _p._sfinae--; }
            }
            return at == given.Length;
        }

        public bool Call(List<Expr> args, bool noUser)
        {
            CType[] ps = _t.ParamPats;
            _loose = true;
            for (int k = 0; k < ps.Length; k++)
            {
                if (ps[k].Kind == TypeKind.Expand)
                {
                    if (k != ps.Length - 1) continue;
                    int from = k;
                    CType x = ps[k].Base!;
                    if (args.Count < from) return false;
                    if (!Spread(x, args.Count - from, j => FromArg(x, args[from + j]))) return false;
                    break;
                }
                if (k >= args.Count) break;
                if (!IsDependent(ps[k]) && !HasAuto(ps[k]))
                {
                    if (args[k].Kind is not ExprKind.List && _p.Implicit(args[k], ps[k], !noUser) == null) return false;
                    continue;
                }
                if ((_given > 0 && Known(ps[k])) || !Deducible(ps[k])) continue;
                if (!FromArg(ps[k], args[k])) return false;
            }
            return true;
        }

        /// <summary>Whether an argument tells anything: format_string&lt;type_identity_t&lt;A&gt;...&gt; does not.</summary>
        private static bool Deducible(CType t) => t.Kind switch
        {
            TypeKind.TParam or TypeKind.Auto => true,
            TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef or TypeKind.Expand => Deducible(t.Base!),
            TypeKind.Array => Deducible(t.Base!) || (t.X?.Class != null && Deducible(t.X.Class)),
            TypeKind.MemPtr => Deducible(t.Base!) || Deducible(t.X!.Class!),
            TypeKind.Func => Deducible(t.Base!) || Array.Exists(t.Params, Deducible),
            TypeKind.TInst => t.X!.Tmpl!.Kind == TK.Param || Array.Exists(t.X.Args, Deducible),
            _ => false,
        };

        private static bool Deducible(TArg a) => a.Pack != null ? Array.Exists(a.Pack, Deducible) : a.Ty != null ? Deducible(a.Ty) : a.Pat != null ? Deducible(a.Pat) : a.T is { Kind: TK.Param };

        /// <summary>Whether the explicit arguments say all there is to say about a type: then the argument may convert to it.</summary>
        private bool Known(CType t) => t.Kind switch
        {
            TypeKind.TParam => t.X!.Index < _given && !t.X.Pack && t.X.Tmpl == null,
            TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef => Known(t.Base!),
            TypeKind.Array => Known(t.Base!) && (t.X?.Class == null || Known(t.X.Class)),
            TypeKind.MemPtr => Known(t.Base!) && Known(t.X!.Class!),
            TypeKind.Func => Known(t.Base!) && Array.TrueForAll(t.Params, Known),
            TypeKind.TInst => t.X!.Tmpl!.Kind != TK.Param && Array.TrueForAll(t.X.Args, Known),
            TypeKind.Dep => KnownText(TypeText(t)),
            TypeKind.Expand or TypeKind.Auto => false,
            _ => true,
        };

        /// <summary>Of typename T::type: whether the parameters that it names have explicit arguments.</summary>
        private bool KnownText(string text)
        {
            for (int k = 0; k < _r.Length; k++)
                if ((k >= _given || _t.Params[k].Pack) && HasWord(text, _t.Params[k].Name != 0 ? _p._names.Name(_t.Params[k].Name) : "$" + k, k)) return false;
            return true;
        }

        private bool Known(TArg a) => a.Pack != null ? Array.TrueForAll(a.Pack, Known) : a.Ty != null ? Known(a.Ty) : a.Pat != null ? Known(a.Pat) : a.T is not { Kind: TK.Param };

        public bool FromArg(CType p, Expr e)
        {
            _loose = true;
            bool r = p.Kind is TypeKind.Ref or TypeKind.RRef;
            CType q = r ? p.Base! : p;
            if (e.Kind == ExprKind.List)
            {
                if (q.Kind == TypeKind.TInst && q.X!.Tmpl == _p.InitListTemplate())
                {
                    TArg inner = q.X.Args[0];
                    foreach (Expr x in e.Args) if (inner.Ty == null || !FromArg(inner.Ty, x)) return false;
                    return true;
                }
                if (q.Kind == TypeKind.Array)
                {
                    foreach (Expr x in e.Args) if (!FromArg(q.Base!, x)) return false;
                    return q.X?.Class is not { } n || UnifyValue(n, TArg.Value(CType.ULong, e.Args.Length));
                }
                return true;
            }
            if (e.Kind == ExprKind.Ovl) return FromSet(p, q, e);
            CType a = e.Ty;
            if (p.Kind == TypeKind.RRef && q.Kind == TypeKind.TParam && q.Q == 0 && q.X!.Index >= NoForward && IsLv(e)) return Unify(q, RefTo(a, false));
            if (!r) { a = Decayed(a); q = q.Unq; }
            else if (!IsGl(e) && a.Kind is not TypeKind.Array) { if (!IsClass(a)) a = a.Unq; }
            if (q.Kind == TypeKind.Ptr && a.Kind == TypeKind.Ptr && q.Base!.Kind == TypeKind.TInst) return Unify(q.Unq, a.Unq);
            return Unify(q, a);
        }

        private bool FromSet(CType p, CType q, Expr e)
        {
            ExprInfo x = e.X!;
            if (x.Fns != null && x.Tmpls is null or [] && x.Targs == null)
            {
                int n = 0;
                TArg?[] start = (TArg?[])_r.Clone(), found = start;
                foreach (Func f in x.Fns)
                {
                    Array.Copy(start, _r, _r.Length);
                    if (f.X!.AutoRet) _p.NeedType(f);
                    CType a = p.Kind is TypeKind.Ref or TypeKind.RRef && !x.Addressed ? f.Ty : f.Ty.Ptr;
                    if (!x.Addressed && p.Kind == TypeKind.RRef && q.Kind == TypeKind.TParam) a = RefTo(f.Ty, false);
                    if (!Unify(q, a)) continue;
                    n++;
                    found = (TArg?[])_r.Clone();
                }
                Array.Copy(n == 1 ? found : start, _r, _r.Length);
                return n > 0;
            }
            if (x.Targs != null)
                try { _p._sfinae++; Expr s = _p.Single(e); return Unify(q, p.Kind is TypeKind.Ref or TypeKind.RRef && !x.Addressed ? p.Kind == TypeKind.RRef && q.Kind == TypeKind.TParam ? RefTo(s.Ty, false) : s.Ty : s.Ty.Ptr); }
                catch (CompileError er) when (!er.Fatal) { return true; }
                finally { _p._sfinae--; }
            return q.Kind != TypeKind.TParam;
        }

        /// <summary>All arguments, defaults included; null when some cannot be known.</summary>
        public TArg[]? Finish(int pos, int given = -1)
        {
            for (int k = 0; k < _r.Length; k++)
            {
                TParam p = _t.Params[k];
                if (k == _prefixOf && _r[k] == null) _r[k] = new TArg { Pack = _prefix };
                if (_r[k] == null)
                {
                    if (p.Pack) _r[k] = new TArg { Pack = [] };
                    else if (p.Default.Has) _r[k] = _p.DefaultArg(_t, k, _r!, false);
                    else return null;
                }
                else if (p.Kind == 1 && p.TypeAt.Has)
                {
                    Scope? b = null;
                    if (_r[k]!.Pack is { } pk) { for (int j = 0; j < pk.Length; j++) pk[j] = _p.Fix(_t, k, pk[j], pos, ref b, _r!, false); }
                    else _r[k] = _p.Fix(_t, k, _r[k]!, pos, ref b, _r!, false);
                }
                else if (p.Kind == 2 && _r[k]!.T == null && !p.Pack) return null;
            }
            return _r!;
        }
    }

    private Template? _initList;        // std::initializer_list

    // ---- which of two templates is more specialized ----

    private bool AtLeast(Template a, Template b, int n, bool swap)
    {
        var d = new Deduction(this, b) { Ordering = true };
        CType[] pa = a.ParamPats, pb = b.ParamPats;
        if (a.Conv && b.Conv) return d.Unify(Plainest(b.RetPat!), Plainest(a.RetPat!));
        if (swap && pa.Length >= 2) pa = [pa[1], pa[0]];
        if (n == 99) n = Math.Max(pa.Length, pb.Length);
        bool memberA = a.Owner != null && !a.Static && !a.Ctor && !a.Friend, memberB = b.Owner != null && !b.Static && !b.Ctor && !b.Friend;
        if (memberA != memberB) { if (memberA) pa = [SelfOf(a), .. pa]; else pb = [SelfOf(b), .. pb]; }
        else if (memberA) n = Math.Max(0, n - 1);
        for (int k = 0; k < n; k++)
        {
            bool ea = pa.Length == 0 || (k >= pa.Length - 1 && pa[^1].Kind == TypeKind.Expand), eb = pb.Length > 0 && k >= pb.Length - 1 && pb[^1].Kind == TypeKind.Expand;
            if (k >= pa.Length && !ea) return true;
            if (k >= pb.Length && !eb) return true;
            CType x = ea ? pa.Length == 0 ? CType.Void : pa[^1].Base! : pa[k], y = eb ? pb[^1].Base! : pb[k];
            if (ea && !eb) return false;
            if (eb)
            {
                if (!ea) { var e = new Deduction(this, b) { Ordering = true }; if (!e.Unify(Plainest(y), Plainest(x))) return false; continue; }
                if (!d.Unify(Plainest(y), Plainest(x))) return false;
                break;
            }
            if (!d.Unify(Plainest(y), Plainest(x))) return false;
        }
        // A parameter that is only in what cannot be deduced (an alias of a trait's type) has no value: b is the special one.
        foreach (CType y in pb)
            if (HasOpaque(y) && TypeText(y) is var text)
                for (int k = 0; k < d.Raw.Length; k++)
                    if (d.Raw[k] == null && b.Params[k].Name != 0 && HasWord(text, _names.Name(b.Params[k].Name), k)) return false;
        return true;
    }

    /// <summary>Whether a pattern's text names the parameter, by its name or by its number.</summary>
    private static bool HasWord(string text, string name, int index)
    {
        return At(text, name) || At(text, "$" + index);
        static bool At(string s, string w)
        {
            for (int i = s.IndexOf(w, StringComparison.Ordinal); i >= 0; i = s.IndexOf(w, i + 1, StringComparison.Ordinal))
                if ((i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] is '_' or '$')) && (i + w.Length == s.Length || !(char.IsLetterOrDigit(s[i + w.Length]) || s[i + w.Length] == '_'))) return true;
            return false;
        }
    }

    private static CType SelfOf(Template t) => Info(t.Owner!).Ty.With(t.ThisQ);

    private static CType Plainest(CType t) { t = NoRef(t); return t.Kind == TypeKind.Array ? t : t.Unq; }

    private bool MoreSpecialized(Template a, Template b, int n, bool swap = false)
    {
        bool ab = AtLeast(a, b, n, swap), ba = AtLeast(b, a, n, swap);
        if (ab != ba) return ab;
        if (!ab) return false;
        for (int k = 0; k < Math.Min(a.ParamPats.Length, b.ParamPats.Length) && !swap; k++)
        {
            CType x = a.ParamPats[k], y = b.ParamPats[k];
            if (!IsRef(x) || !IsRef(y)) continue;
            if (x.Kind != y.Kind) return x.Kind == TypeKind.Ref;
            Quals qx = CvOf(x.Base!), qy = CvOf(y.Base!);
            if (qx != qy) { if (CvAtLeast(qx, qy)) return true; if (CvAtLeast(qy, qx)) return false; }
        }
        bool pa = a.ParamPats is [.., { Kind: TypeKind.Expand }], pb = b.ParamPats is [.., { Kind: TypeKind.Expand }];
        if (pa != pb) return pb;
        if (pa && a.ParamPats.Length != b.ParamPats.Length) return a.ParamPats.Length > b.ParamPats.Length;
        if (a.Params.Length != b.Params.Length && a.HeadReq.Has == b.HeadReq.Has) return false;
        return MoreConstrained(a, b);
    }

    // ---- constraints ----

    /// <summary>Whether the arguments satisfy what a template requires of them.</summary>
    private bool Constrained(Template t, TArg[] args)
    {
        bool any = t.HeadReq.Has || t.TrailReq.Has;
        if (!any) foreach (TParam p in t.Params) if (p.ConceptAt.Has) { any = true; break; }
        if (!any) return true;
        Scope s = Bind(t, args);
        for (int k = 0; k < t.Params.Length; k++)
        {
            if (!t.Params[k].ConceptAt.Has) continue;
            if (args[k].Pack is { } pack) { foreach (TArg a in pack) if (!CheckConcept(t.Params[k].ConceptAt, a, s)) return false; }
            else if (!CheckConcept(t.Params[k].ConceptAt, args[k], s)) return false;
        }
        if (t.HeadReq.Has && !CheckReq(t.HeadReq, s)) return false;
        if (t.TrailReq.Has)
        {
            if (t.Proto?.ParamScope?.Map is { } names && NamesAny(t.TrailReq, names)) s = ParamScopeOf(t, s);
            if (!CheckReq(t.TrailReq, s)) return false;
        }
        return true;
    }

    private static bool NamesAny(Src s, SymMap names)
    {
        int d = 0;
        for (int i = s.I; ; i++)
        {
            Token t = s.T![i];
            if (t.Kind == Tok.Eof || (d == 0 && t.Kind is Tok.Semi or Tok.LBrace && !(i > s.I && s.T[i - 1].Kind is Tok.RParen or Tok.Ident && d > 0))) { if (t.Kind != Tok.LBrace) return false; int j = i; int q = 0; do { if (s.T[j].Kind == Tok.LBrace) q++; else if (s.T[j].Kind == Tok.RBrace) q--; if (s.T[j].Kind == Tok.Ident && names.ContainsKey(s.T[j].Sym)) return true; j++; } while (q > 0); return false; }
            if (t.Kind is Tok.LParen) d++; else if (t.Kind == Tok.RParen) d--;
            if (t.Kind == Tok.Ident && names.ContainsKey(t.Sym)) return true;
        }
    }

    private Scope ParamScopeOf(Template t, Scope bound) => At((t.Def ?? t).Decl, bound, () =>
    {
        _pat = false; _fn = null; _this = null;
        int before = _autoAt;
        _autoAt = -1;
        try
        {
            XSpec s = t.Ctor && t.Owner != null ? ClassSpecs(t.Owner.Struct!.X!.Scope) : XSpecifiers();
            var d = new XDecl();
            _autoAt = Array.Exists((t.Def ?? t).Params, p => p.Name <= AutoName(0)) ? 0 : -1;
            XDeclarator(s.Ty, d);
            return d.ParamScope ?? bound;
        }
        finally { _autoAt = before; }
    });

    /// <summary>A type-constraint at <paramref name="at"/> for a type (or value).</summary>
    private bool CheckConcept(Src at, TArg arg, Scope scope) => At(at, scope, () =>
    {
        _pat = false; _fn = null;
        Scope? q = null;
        if (K == Tok.ColonColon) { Advance(); q = _global; }
        while (true)
        {
            Sym? s = q == null ? Find(_t[_i].Sym) : InScope(q, _t[_i].Sym);
            Advance();
            if (s is { Kind: SK.Namespace }) { Expect(Tok.ColonColon); q = s.Ns; continue; }
            if (s is not { Kind: SK.Template, T: { Kind: TK.Concept } c }) throw Err("expected a concept");
            TArg[] a = K == Tok.Lt ? ReadArgs() : [];
            return Satisfied(c, [arg, .. a], P);
        }
    });

    private static readonly object Busy = new();

    private int _soon;                 // how often a class was asked for something before it was complete

    private bool Satisfied(Template c, TArg[] given, int pos)
    {
        TArg[] args;
        if (given.Length >= c.Params.Length) args = FixArgs(c, given, pos);
        else
        {
            // A default argument that does not exist for this type: not satisfied, as in the original, whose library relies on it.
            Spot p = Save();
            int at = _i;
            _sfinae++;
            try { args = FixArgs(c, given, pos); }
            catch (CompileError e) when (!e.Fatal) { Restore(p); _i = at; return false; }
            finally { _sfinae--; }
        }
        c.Sat ??= new(TArgs.Eq);
        if (c.Sat.TryGetValue(args, out bool r)) return r;
        if (!c.Insts.TryAdd(args, Busy)) throw Err(pos, $"satisfaction of concept '{_names.Name(c.Name)}' depends on itself");
        int early = _soon;
        try { r = At(c.Body, Bind(c, args), () => { _fn = null; _state = null; _this = null; return Constraint(_i, ToSemi(_i)); }); }
        finally { c.Insts.Remove(args); }
        // A class that is not complete yet may give another answer later; one of the library that nobody needed yet will not.
        if (Array.Exists(args, a => a.Ty is { Kind: TypeKind.Struct } t && Info(t) is { Laid: false } x && !(x is { Completing: false, LazyAttrs: not null } && x.Body.Has))) _soon++;
        if (early == _soon) c.Sat[args] = r;
        return r;
    }

    private int ToSemi(int i) { while (_t[i].Kind != Tok.Semi) i = _t[i].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket ? Matching(i) + 1 : i + 1; return i; }

    private bool CheckReq(Src at, Scope scope, FuncInfo? fn = null) => At(at, scope, () =>
    {
        _pat = false;
        _fn = null;
        _state = null;
        _this = fn?.This is { } v ? new Expr(ExprKind.Var, v.Ty, P) { V = v } : null;
        int from = _i;
        _i--;
        SkipConstraint();
        return Constraint(from, _i);
    });

    /// <summary>The value of a constraint in the tokens given: an atom that makes no sense is false.</summary>
    private bool Constraint(int a, int b)
    {
        int or = -1, and = -1;
        bool whole = false;
        for (int k = a; k < b; k++)
        {
            Tok t = _t[k].Kind;
            if (t is Tok.LParen or Tok.LBrace or Tok.LBracket) { k = Matching(k); continue; }
            if (t == Tok.Lt && OpensAngle(k)) { k = SkipAngles(k) - 1; continue; }
            if (t == Tok.Question) whole = true;
            else if (t == Tok.OrOr && or < 0) or = k;
            else if (t == Tok.AndAnd && and < 0) and = k;
        }
        if (!whole && or >= 0) return Constraint(a, or) || Constraint(or + 1, b);
        if (!whole && and >= 0) return Constraint(a, and) && Constraint(and + 1, b);
        if (_t[a].Kind == Tok.LParen && Matching(a) == b - 1 && !IsFold(a + 1, b - 1)) return Constraint(a + 1, b - 1);
        int save = _i;
        Spot p = Save();
        _sfinae++;
        try
        {
            _i = a;
            _pat = false;
            _noGt = false;
            _unevaluated++;
            Expr e = XRvalue(whole ? XConditional() : XBinary(3));
            if (_i != b) throw Err("unexpected tokens in a constraint");
            if (e.Ty.Kind != TypeKind.Bool) throw Err(e.Pos, "an atomic constraint must be of type 'bool'");
            bool yes = ConstTrue(e);
            if (!yes) Why("false: " + Key(a, b));
            return yes;
        }
        catch (CompileError e) when (!e.Fatal) { Why("fails: " + e.Message); return false; }
        finally { _sfinae--; Restore(p); _i = save; }
    }

    /// <summary>At 'requires' of a requires-expression: whether all it asks for is there.</summary>
    private Expr RequiresExpr()
    {
        int pos = P;
        Advance();
        Scope outer = _scope;
        int body = _i;
        if (_t[body].Kind == Tok.LParen) body = Matching(body) + 1;
        if (_t[body].Kind != Tok.LBrace) throw Err(pos, "expected '{' in a requires-expression");
        int end = Matching(body);
        bool ok = true;
        Spot p = Save();
        _sfinae++;
        _unevaluated++;
        try
        {
            if (K == Tok.LParen)
            {
                Push(ScopeKind.Params);
                Advance();
                bool variadic = false;
                var ps = new List<XParam>();
                if (XKw == Kw.Void && Peek() == Tok.RParen) Advance(); else Parameters(ps, ref variadic);
                Expect(Tok.RParen);
            }
            Advance();
            while (ok && _i < end) ok = Requirement();
        }
        catch (CompileError e) when (!e.Fatal) { Why("requirement: " + e.Message.Split('\n')[0]); ok = false; }
        finally { _sfinae--; Restore(p); }
        _scope = outer;
        _i = end;
        Advance();
        return IntLit(ok ? 1 : 0, pos, CType.Bool);
    }

    private bool Requirement()
    {
        if (IsX(Kw.Typename))
        {
            int at = _i;
            Advance();
            NameRef r = ReadName(true, typename: true);
            if (K == Tok.Semi) { Advance(); return r.IsType; }
            _i = at;
        }
        if (IsX(Kw.Requires) && !(Peek() == Tok.LBrace || (Peek() == Tok.LParen && _t[Matching(_i + 1) + 1].Kind == Tok.LBrace)))
        {
            int from = _i + 1, to = ToSemi(from);
            if (!Constraint(from, to)) return false;
            _i = to;
            Advance();
            return true;
        }
        if (K == Tok.LBrace)
        {
            Advance();
            Expr e = XExpression();
            if (e.Kind == ExprKind.Ovl) e = Single(e);
            Expect(Tok.RBrace);
            if (AcceptX(Kw.Noexcept) && MightThrow(e)) return false;
            if (Accept(Tok.Arrow))
            {
                // C<args>: of decltype((e)).
                CType t = DecltypeParen(e);
                int from = _i;
                if (!CheckConcept(new Src(_t, from), TArg.Of(t), _scope)) return false;
                _i = ToSemi(from);
            }
            Expect(Tok.Semi);
            return true;
        }
        Expr x = XExpression();
        if (x.Kind == ExprKind.Ovl) Single(x);
        Expect(Tok.Semi);
        return true;
    }

    // ---- subsumption ----

    private bool MoreConstrained(Template a, Template b) => Compare(NormalOf(a), NormalOf(b));

    private bool MoreConstrainedFn(Func a, Func b)
    {
        return Compare(Of(a.X!), Of(b.X!));

        Constraint? Of(FuncInfo x) => x.ReqAt.Has ? x.Normal ??= Normalize(x.ReqAt.T!, x.ReqAt.I, EndOfReq(x.ReqAt), x.Scope, []) : null;
    }

    private int EndOfReq(Src s) => At(s, _scope, () => { _i--; SkipConstraint(); return _i; });

    private static bool Compare(Constraint? a, Constraint? b)
    {
        if (a == null) return false;
        if (b == null) return true;
        return Subsumes(a, b) && !Subsumes(b, a);
    }

    private Constraint? NormalOf(Template t)
    {
        if (t.NormalDone) return t.Normal;
        t.NormalDone = true;
        var map = new Dictionary<int, string>();
        for (int k = 0; k < t.Params.Length; k++) if (t.Params[k].Name != 0) map[t.Params[k].Name] = "$" + k;
        Constraint? c = null;
        void And(Constraint? x) => c = c == null ? x : x == null ? c : new Constraint { Kind = 1, L = c, R = x };
        for (int k = 0; k < t.Params.Length; k++)
            if (t.Params[k].ConceptAt is { Has: true } at) And(TypeConstraint(at, "$" + k, t.Scope, map));
        if (t.HeadReq.Has) And(Normalize(t.HeadReq.T!, t.HeadReq.I, EndOfReq(t.HeadReq), t.Scope, map));
        if (t.TrailReq.Has) And(Normalize(t.TrailReq.T!, t.TrailReq.I, EndOfReq(t.TrailReq), t.Scope, map));
        return t.Normal = c;
    }

    private Constraint TypeConstraint(Src at, string first, Scope scope, Dictionary<int, string> map) => At(at, scope, () =>
    {
        Template? c = ConceptAt(out int i);
        var args = new List<string> { first };
        if (c != null && _t[i].Kind == Tok.Lt) args.AddRange(SplitArgs(i, map));
        return c == null ? new Constraint { T = _t, At = at.I, Map = first } : OfConcept(c, args);
    });

    private Template? ConceptAt(out int i)
    {
        i = _i;
        Scope? q = null;
        if (_t[i].Kind == Tok.ColonColon) { q = _global; i++; }
        while (_t[i].Kind == Tok.Ident)
        {
            Sym? s = q == null ? Find(_t[i].Sym) : InScope(q, _t[i].Sym);
            i++;
            if (s is { Kind: SK.Namespace } && _t[i].Kind == Tok.ColonColon) { q = s.Ns; i++; continue; }
            return s is { Kind: SK.Template, T: { Kind: TK.Concept } c } ? c : null;
        }
        return null;
    }

    private List<string> SplitArgs(int lt, Dictionary<int, string> map)
    {
        int end = SkipAngles(lt) - 1, start = lt + 1;
        var l = new List<string>();
        for (int k = start; k <= end; k++)
        {
            if (k == end || _t[k].Kind == Tok.Comma) { if (k > start) l.Add(Spelled(start, k, map)); start = k + 1; continue; }
            if (_t[k].Kind is Tok.LParen or Tok.LBrace or Tok.LBracket) k = Matching(k);
            else if (_t[k].Kind == Tok.Lt && OpensAngle(k)) k = SkipAngles(k) - 1;
        }
        return l;
    }

    private string Spelled(int a, int b, Dictionary<int, string> map)
    {
        var s = new System.Text.StringBuilder();
        for (int k = a; k < b; k++)
        {
            Token t = _t[k];
            if (t.Kind == Tok.Ident) s.Append(map.TryGetValue(t.Sym, out string? m) ? m : _names.Name(t.Sym)).Append(' ');
            else if (t.Kind is Tok.Num or Tok.Str or Tok.Char) s.Append(_names.Name(t.Sym)).Append(' ');
            else s.Append(System.Text.Encoding.UTF8.GetString(Lexer.Spelling(t.Kind)));
        }
        return s.ToString().TrimEnd();
    }

    private Constraint OfConcept(Template c, List<string> args)
    {
        var key = (c, string.Join('\n', args));
        return _ofConcept.TryGetValue(key, out Constraint? made) ? made : _ofConcept[key] = NewOfConcept(c, args);
    }

    private Constraint NewOfConcept(Template c, List<string> args)
    {
        var map = new Dictionary<int, string>();
        for (int k = 0; k < c.Params.Length; k++)
            if (c.Params[k].Name != 0) map[c.Params[k].Name] = c.Params[k].Pack ? string.Join(",", args.Skip(k)) : k < args.Count ? args[k] : "?" + k;
        return At(c.Body, c.Scope, () => Normalize(_t, _i, ToSemi(_i), c.Scope, map));
    }

    private Constraint Normalize(Token[] t, int a, int b, Scope scope, Dictionary<int, string> map) => At(new Src(t, a), scope, () => Norm(a, b, map));

    private Constraint Norm(int a, int b, Dictionary<int, string> map)
    {
        int or = -1, and = -1;
        for (int k = a; k < b; k++)
        {
            Tok t = _t[k].Kind;
            if (t is Tok.LParen or Tok.LBrace or Tok.LBracket) { k = Matching(k); continue; }
            if (t == Tok.Lt && OpensAngle(k)) { k = SkipAngles(k) - 1; continue; }
            if (t == Tok.OrOr && or < 0) or = k;
            else if (t == Tok.AndAnd && and < 0) and = k;
        }
        int at = or >= 0 ? or : and;
        if (at >= 0) return new Constraint { Kind = (byte)(or >= 0 ? 2 : 1), L = Norm(a, at, map), R = Norm(at + 1, b, map) };
        if (_t[a].Kind == Tok.LParen && Matching(a) == b - 1) return Norm(a + 1, b - 1, map);
        if (_t[a].Kind is Tok.Ident or Tok.ColonColon)
        {
            _i = a;
            if (ConceptAt(out int i) is { } c && _t[i].Kind == Tok.Lt && SkipAngles(i) == b) return OfConcept(c, SplitArgs(i, map));
        }
        // The same tokens with the same meaning of the parameters.
        var m = new System.Text.StringBuilder();
        for (int k = a; k < b; k++) if (_t[k].Kind == Tok.Ident && map.TryGetValue(_t[k].Sym, out string? v)) m.Append(v).Append(';');
        return new Constraint { T = _t, At = a, Map = m.ToString() };
    }

    // ---- auto ----

    private static readonly Template AutoTemplate = new() { Kind = TK.Func, Params = [new TParam()] };
    private static readonly CType AutoParam = new(TypeKind.TParam, 1, 1) { X = new CxxType() };

    /// <summary>The type with every 'auto' replaced.</summary>
    private static CType Replace(CType t, CType by)
    {
        switch (t.Kind)
        {
            case TypeKind.Auto: return AddQ(by, t.Q);
            case TypeKind.Ptr: return AutoIn(t.Base!) != null ? AddQ(Replace(t.Base!, by).Ptr, t.Q) : t;
            case TypeKind.Ref or TypeKind.RRef: return AutoIn(t.Base!) != null ? RefTo(Replace(t.Base!, by), t.Kind == TypeKind.RRef) : t;
            case TypeKind.MemPtr: return AutoIn(t.Base!) != null ? AddQ(MemPtrTo(t.X!.Class!, Replace(t.Base!, by)), t.Q) : t;
            case TypeKind.Array: return new CType(TypeKind.Array) { Base = Replace(t.Base!, by), Count = t.Count, VlaCount = t.VlaCount, X = t.X };
            case TypeKind.Func: return FnType(Replace(t.Base!, by), [.. t.Params.Select(p => Replace(p, by))], t.Variadic, t.X?.FnQ ?? 0, t.X?.FnRef ?? 0, t.X?.NoThrow ?? false);
            default: return t;
        }
    }

    private static CType? AutoIn(CType t)
    {
        while (t.Kind is TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef or TypeKind.Array or TypeKind.Func or TypeKind.MemPtr) t = t.Base!;
        return t.Kind == TypeKind.Auto ? t : null;
    }

    /// <summary>What a declared type with 'auto' in it is, for this initializer.</summary>
    private CType DeduceAuto(CType want, Expr e, int pos, bool list = true)
    {
        CType a = AutoIn(want)!;
        if (a.X!.Decltype)
        {
            if (e.Kind == ExprKind.Ovl) e = Single(e);
            return CheckAuto(a, DecltypeOf(e), pos);
        }
        if (e.Kind == ExprKind.List)
        {
            if (!list) throw Err(pos, "cannot deduce 'auto' from a braced list");
            if (e.Args.Length == 0) throw Err(pos, "cannot deduce 'auto' from an empty braced list");
            CType? el = null;
            foreach (Expr x in e.Args)
            {
                if (x.Kind == ExprKind.List) continue;
                CType xt = Decayed(x.Kind == ExprKind.Ovl ? Single(x).Ty : x.Ty);
                if (el != null && !SameType(el, xt)) throw Err(pos, $"deducing from a braced list found inconsistent types '{TypeText(el)}' and '{TypeText(xt)}'");
                el = xt;
            }
            return Replace(want, InitListOf(el ?? throw Err(pos, "cannot deduce 'auto' from nested braced lists"), pos));
        }
        if (e.Kind == ExprKind.Ovl && SingleMember(e) is { } mp) e = mp;
        else if (e.Kind == ExprKind.Ovl) e = Single(e);
        if (e.Ty.Kind == TypeKind.Void) throw Err(pos, $"variable has incomplete type 'void'");
        if (e.Ty.Kind == TypeKind.Func && !IsRef(want)) e = XRvalue(e);
        var d = new Deduction(this, AutoTemplate);
        CType p = Replace(want, AutoParam);
        if (!d.FromArg(p, e) || d.Raw[0]?.Ty is not { } t) throw Err(pos, $"unable to deduce '{TypeText(want)}' from '{TypeText(e.Ty)}'");
        return Replace(want, CheckAuto(a, t, pos));
    }

    private CType CheckAuto(CType a, CType t, int pos)
    {
        if (a.X!.ConceptAt >= 0 && !CheckConcept(new Src(a.X.ConceptT, a.X.ConceptAt), TArg.Of(t), _scope)) throw Err(pos, $"deduced type '{TypeText(t)}' does not satisfy the placeholder's constraint");
        return t;
    }

    private CType InitListOf(CType el, int pos)
    {
        if (_initList == null && InSpace(_std, N("initializer_list")) is { Kind: SK.Template } s) _initList = s.T;
        return InstClass(_initList ?? throw Err(pos, "deducing from a braced list needs <initializer_list>"), [TArg.Of(el)], pos);
    }

    private bool IsInitList(CType t, out CType el)
    {
        el = CType.Void;
        if (!IsClass(t) || Info(t).Tmpl is not { } m) return false;
        if (_initList == null && _names.Name(m.Name) == "initializer_list" && m.Lib) _initList = m;
        if (m != _initList) return false;
        el = Info(t).Args[0].Ty!;
        return true;
    }

    // ---- class template argument deduction ----

    /// <summary>The class a template's name alone means for these arguments.</summary>
    private CType DeduceClass(Template t, List<Expr> args, bool list, int pos)
    {
        if (t.Kind == TK.Alias)
        {
            // An alias of a template with all its parameters in place.
            CType al = At(t.Body, PatternScope(t), () => { _pat = true; return TypeId(); });
            if (al.Kind == TypeKind.TInst && al.X!.Tmpl!.Kind == TK.Class) t = al.X.Tmpl; else throw Err(pos, "deducing the arguments of this alias template");
        }
        if (args is [{ Kind: not (ExprKind.List or ExprKind.Ovl) } one] && IsClass(one.Ty) && Info(one.Ty).Tmpl == t) return one.Ty.Unq;
        var found = new List<(Cand C, CType T, bool Guide)>();
        foreach (bool lists in list ? [true, false] : new[] { false })
        {
            List<Expr> a = lists ? [new Expr(ExprKind.List, ListTy, pos) { Args = [.. args] }] : args;
            foreach (Template g in t.OutGuides ?? [])
            {
                if (lists && !(g.ParamPats is [{ } q, ..] && NoRef(q) is { Kind: TypeKind.TInst } qi && qi.X!.Tmpl == InitListTemplate())) continue;
                Try(() =>
                {
                    var l = new List<Cand>();
                    Gather(l, null, [g], a, null, null, pos, default);
                    foreach (Cand c in l) found.Add((c, c.F.Ty.Base!, true));
                });
            }
            foreach (Func g in t.PlainGuides ?? [])
                if (Viable(g, a, null, default) is { } c) found.Add((c, g.Ty.Base!, true));
            foreach (Template g in CtorGuides(t))
            {
                if (lists && !(g.ParamPats is [{ } q, ..] && NoRef(q) is { Kind: TypeKind.TInst } qi && qi.X!.Tmpl == InitListTemplate())) continue;
                if (a.Count < g.MinArgs || (a.Count > g.ParamPats.Length && !g.Variadic && !Array.Exists(g.ParamPats, p => p.Kind == TypeKind.Expand))) continue;
                Try(() =>
                {
                    var d = new Deduction(this, g) { NoForward = t.Params.Length };
                    if (!d.Call(a, false) || d.Finish(pos, a.Count) is not { } r) return;
                    TArg[] first = r[..t.Params.Length];
                    if (!Constrained(t, first)) return;
                    CType c = InstClass(t, [.. first.SelectMany(x => x.Pack ?? [x])], pos);
                    Complete(c);
                    ClassInfo x = Info(c);
                    if (g.ParamPats.Length == 0 && x.Ctors.Count == 0) { found.Add((new Cand { F = new Func { Name = "", Ty = FnType(c, [], false), X = new FuncInfo { Scope = _scope } }, T = g }, c, false)); return; }
                    foreach (Func f in x.Ctors) if (f.Pos == g.Pos && Viable(f, a, null, default) is { } v) { v.T = g; found.Add((v, c, false)); return; }
                    foreach (Template m in x.CtorTmpls)
                        if (m.Pos == g.Pos)
                        {
                            var l = new List<Cand>();
                            Gather(l, null, [m], a, null, null, pos, default);
                            foreach (Cand v in l) { v.T = g; found.Add((v, c, false)); }
                            return;
                        }
                    // The constructors are the primary template's; a partial specialization has others.
                    if (x.Ctors.Exists(f => f.Pos == g.Pos)) return;
                    if (!g.Decl.Has) return;
                    var names = new Scope(ScopeKind.Template, x.Scope);
                    foreach (var (name, y) in Bind(g, r).Map!) names.Put(name, y);
                    CType like = At(g.Decl, names, () => { _pat = false; return XSuffix(CType.Void, new XDecl { Name = t.Name }, true); });
                    var stand = new Func { Name = "", Ty = FnType(c, like.Params[..Math.Min(a.Count, like.Params.Length)], like.Variadic), X = new FuncInfo { Scope = _scope, Name = t.Name } };
                    if (Viable(stand, a, null, default) is { } w) { w.T = g; found.Add((w, c, false)); }
                });
            }
            if (found.Count > 0) break;
        }
        if (found.Count == 0)
        {
            CType? ag = AggregateGuide(t, args, pos);
            if (ag != null) return ag;
            throw Err(pos, $"class template argument deduction failed for '{_names.Name(t.Name)}({ArgTexts(args)})'");
        }
        var best = found[0];
        for (int k = 1; k < found.Count; k++)
        {
            int c = Better(found[k].C, best.C);
            if (c > 0 || (c == 0 && found[k].Guide && !best.Guide)) best = found[k];
        }
        return best.T;
        void Try(Action a) { _sfinae++; try { a(); } catch (CompileError e) when (!e.Fatal) { if (_whying) Console.Error.WriteLine($"  guide: {e.Message}"); } finally { _sfinae--; } }
    }

    private Template? InitListTemplate()
    {
        if (_initList == null && InSpace(_std, N("initializer_list")) is { Kind: SK.Template } s) _initList = s.T;
        return _initList;
    }

    /// <summary>The scope of a class template's body as a pattern: its parameters and what its member types stand for.</summary>
    private Scope PatternBody(Template t)
    {
        if (t.BodyPattern != null) return t.BodyPattern;
        var s = new Scope(ScopeKind.Template, PatternScope(t));
        t.BodyPattern = s;
        s.Put(t.Name, new Sym { Kind = SK.Type, Ty = InstOf(t, SelfArgs(t)), T = t, User = true });
        ForMembers(t, s, () =>
        {
            int i = _i;
            if (IsX(Kw.Using) && _t[_i + 2].Kind == Tok.Assign)
            {
                int name = _t[_i + 1].Sym;
                Advance(); Advance(); Advance();
                CType ty;
                try { ty = TypeId(); } catch (CompileError e) when (!e.Fatal) { ty = new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = _names.Name(name) } }; }
                s.Put(name, new Sym { Kind = SK.Type, Ty = ty, User = true });
            }
            else if (XKw == Kw.Typedef)
            {
                try
                {
                    XSpec q = XSpecifiers();
                    var d = new XDecl();
                    CType ty = XDeclarator(q.Ty, d);
                    s.Put(d.Name, new Sym { Kind = SK.Type, Ty = ty, User = true });
                }
                catch (CompileError e) when (!e.Fatal) { }
            }
            else if (XKw is Kw.Struct or Kw.Class or Kw.Enum or Kw.Union)
            {
                Advance();
                if (XKw is Kw.Class or Kw.Struct) Advance();
                if (IsName) { int n = _t[_i].Sym; s.Put(n, new Sym { Kind = SK.Type, Ty = new CType(TypeKind.Dep, 1, 1) { X = new CxxType { Key = _names.Name(n) } }, User = true }); }
            }
            _i = i;
        });
        return s;
    }

    private static TArg[] SelfArgs(Template t)
    {
        var r = new TArg[t.Params.Length];
        for (int k = 0; k < r.Length; k++)
        {
            TParam p = t.Params[k];
            var ty = new CType(TypeKind.TParam, 1, 1) { X = new CxxType { Index = k, Pack = p.Pack } };
            TArg a;
            if (p.Kind == 0) a = TArg.Of(p.Pack ? new CType(TypeKind.Expand) { Base = ty } : ty);
            else if (p.Kind == 1) a = new TArg { Pat = p.Pack ? new CType(TypeKind.Expand) { Base = ty } : ty, VTy = CType.Int };
            else { var pt = new Template { Kind = TK.Param, Name = p.Name, Params = p.Inner!, Depth = k, ParamType = ty, Scope = t.Scope }; ty.X.Tmpl = pt; a = p.Pack ? TArg.Of(new CType(TypeKind.Expand) { Base = ty }) : new TArg { T = pt }; }
            r[k] = p.Pack ? new TArg { Pack = [a] } : a;
        }
        return r;
    }

    /// <summary>Goes over the members in the tokens of a class template's body.</summary>
    private void ForMembers(Template t, Scope s, Action one)
    {
        if (!t.Body.Has) return;
        At(t.Body, s, () =>
        {
            _pat = true;
            _fn = null;
            while (K != Tok.LBrace) { if (K == Tok.Lt && OpensAngle(_i)) _i = SkipAngles(_i); else if (K == Tok.LParen) SkipBalanced(); else _i++; }
            int end = Matching(_i);
            Advance();
            while (_i < end)
            {
                if (XKw is Kw.Public or Kw.Private or Kw.Protected && Peek() == Tok.Colon) { Advance(); Advance(); continue; }
                if (K == Tok.Semi) { Advance(); continue; }
                int at = _i;
                one();
                _i = at;
                SkipMember();
            }
            return 0;
        });
    }

    private void SkipMember()
    {
        while (IsX(Kw.Template))
        {
            Advance();
            if (K == Tok.Lt) { _i = SkipAngles(_i) - 1; Advance(); }
            if (IsX(Kw.Requires)) SkipConstraint();
        }
        SkipDeclaration();
    }

    private List<Template> CtorGuides(Template t)
    {
        if (t.CtorGuides != null) return t.CtorGuides;
        var l = t.CtorGuides = [];
        Scope s = PatternBody(t);
        bool any = false;
        CType self = InstOf(t, SelfArgs(t));
        ForMembers(t, s, () =>
        {
            var own = new List<TParam>();
            int from = _i, pos = P;
            var g = new Template { Kind = TK.Func, Name = t.Name, Scope = t.Scope, Lib = t.Lib, User = t.User, FixedClass = self, Pos = P };
            Scope head = s;
            if (IsX(Kw.Template))
            {
                // The class's parameters come first.
                Advance();
                if (K != Tok.Lt) return;
                int at = _i;
                TParam[] ps = TemplateHead(out Src req);
                g.TrailReq = req;
                own.AddRange(ps);
                head = new Scope(ScopeKind.Template, s);
                for (int k = 0; k < ps.Length; k++)
                {
                    CType? vt = null;
                    if (ps[k].Kind == 1) vt = At(ps[k].TypeAt, _scope, () => { _pat = true; XSpec q = XSpecifiers(typeOnly: true); return XDeclarator(q.Ty, new XDecl()); });
                    BindPattern(head, ps[k], t.Params.Length + k, vt);
                }
                _ = at;
            }
            _scope = head;
            int i = _i;
            while (KwAt(i) is Kw.Explicit or Kw.Constexpr or Kw.Consteval or Kw.Inline || _t[i].Kind == Tok.LBracket) i = _t[i].Kind == Tok.LBracket ? Matching(i) + 1 : _t[i + 1].Kind == Tok.LParen && KwAt(i) == Kw.Explicit ? Matching(i + 1) + 1 : i + 1;
            if (_t[i].Kind != Tok.Ident || _t[i].Sym != t.Name || _t[i + 1].Kind != Tok.LParen) return;
            any = true;
            g.Params = [.. t.Params, .. own];
            g.Pos = own.Count > 0 ? pos : _t[i].Pos;
            _i = i;
            Advance();
            g.Decl = Here;
            var d = new XDecl { Name = t.Name };
            CType ty;
            try { ty = XSuffix(CType.Void, d, true); }
            catch (CompileError e) when (!e.Fatal) { if (_whying) Console.Error.WriteLine($"  constructor: {e.Message}"); return; }
            if (d.Params == null) return;
            if (K == Tok.Assign && KwAt(_i + 1) == Kw.Delete) return;
            g.ParamPats = ty.Params;
            g.Variadic = ty.Variadic;
            g.RetPat = self;
            g.MinArgs = d.Params.Count(p => !p.Default.Has && !p.Pack);
            g.HasDefault = [.. d.Params.Select(p => p.Default.Has)];
            g.Proto = new FuncInfo();
            l.Add(g);
            _ = from;
        });
        if (!any) { l.Add(new Template { Kind = TK.Func, Name = t.Name, Scope = t.Scope, Params = t.Params, FixedClass = self, RetPat = self, Proto = new FuncInfo(), Pos = -1 }); t.NoCtors = true; }
        return l;
    }

    /// <summary>An aggregate's arguments from the types of its bases and members.</summary>
    private CType? AggregateGuide(Template t, List<Expr> args, int pos)
    {
        CtorGuides(t);
        if (!t.NoCtors) return null;
        var types = new List<CType>();
        Scope s = PatternBody(t);
        At(t.Body, s, () =>
        {
            _pat = true;
            if (K == Tok.Colon)
                do
                {
                    Advance();
                    while (XKw is Kw.Public or Kw.Private or Kw.Protected or Kw.Virtual) Advance();
                    CType b = ReadName(true).Ty ?? CType.Void;
                    if (Accept(Tok.Ellipsis)) b = new CType(TypeKind.Expand) { Base = b };
                    types.Add(b);
                } while (K == Tok.Comma);
            return 0;
        });
        ForMembers(t, s, () =>
        {
            if (IsX(Kw.Using) || IsX(Kw.Template) || IsX(Kw.Friend) || XKw is Kw.Typedef or Kw.Static or Kw.StaticAssert) return;
            XSpec q = XSpecifiers();
            if (K == Tok.Semi || q.Static || q.Typedef) return;
            do
            {
                var d = new XDecl();
                CType ty = XDeclarator(q.Ty, d);
                if (ty.Kind != TypeKind.Func && d.Name != 0) types.Add(ty);
                while (K is not (Tok.Comma or Tok.Semi)) { if (K is Tok.LBrace or Tok.LParen or Tok.LBracket) SkipBalanced(); else Advance(); }
            } while (Accept(Tok.Comma));
        });
        var g = new Template { Kind = TK.Func, Params = t.Params, Scope = t.Scope, Name = t.Name, ParamPats = [.. types], Proto = new FuncInfo() };
        var dd = new Deduction(this, g);
        if (args.Count > types.Count && !types.Exists(x => x.Kind == TypeKind.Expand)) return null;
        if (!dd.Call(args, false) || dd.Finish(pos, args.Count) is not { } r) return null;
        return InstClass(t, Deduction.Flat(r), pos);
    }
}
