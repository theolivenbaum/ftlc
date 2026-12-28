using Ftlc.Plugins;

namespace Ftlc.Front;

/// <summary>A part of a literal in backticks: text, or the inside of a hole, as offsets in what was scanned.</summary>
internal readonly record struct Segment(bool Hole, int Begin, int End);

/// <summary>Literals in backticks, <c>`text ${expression}`</c> and <c>tag`text`</c>: where they end, and their parts
/// (src/front/lexer_raw.cpp, namespace Lit). A token <see cref="Tok.Literal"/> has the whole spelling; the preprocessor expands it.</summary>
public static partial class Lexer
{
    private const byte Tick = (byte)'`';

    private static bool IsName(byte b) => (Class[b] & ClsIdent) != 0;
    private static bool IsDigit(byte b) => (Class[b] & ClsDigit) != 0;

    /// <summary>Where the name that ends at <paramref name="q"/> starts.</summary>
    private static int TagStart(ReadOnlySpan<byte> s, int lo, int q)
    {
        int b = q;
        while (b > lo && IsName(s[b - 1])) b--;
        while (b < q && IsDigit(s[b])) b++;
        return b;
    }

    internal static int Fence(ReadOnlySpan<byte> s, int q)
    {
        int e = q;
        while (e < s.Length && s[e] == Tick) e++;
        return e - q;
    }

    /// <summary>The kind of holes that the literal with this tag has.</summary>
    internal static HoleStyle StyleOf(ReadOnlySpan<byte> tag) => tag.Length == 0 ? HoleStyle.Dollar : Plugin.Literal(tag)?.Holes ?? HoleStyle.Dollar;

    /// <summary>The end of the literal whose first backtick is at <paramref name="q"/>; -1: it has none.</summary>
    private static int BacktickEnd(ReadOnlySpan<byte> s, int lo, int q)
    {
        int n = Fence(s, q), close = Body(s, q + n, n, StyleOf(s[TagStart(s, lo, q)..q]), null);
        return close < 0 ? -1 : close + n;
    }

    /// <summary>What the lexer takes for the token: to the end of the line if nothing closes it.</summary>
    private static int BacktickToken(ReadOnlySpan<byte> s, int q)
    {
        int e = BacktickEnd(s, 0, q);
        if (e >= 0) return e;
        e = s[q..].IndexOf((byte)'\n');
        return e < 0 ? s.Length : q + e;
    }

    /// <summary>Past a string, a character, a comment or a literal in a hole; <paramref name="q"/> itself: it is something else; -1: no end.</summary>
    private static int SkipToken(ReadOnlySpan<byte> s, int lo, int q)
    {
        byte c = s[q];
        if (c == '"' || c == '\'' && !DigitSeparator(s, lo, q))
        {
            if (c == '"' && q > lo && s[q - 1] == 'R')
            {
                int b = q;
                while (b > lo && IsName(s[b - 1])) b--;
                if (IsRawPrefix(s[b..q]) && RawEnd(s, q) is var raw) return raw < 0 ? -1 : raw;
            }
            for (q++; q < s.Length && s[q] != c && s[q] != '\n';) q += s[q] == '\\' ? 2 : 1;
            return q < s.Length && s[q] == c ? q + 1 : Math.Min(q, s.Length);
        }
        if (c == '/' && q + 1 < s.Length && s[q + 1] == '/')
        {
            int e = s[q..].IndexOf((byte)'\n');
            return e < 0 ? s.Length : q + e;
        }
        if (c == '/' && q + 1 < s.Length && s[q + 1] == '*')
        {
            int e = s[(q + 2)..].IndexOf("*/"u8);
            return e < 0 ? s.Length : q + e + 4;
        }
        return c == Tick ? BacktickEnd(s, lo, q) : q;
    }

    private static bool DigitSeparator(ReadOnlySpan<byte> s, int lo, int q)
    {
        int b = q;
        while (b > lo && (IsName(s[b - 1]) || s[b - 1] is (byte)'\'' or (byte)'.')) b--;
        return b < q && IsDigit(s[b]);
    }

    private static int HoleEnd(ReadOnlySpan<byte> s, int lo, int q)
    {
        for (int depth = 1; q < s.Length;)
        {
            int t = SkipToken(s, lo, q);
            if (t < 0) return -1;
            if (t != q) { q = t; continue; }
            if (s[q] == '{') depth++;
            else if (s[q] == '}' && --depth == 0) return q;
            q++;
        }
        return -1;
    }

    /// <summary>Where the closing fence of <paramref name="n"/> backticks is, from the first byte of the text; -1: nowhere.</summary>
    internal static int Body(ReadOnlySpan<byte> s, int q, int n, HoleStyle style, List<Segment>? parts)
    {
        int lo = q, t = q;
        void Text(int b, int e) { if (e > b) parts?.Add(new Segment(false, b, e)); }
        while (q < s.Length)
        {
            byte c = s[q];
            if (c == Tick)
            {
                int m = Fence(s, q);
                if (m == n) { Text(t, q); return q; }
                q += m;
                continue;
            }
            if (n == 1 && c == '\\' && q + 1 < s.Length)
            {
                if (s[q + 1] is (byte)'$' or (byte)'{') { Text(t, q); t = q + 1; }
                q += 2;
                continue;
            }
            int open = -1;
            if (style == HoleStyle.Brace && n == 1)
            {
                if (c is (byte)'{' or (byte)'}' && q + 1 < s.Length && s[q + 1] == c)
                {
                    Text(t, q + 1);
                    t = q += 2;
                    continue;
                }
                if (c == '{') { Text(t, q); open = q; }
            }
            else if (c == '$')
            {
                int r = q;
                while (r < s.Length && s[r] == '$') r++;
                if (r - q < n || r >= s.Length || s[r] != '{') { q = r; continue; }
                Text(t, r - n);
                open = r;
            }
            if (open < 0) { q++; continue; }
            int close = HoleEnd(s, lo, open + 1);
            if (close < 0) return -1;
            parts?.Add(new Segment(true, open + 1, close));
            q = t = close + 1;
        }
        return -1;
    }

    /// <summary>The text of a literal as it means: CR LF is LF, and what starts with a line of its own loses the indentation that its lines
    /// share, and the lines of the fences. With <paramref name="map"/>: where each byte came from, and the end.</summary>
    internal static byte[] Normalize(ReadOnlySpan<byte> s, int b, int e, out int[] map, out bool mixed)
    {
        static bool Blank(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r';
        static bool AllBlank(ReadOnlySpan<byte> l) => l.IndexOfAnyExcept(" \t\r"u8) < 0;
        mixed = false;
        var text = new List<byte>(e - b);
        var from = new List<int>(e - b + 1);
        void Put(ReadOnlySpan<byte> s, int k)
        {
            if (s[k] == '\r' && k + 1 < e && s[k + 1] == '\n') return;
            text.Add(s[k]);
            from.Add(k);
        }
        int q = b;
        while (q < e && Blank(s[q])) q++;
        if (q >= e || s[q] != '\n')
        {
            for (int k = b; k < e; k++) Put(s, k);
            from.Add(e);
            map = [.. from];
            return [.. text];
        }
        int cb = q + 1, last = s[cb..e].LastIndexOf((byte)'\n') + 1 + cb;
        bool alone = AllBlank(s[last..e]);
        int ce = alone ? last > cb ? last - 1 : cb : e;
        if (alone && ce > cb && s[ce - 1] == '\r') ce--;
        int pb = 0, pn = -1;        // the prefix
        void Meet(ReadOnlySpan<byte> s, int wb, int wn, ref bool mixed)
        {
            if (pn < 0) { (pb, pn) = (wb, wn); return; }
            int k = s.Slice(pb, pn).CommonPrefixLength(s.Slice(wb, wn));
            mixed |= k < pn && k < wn;
            pn = k;
        }
        if (alone) Meet(s, last, e - last, ref mixed);
        for (int l = cb; ;)
        {
            int n = s[l..ce].IndexOf((byte)'\n'), end = n < 0 ? ce : l + n;
            int w = l;
            while (w < end && s[w] is (byte)' ' or (byte)'\t') w++;
            if (!AllBlank(s[w..end])) Meet(s, l, w - l, ref mixed);
            if (n < 0) break;
            l = end + 1;
        }
        for (int l = cb; ;)
        {
            int n = s[l..ce].IndexOf((byte)'\n'), end = n < 0 ? ce : l + n;
            if (!AllBlank(s[l..end])) for (int k = l + Math.Max(pn, 0); k < end; k++) Put(s, k);
            if (n < 0) break;
            text.Add((byte)'\n');
            from.Add(end);
            l = end + 1;
        }
        from.Add(e);
        map = [.. from];
        return [.. text];
    }
}
