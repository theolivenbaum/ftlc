using System.Globalization;

namespace Ftlc.Front;

// Bytes of #embed: one token for all but the first and last of a long file.
public sealed partial class Parser
{
    /// <summary>The bytes at the current token as elements of an array of characters; 0: they are not that.</summary>
    private long EmbedInto(CType element, long at, long room, List<InitItem> items)
    {
        ReadOnlySpan<byte> data = _names.Bytes(_t[_i].Sym);
        if (element.Kind is not (TypeKind.Char or TypeKind.SChar or TypeKind.UChar) || data.Length > room) return 0;
        Expr e = MakeString(data.ToArray(), element.Unq, P);
        items.Add(new InitItem(at, e.Ty, null, e));
        Advance();
        return e.Ty.Count;
    }

    /// <summary>Puts the numbers and commas that the current token stands for in its place.</summary>
    private void ExpandEmbed()
    {
        ReadOnlySpan<byte> data = _names.Bytes(_t[_i].Sym);
        var t = new Token[_t.Length + 2 * data.Length - 2];
        _t.AsSpan(0, _i).CopyTo(t);
        for (int k = 0; k < data.Length; k++)
        {
            t[_i + 2 * k] = new Token { Kind = Tok.Num, Flags = TokFlags.Space, Pos = P, Sym = _names.Intern(data[k].ToString(CultureInfo.InvariantCulture)) };
            if (k > 0) t[_i + 2 * k - 1] = new Token { Kind = Tok.Comma, Pos = P };
        }
        _t.AsSpan(_i + 1).CopyTo(t.AsSpan(_i + 2 * data.Length - 1));
        _t = t;
    }

    // ---- C++ ----

    /// <summary>{ first, bytes, last } for an array of characters, as one string: a long file need not become a list of numbers.</summary>
    private Expr? EmbeddedArray(CType t)
    {
        int i = K == Tok.Assign ? _i + 1 : _i;
        if (_t[i].Kind != Tok.LBrace || i + 6 >= _t.Length || _t[i + 3].Kind != Tok.EmbedData || t.Base!.Kind is not (TypeKind.Char or TypeKind.SChar or TypeKind.UChar)) return null;
        int end = _t[i + 6].Kind == Tok.Comma ? i + 7 : i + 6;
        if (_t[i + 1].Kind != Tok.Num || _t[i + 5].Kind != Tok.Num || _t[end].Kind != Tok.RBrace) return null;
        int pos = _t[i].Pos;
        ReadOnlySpan<byte> middle = _names.Bytes(_t[i + 3].Sym);
        if (t.Count >= 0 && t.Count < middle.Length + 2) return null;
        if (!byte.TryParse(_names.Bytes(_t[i + 1].Sym), CultureInfo.InvariantCulture, out byte first) || !byte.TryParse(_names.Bytes(_t[i + 5].Sym), CultureInfo.InvariantCulture, out byte last)) return null;
        _i = end;
        Advance();
        return new Expr(ExprKind.List, ListTy, pos) { Args = [MakeString([first, .. middle, last], t.Base.Unq, pos)] };
    }

    /// <summary>The bytes at the current token as elements of a list.</summary>
    private void EmbeddedNumbers(List<Expr> to)
    {
        foreach (byte b in _names.Bytes(_t[_i].Sym)) to.Add(IntLit(b, P));
        Advance();
    }
}
