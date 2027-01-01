using Ftlc.Support;

namespace Ftlc.Front;

// Constants of headers, such as EPERM or REG_ICASE: an include brings those of all headers, and a program may have its own names
// like these from headers that it did not ask for. So they are no macros in its text: the name stays, and the parser
// gives it the value if nothing declares it. To #if, # and ## they are macros.
public sealed partial class Preprocessor
{
    /// <summary>Off for the text of the runtime and the library, and for -E.</summary>
    public bool Constants { get; init; }
    private bool _soft, _hard;      // whether the last name was such a constant; within a directive

    private static bool IsConstant(Token[] b) => b is [{ Kind: Tok.Num }] or [{ Kind: Tok.LParen }, { Kind: Tok.Minus }, { Kind: Tok.Num }, { Kind: Tok.RParen }];

    /// <summary>What a marked name stands for.</summary>
    private Token[]? Body(in Token t) =>
        t.Kind == Tok.Ident && (t.Flags & TokFlags.Constant) != 0 && _macros.TryGetValue(t.Sym, out Macro? m) && m.Soft ? m.Body : null;

    private Token Hard(in Token t)
    {
        if (Body(t) is not [var n]) return t;
        n.Flags = n.Flags & ~TokFlags.Space | t.Flags & TokFlags.Space;
        return n;
    }
}

public sealed partial class Parser
{
    /// <summary>The value of a name that the preprocessor marked and nothing declares.</summary>
    private Expr? HeaderConstant(in Token t, int pos)
    {
        if (t.Kind != Tok.Ident || (t.Flags & TokFlags.Constant) == 0 || !TargetMacros.Values.TryGetValue(_names.Name(t.Sym), out string? text)) return null;
        bool minus = text[0] == '(';
        Expr e = Number(Literals.ParseNumber(System.Text.Encoding.ASCII.GetBytes(minus ? text[2..^1] : text))!.Value, pos);
        return minus ? IntLit(-e.I, pos, e.Ty) : e;
    }
}
