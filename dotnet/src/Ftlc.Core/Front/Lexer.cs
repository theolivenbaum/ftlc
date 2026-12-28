using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>Bytes to preprocessing tokens. Long runs (blanks, comments, names) are scanned with vectors.</summary>
public static partial class Lexer
{
    private const byte ClsIdent = 1, ClsDigit = 2, ClsBlank = 4;
    private static readonly byte[] Class = MakeClasses();
    private static readonly SearchValues<byte> StringStops = SearchValues.Create("\"\\\n"u8);
    private static readonly SearchValues<byte> CharStops = SearchValues.Create("'\\\n"u8);

    private static byte[] MakeClasses()
    {
        var c = new byte[256];
        for (int b = 0; b < 256; b++)
        {
            if (b is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_' or '$' or >= 0x80) c[b] = ClsIdent;
            else if (b is >= '0' and <= '9') c[b] = ClsIdent | ClsDigit;
            else if (b is ' ' or '\t' or '\r' or '\f' or '\v') c[b] = ClsBlank;
        }
        return c;
    }

    /// <summary>Removes backslash-newline pairs, and adds the newlines back at the end of the logical line, so that the
    /// numbers of later lines do not change. Returns the input itself when there is nothing to do. The anchors say where
    /// the parts came from (see <see cref="SourceFile"/>).</summary>
    public static byte[] JoinLines(byte[] text, out int[]? anchors, bool cxx = false)
    {
        anchors = null;
        if (text.AsSpan().IndexOf("\\\n"u8) < 0 && text.AsSpan().IndexOf("\\\r\n"u8) < 0) return text;
        var o = new byte[text.Length];
        var from = new List<int>();
        int n = 0, owed = 0, raw = 0;
        List<(int From, int To)> keep = RawStrings(text, cxx);
        for (int k = 0; k < text.Length; k++)
        {
            if (raw < keep.Count && k == keep[raw].From)
            {
                int to = keep[raw++].To;
                text.AsSpan(k, to - k).CopyTo(o.AsSpan(n));
                n += to - k;
                k = to - 1;
                continue;
            }
            // As much as nothing happens to: to the next backslash, or to the end of the line that owes some.
            ReadOnlySpan<byte> rest = text.AsSpan(k, (raw < keep.Count ? keep[raw].From : text.Length) - k);
            int plain = owed == 0 ? rest.IndexOf((byte)'\\') : rest.IndexOfAny((byte)'\\', (byte)'\n');
            if (plain != 0)
            {
                if (plain < 0) plain = rest.Length;
                rest[..plain].CopyTo(o.AsSpan(n));
                n += plain;
                k += plain - 1;
                continue;
            }
            byte b = text[k];
            if (b == '\\')
            {
                int e = k + 1;
                if (e < text.Length && text[e] == '\r') e++;
                if (e < text.Length && text[e] == '\n') { owed++; k = e; from.AddRange([n, k + 1]); continue; }
            }
            o[n++] = b;
            if (b != '\n' || owed == 0) continue;
            for (; owed > 0; owed--) o[n++] = (byte)'\n';
            from.AddRange([n, k + 1]);
        }
        anchors = [.. from];
        return o.AsSpan(0, n).ToArray();
    }

    /// <summary>The end of the run of name characters from <paramref name="i"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NameEnd(ReadOnlySpan<byte> s, int i)
    {
        int stop = Math.Min(s.Length, i + 12);
        while (i < stop && (Class[s[i]] & ClsIdent) != 0) i++;
        return i < stop || i == s.Length ? i : NameEndLong(s, i);
    }

    private static int NameEndLong(ReadOnlySpan<byte> s, int i)
    {
        while (Vector128.IsHardwareAccelerated && i + 16 <= s.Length)
        {
            Vector128<byte> v = Vector128.Create(s.Slice(i, 16));
            Vector128<byte> letter = Vector128.LessThanOrEqual(
                (v | Vector128.Create((byte)0x20)) - Vector128.Create((byte)'a'), Vector128.Create((byte)25));
            Vector128<byte> digit = Vector128.LessThanOrEqual(v - Vector128.Create((byte)'0'), Vector128.Create((byte)9));
            uint m = (letter | digit | Vector128.Equals(v, Vector128.Create((byte)'_'))).ExtractMostSignificantBits();
            if (m != 0xFFFF) { i += System.Numerics.BitOperations.TrailingZeroCount(~m); break; }
            i += 16;
        }
        while (i < s.Length && (Class[s[i]] & ClsIdent) != 0) i++;
        return i;
    }

    public static Token[] Lex(SourceFile file, Interner names, SourceMap map, bool cxx = false)
    {
        ReadOnlySpan<byte> s = file.Text;
        var o = ArrayPool<Token>.Shared.Rent(s.Length / 3 + 64);
        int n = 0, i = 0;
        var flags = TokFlags.LineStart;
        try
        {
            if (s.StartsWith("\uFEFF"u8)) i = 3;
            while (i < s.Length)
            {
                byte c = s[i];
                byte cls = Class[c];
                if ((cls & ClsBlank) != 0) { i++; flags |= TokFlags.Space; continue; }
                if (c == '\n') { i++; flags |= TokFlags.LineStart | TokFlags.Space; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    int e = s[i..].IndexOf((byte)'\n');
                    i = e < 0 ? s.Length : i + e;
                    flags |= TokFlags.Space;
                    continue;
                }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    int e = s[(i + 2)..].IndexOf("*/"u8);
                    if (e < 0) throw map.Error(file.Base + i, "unterminated comment");
                    i += e + 4;
                    flags |= TokFlags.Space;
                    continue;
                }
                int start = i, sym = 0;
                Tok kind;
                if ((cls & ClsDigit) != 0 || (c == '.' && i + 1 < s.Length && (Class[s[i + 1]] & ClsDigit) != 0))
                {
                    i++;
                    while (i < s.Length)
                    {
                        byte d = s[i];
                        if ((Class[d] & ClsIdent) != 0 || d == '.') i++;
                        else if ((d is (byte)'+' or (byte)'-') && s[i - 1] is (byte)'e' or (byte)'E' or (byte)'p' or (byte)'P') i++;
                        else if (d == '\'' && i + 1 < s.Length && (Class[s[i + 1]] & ClsIdent) != 0) i += 2;
                        else break;
                    }
                    kind = Tok.Num;
                    sym = names.Intern(s[start..i]);
                }
                else if (cls != 0)
                {
                    i = NameEnd(s, i);
                    if (cxx && i < s.Length && s[i] == '"' && RawPrefix(s[start..i]) is >= 0 and var pre)
                    {
                        kind = Tok.Str;
                        sym = names.Intern(Raw(s, start, pre, ref i, file, map));
                    }
                    else if (i < s.Length && s[i] is (byte)'"' or (byte)'\'' && IsPrefix(s[start..i]))
                    {
                        kind = s[i] == '"' ? Tok.Str : Tok.Char;
                        i = LiteralEnd(s, i, file, map);
                        if (cxx) i = SuffixEnd(s, i);
                        sym = names.Intern(s[start..i]);
                    }
                    else if (i < s.Length && s[i] == '"' && s[i - 1] == 'R' && IsRawPrefix(s[start..i]) && RawEnd(s, i) is > 0 and var raw)
                    {
                        kind = Tok.Str;
                        i = raw;
                    }
                    else kind = Tok.Ident;
                    if (sym != 0) { }
                    else if (i < s.Length && s[i] == '\\' && kind == Tok.Ident)
                    {
                        i = start;
                        List<byte> name = [];
                        UniversalName(s, ref i, name);
                        sym = names.Intern([.. name]);
                        flags |= (TokFlags)(names.Spelling(sym, s[start..i]) << 5);
                    }
                    else sym = names.Intern(s[start..i]);
                }
                else if (c is (byte)'"' or (byte)'\'')
                {
                    kind = c == '"' ? Tok.Str : Tok.Char;
                    i = LiteralEnd(s, i, file, map);
                    if (cxx) i = SuffixEnd(s, i);
                    sym = names.Intern(s[start..i]);
                }
                else if (c == Tick && cxx)
                {
                    int tag = TagStart(s, 0, i);
                    if (tag < i && n > 0 && o[n - 1].Kind == Tok.Ident && o[n - 1].Pos == file.Base + tag) (start, flags) = (tag, o[--n].Flags);
                    kind = Tok.Literal;
                    i = BacktickToken(s, i);
                    sym = names.Intern(s[start..i]);
                }
                else
                {
                    kind = Punct(s, ref i);
                    if (kind == Tok.Other)
                    {
                        List<byte> name = [];
                        i = start;
                        if (c == '\\' && UniversalName(s, ref i, name)) { kind = Tok.Ident; sym = names.Intern([.. name]); flags |= (TokFlags)(names.Spelling(sym, s[start..i]) << 5); }
                        else sym = names.Intern(s[start..++i]);
                    }
                    else if (c is (byte)'<' or (byte)':' or (byte)'%' && kind is Tok.LBracket or Tok.RBracket or Tok.LBrace or Tok.RBrace or Tok.Hash or Tok.HashHash)
                        flags |= TokFlags.Digraph;
                }
                if (n == o.Length)
                {
                    var bigger = ArrayPool<Token>.Shared.Rent(n * 2);
                    o.AsSpan(0, n).CopyTo(bigger);
                    ArrayPool<Token>.Shared.Return(o);
                    o = bigger;
                }
                o[n++] = new Token { Kind = kind, Flags = flags, Sym = sym, Pos = file.Base + start };
                flags = TokFlags.None;
            }
            var r = new Token[n + 1];
            o.AsSpan(0, n).CopyTo(r);
            r[n] = new Token { Kind = Tok.Eof, Flags = TokFlags.LineStart, Pos = file.Base + s.Length };
            return r;
        }
        finally { ArrayPool<Token>.Shared.Return(o); }
    }

    private static bool IsPrefix(ReadOnlySpan<byte> p) =>
        p.Length == 1 ? p[0] is (byte)'L' or (byte)'u' or (byte)'U' : p.SequenceEqual("u8"u8);

    private static int LiteralEnd(ReadOnlySpan<byte> s, int i, SourceFile file, SourceMap map)
    {
        int start = i;
        byte q = s[i++];
        SearchValues<byte> stops = q == '"' ? StringStops : CharStops;
        while (true)
        {
            int k = s[i..].IndexOfAny(stops);
            if (k < 0 || s[i + k] == '\n')
            {
                // Only an error if the token is used: an apostrophe in skipped text is common.
                return k < 0 ? s.Length : i + k;
            }
            i += k;
            if (s[i] == '\\') { i = Math.Min(i + 2, s.Length); continue; }
            return i + 1;
        }
    }

    private static Tok Punct(ReadOnlySpan<byte> s, ref int i)
    {
        byte c = s[i++];
        byte d = i < s.Length ? s[i] : (byte)0, e = i + 1 < s.Length ? s[i + 1] : (byte)0;
        switch (c)
        {
            case (byte)'(': return Tok.LParen;
            case (byte)')': return Tok.RParen;
            case (byte)'{': return Tok.LBrace;
            case (byte)'}': return Tok.RBrace;
            case (byte)'[': return Tok.LBracket;
            case (byte)']': return Tok.RBracket;
            case (byte)';': return Tok.Semi;
            case (byte)',': return Tok.Comma;
            case (byte)'?': return Tok.Question;
            case (byte)'~': return Tok.Tilde;
            case (byte)'.':
                if (d == '.' && e == '.') { i += 2; return Tok.Ellipsis; }
                return Tok.Dot;
            case (byte)':':
                if (d == ':') { i++; return Tok.ColonColon; }
                if (d == '>') { i++; return Tok.RBracket; }
                return Tok.Colon;
            case (byte)'+':
                if (d == '+') { i++; return Tok.PlusPlus; }
                if (d == '=') { i++; return Tok.PlusEq; }
                return Tok.Plus;
            case (byte)'-':
                if (d == '-') { i++; return Tok.MinusMinus; }
                if (d == '=') { i++; return Tok.MinusEq; }
                if (d == '>') { i++; return Tok.Arrow; }
                return Tok.Minus;
            case (byte)'*': return Eq(d, ref i, Tok.StarEq, Tok.Star);
            case (byte)'/': return Eq(d, ref i, Tok.SlashEq, Tok.Slash);
            case (byte)'%':
                if (d == '>') { i++; return Tok.RBrace; }
                if (d == ':') { i++; if (e == '%' && i + 1 < s.Length && s[i + 1] == ':') { i += 2; return Tok.HashHash; } return Tok.Hash; }
                return Eq(d, ref i, Tok.PercentEq, Tok.Percent);
            case (byte)'&':
                if (d == '&') { i++; return Tok.AndAnd; }
                return Eq(d, ref i, Tok.AmpEq, Tok.Amp);
            case (byte)'|':
                if (d == '|') { i++; return Tok.OrOr; }
                return Eq(d, ref i, Tok.PipeEq, Tok.Pipe);
            case (byte)'^': return Eq(d, ref i, Tok.CaretEq, Tok.Caret);
            case (byte)'!': return Eq(d, ref i, Tok.Ne, Tok.Bang);
            case (byte)'=': return Eq(d, ref i, Tok.EqEq, Tok.Assign);
            case (byte)'<':
                if (d == '<') { i++; if (e == '=') { i++; return Tok.ShlEq; } return Tok.Shl; }
                // "<::" is "<" and "::", unless a ':' or '>' follows.
                if (d == ':' && (e != ':' || (i + 2 < s.Length && s[i + 2] is (byte)':' or (byte)'>'))) { i++; return Tok.LBracket; }
                if (d == '%') { i++; return Tok.LBrace; }
                if (d == '=' && e == '>') { i += 2; return Tok.Spaceship; }
                return Eq(d, ref i, Tok.Le, Tok.Lt);
            case (byte)'>':
                if (d == '>') { i++; if (e == '=') { i++; return Tok.ShrEq; } return Tok.Shr; }
                return Eq(d, ref i, Tok.Ge, Tok.Gt);
            case (byte)'#':
                if (d == '#') { i++; return Tok.HashHash; }
                return Tok.Hash;
            default: return Tok.Other;
        }
        static Tok Eq(byte d, ref int i, Tok with, Tok without)
        {
            if (d != '=') return without;
            i++;
            return with;
        }
    }

    public static ReadOnlySpan<byte> Spelling(Tok k) => k switch
    {
        Tok.LParen => "("u8, Tok.RParen => ")"u8, Tok.LBrace => "{"u8, Tok.RBrace => "}"u8, Tok.LBracket => "["u8,
        Tok.RBracket => "]"u8, Tok.Semi => ";"u8, Tok.Comma => ","u8, Tok.Dot => "."u8, Tok.Arrow => "->"u8,
        Tok.Question => "?"u8, Tok.Colon => ":"u8, Tok.ColonColon => "::"u8, Tok.Plus => "+"u8, Tok.Minus => "-"u8,
        Tok.Star => "*"u8, Tok.Slash => "/"u8, Tok.Percent => "%"u8, Tok.Amp => "&"u8, Tok.Pipe => "|"u8,
        Tok.Caret => "^"u8, Tok.Tilde => "~"u8, Tok.Bang => "!"u8, Tok.Assign => "="u8, Tok.Lt => "<"u8, Tok.Gt => ">"u8,
        Tok.Le => "<="u8, Tok.Spaceship => "<=>"u8, Tok.Ge => ">="u8, Tok.EqEq => "=="u8, Tok.Ne => "!="u8, Tok.AndAnd => "&&"u8, Tok.OrOr => "||"u8,
        Tok.Shl => "<<"u8, Tok.Shr => ">>"u8, Tok.PlusPlus => "++"u8, Tok.MinusMinus => "--"u8, Tok.PlusEq => "+="u8,
        Tok.MinusEq => "-="u8, Tok.StarEq => "*="u8, Tok.SlashEq => "/="u8, Tok.PercentEq => "%="u8, Tok.AmpEq => "&="u8,
        Tok.PipeEq => "|="u8, Tok.CaretEq => "^="u8, Tok.ShlEq => "<<="u8, Tok.ShrEq => ">>="u8, Tok.Ellipsis => "..."u8,
        Tok.Hash => "#"u8, Tok.HashHash => "##"u8, _ => ""u8,
    };
}
