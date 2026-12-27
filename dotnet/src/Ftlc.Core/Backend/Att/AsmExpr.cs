namespace Ftlc.Backend;

/// <summary>Constant expressions of the assembler, with its precedences.</summary>
internal ref struct AsmExpr
{
    private readonly ReadOnlySpan<char> _s;
    private int _p, _depth;
    private bool _bad;

    private AsmExpr(ReadOnlySpan<char> s) => _s = s;

    public static bool Evaluate(ReadOnlySpan<char> s, out long v)
    {
        var e = new AsmExpr(s);
        v = e.Logic();
        return e.C == '\0' && !e._bad && e._p == s.Length;
    }

    /// <summary>The next character that is no space; 0: the end.</summary>
    private char C
    {
        get
        {
            while (_p < _s.Length && _s[_p] is ' ' or '\t') _p++;
            return _p < _s.Length ? _s[_p] : '\0';
        }
    }

    private readonly char Next => _p + 1 < _s.Length ? _s[_p + 1] : '\0';

    private long Bad() { _bad = true; return 0; }

    private long Primary()
    {
        if (_depth == 500) return Bad();
        _depth++;
        long v = Unary();
        _depth--;
        return v;
    }

    private long Unary()
    {
        char c = C;
        switch (c)
        {
            case '-': _p++; return -Primary();
            case '+': _p++; return Primary();
            case '~': _p++; return ~Primary();
            case '(':
            {
                _p++;
                long v = Logic();
                if (C == ')') _p++; else _bad = true;
                return v;
            }
            case '\'' when Next != 0:
                c = _s[++_p];
                if (c == '\\' && Next != 0) c = _s[++_p] switch { 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', var x => x };
                if (Next == '\'') _p++;
                _p++;
                return (sbyte)c;
        }
        if (!char.IsAsciiDigit(c)) return Bad();
        int from = _p;
        while (_p < _s.Length && (char.IsAsciiHexDigit(_s[_p]) || _s[_p] is 'x' or 'X')) _p++;
        ReadOnlySpan<char> n = _s[from.._p];
        int radix = n.Length > 2 && n[1] is 'x' or 'X' ? 16 : n.Length > 2 && n[0] == '0' && n[1] is 'b' or 'B' ? 2 : n[0] == '0' ? 8 : 10;
        if (radix is 16 or 2) n = n[2..];
        ulong r = 0;
        foreach (char d in n)
        {
            int x = char.IsAsciiDigit(d) ? d - '0' : char.IsAsciiHexDigit(d) ? (d | 32) - 'a' + 10 : 99;
            if (x >= radix) return Bad();
            r = r * (ulong)radix + (ulong)x;
        }
        return (long)r;
    }

    private long Product()
    {
        long v = Primary();
        while (true)
        {
            char c = C;
            if (c == '*') { _p++; v *= Primary(); }
            else if (c is '/' or '%')
            {
                _p++;
                long d = Primary();
                if (d == 0) return Bad();
                v = d == -1 ? c == '/' ? -v : 0 : c == '/' ? v / d : v % d;
            }
            else if (c == '<' && Next == '<') { _p += 2; v <<= (int)(Primary() & 63); }
            else if (c == '>' && Next == '>') { _p += 2; v >>= (int)(Primary() & 63); }
            else return v;
        }
    }

    private long Bits()
    {
        long v = Product();
        while (C is '|' or '&' or '^' && Next != _s[_p])
        {
            char c = _s[_p++];
            long w = Product();
            v = c == '|' ? v | w : c == '&' ? v & w : v ^ w;
        }
        return v;
    }

    private long Sum()
    {
        long v = Bits();
        while (C is '+' or '-') v = _s[_p++] == '+' ? v + Bits() : v - Bits();
        return v;
    }

    private long Relation()
    {
        long v = Sum();
        while (true)
        {
            char c = C, n = Next;
            string? op = c switch
            {
                '=' when n == '=' => "==", '!' when n == '=' => "!=", '<' when n == '>' => "!=", '<' when n == '=' => "<=", '>' when n == '=' => ">=",
                '<' => "<", '>' => ">", _ => null,
            };
            if (op == null) return v;
            _p += c is '=' or '!' || n is '=' or '>' ? 2 : 1;
            long w = Sum();
            v = op switch { "==" => v == w, "!=" => v != w, "<=" => v <= w, ">=" => v >= w, "<" => v < w, _ => v > w } ? -1 : 0;
        }
    }

    private long Logic()
    {
        long v = Relation();
        while (C is '&' or '|' && Next == _s[_p])
        {
            bool and = _s[_p] == '&';
            _p += 2;
            long w = Relation();
            v = (and ? v != 0 && w != 0 : v != 0 || w != 0) ? 1 : 0;
        }
        return v;
    }
}
