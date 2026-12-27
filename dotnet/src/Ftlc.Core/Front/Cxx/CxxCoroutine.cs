namespace Ftlc.Front;

// Coroutines: not ported yet.
public sealed partial class Parser
{
    private bool IsCoroutine(int i)
    {
        int d = 0;
        for (; ; i++)
        {
            switch (_t[i].Kind)
            {
                case Tok.LBrace: d++; break;
                case Tok.RBrace: if (--d == 0) return false; break;
                case Tok.Eof: return false;
                case Tok.Ident when _t[i].Sym is >= (int)Kw.CoAwait and <= (int)Kw.CoReturn && d > 0: return true;
            }
        }
    }

    private void CoroutineBody(Func f, Stmt into) => throw Unsupported(f.Pos, "coroutines yet (C# port)");
    private Stmt CoReturn() => throw Unsupported(P, "coroutines yet (C# port)");
    private Expr CoAwait() => throw Unsupported(P, "coroutines yet (C# port)");
    private Expr CoYield() => throw Unsupported(P, "coroutines yet (C# port)");
}
