using System.Runtime.InteropServices;

namespace Ftlc.Front;

// What a macro's body becomes. An empty argument or expansion leaves a placemarker: ## takes it as nothing, and the
// space before it goes to the token that comes next (see Next).
public sealed partial class Preprocessor
{
    private Token[] Substitute(Macro m, List<Token>[]? args, int pos)
    {
        var o = new List<Token>(m.Body.Length + 8);
        Substitute(m, m.Body, args, args == null ? null : new Token[args.Length][], pos, o);
        return [.. o];
    }

    private void Substitute(Macro m, ReadOnlySpan<Token> body, List<Token>[]? args, Token[]?[]? expanded, int pos, List<Token> o)
    {
        bool paste = false;
        for (int i = 0; i < body.Length; i++)
        {
            Token t = body[i];
            t.Pos = pos;
            if (t.Kind == Tok.HashHash && i > 0 && i + 1 < body.Length && !paste) { paste = true; continue; }
            int from = o.Count;
            int p = Param(m, args, t);
            if (t.Kind == Tok.Hash && args != null && i + 1 < body.Length && Param(m, args, body[i + 1]) is >= 0 and var q)
            {
                o.Add(Stringize(args[q], t));
                i++;
            }
            else if (t.Kind == Tok.Hash && args != null && IsVaOpt(m, body[(i + 1)..]))
            {
                var inside = new List<Token>();
                int e = Group(body, i + 2);
                if (args[^1].Count > 0) Substitute(m, body[(i + 3)..e], args, expanded, pos, inside);
                MovePlacemarkers(inside);
                o.Add(Stringize(inside, t));
                i = e;
            }
            else if (IsVaOpt(m, body[i..]))
            {
                int e = Group(body, i + 1);
                if ((expanded![^1] ??= ExpandList(CollectionsMarshal.AsSpan(args![^1]))).AsSpan() is [{ Kind: not Tok.Placemarker }, ..]) Substitute(m, body[(i + 2)..e], args, expanded, pos, o);
                i = e;
            }
            else if (p >= 0)
            {
                bool comma = paste && m.Variadic && p == args!.Length - 1 && o.Count > 0 && o[^1].Kind == Tok.Comma;
                if (comma && args![p].Count == 0)
                {
                    // GNU: ", ## __VA_ARGS__" drops the comma when there are no arguments, else pastes nothing.
                    o.RemoveAt(o.Count - 1);
                    paste = false;
                    continue;
                }
                if ((paste && !comma) || (i + 1 < body.Length && body[i + 1].Kind == Tok.HashHash && i + 2 < body.Length)) o.AddRange(args![p]);
                else o.AddRange(expanded![p] ??= ExpandList(CollectionsMarshal.AsSpan(args![p])));
                if (comma) paste = false;
            }
            else o.Add(t);

            if (o.Count == from) o.Add(new Token { Kind = Tok.Placemarker, Pos = pos });
            Span<Token> added = CollectionsMarshal.AsSpan(o)[from..];
            foreach (ref Token x in added) x.Pos = pos;
            if (added[0].Kind != Tok.Placemarker) added[0].Flags &= ~TokFlags.Space;
            added[0].Flags |= t.Flags & TokFlags.Space;
            if (!paste) continue;
            paste = false;
            if (from == 0) continue;
            Token left = o[from - 1], right = o[from];
            if (left.Kind == Tok.Placemarker) right.Flags = right.Flags & ~TokFlags.Space | left.Flags & TokFlags.Space;
            else if (right.Kind == Tok.Placemarker) right = left;
            else right = Paste(left, right, pos);
            o[from - 1] = right;
            o.RemoveAt(from);
        }
    }

    private static int Param(Macro m, List<Token>[]? args, in Token t) => t.Kind == Tok.Ident && args != null ? Array.IndexOf(m.Params!, t.Sym) : -1;

    private bool IsVaOpt(Macro m, ReadOnlySpan<Token> body) =>
        m.Variadic && body.Length > 1 && body[0].Kind == Tok.Ident && body[0].Sym == _vaOpt && body[1].Kind == Tok.LParen;

    /// <summary>The ')' of the '(' at <paramref name="i"/>.</summary>
    private static int Group(ReadOnlySpan<Token> body, int i)
    {
        for (int depth = 0; i < body.Length; i++)
        {
            if (body[i].Kind == Tok.LParen) depth++;
            else if (body[i].Kind == Tok.RParen && --depth == 0) break;
        }
        return i;
    }

    private static void MovePlacemarkers(List<Token> l)
    {
        for (int k = l.Count - 1; k >= 0; k--)
        {
            if (l[k].Kind != Tok.Placemarker) continue;
            if (k + 1 < l.Count) { Token n = l[k + 1]; n.Flags |= l[k].Flags & TokFlags.Space; l[k + 1] = n; }
            l.RemoveAt(k);
        }
    }
}
