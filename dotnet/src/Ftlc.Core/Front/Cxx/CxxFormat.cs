using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// std::format, print, println and their like with a string literal. The compiler reads the format as it reads one of printf:
// what no argument allows is an error, and where all arguments are numbers, characters, pointers and strings the call becomes
// one of the runtime for each piece, without the library's machinery for formats (format_call in src/front/sema_library.cpp).
// For that the literal is passed as an object of a type of its own, __ftl_lit<N>, for which the port's library has overloads;
// their __builtin_ftl_format<N>(args...) is the calls.
public sealed partial class Parser
{
    private readonly record struct Piece(string? Text, int Arg, int Fill, int Align, int Sign, bool Alt, bool Zero, int Width, int Prec, int Type)
    {
        public bool Plain => Align == 0 && Sign == 0 && !Alt && !Zero && Width == 0 && Prec < 0 && Type == 0;
    }

    private readonly List<List<Piece>> _formats = [];
    private readonly Dictionary<string, int> _formatNumbers = [];

    /// <summary>Which argument is the format; -1: none, or it is not a function of the library.</summary>
    private int FormatAt(ExprInfo x, List<Expr> args)
    {
        if (x.Name == 0 || x.Named != null || x.Tmpls is not [{ Lib: true }, ..]) return -1;
        int from = 0, to = 1;
        switch (_names.Name(x.Name))
        {
            case "print" or "println" or "format" or "formatted_size": break;
            case "format_to": (from, to) = (1, 2); break;
            case "format_to_n": (from, to) = (2, 3); break;
            default: return -1;
        }
        for (int k = from; k <= to && k < args.Count; k++) if (args[k] is { Kind: ExprKind.Str, V.Data: not null }) return k;
        return -1;
    }

    /// <summary>Looks at a call before its function is chosen. May replace the format in the list, which is the caller's own then.</summary>
    private void Format(ExprInfo x, ref List<Expr> args, int pos)
    {
        if (_lib || _unevaluated > 0 || _pat || FormatAt(x, args) is not (>= 0 and var at)) return;
        Expr lit = args[at];
        int unit = lit.Ty.Base!.Size is var s ? (int)s : 1;
        bool wide = lit.Ty.Base.Kind == TypeKind.WChar;
        if (!wide && lit.Ty.Base.Kind != TypeKind.Char) return;
        byte[] data = lit.V!.Data!;
        string text = wide ? (unit == 4 ? Encoding.UTF32 : Encoding.Unicode).GetString(data) : Encoding.Latin1.GetString(data);
        if (text.IndexOf('\0') is >= 0 and var z) text = text[..z];
        if (Pieces(text, args, at, wide, pos) is not { } pieces) return;
        if (_names.Name(x.Name) == "println")
        {
            if (pieces is [.., { Text: { } last }]) pieces[^1] = pieces[^1] with { Text = last + "\n" };
            else pieces.Add(new Piece("\n", 0, 0, 0, 0, false, false, 0, 0, 0));
            text += "\0";
        }
        ref int n = ref CollectionsMarshal.GetValueRefOrAddDefault(_formatNumbers, text, out bool known);
        if (!known) { n = _formats.Count; _formats.Add(pieces); }
        int number = n;
        CType t = InstClass(LibSym("__ftl_lit", pos).T!, [TArg.Value(CType.Int, number)], pos);
        args = [.. args];
        args[at] = Construct(t, [], lit.Pos);
    }

    /// <summary>The parts of a format; null: something for the library.</summary>
    private List<Piece>? Pieces(string f, List<Expr> args, int at, bool wide, int pos)
    {
        var r = new List<Piece>();
        var text = new StringBuilder();
        bool plain = !wide, manual = false, automatic = false;
        int next = at + 1;
        for (int i = 0; i < f.Length; i++)
        {
            char c = f[i];
            if (c is '{' or '}' && i + 1 < f.Length && f[i + 1] == c) { text.Append(c); i++; continue; }
            if (c == '}') throw Err(pos, "format: unmatched '}' in the format string");
            if (c != '{') { text.Append(c); continue; }
            int close = i + 1;
            for (int depth = 1; close < f.Length; close++)
                if (f[close] == '{') depth++;
                else if (f[close] == '}' && --depth == 0) break;
            if (close >= f.Length) throw Err(pos, "format: unmatched '{'");
            string field = f[(i + 1)..close];
            i = close;
            int colon = field.IndexOf(':');
            Expr a = args[Argument(colon < 0 ? field : field[..colon])];
            int arg = _formatArg - at - 1;
            string spec = colon < 0 ? "" : field[(colon + 1)..];
            CType t = NoRef(a.Ty).Unq;
            // What is known of the type: s: text, c: char, b: bool, f: a float, i: an integer, p: void*. 0: the library's or the user's.
            char kind = a.Kind is ExprKind.Ovl or ExprKind.List ? '\0' : KindOf(t, wide);
            if (kind == '\0')
            {
                plain = false;
                foreach (int k in Nested(spec)) Argument(spec[k..spec.IndexOf('}', k)]);
                continue;
            }
            Piece p = Spec(spec, kind, out bool bad, out bool more) with { Arg = arg };
            bool words = kind == 's' || (kind is 'c' or 'b' && p.Type is 0 or 'c' or 's' or '?');
            string ok = kind switch { 's' => "s?", 'c' => "?cbBdoxX", 'b' => "sbBdoxX", 'f' => "aAeEfFgG", 'i' => "cbBdoxX", _ => "pP" };
            if (bad || (p.Type != 0 && !ok.Contains((char)p.Type)) || (p.Prec >= 0 && kind is not ('s' or 'f'))
                || ((words || kind == 'p') && (p.Sign != 0 || p.Alt)) || (words && p.Zero) || (kind is 's' or 'p' && _formatLocal))
                throw Err(args[at].Pos, $"format: invalid format spec '{{{field}}}' for argument {arg + 1}");
            // (An integer as a character may not be one.)
            if (more || _formatLocal || p.Type == '?' || (kind == 'i' && p.Type == 'c') || (kind == 'b' && p.Type is not (0 or 's')) || t.Size > 8 && t.IsArith && !t.IsX87 || t.Kind == TypeKind.Float16 || t.Variant != 0) plain = false;
            Flush();
            r.Add(p);
        }
        Flush();
        return plain ? r : null;

        void Flush()
        {
            if (text.Length > 0) r.Add(new Piece(text.ToString(), 0, 0, 0, 0, false, false, 0, 0, 0));
            text.Clear();
        }

        int Argument(string id)
        {
            if (id.Length == 0 ? manual : automatic) throw Err(pos, "format: cannot switch between manual and automatic argument indexing");
            if (id.Length == 0) { automatic = true; _formatArg = next++; }
            else
            {
                manual = true;
                if (id.Length > 9 || id.AsSpan().ContainsAnyExceptInRange('0', '9')) throw Err(pos, $"format: invalid argument index '{id}'");
                _formatArg = int.Parse(id) + at + 1;
            }
            return _formatArg < args.Count ? _formatArg : throw Err(pos, "format: argument index out of range");
        }

        static List<int> Nested(string spec)
        {
            var l = new List<int>();
            for (int k = 0; k < spec.Length; k++) if (spec[k] == '{') l.Add(k + 1);
            return l;
        }

        Piece Spec(string s, char kind, out bool bad, out bool more)
        {
            int k = 0, fill = ' ', align = 0, sign = 0, width = 0, prec = -1, type = 0;
            // (The bytes of a fill character are those of UTF-8 here.)
            int len = wide || s.Length == 0 || s[0] < 0xC0 ? 1 : s[0] < 0xE0 ? 2 : s[0] < 0xF0 ? 3 : 4;
            if (s.Length > len && s[len] is '<' or '>' or '^')
            {
                fill = len == 1 ? s[0] : s[0] & (0x7F >> len);
                for (int j = 1; j < len; j++) fill = fill << 6 | (s[j] & 0x3F);
                align = s[len];
                k = len + 1;
            }
            else if (s.Length > 0 && s[0] is '<' or '>' or '^') { align = s[0]; k = 1; }
            bool dynamic = false, wrong = false, minus = false;
            if (At('+') || At('-') || At(' ')) { sign = s[k] == '-' ? 0 : s[k]; minus = s[k++] == '-'; }
            bool alt = At('#');
            if (alt) k++;
            bool zero = At('0');
            if (zero) { k++; wrong = At('0'); }
            if (At('{')) { Dynamic(); wrong |= Digit(); }
            Number(ref width, "width");
            if (At('.'))
            {
                k++;
                prec = 0;
                wrong |= !Digit() && !At('{');
                if (At('{')) { Dynamic(); wrong |= Digit(); }
                Number(ref prec, "precision");
            }
            _formatLocal = At('L');
            if (_formatLocal) k++;
            if (k < s.Length) type = s[k++];
            wrong |= k < s.Length || (minus && (kind is 's' or 'p' || (kind is 'c' or 'b' && type is 0 or 'c' or 's' or '?')));
            (bad, more) = (wrong, dynamic);
            return new Piece(null, 0, fill, align, sign, alt, zero, width, prec, type);

            bool At(char c) => k < s.Length && s[k] == c;
            bool Digit() => k < s.Length && s[k] is >= '0' and <= '9';

            void Dynamic()
            {
                int e = s.IndexOf('}', k);
                Argument(s[(k + 1)..e]);
                k = e + 1;
                dynamic = true;
            }

            void Number(ref int v, string what)
            {
                while (Digit())
                {
                    if (v > 99999999) throw Err(pos, $"format: {what} out of range");
                    v = v * 10 + (s[k++] - '0');
                }
            }
        }
    }

    private int _formatArg;         // the last one asked for
    private bool _formatLocal;      // the last one had an 'L'

    private char KindOf(CType t, bool wide)
    {
        TypeKind chr = wide ? TypeKind.WChar : TypeKind.Char;
        if (t.Enum != null) return '\0';
        if (t.Kind == chr) return 'c';
        if (t.Kind == TypeKind.Bool) return 'b';
        if (t.IsFloat) return 'f';
        if (t.Kind is TypeKind.Array or TypeKind.Ptr) return t.Base!.Kind == chr ? 's' : t.Kind == TypeKind.Ptr && t.Base.Kind == TypeKind.Void ? 'p' : '\0';
        if (t.Kind == TypeKind.NullPtr) return 'p';
        if (t.Kind == TypeKind.Struct) return !wide && (SameType(t, LibSym("string", 0).Ty!) || SameType(t, LibSym("string_view", 0).Ty!)) ? 's' : '\0';
        return t.IsInteger && t.Bits == 0 && t.Kind is not (TypeKind.Char or TypeKind.WChar or TypeKind.Char8 or TypeKind.Char16 or TypeKind.Char32) ? 'i' : '\0';
    }

    /// <summary>At the arguments of __builtin_ftl_format&lt;N&gt;(...): what the pieces of the format write.</summary>
    private Expr FormatCalls(int number, List<Expr> args, int pos)
    {
        Expr? all = null;
        foreach (Piece p in _formats[number]) { Expr e = One(p); all = all == null ? e : Before(all, e); }
        return all ?? new Expr(ExprKind.Cast, CType.Void, pos) { A = IntLit(0, pos) };

        Expr I(int v) => IntLit(v, pos);

        Expr One(in Piece p)
        {
            if (p.Text is { } text)
            {
                if (text.Length == 1) return RuntimeCall("__ftl_put_char", pos, I((sbyte)text[0]));
                Expr s = MakeString([.. Encoding.Latin1.GetBytes(text), 0], CType.Char, pos);
                return RuntimeCall("__ftl_put_str", pos, new Expr(ExprKind.Decay, CType.Char.Ptr, pos) { A = s }, IntLit(text.Length, pos, CType.Long));
            }
            Expr a = args[p.Arg];
            CType t = NoRef(a.Ty).Unq;
            char kind = KindOf(t, false);
            switch (kind)
            {
                case 's': return p.Plain ? LibCall("__ftl_piece", pos, a) : LibCall("__ftl_piece_in", pos, a, I(p.Fill), I(p.Align), I(p.Width), I(p.Prec));
                case 'b': return LibCall("__ftl_piece_bool", pos, a, I(p.Fill), I(p.Align), I(p.Width));
                case 'f' when p.Plain && t.Kind == TypeKind.Double: return RuntimeCall("__ftl_fmt_f64_plain", pos, XRvalue(a));
                case 'f':
                {
                    Expr[] rest = [I(p.Fill), I(p.Align), I(p.Sign), I(p.Alt ? 1 : 0), I(p.Zero ? 1 : 0), I(p.Width), I(p.Prec), I(p.Type)];
                    if (t.IsX87) return RuntimeCall("__ftl_fmt_ldp", pos, [new Expr(ExprKind.Cast, CType.Void.Ptr, pos) { A = AddrOf(a, pos) }, .. rest]);
                    return RuntimeCall(t.Kind == TypeKind.Double ? "__ftl_fmt_f64" : "__ftl_fmt_f32", pos, [As(XRvalue(a), CType.Double), .. rest]);
                }
            }
            Expr v = XRvalue(a);
            if (p.Plain && kind == 'c') return RuntimeCall("__ftl_put_char", pos, As(v, CType.Int));
            if (p.Plain && kind == 'i')
                return t.Size < 4 || t.Kind == TypeKind.Int ? RuntimeCall("__ftl_put_i32", pos, As(v, CType.Int))
                    : t.IsUnsigned ? RuntimeCall("__ftl_put_u64", pos, As(v, CType.ULong)) : RuntimeCall("__ftl_put_i64", pos, As(v, CType.Long));
            int type = kind == 'p' ? p.Type == 'P' ? 'X' : 'x' : kind == 'c' && p.Type == 0 ? 'c' : p.Type;
            bool unsigned = kind == 'p' || t.IsUnsigned || (kind == 'c' && type != 'c');
            if (kind == 'c' && type != 'c') v = As(v, CType.UChar);
            return RuntimeCall("__ftl_fmt_int", pos, As(v, CType.Long), I(unsigned ? 1 : 0), I(p.Fill), I(p.Align), I(p.Sign), I(p.Alt || kind == 'p' ? 1 : 0), I(p.Zero ? 1 : 0), I(p.Width), I(type));
        }

        Expr As(Expr e, CType to) => e.Ty.Unq.Kind == to.Kind ? e : new Expr(ExprKind.Cast, to, pos) { A = e };
    }
}
