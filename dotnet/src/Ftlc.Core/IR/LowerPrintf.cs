using Ftlc.Front;

namespace Ftlc.IR;

public sealed partial class Lower
{
    private const int FmtLeft = 1, FmtZero = 2, FmtPlus = 4, FmtSpace = 8, FmtUnsigned = 16, FmtHex = 32, FmtUpper = 64, FmtOctal = 128, FmtAlt = 256;

    private readonly record struct Piece(int From, int To, int Flags, int Width, int Prec, bool PrecArg, char Length, char Conv);

    /// <summary>printf and its kin with a literal format: one call per piece, nothing to interpret at run time, and only the
    /// conversions that the program uses in the executable.</summary>
    private Inst? Printf(Func f, Expr[] args, bool fromRight)
    {
        if (_f.Source.Runtime || !f.Runtime || f.Name is not ("printf" or "fprintf" or "sprintf" or "snprintf")) return null;
        bool file = f.Name == "fprintf", std = f.Name == "printf", sink = !file && !std;
        int at = std ? 0 : f.Name == "snprintf" ? 2 : 1;
        if (args.Length <= at + (sink ? 1 : 0)) return null;
        Expr lit = args[at];
        while (lit.Kind is ExprKind.Cast or ExprKind.Decay && lit.A != null) lit = lit.A;
        if (lit is not { Kind: ExprKind.Str, V.Data: { } data } || lit.Ty.Base!.Size != 1) return null;
        ReadOnlySpan<byte> s = data.AsSpan(0, data.Length - 1);
        if (s.Contains((byte)0) || Pieces(s) is not { } pieces) return null;
        int next = at + 1;
        foreach (Piece p in pieces)
        {
            if (p.Conv is '\0' or '%') continue;
            if (p.PrecArg && (next >= args.Length || TyOf(args[next++].Ty) != Ty.I32)) return null;
            if (next >= args.Length) return null;
            CType t = args[next++].Ty.Unq;
            if (p.Length == 'L') { if (!t.IsLd80) return null; continue; }
            if (t.IsMemory) return null;
            Ty want = p.Conv switch
            {
                's' or 'p' => TyOf(CType.Char.Ptr), 'c' => Ty.I32, 'd' or 'i' or 'u' or 'x' or 'X' or 'o' => p.Length is 'l' ? TyOf(CType.Long) : Ty.I32, _ => Ty.F64,
            };
            if (TyOf(t) != want) return null;
        }
        if (next != args.Length) return null;

        var v = new Inst[args.Length];
        Inst[]? early = fromRight ? FromRight(args, 0) : null;
        for (int k = 0; k < v.Length; k++) if (k != at) v[k] = early?[k] ?? Value(args[k]);
        next = at + 1;
        var text = new List<byte>();
        if (file && args.Length == 3 && pieces[0] is { Conv: 's', Flags: 0, Width: 0, Prec: < 0, PrecArg: false } && (pieces.Count == 1 || pieces.Count == 2 && s[2..].SequenceEqual("\n"u8)))
            return CallRuntime("__ftl_fprint_s", v[0], v[2], I32(pieces.Count - 1));
        if (file && args.Length == 2)
        {
            foreach (Piece p in pieces) if (p.Conv == '%') text.Add((byte)'%'); else text.AddRange(data.AsSpan(p.From, p.To - p.From));
            if (text.Count == 0) return I32(0);
            int n = text.Count;
            Inst w = CallRuntime("__ftl_fd_write", v[0], Text(), I64(n))!;
            return Emit(Op.Select, Ty.I32, Emit(Op.Slt, Ty.I32, w, I64(n)), I32(-1), I32(n));
        }
        Inst save = null!, start = null!;
        if (sink) CallRuntime("__ftl_sink_open", save = Alloca(72, 16), v[0], at == 2 ? v[1] : I64(int.MaxValue));
        else if (file) CallRuntime("__ftl_fprint_open", save = Alloca(32, 16));
        else
        {
            CallRuntime("__ftl_out_begin");
            if (_f.Source.X != null) CallRuntime("__ftl_osb_take");       // C++: what cout holds comes first
            start = Written();
        }
        foreach (Piece p in pieces)
        {
            if (p.Conv is '\0') { text.AddRange(data.AsSpan(p.From, p.To - p.From)); continue; }
            if (p.Conv is '%') { text.Add((byte)'%'); continue; }
            Flush();
            Inst prec = I32(p.Prec);
            if (p.PrecArg)
            {
                Inst x = v[next++];
                prec = Emit(Op.Select, Ty.I32, Emit(Op.Slt, Ty.I32, x, I32(0)), I32(-1), x);
            }
            Inst a = v[next++];
            bool plain = p.Flags == 0 && p.Width == 0 && p.Prec < 0 && !p.PrecArg;
            Inst width = I32(p.Width), flags = I32(p.Flags);
            switch (p.Conv)
            {
                case 'd' or 'i':
                    if (p.Length == 'h') a = Emit(Op.SExt16, Ty.I32, a);
                    if (p.Length == 'H') a = Emit(Op.SExt8, Ty.I32, a);
                    if (plain) CallRuntime(a.Ty == Ty.I32 ? "__ftl_put_i32" : "__ftl_put_i64", a);
                    else CallRuntime(a.Ty == Ty.I32 ? "__ftl_put_fmt_i32" : "__ftl_put_fmt_int", a, width, flags, prec);
                    break;
                case 'u' or 'x' or 'X' or 'o':
                    if (p.Length == 'h') a = Emit(Op.ZExt16, Ty.I32, a);
                    if (p.Length == 'H') a = Emit(Op.ZExt8, Ty.I32, a);
                    if (a.Ty == Ty.I32) a = Emit(Op.ZExt, Ty.I64, a);
                    if (plain && p.Conv == 'u') { CallRuntime("__ftl_put_u64", a); break; }
                    CallRuntime("__ftl_put_fmt_int", a, width, I32(p.Flags & ~(FmtPlus | FmtSpace) | FmtUnsigned | p.Conv switch
                    {
                        'x' => FmtHex, 'X' => FmtHex | FmtUpper, 'o' => FmtOctal, _ => 0,
                    }), prec);
                    break;
                case 'f' or 'F' or 'e' or 'E' or 'g' or 'G' when p.Length == 'L':
                    CallRuntime("__ftl_put_fmt_ld", a, width, I32(p.Flags | (p.Conv < 'a' ? FmtUpper : 0)), prec, I32(p.Conv | 32));
                    break;
                case 'p': CallRuntime("__ftl_put_fmt_ptr", a, width, flags); break;
                case 'c': if (plain) CallRuntime("__ftl_put_char", a); else CallRuntime("__ftl_put_fmt_char", a, width, flags); break;
                case 's': if (plain) CallRuntime("__ftl_put_fmt_cstr", a); else CallRuntime("__ftl_put_fmt_str", a, width, flags, prec); break;
                default: CallRuntime("__ftl_put_fmt_f64", a, width, I32(p.Flags | (p.Conv < 'a' ? FmtUpper : 0)), prec, I32(p.Conv | 32)); break;
            }
        }
        Flush();
        if (sink) return CallRuntime("__ftl_sink_close", save);
        if (file) return CallRuntime("__ftl_fprint_close", save, v[0]);
        Inst count = Emit(Op.Trunc, Ty.I32, Emit(Op.Sub, Ty.I64, Written(), start));
        CallRuntime("__ftl_out_end");
        return count;

        // What has gone to stdout so far.
        Inst Written() => Emit(Op.Add, Ty.I64, Load(VarAddr(RuntimeVar("__ftl_oflushed")), CType.Long), Load(VarAddr(RuntimeVar("__ftl_olen")), CType.Long));

        Inst Text()
        {
            text.Add(0);
            return VarAddr(new Var { Name = ".str", Ty = CType.ArrayOf(CType.Char, text.Count), Pos = lit.Pos, Global = true, Static = true, Defined = true, Data = [.. text], IsString = true });
        }

        void Flush()
        {
            if (text.Count == 1) CallRuntime("__ftl_put_char", I32((sbyte)text[0]));
            else if (text.Count > 1)
            {
                int n = text.Count;
                CallRuntime("__ftl_put_str", Text(), I64(n));
            }
            text.Clear();
        }
    }

    /// <summary>The parts of a format; null: something unusual.</summary>
    private static List<Piece>? Pieces(ReadOnlySpan<byte> s)
    {
        var r = new List<Piece>();
        for (int i = 0; i < s.Length;)
        {
            int n = s[i..].IndexOf((byte)'%');
            if (n < 0) n = s.Length - i;
            if (n > 0) { r.Add(new(i, i + n, 0, 0, 0, false, '\0', '\0')); i += n; continue; }
            if (++i == s.Length) return null;
            if (s[i] == '%') { r.Add(new(0, 0, 0, 0, 0, false, '\0', '%')); i++; continue; }
            int flags = 0;
            for (; i < s.Length && s[i] is (byte)'-' or (byte)'+' or (byte)' ' or (byte)'#' or (byte)'0'; i++)
                flags |= s[i] switch { (byte)'-' => FmtLeft, (byte)'0' => FmtZero, (byte)'+' => FmtPlus, (byte)' ' => FmtSpace, _ => FmtAlt };
            int width = 0, prec = -1;
            for (; i < s.Length && s[i] is >= (byte)'0' and <= (byte)'9'; i++) if ((width = width * 10 + s[i] - '0') > 9999) return null;
            bool star = false;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                if (i < s.Length && s[i] == '*') { star = true; i++; }
                else for (prec = 0; i < s.Length && s[i] is >= (byte)'0' and <= (byte)'9'; i++) if ((prec = prec * 10 + s[i] - '0') > 9999) return null;
            }
            char len = '\0';
            if (i < s.Length && s[i] is (byte)'h' or (byte)'l' or (byte)'j' or (byte)'z' or (byte)'t')
            {
                len = s[i] == 'h' ? 'h' : 'l';
                i++;
                if (i < s.Length && s[i] == s[i - 1] && s[i] is (byte)'h' or (byte)'l') { i++; if (len == 'h') len = 'H'; }
            }
            else if (i < s.Length && s[i] == 'L') { len = 'L'; i++; }
            if (i == s.Length || "diuxXopcsfFeEgG".IndexOf((char)s[i]) < 0) return null;
            char c = (char)s[i++];
            if (len != '\0' && (len == 'L' ? "feEgFG" : "diuxXo").IndexOf(c) < 0 || c == 'p' && (prec >= 0 || star)) return null;
            r.Add(new(0, 0, flags, width, prec, star, len, c));
        }
        return r;
    }
}
