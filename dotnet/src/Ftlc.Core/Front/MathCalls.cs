using Ftlc.Support;

namespace Ftlc.Front;

// The floating-point functions and builtins, for every format: which function of the runtime a name means.
public sealed partial class Parser
{
    /// <summary>The number that the runtime keeps in a struct of this name.</summary>
    private static CType? NumberOf(CType t) => t.Kind != TypeKind.Struct ? null : t.Struct!.Name switch
    {
        "__ftl_ld" => CType.LDouble, "__ftl_f128" => CType.Float128, "__ftl_f16" => CType.Float16, "__ftl_bf16" => CType.BFloat16,
        "__ftl_u128" => CType.UInt128, "__ftl_cplx" => CType.Double.Complex, "__ftl_cplxf" => CType.Float.Complex, "__ftl_cplxl" => CType.LDouble.Complex,
        "__ftl_cplxf128" => CType.Float128.Complex, _ => null,
    };

    /// <summary>Structs whose values the compiler takes for those of a type that is not passed as its parts.</summary>
    public static bool StandsForScalar(string name) => name is "__ftl_ld" or "__ftl_f128" or "__ftl_f16" or "__ftl_bf16" or "__ftl_u128" or "__ftl_i128"
        || name.StartsWith("__ftl_cplx", StringComparison.Ordinal);

    private Expr FromRuntime(Expr r) => NumberOf(r.Ty) is { } n ? As(r, n) : r;

    /// <summary>The long double functions whose own version in the runtime has all 64 bits.</summary>
    private static readonly string[] WideFunctions =
    [
        "sqrtl", "logl", "log2l", "log10l", "expl", "exp2l", "powl", "fabsl", "strtold", "nanl", "sinl", "cosl", "tanl", "atanl", "atan2l", "fmodl",
        "truncl", "floorl", "ceill", "roundl", "roundevenl", "log1pl", "expm1l", "asinl", "acosl", "sinhl", "coshl", "tanhl", "hypotl", "cbrtl",
        "copysignl", "fmal", "lgammal", "tgammal", "erfl", "erfcl", "asinhl", "acoshl", "atanhl", "exp10l", "remainderl", "remquol", "fdiml",
        "lgammal_r", "sincosl", "frexpl", "logbl", "ilogbl", "modfl", "nextafterl", "nexttowardl:nextafterl", "rintl", "nearbyintl", "lrintl", "llrintl:lrintl",
        "lroundl", "llroundl:lroundl", "scalblnl:ldexpl",
    ];

    /// <summary>The runtime's long double functions compute in double; those that x87 has better ones for become those.</summary>
    private readonly Dictionary<string, string> _wide = WideNames();

    private static Dictionary<string, string> WideNames()
    {
        var r = new Dictionary<string, string>();
        if (!Target.Current.X87) return r;
        foreach (string f in WideFunctions)
        {
            int c = f.IndexOf(':');
            r[c < 0 ? f : f[..c]] = "__ftl_x87_" + f[(c + 1)..];
        }
        r["ldexpl"] = r["scalbnl"] = "__ftl_port_ldexpl";
        return r;
    }

    private void Stand(string name, string by)
    {
        if (_prog.Runtime.TryGetValue(name, out Func? f) && _prog.Runtime.TryGetValue(by, out Func? g)) f.AliasTo = g;
    }

    // ---- names with the suffix of a format ----

    private static readonly (string Suffix, CType T)[] Formats =
    [
        ("f128", CType.Float128), ("f16b", CType.BFloat16), ("f32x", CType.Float32x), ("f64x", CType.Float64x), ("f16", CType.Float16),
        ("f32", CType.Float32), ("f64", CType.Float64),
    ];

    private static bool Suffixed(string n, out string stem, out CType t)
    {
        bool reentrant = n.EndsWith("_r", StringComparison.Ordinal);
        if (reentrant) n = n[..^2];
        foreach (var (s, f) in Formats)
            if (n.Length > s.Length && n.EndsWith(s, StringComparison.Ordinal)) { stem = n[..^s.Length] + (reentrant ? "_r" : ""); t = f; return true; }
        stem = n;
        t = CType.Double;
        return false;
    }

    private static string OwnName(string stem) => stem switch { "scalbn" or "scalbln" => "ldexp", "llrint" => "lrint", "llround" => "lround", _ => stem };

    private readonly Dictionary<string, Func> _formatFunctions = [];

    /// <summary>The runtime's function of this name, also when it has the suffix of an interchange format.</summary>
    private Func? RuntimeNamed(string name)
    {
        if (_prog.Runtime.TryGetValue(name, out Func? f)) return f;
        if (_formatFunctions.TryGetValue(name, out f)) return f;
        if (!Suffixed(name, out string stem, out CType t) || t.IsHalf) return null;
        string target = t.Kind == TypeKind.Float128 ? "__ftl_f128_" + OwnName(stem) : stem == "strfrom" && t.Kind == TypeKind.Double ? "strfromd"
            : stem + (t.Kind == TypeKind.Float ? "f" : t.Kind == TypeKind.LDouble ? stem == "strto" ? "ld" : "l" : stem == "strto" ? "d" : "");
        if (!_prog.Runtime.TryGetValue(target, out Func? g)) return null;
        CType Named(CType p) => p.IsPtr ? Named(p.Base!).Ptr.With(p.Q) : NumberOf(p) is { } n ? n.With(p.Q) : p.Kind == t.Kind && p.Variant == 0 ? t.With(p.Q)
            : p.IsComplex && p.Base!.Kind == t.Kind ? t.Complex : p;
        f = new Func
        {
            Name = name, Ty = CType.Function(stem.StartsWith("ll") ? CType.LLong : Named(g.Ty.Base!), [.. g.Ty.Params.Select(Named)], g.Ty.Variadic, false), Pos = g.Pos, Runtime = true, AliasTo = g,
        };
        _formatFunctions[name] = f;
        _prog.Funcs.Add(f);
        return f;
    }

    /// <summary>A call of a function on halves: the runtime's own, else that for double.</summary>
    private Expr? HalfCall(string stem, CType t, List<Expr> args, int pos)
    {
        string prefix = t.Kind == TypeKind.Float16 ? "__ftl_f16_" : "__ftl_bf16_";
        if (_prog.Runtime.TryGetValue(prefix + OwnName(stem), out Func? f)) return FromRuntime(MakeCall(FuncPtr(f, pos), args, pos));
        if (!_prog.Runtime.TryGetValue(stem, out f)) return null;
        Expr r = MakeCall(FuncPtr(f, pos), args, pos);
        return r.Ty.IsComplex ? Cast(r, t.Complex) : r.Ty.IsFloat ? Cast(r, t) : r;
    }

    // ---- <tgmath.h> ----

    private static readonly HashSet<string> ComplexToo = ["acos", "asin", "atan", "acosh", "asinh", "atanh", "cos", "sin", "tan", "cosh", "sinh", "tanh", "exp", "log", "pow", "sqrt", "fabs"];

    private Expr GenericCall(string n, int pos)
    {
        List<Expr> a = Args(1, pos, true);
        bool complexOnly = n is "carg" or "cimag" or "conj" or "cproj" or "creal", complex = complexOnly;
        CType? t = null;
        // Integer arguments count as double, but not those that the function takes as integers.
        CType[] ps = _prog.Runtime.TryGetValue(n, out Func? d) ? d.Ty.Params : [];
        for (int k = 0; k < a.Count; k++)
        {
            CType x = a[k].Ty.Unq;
            if (x.IsPtr || (k < ps.Length && ps[k].IsInteger)) continue;
            if (n == "nexttoward" && k == 1) continue;
            complex |= x.IsComplex;
            x = x.IsComplex ? x.Base! : x;
            if (x.IsInteger) x = CType.Double;
            if (!x.IsFloat) throw Err(pos, $"'{x}' as an argument of a type-generic function");
            t = t == null ? x : CommonFloat(t, x);
        }
        t ??= CType.Double;
        if (complex && !complexOnly && !ComplexToo.Contains(n)) throw Err(pos, $"'{n}' has no complex version");
        string stem = complex && !complexOnly ? n == "fabs" ? "cabs" : "c" + n : n;
        if (t.IsHalf) return HalfCall(stem, t, a, pos) ?? throw Err(pos, $"no version of '{n}' for '{t}'");
        string name = stem + (t.Kind switch { TypeKind.Float => "f", TypeKind.Double => "", TypeKind.LDouble => "l", _ => "f128" });
        if (ComplexPart(name, a, pos) is { } part) return part;
        if (RuntimeNamed(name) is not { } f) throw Err(pos, $"no version of '{n}' for '{t}'");
        Expr r = MakeCall(FuncPtr(f, pos), a, pos);
        return t.Variant == 0 ? r : r.Ty.IsComplex ? Cast(r, t.Complex) : r.Ty.IsFloat ? Cast(r, t) : r;
    }

    /// <summary>creal, cimag, conj: no call.</summary>
    private Expr? ComplexPart(string n, List<Expr> a, int pos)
    {
        string stem = n is "conj" or "creal" or "cimag" ? n : n[..^1];
        if (stem is not ("conj" or "creal" or "cimag") && !Suffixed(n, out stem, out _) || stem is not ("conj" or "creal" or "cimag")) return null;
        CType t = n.Length == stem.Length ? CType.Double : n.EndsWith("f", StringComparison.Ordinal) ? CType.Float : n[^1] == 'l' ? CType.LDouble : Formats.First(f => n.EndsWith(f.Suffix, StringComparison.Ordinal)).T;
        if (a.Count != 1) throw Err(pos, $"'{n}' has one argument");
        Expr z = ConvertAssign(a[0], t.Complex, pos);
        return stem == "conj" ? Conjugate(z, pos) : Part(z, stem == "creal" ? 0 : 1);
    }

    // ---- builtins ----

    private static readonly HashSet<string> FloatBuiltins =
    [
        "inf", "huge_val", "nan", "nans", "fabs", "copysign", "sqrt", "floor", "ceil", "trunc", "rint", "nearbyint", "roundeven", "fma", "signbit",
        "isnan", "isinf", "isfinite", "finite", "isnormal", "isinf_sign", "issubnormal", "iszero", "issignaling", "iseqsig", "isgreater", "isgreaterequal", "isless",
        "islessequal", "islessgreater", "isunordered", "fpclassify", "creal", "cimag", "conj",
        "iceil", "lceil", "llceil", "ifloor", "lfloor", "llfloor", "irint", "iround",
    ];

    /// <summary>__builtin_NAME, where NAME may end in the suffix of a type.</summary>
    private Expr? FloatBuiltin(string n, int pos)
    {
        string stem = n;
        CType? t = null;
        if (!FloatBuiltins.Contains(n))
        {
            if (n.Length > 1 && n[^1] is 'f' or 'l' or 'q' && FloatBuiltins.Contains(n[..^1])) { stem = n[..^1]; t = n[^1] == 'f' ? CType.Float : n[^1] == 'l' ? CType.LDouble : CType.Float128; }
            else if (Suffixed(n, out string s, out CType st) && FloatBuiltins.Contains(s)) { stem = s; t = st; }
            else
            {
                if (!Suffixed(n, out s, out st) || !st.IsHalf) return null;
                return HalfCall(s, st, Args(0, pos, true), pos) ?? throw Err(pos, $"unknown builtin '__builtin_{n}'");
            }
        }
        return stem.StartsWith("is", StringComparison.Ordinal) || stem is "signbit" or "fpclassify" or "finite" ? FloatTest(stem == "finite" ? "isfinite" : stem, t, Args(1, pos, true), pos)
            : FloatValue(stem, t ?? CType.Double, Args(0, pos, true), pos);
    }

    private Expr FloatValue(string n, CType t, List<Expr> a, int pos)
    {
        int want = n switch { "inf" or "huge_val" => 0, "copysign" => 2, "fma" => 3, _ => 1 };
        if (a.Count != want) throw Err(pos, $"wrong number of arguments to '__builtin_{n}'");
        switch (n)
        {
            case ['i' or 'l', .. "ceil" or "floor" or "rint" or "round"] or "llceil" or "llfloor":
            {
                string f = n.StartsWith("ll") ? n[2..] : n[1..];
                f += t.Kind switch { TypeKind.Float => "f", TypeKind.LDouble => "l", TypeKind.Float128 => "f128", _ => "" };
                return Cast(MakeCall(FuncPtr(RuntimeNamed(f)!, pos), a, pos), n[0] == 'i' ? CType.Int : n[1] == 'l' ? CType.LLong : CType.Long);
            }
            case "inf" or "huge_val": return Literal(FloatFormat.Infinity(t), t, pos);
            case "nan" or "nans":
            {
                Expr s = a[0];
                while (s.Kind == ExprKind.Cast) s = s.A!;
                if (s is { Kind: ExprKind.Decay, A.Kind: ExprKind.Str }) return Literal(FloatFormat.NaN(t, Payload(s.A.V!.Data), n == "nan"), t, pos);
                if (n == "nans") throw Err(pos, "the payload of a signaling NaN must be a string literal");
                return Cast(RuntimeCall("nan", pos, s), t);
            }
            case "creal" or "cimag": return Part(ConvertAssign(a[0], t.Complex, pos), n == "creal" ? 0 : 1);
            case "conj": return Conjugate(ConvertAssign(a[0], t.Complex, pos), pos);
        }
        for (int k = 0; k < a.Count; k++) a[k] = Cast(a[k], t);
        if (n == "fabs") return Fabs(a[0], pos);
        if (t.IsHalf && n == "fma") return HalfCall("fma", t, a, pos)!;
        if (t.IsMemory)
        {
            Func f = RuntimeNamed(n + (t.IsX87 ? "l" : "f128")) ?? throw Err(pos, $"no version of '{n}' for '{t}'");
            return Cast(MakeCall(FuncPtr(f, pos), a, pos), t);
        }
        if (n == "sqrt" && a[0].Kind == ExprKind.Float && a[0].F >= 0) return FloatLit(t.Kind == TypeKind.Double ? Math.Sqrt(a[0].F) : MathF.Sqrt((float)a[0].F), t, pos);
        if (n is "copysign" && a[0].Kind == ExprKind.Float && a[1].Kind == ExprKind.Float) return Literal(new Const { F = Math.CopySign(a[0].F, a[1].F) }, t, pos);
        if (n is "sqrt" or "copysign" or "fma") return Special(n, t, pos, [.. a]);
        int mode = n switch { "floor" => 9, "ceil" => 10, "trunc" => 11, "rint" => 4, "roundeven" => 8, _ => 12 };
        return new Expr(ExprKind.Builtin, t, pos) { Name = "round", I = mode, Args = [.. a] };
    }

    private static ulong Payload(ReadOnlySpan<byte> s)
    {
        uint radix = 10;
        if (s.Length >= 2 && s[0] == '0') { radix = (s[1] | 32) == 'x' ? 16u : 8u; s = s[(radix == 16 ? 2 : 1)..]; }
        ulong p = 0;
        foreach (byte c in s)
        {
            int d = char.IsAsciiHexDigit((char)c) ? Convert.ToInt32(((char)c).ToString(), 16) : 99;
            if (d >= radix) break;
            p = p * radix + (uint)d;
        }
        return p;
    }

    /// <summary>The classification and comparison macros of math.h.</summary>
    private Expr FloatTest(string n, CType? forced, List<Expr> a, int pos)
    {
        int count = n == "fpclassify" ? 6 : n is "isgreater" or "isgreaterequal" or "isless" or "islessequal" or "islessgreater" or "isunordered" or "iseqsig" ? 2 : 1;
        if (a.Count != count) throw Err(pos, $"wrong number of arguments to '{n}'");
        Expr last = a[^1];
        CType t = forced ?? (count == 2 ? Common(a[0], a[1]) : last.Ty.Unq);
        if (!t.IsFloat)
        {
            if (!t.IsInteger) throw Err(pos, $"a '{t}' as the argument of '{n}'");
            t = CType.Double;
        }
        if (n == "signbit") return SignBit(Cast(last, t), pos);
        if (count == 2)
        {
            var (s0, x) = Once(Cast(a[0], t));
            var (s1, y) = Once(Cast(a[1], t));
            Expr Cmp(ExprKind op) => n == "iseqsig" ? Binary(op, VarRef(x, pos), VarRef(y, pos), pos) : Quiet(op, VarRef(x, pos), VarRef(y, pos), pos);
            Expr two = n switch
            {
                "isgreater" => Cmp(ExprKind.Gt), "isgreaterequal" => Cmp(ExprKind.Ge), "isless" => Cmp(ExprKind.Lt), "islessequal" => Cmp(ExprKind.Le),
                "islessgreater" => Binary(ExprKind.LogOr, Cmp(ExprKind.Lt), Cmp(ExprKind.Gt), pos), "iseqsig" => Binary(ExprKind.LogAnd, Cmp(ExprKind.Le), Cmp(ExprKind.Ge), pos),
                _ => Unordered(),
            };
            Expr Unordered() => Binary(ExprKind.LogOr, Binary(ExprKind.Ne, VarRef(x, pos), VarRef(x, pos), pos), Binary(ExprKind.Ne, VarRef(y, pos), VarRef(y, pos), pos), pos);
            return Then(s0, Then(s1, two));
        }
        if (IsNumber(Cast(last, t)) && FoldTest(n, Cast(last, t), t, a, pos) is { } known) return known;
        if (n == "issignaling")
        {
            if (t.Kind == TypeKind.Float16 && last is { IsLvalue: true, Ty.Kind: TypeKind.Float16 })
            {
                // Reading it as a number would make it quiet.
                Expr bits = Binary(ExprKind.BitAnd, MakeDeref(Cast(MakeAddr(last, pos), CType.UShort.With(last.Ty.Q).Ptr, true), pos), IntLit(0x7FFF, pos), pos);
                return Binary(ExprKind.Lt, Cast(Binary(ExprKind.Sub, bits, IntLit(0x7C01, pos), pos), CType.UInt), IntLit(0x1FF, pos, CType.UInt), pos);
            }
            string f = t.Kind switch { TypeKind.Float or TypeKind.BFloat16 => "__ftl_issignalingf", TypeKind.LDouble when t.IsX87 => "__ftl_x87_issignaling", TypeKind.Float128 => "__ftl_f128_issignaling", _ => "issignaling" };
            return RuntimeCall(f, pos, Cast(last, t));
        }
        var (set, v) = Once(Cast(last, t));
        Expr X() => VarRef(v, pos);
        Expr Lit(in Const c) => Literal(c, t, pos);
        Expr zero = Lit(FloatFormat.FromInt(0, false, t)), max = Lit(FloatFormat.Largest(t)), min = Lit(FloatFormat.Smallest(t));
        Expr r;
        switch (n)
        {
            case "isnan": r = Binary(ExprKind.Ne, X(), X(), pos); break;
            case "isinf": r = Binary(ExprKind.Eq, Fabs(X(), pos), Lit(FloatFormat.Infinity(t)), pos); break;
            case "isinf_sign":
                r = MakeCond(Binary(ExprKind.Eq, X(), Lit(FloatFormat.Infinity(t)), pos), IntLit(1, pos),
                    MakeCond(Binary(ExprKind.Eq, X(), Lit(FloatFormat.Infinity(t, true)), pos), IntLit(-1, pos), IntLit(0, pos), pos), pos);
                break;
            case "isfinite": r = Quiet(ExprKind.Le, Fabs(X(), pos), max, pos); break;
            case "isnormal": r = Binary(ExprKind.LogAnd, Quiet(ExprKind.Ge, Fabs(X(), pos), min, pos), Quiet(ExprKind.Le, Fabs(X(), pos), max, pos), pos); break;
            case "iszero": r = Binary(ExprKind.Eq, X(), zero, pos); break;
            case "issubnormal": r = Binary(ExprKind.LogAnd, Quiet(ExprKind.Lt, Fabs(X(), pos), min, pos), Binary(ExprKind.Ne, X(), zero, pos), pos); break;
            default:    // fpclassify
                r = MakeCond(Binary(ExprKind.Ne, X(), X(), pos), a[0],
                    MakeCond(Binary(ExprKind.Eq, X(), zero, pos), a[4],
                        MakeCond(Quiet(ExprKind.Gt, Fabs(X(), pos), max, pos), a[1],
                            MakeCond(Quiet(ExprKind.Lt, Fabs(X(), pos), min, pos), a[3], a[2], pos), pos), pos), pos);
                break;
        }
        return Then(set, r);
    }

    /// <summary>A comparison that differs from the operator in that a NaN is not invalid.</summary>
    private Expr Quiet(ExprKind op, Expr a, Expr b, int pos)
    {
        Expr e = Binary(op, a, b, pos);
        if (e.Kind == op) e.Post = true;
        return e;
    }

    private Expr? FoldTest(string n, Expr x, CType t, List<Expr> a, int pos)
    {
        if (!Eval(x, out Const c)) return null;
        bool nan = FloatFormat.IsNaN(c, t), zero = FloatFormat.IsZero(c, t);
        bool neg = !nan && !zero && FloatFormat.Compare(c, FloatFormat.FromInt(0, false, t), t) < 0;
        Const m = neg ? FloatFormat.Negate(c, t) : c;
        bool inf = !nan && FloatFormat.Compare(m, FloatFormat.Largest(t), t) == 1, small = !nan && !zero && FloatFormat.Compare(m, FloatFormat.Smallest(t), t) == -1;
        return n switch
        {
            "isnan" => IntLit(nan ? 1 : 0, pos), "isinf" => IntLit(inf ? 1 : 0, pos), "isinf_sign" => IntLit(inf ? neg ? -1 : 1 : 0, pos),
            "isfinite" => IntLit(nan || inf ? 0 : 1, pos), "isnormal" => IntLit(nan || inf || zero || small ? 0 : 1, pos), "iszero" => IntLit(zero ? 1 : 0, pos),
            "issignaling" => IntLit(nan && !FloatFormat.IsQuiet(c, t) ? 1 : 0, pos),
            "issubnormal" => IntLit(small ? 1 : 0, pos), "fpclassify" => nan ? a[0] : inf ? a[1] : zero ? a[4] : small ? a[3] : a[2], _ => null,
        };
    }

    private Expr Fabs(Expr x, int pos)
    {
        CType t = x.Ty.Unq;
        if (IsNumber(x) && Eval(x, out Const c) && !FloatFormat.IsNaN(c, t))
            return FloatFormat.IsZero(c, t) ? Literal(FloatFormat.FromInt(0, false, t), t, pos)
                : FloatFormat.Compare(c, FloatFormat.FromInt(0, false, t), t) < 0 ? Literal(FloatFormat.Negate(c, t), t, pos) : x;
        if (!t.IsMemory) return Special("fabs", t, pos, x);
        var (set, v) = Once(x);
        return Then(set, MakeCond(SignBitOf(v, pos), new Expr(ExprKind.Neg, t, pos) { A = VarRef(v, pos) }, VarRef(v, pos), pos));
    }

    private Expr SignBit(Expr a, int pos)
    {
        if (a.Ty.IsMemory)
        {
            var (set, v) = Once(a);
            return Then(set, SignBitOf(v, pos));
        }
        CType it = a.Ty.Kind == TypeKind.Float || a.Ty.IsHalf ? CType.Int : CType.Long;
        return Binary(ExprKind.Lt, Special("bits", it, pos, a), IntLit(0, pos, it), pos);
    }

    /// <summary>The sign of a long double (in its fifth 16-bit word) or quad (in its eighth).</summary>
    private Expr SignBitOf(Var v, int pos)
    {
        Expr p = Cast(MakeAddr(VarRef(v, pos), pos), CType.Short.Ptr);
        return Binary(ExprKind.Lt, MakeDeref(Binary(ExprKind.Add, p, IntLit(v.Ty.IsX87 ? 4 : 7, pos), pos), pos), IntLit(0, pos), pos);
    }
}
