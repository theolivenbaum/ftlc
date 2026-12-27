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
}
