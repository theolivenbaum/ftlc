namespace Ftlc.Front;

// Calls of math.h's functions in the initializers of static objects, which GCC and Clang compute.
public sealed partial class Parser
{
    private bool _static;           // a static object's initializer is evaluated

    private static double Cbrt(double x)
    {
        double r = Math.Cbrt(x);
        return r == 0 || !double.IsFinite(r) ? r : r - Math.FusedMultiplyAdd(r * r, r, -x) / (3 * r * r);      // to the last bit
    }

    private bool EvalCall(Expr e, CType to, out Const c)
    {
        c = default;
        Func? f = e.A is { Kind: ExprKind.Cast or ExprKind.Decay or ExprKind.AddrOf, A: { Fn: { } inner } } ? inner : e.A?.Fn;
        if (!_static || f?.Resolved is not { Runtime: true } r || e.Args.Length is 0 or > 2) return false;
        if (r.Name is "nan" or "nanf" or "nanl" && e.Args is [{ } tag] && Eval(tag, out Const at) && at is { I: 0, Base: { IsString: true, Data: { } digits } })
        {
            c = FloatFormat.NaN(to, Payload(digits), true);
            return true;
        }
        Span<double> a = stackalloc double[2];
        for (int k = 0; k < e.Args.Length; k++)
        {
            Expr arg = e.Args[k];
            while (arg is { Kind: ExprKind.Builtin, Name: "as" }) arg = arg.Args[0];
            CType t = arg.Ty.Unq;
            if (!t.IsArith || !Eval(arg, out Const v) || v.IsAddress) return false;
            a[k] = t.IsFloat ? FloatFormat.Convert(v, t, CType.Double).F : (double)Get(v);
        }
        double x = a[0], y = a[1];
        string n = r.Name;
        if (n.StartsWith("__ftl_")) n = n[(n.LastIndexOf('_') + 1)..];
        if (e.Args[0].Ty.Kind is TypeKind.Float or TypeKind.LDouble && n is [.., 'f' or 'l'] && n is not ("erf" or "ceil" or "modf")) n = n[..^1];
        double? z = e.Args.Length == 1 ? n switch
        {
            "acosh" => Math.Acosh(x), "acos" => Math.Acos(x), "asinh" => Math.Asinh(x), "asin" => Math.Asin(x), "atanh" => Math.Atanh(x), "atan" => Math.Atan(x),
            "cbrt" => Cbrt(x), "cosh" => Math.Cosh(x), "cos" => Math.Cos(x), "sinh" => Math.Sinh(x), "sin" => Math.Sin(x), "tanh" => Math.Tanh(x),
            "tan" => Math.Tan(x), "exp" => Math.Exp(x), "exp2" => Math.Pow(2, x), "expm1" => double.ExpM1(x), "log" => Math.Log(x), "log2" => Math.Log2(x),
            "log10" => Math.Log10(x), "log1p" => double.LogP1(x), "sqrt" => Math.Sqrt(x), "floor" => Math.Floor(x), "ceil" => Math.Ceiling(x),
            "trunc" => Math.Truncate(x), "round" or "lround" or "llround" => Math.Round(x, MidpointRounding.AwayFromZero),
            "rint" or "nearbyint" or "lrint" or "llrint" or "roundeven" => Math.Round(x, MidpointRounding.ToEven), "fabs" => Math.Abs(x),
            "logb" when x != 0 && double.IsFinite(x) => Math.ILogB(x), "ilogb" when x != 0 && double.IsFinite(x) => Math.ILogB(x),
            "erf" when x == 0 => x, "erfc" when x == 0 => 1, _ => null,
        }
        : n switch
        {
            "pow" => Math.Pow(x, y), "atan2" => Math.Atan2(x, y), "hypot" => double.Hypot(x, y), "fmod" => x % y,
            "remainder" => Math.IEEERemainder(x, y), "fmin" => double.MinNumber(x, y), "fmax" => double.MaxNumber(x, y), "copysign" => Math.CopySign(x, y),
            "fdim" => x > y ? x - y : double.IsNaN(x - y) ? x - y : 0, "ldexp" or "scalbn" or "scalbln" => Math.ScaleB(x, (int)Math.Clamp(y, -5000, 5000)),
            "nextafter" => x == y ? y : double.IsNaN(x + y) ? null : e.Args[0].Ty.Kind == TypeKind.Double ? x < y ? Math.BitIncrement(x) : Math.BitDecrement(x) : null, _ => null,
        };
        if (z is not { } result || (double.IsNaN(result) && !double.IsNaN(x + y))) return false;
        c.F = result;
        if (to.IsFloat) { c = to.Kind == TypeKind.Double ? c : FloatFormat.Convert(c, CType.Double, to); return true; }
        if (!FloatFormat.ToInt(c, CType.Double, to, out Int128 i)) return false;
        c = default;
        Set(ref c, i, to);
        return true;
    }
}
