using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// printf and scanf formats against their arguments (check_format in src/front/warnings.cpp).
public sealed partial class Parser
{
    private enum Length { None, HH, H, L, LL, BigL, J, Z, T }

    private static readonly (string Name, int Format, int First, bool Scan)[] FormatFunctions =
    [
        ("printf", 1, 2, false), ("fprintf", 2, 3, false), ("dprintf", 2, 3, false), ("sprintf", 2, 3, false), ("snprintf", 3, 4, false), ("asprintf", 2, 3, false),
        ("vprintf", 1, 0, false), ("vfprintf", 2, 0, false), ("vsprintf", 2, 0, false), ("vsnprintf", 3, 0, false), ("vdprintf", 2, 0, false), ("vasprintf", 2, 0, false),
        ("scanf", 1, 2, true), ("fscanf", 2, 3, true), ("sscanf", 2, 3, true), ("vscanf", 1, 0, true), ("vfscanf", 2, 0, true), ("vsscanf", 2, 0, true),
    ];

    private void FormatCall(Func f, FuncNotes? n, List<Expr> args, int pos)
    {
        int format, first;
        bool scan;
        if (n is { Format: not 0 and var a }) (format, first, scan) = (a >> 8 & 255, a & 255, a >> 16 != 0);
        else
        {
            if ((!f.Runtime && f.Fallback == null) || !f.Name.EndsWith('f')) return;
            int k = Array.FindIndex(FormatFunctions, x => x.Name == f.Name);
            if (k < 0) return;
            (_, format, first, scan) = FormatFunctions[k];
        }
        if (format > args.Count) return;
        FormatSecurity(args, format - 1, first - 1, pos);
        if (Warns(Warn.Format)) new FormatCheck(this, args, format - 1, first - 1, scan).Run();
    }

    private void FormatSecurity(List<Expr> args, int format, int first, int pos)
    {
        if (first < 0 || first < args.Count || !Warns(Warn.FormatSecurity)) return;
        static Expr Strip(Expr e)
        {
            while (e.Kind is ExprKind.Cast or ExprKind.Decay or ExprKind.Deref) e = e.A!;
            return e;
        }
        Expr? bad = null;
        bool Literal(Expr e)
        {
            e = Strip(e);
            if (e.Kind == ExprKind.Cond) return Literal(e.B!) && Literal(e.C!);
            if (e.Kind == ExprKind.Str || (e.Kind == ExprKind.Var && e.Ty.Kind == TypeKind.Array && (e.Ty.Base!.Q & Quals.Const) != 0)) return true;
            bad ??= e;
            return false;
        }
        Expr f = Strip(args[format]);
        if (!Literal(f)) Report(Warn.FormatSecurity, new Diagnostic(f.Kind == ExprKind.Cond ? bad!.Pos : pos, "format not a string literal and no format arguments"));
    }

    private bool LineHas(int pos, string word)
    {
        if (_map.Find(pos) is not { } f) return false;
        string s = Encoding.UTF8.GetString(f.LineText(f.LineOf(pos).Line));
        for (int k = s.IndexOf(word, StringComparison.Ordinal); k >= 0; k = s.IndexOf(word, k + 1, StringComparison.Ordinal))
            if ((k == 0 || !IsWord(s[k - 1])) && (k + word.Length >= s.Length || !IsWord(s[k + word.Length]))) return true;
        return false;
    }

    private static bool IsWord(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    /// <summary>Whether the reader can see the argument's integer type: a typedef may be another type elsewhere.</summary>
    private bool TypeSeen(Expr e)
    {
        switch (e.Kind)
        {
            case ExprKind.Var: return !(e.V!.Name.StartsWith(".tmp", StringComparison.Ordinal) && !SourceIs(e.V.Pos, e.V.Name)) && !LineHas(e.V.Pos, "auto");
            case ExprKind.Int: return _map.Find(e.Pos) is { } f && (char.IsAsciiDigit((char)f.Text[f.Offset(e.Pos)]) || SourceIs(e.Pos, "sizeof"));
            case ExprKind.Cast: return true;
            case ExprKind.Call: return Callee(e) is { Runtime: false, Fallback: null };
            case >= ExprKind.Eq and <= ExprKind.LogOr or ExprKind.LogNot: return true;
            case ExprKind.Neg or ExprKind.BitNot or ExprKind.Shl or ExprKind.Shr: return TypeSeen(e.A!);
            case >= ExprKind.Add and <= ExprKind.BitXor: return TypeSeen(e.A!) && TypeSeen(e.B!);
            case ExprKind.Cond: return TypeSeen(e.B!) && TypeSeen(e.C!);
            default: return false;
        }
    }

    private bool IsSizeT(Expr e)
    {
        if (e.Kind != ExprKind.Var) return SourceIs(e.Pos, "sizeof");
        int d = DeclToken(e.V!);
        while (--d >= 0 && Kind(d) is Tok.Ident or Tok.Comma or Tok.Star) if (_names.Name(_t[d].Sym) == "size_t") return true;
        return false;
    }

    /// <summary>A type as GCC's messages have it.</summary>
    private static string GccName(CType t)
    {
        string q = ((t.Q & Quals.Const) != 0 ? "const " : "") + ((t.Q & Quals.Volatile) != 0 ? "volatile " : "");
        return t.Kind switch
        {
            TypeKind.Array => GccName(t.Base!) + " *",
            TypeKind.Ptr when t.Base!.Kind != TypeKind.Func => (GccName(t.Base) is var b && b.EndsWith('*') ? b + "*" : b + " *") + (q.Length > 0 ? " " + q.Trim() : ""),
            _ when t.Enum != null => q + "enum " + t.Enum.Name,
            TypeKind.Bool => q + "_Bool", TypeKind.Short => q + "short int", TypeKind.UShort => q + "short unsigned int", TypeKind.Long => q + "long int",
            TypeKind.ULong => q + "long unsigned int", TypeKind.LLong => q + "long long int", TypeKind.ULLong => q + "long long unsigned int", _ => t.ToString(),
        };
    }

    private sealed class FormatCheck(Parser p, List<Expr> args, int format, int first, bool scan)
    {
        private Expr _lit = null!;
        private byte[] _f = [];
        private int _next, _start, _lenAt;
        private bool _va, _integer;
        private string? _lenName;

        private void Say(Diagnostic d) => p.Report(Warn.Format, d);
        private char At(int k) => k < _f.Length ? (char)_f[k] : '\0';
        private string Part(int from, int end) => Encoding.UTF8.GetString(_f, from, end - from);

        /// <summary>Where a byte of the format is in the source, if it is on the line where the literal starts.</summary>
        private int Place(int offset)
        {
            if (p._map.Find(_lit.Pos) is not { } file) return _lit.Pos;
            ReadOnlySpan<byte> s = file.Text;
            int i = file.Offset(_lit.Pos), d = 0;
            bool Open(ReadOnlySpan<byte> s)
            {
                while (i < s.Length && s[i] is (byte)'u' or (byte)'U' or (byte)'L' or (byte)'8') i++;
                return i < s.Length && s[i++] == '"';
            }
            if (!Open(s)) return _lit.Pos;
            for (; i < s.Length && s[i] != '\n'; d++)
            {
                if (s[i] == '"')
                {
                    i++;
                    while (i < s.Length && s[i] is (byte)' ' or (byte)'\t') i++;
                    if (!Open(s)) break;
                    d--;
                    continue;
                }
                if (d == offset) return file.Base + i;
                if (s[i++] != '\\' || i >= s.Length) continue;
                byte c = s[i++];
                if (c == 'x') while (i < s.Length && char.IsAsciiHexDigit((char)s[i])) i++;
                else if (c is >= (byte)'0' and <= (byte)'7') for (int k = 0; k < 2 && s[i] is >= (byte)'0' and <= (byte)'7'; k++) i++;
                else if (c is (byte)'u' or (byte)'U')
                {
                    int n = c == 'u' ? 4 : 8;
                    int.TryParse(Encoding.ASCII.GetString(s.Slice(i, Math.Min(n, s.Length - i))), System.Globalization.NumberStyles.HexNumber, null, out int v);
                    d += v < 0x80 ? 0 : v < 0x800 ? 1 : v < 0x10000 ? 2 : 3;
                    i += n;
                }
            }
            return _lit.Pos;
        }

        private static int RankOf(CType? t) => t is not { IsInteger: true } || t.Is128 ? -1 : t.Kind switch { TypeKind.LLong or TypeKind.ULLong => 2, TypeKind.Long or TypeKind.ULong => 1, _ => 0 };
        private static CType? Pointee(CType t) => t.Kind is TypeKind.Array or TypeKind.Ptr ? t.Base!.Unq : null;

        private void Take(int at, string directive, string want, Func<CType, bool> ok, string? what = null)
        {
            if (_va) return;
            if (_next >= args.Count)
            {
                _next++;
                Say(new Diagnostic(Place(at), what != null ? $"{what} expects a matching '{want}' argument" : $"format '{directive}' expects a matching '{want}' argument"));
                return;
            }
            Expr a = args[_next++];
            CType t = a.Ty.Unq;
            if (t.Kind == TypeKind.Void || ok(t)) return;
            Mismatch(at, directive, want, what, t, a);
        }

        private void Mismatch(int at, string directive, string want, string? what, CType t, Expr a)
        {
            Expr seen = a.Kind is ExprKind.AddrOf or ExprKind.Decay ? a.A! : a;
            if (_integer && (RankOf(t) >= 0 || (want.Contains('*') && RankOf(Pointee(t)) >= 0)) && !p.TypeSeen(seen)) return;
            string have = RankOf(t) == 0 && t.Kind != TypeKind.UInt && t.Enum == null && t.Size < 4 ? "int" : t.Kind == TypeKind.Float ? "double" : p._cxx ? TypeText(a.Ty.Unq) : GccName(a.Ty);
            if (p._cxx) want = want.Replace(" *", "*");
            string raw = what != null ? "" : Part(_start, at + 1), to = "";
            int where = Place(what != null ? at : _start);
            bool exact = what == null && p.SourceIs(where, raw);
            char conv = raw.Length > 0 ? raw[^1] : '\0';
            if (exact && _lenName == null && _lenAt >= _start && _lenAt <= at)
            {
                string? mod = null;
                CType? q = scan ? Pointee(t) : null;
                if (q != null && "diouxX".Contains(conv) && RankOf(q) >= 0 && q.Enum == null && q.Kind != TypeKind.Bool)
                    mod = q.Size switch { 1 => "hh", 2 => "h", 4 => "", _ => RankOf(q) == 2 ? "ll" : "l" };
                else if (q is { IsFloat: true } && "fFeEgGaA".Contains(conv)) mod = q.Kind switch { TypeKind.LDouble => "L", TypeKind.Double => "l", _ => "" };
                else if (!scan && _integer && "diouxX".Contains(conv) && RankOf(t) >= 0 && t.Enum == null)
                {
                    mod = RankOf(t) switch { 2 => "ll", 1 => "l", _ => "" };
                    if (t.Kind == TypeKind.ULong && p.IsSizeT(a)) { mod = "z"; if (conv is 'd' or 'i') conv = 'u'; }
                }
                else if (!scan && "fFeEgGaA".Contains(conv) && t.IsFloat) mod = t.Kind == TypeKind.LDouble ? "L" : "";
                if (mod != null) to = Part(_start, _lenAt) + mod + conv;
            }
            var d = new Diagnostic(a.Pos, $"{what ?? $"format '{directive}'"} expects argument of type '{want}', but argument {_next} has type '{have}'")
                .Second(where, exact ? raw.Length : 1, $"expects '{want}'");
            if (to.Length > 0 && to != raw) d.Labelled($"'{have}': use '{to}'").Fixed(new Edit(EditKind.At, to, where, raw.Length));
            else d.Labelled($"'{have}'");
            Say(d);
        }

        private Length ReadLength(ref int i)
        {
            _lenAt = i;
            _lenName = null;
            switch (At(i))
            {
                case 'h': i++; if (At(i) == 'h') { i++; return Length.HH; } return Length.H;
                case 'l': i++; if (At(i) == 'l') { i++; return Length.LL; } return Length.L;
                case 'L': i++; return Length.BigL;
                case 'q': i++; return Length.LL;
                case 'j': i++; return Length.J;
                case 'z' or 'Z': i++; return Length.Z;
                case 't': i++; return Length.T;
                case 'w':
                {
                    bool fast = At(i + 1) == 'f';
                    int j = i + 1 + (fast ? 1 : 0), n = 0;
                    while (char.IsAsciiDigit(At(j)) && n < 1000) n = n * 10 + (At(j++) - '0');
                    if (n is not (8 or 16 or 32 or 64)) return Length.None;
                    i = j;
                    _lenName = $"int_{(fast ? "fast" : "least")}{n}_t";
                    return n == 64 || (fast && n > 8) ? Length.L : n == 32 ? Length.None : n == 16 ? Length.H : Length.HH;
                }
            }
            return Length.None;
        }

        private static readonly string[] Signed = ["int", "signed char", "short", "long", "long long", "?", "intmax_t", "signed size_t", "ptrdiff_t"],
            Unsigned = ["unsigned int", "unsigned char", "unsigned short", "unsigned long", "unsigned long long", "?", "uintmax_t", "size_t", "ptrdiff_t"];

        public void Run()
        {
            (_next, _va) = (first, first < 0);
            Expr e = args[format];
            while (e.Kind is ExprKind.Cast or ExprKind.Decay) e = e.A!;
            if (e.Kind != ExprKind.Str || e.Ty.Base!.Size != 1) return;
            _lit = e;
            _f = e.V!.Data!;
            int nul = Array.IndexOf(_f, (byte)0);
            if (nul >= 0) _f = _f[..nul];
            // Numbered arguments (%2$d) are not checked.
            for (int d = 1; d < _f.Length; d++)
            {
                if (_f[d] != '$') continue;
                int k = d;
                while (k > 0 && char.IsAsciiDigit(At(k - 1))) k--;
                if (k < d && k > 0 && At(k - 1) is '%' or '*') return;
            }
            bool lacked = false;
            for (int i = 0; i < _f.Length; i++)
            {
                if (_f[i] != '%') continue;
                _start = i++;
                if (i >= _f.Length) { Say(new Diagnostic(Place(_start), "spurious trailing '%' in format")); break; }
                if (_f[i] == '%') continue;
                bool suppress = false, alloc = false, zero = false, plus = false, space = false, precision = false;
                _integer = true;
                Length len;
                if (scan)
                {
                    for (; At(i) is '*' or '\'' or 'I'; i++) suppress |= _f[i] == '*';
                    while (char.IsAsciiDigit(At(i))) i++;
                    if (At(i) is 'm' or 'a' && At(i + 1) is 's' or 'c' or '[' or 'S') { alloc = true; i++; }
                    len = ReadLength(ref i);
                }
                else
                {
                    for (; At(i) is '-' or '+' or ' ' or '#' or '0' or '\'' or 'I'; i++) { zero |= _f[i] == '0'; plus |= _f[i] == '+'; space |= _f[i] == ' '; }
                    if (At(i) == '*') Take(i++, "", "int", t => RankOf(t) == 0, "field width specifier '*'");
                    else while (char.IsAsciiDigit(At(i))) i++;
                    if (At(i) == '.')
                    {
                        i++;
                        if (At(i) == '*') Take(i++, "", "int", t => RankOf(t) == 0, "field precision specifier '.*'");
                        for (precision = At(i - 1) != '*'; char.IsAsciiDigit(At(i)); i++) { }
                    }
                    len = ReadLength(ref i);
                }
                if (i >= _f.Length) { Say(new Diagnostic(Place(_start), "spurious trailing '%' in format")); break; }
                char conv = At(i);
                if (conv == '%')
                {
                    Say(new Diagnostic(Place(i - 1), "conversion lacks type at end of format"));
                    i--;
                    lacked = true;
                    continue;
                }
                _integer = "diouxXnbBcC".Contains(conv);
                if (alloc)
                {
                    if (!suppress && !_va) _next++;
                    if (conv == '[') while (i < _f.Length && _f[i] != ']') i++;
                    continue;
                }
                if (scan && conv == '[')
                {
                    int j = i + 1;
                    if (At(j) == '^') j++;
                    if (At(j) == ']') j++;
                    while (j < _f.Length && _f[j] != ']') j++;
                    if (!suppress) Take(i, "%[", len == Length.L ? "wchar_t *" : "char *", t => Chars(t, len == Length.L));
                    i = j;
                    continue;
                }
                int b = _start + 1;
                while (b < i && (At(b) is '-' or '+' or ' ' or '#' or '\'' or 'I' or '.' or '*' || char.IsAsciiDigit(At(b)))) b++;
                string dir = "%" + Part(b, i + 1);
                if (len == Length.BigL && "diouxX".Contains(conv)) len = Length.LL;
                int rank = len is Length.L or >= Length.J ? 1 : len == Length.LL ? 2 : 0;
                if ("diouxXnbB".Contains(conv) && len != Length.BigL)
                {
                    bool signed = conv is 'd' or 'i' or 'n';
                    if (plus && !signed) Say(new Diagnostic(Place(i), $"'+' flag used with '%{conv}' gnu_printf format"));
                    if (space && !signed) Say(new Diagnostic(Place(i), $"' ' flag used with '%{conv}' gnu_printf format"));
                    if (zero && precision && conv != 'n') Say(new Diagnostic(_lit.Pos, $"'0' flag ignored with precision and '%{conv}' gnu_printf format"));
                    if (suppress) continue;
                    if (scan || conv == 'n')
                        Take(i, dir, (signed ? Signed : Unsigned)[(int)len] + " *", t => Pointee(t) is { } q && RankOf(q) == rank && len switch
                        {
                            Length.HH => q.Size == 1 && q.Kind != TypeKind.Bool, Length.H => q.Size == 2, Length.None => q.Size == 4, _ => true,
                        });
                    else
                        Take(i, dir, _lenName != null ? (signed ? "" : "u") + _lenName : (signed ? Signed : Unsigned)[(int)(len is Length.HH or Length.H ? Length.None : len)], t => RankOf(t) == rank);
                    continue;
                }
                if ("fFeEgGaA".Contains(conv))
                {
                    if (suppress) continue;
                    if (scan)
                    {
                        TypeKind k = len == Length.BigL ? TypeKind.LDouble : len == Length.L ? TypeKind.Double : TypeKind.Float;
                        Take(i, dir, k switch { TypeKind.LDouble => "long double *", TypeKind.Double => "double *", _ => "float *" }, t => Pointee(t)?.Kind == k);
                    }
                    else if (len == Length.BigL) Take(i, dir, "long double", t => t.Kind == TypeKind.LDouble);
                    else Take(i, dir, "double", t => t.Kind is TypeKind.Float or TypeKind.Double);
                    continue;
                }
                if (conv is 'c' or 'C' or 's' or 'S')
                {
                    if (suppress) continue;
                    bool wide = len == Length.L || conv is 'C' or 'S';
                    if (!scan && conv is 'c' or 'C') Take(i, dir, wide ? "wint_t" : "int", t => RankOf(t) == 0);
                    else Take(i, dir, wide ? "wchar_t *" : "char *", t => Chars(t, wide));
                    continue;
                }
                if (conv == 'p')
                {
                    if (!suppress) Take(i, dir, scan ? "void **" : "void *", t => scan ? Pointee(t) is { IsPtr: true } : t.Kind is TypeKind.Ptr or TypeKind.Array or TypeKind.Func);
                    continue;
                }
                if (conv == 'm' && !scan) continue;
                Say(new Diagnostic(Place(i), $"unknown conversion type character '{conv}' in format"));
                _va = true;
            }
            if (first >= 0 && _next < args.Count && !lacked) Say(new Diagnostic(_lit.Pos, "too many arguments for format"));
        }

        private static bool Chars(CType t, bool wide) => Pointee(t) is { } q && (wide ? q.Kind is TypeKind.Int or TypeKind.WChar : q.Kind is TypeKind.Char or TypeKind.SChar or TypeKind.UChar);
    }
}
