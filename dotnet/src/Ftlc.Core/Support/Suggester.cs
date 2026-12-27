namespace Ftlc.Support;

/// <summary>The nearest of several names to one that is not known, by edit distance.</summary>
public sealed class Suggester
{
    private readonly string _name;
    private int _score;
    private bool _tie;

    public Suggester(string name)
    {
        _name = name;
        _score = (name.Length <= 2 ? 0 : name.Length <= 5 ? 1 : 2) * 2 + 1;
    }

    public string Best { get; private set; } = "";
    public bool Found => Best.Length > 0;
    public bool Unique => Found && !_tie;

    /// <summary>One letter left out, or two swapped: sure enough to apply.</summary>
    public bool TypoOnly
    {
        get
        {
            static bool Letter(char c) => char.IsAsciiLetter(c) || c == '_';
            string a = _name, b = Best;
            if (a.Length < 4) return false;
            int k = a.AsSpan().CommonPrefixLength(b);
            if (b.Length == a.Length + 1) return Letter(b[k]) && a.AsSpan(k).SequenceEqual(b.AsSpan(k + 1));
            if (b.Length != a.Length || k + 1 >= a.Length || a[k] != b[k + 1] || a[k + 1] != b[k]) return false;
            return Letter(a[k]) && Letter(a[k + 1]) && a.AsSpan(k + 2).SequenceEqual(b.AsSpan(k + 2));
        }
    }

    public void Consider(string cand, int bias = 0)
    {
        int n = cand.Length, len = _name.Length;
        if (n == 0 || cand == _name || 2 * Math.Abs(n - len) + bias > _score || n >= 63 || len >= 63) return;
        if (n >= 2 && cand[0] == '_' && cand[1] == '_') return;
        Span<int> before = stackalloc int[64], above = stackalloc int[64], row = stackalloc int[64];
        for (int j = 0; j <= n; j++) above[j] = j * 2;
        for (int i = 1; i <= len; i++)
        {
            row[0] = i * 2;
            for (int j = 1; j <= n; j++)
            {
                char a = _name[i - 1], b = cand[j - 1];
                int v = above[j - 1] + (a == b ? 0 : (a | 0x20) == (b | 0x20) && (char.IsAsciiLetterOrDigit(a) || a == '_') ? 1 : 2);
                v = Math.Min(v, Math.Min(above[j], row[j - 1]) + 2);
                if (i > 1 && j > 1 && a == cand[j - 2] && _name[i - 2] == b) v = Math.Min(v, before[j - 2] + 2);
                row[j] = v;
            }
            Span<int> t = before;
            before = above;
            above = row;
            row = t;
        }
        int score = above[n] + bias;
        if (score < _score) (_score, Best, _tie) = (score, cand, false);
        else if (score == _score && Found && cand != Best) _tie = true;
    }
}
