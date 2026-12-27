using Ftlc.Support;

namespace Ftlc.Front;

// After an error in the user's C++ (src/front/recover.cpp): it is reported, and parsing goes on after the statement or
// declaration that it is in, or with the next function. ParserRecover.cs has what C and C++ share.
public sealed partial class Parser
{
    /// <summary>Above 0 where an error may only mean that something else is chosen, through all bodies and classes read there.</summary>
    private int _trial;

    private bool Guards => Engine != null && !_lib && !_runtime && _sfinae + _trial == 0;

    private void GuardedX(Stmt? block)
    {
        if (!Guards)
        {
            if (block != null) XItem(block); else TopDecl();
            return;
        }
        Spot p = Save();
        int start = _i, items = block?.Items!.Count ?? 0, lives = _lives, noabs = _noAbstract, noacc = _noAccess, nest = _nest;
        bool c = _cLinkage, ext = _externBlock;
        byte access = _access;
        ContractScope? contract = _contract;
        try
        {
            if (block != null) XItem(block); else TopDecl();
        }
        catch (CompileError e)
        {
            Restore(p);
            (_lives, _noAbstract, _noAccess, _nest, _cLinkage, _externBlock, _access, _contract, _pendingVla, _autoAt, _late) = (lives, noabs, noacc, nest, c, ext, access, contract, null, -1, null);
            Report(e, start);
            if (block != null) _errorsBefore = -1;      // the function has a hole: nothing is said about all of it
            if (block != null) block.Items!.RemoveRange(items, block.Items.Count - items);
            int end = SkipX(start, block == null);
            if (end == start && _t[end].Kind != Tok.Eof) end++;
            PoisonX(start, end);
            _i = end;
        }
    }

    private void Report(CompileError e, int start)
    {
        // The names in the message explain it, or those between the beginning of the statement and the error.
        int at = start;
        while (e.Diagnostic.Pos != 0 && _t[at].Kind != Tok.Eof && _t[at].Pos != e.Diagnostic.Pos && at < start + 5000) at++;
        _i = _t[at].Pos == e.Diagnostic.Pos ? at : start;
        Failed(e, start);
        _i = start;
    }

    /// <summary>The body of a function that nothing waits for: an error in it, outside of a statement, is its own.</summary>
    private void GuardedBody(Func f)
    {
        if (Engine == null) { BodyNow(f); return; }
        int poison = _poison.Count;
        try { BodyNow(f); }
        catch (CompileError e) { Engine.Error(e.Diagnostic); if (Engine.LimitReached) throw new TooManyErrors(); }
        finally { _poison.RemoveRange(poison, _poison.Count - poison); }
    }

    /// <summary>The token after the statement or declaration at <paramref name="from"/>.</summary>
    private int SkipX(int from, bool top)
    {
        int first = from;
        if (top && KwAt(from) == Kw.Template && _t[from + 1].Kind == Tok.Lt)
        {
            int depth = 0;
            for (first = from + 1; _t[first].Kind != Tok.Eof; first++)
            {
                if (_t[first].Kind == Tok.Lt) depth++;
                else if (_t[first].Kind == Tok.Gt && --depth == 0) { first++; break; }
            }
        }
        bool isDo = KwAt(from) == Kw.Do;
        bool semi = isDo || (top && KwAt(first) is Kw.Struct or Kw.Class or Kw.Union or Kw.Enum or Kw.Typedef or Kw.Using);
        var open = new Stack<Tok>();
        int braces = 0, brace = 0, i = from;
        bool assign = false, saw = false;
        for (; _t[i].Kind != Tok.Eof; i++)
        {
            Tok k = _t[i].Kind;
            int d = open.Count;
            if (braces == 0 && KwAt(i) == Kw.For) saw = true;
            if (k is Tok.LParen or Tok.LBracket or Tok.LBrace)
            {
                if (k == Tok.LBrace && d == 0) brace = i;
                open.Push(k);
                if (k == Tok.LBrace) braces++;
            }
            else if (k is Tok.RParen or Tok.RBracket)
            {
                if (d > 0 && open.Peek() == (k == Tok.RParen ? Tok.LParen : Tok.LBracket)) open.Pop();
            }
            else if (k == Tok.RBrace)
            {
                if (braces == 0) return i;
                while (open.Pop() != Tok.LBrace) { }
                braces--;
                bool init = brace > from && _t[i + 1].Kind != Tok.Semi && (_t[brace - 1].Kind == Tok.Gt || PlainNameX(brace - 1));
                if (open.Count > 0 || semi || assign || init) continue;
                if (KwAt(i + 1) is Kw.Else or Kw.Catch) continue;
                return _t[i + 1].Kind == Tok.Semi ? i + 2 : i + 1;
            }
            else if (k == Tok.Semi && (d == 0 || (braces == 0 && !saw)))
            {
                if (KwAt(i + 1) == Kw.Else || (isDo && KwAt(i + 1) == Kw.While)) continue;
                return i + 1;
            }
            else if (k == Tok.Assign && d == 0) assign = true;
        }
        return i;
    }

    private bool PlainNameX(int i) => _t[i].Kind == Tok.Ident && _t[i].Sym >= (int)Kw.CxxCount;

    /// <summary>Remembers what the skipped tokens would have declared.</summary>
    private void PoisonX(int from, int to)
    {
        int error = Engine!.Errors, angle = 0;
        int f = from;
        while (_t[f].Kind == Tok.ColonColon) f++;
        if (PlainNameX(f) && _t[f + 1].Kind != Tok.ColonColon && Find(_t[f].Sym) == null) _poison.Add((_t[f].Sym, error));
        for (int i = from + 1; i < to && _t[i].Kind != Tok.Eof; i++)
        {
            Tok k = _t[i].Kind;
            if (k == Tok.Lt && _t[i - 1].Kind == Tok.Ident) angle++;
            if (k == Tok.Gt && angle > 0) angle--;
            if (k is Tok.Semi or Tok.LBrace) angle = 0;
            if (angle > 0 || !PlainNameX(i)) continue;
            if (_t[i - 1].Kind is not (Tok.Ident or Tok.Star or Tok.Amp or Tok.AndAnd or Tok.Gt or Tok.ColonColon)) continue;
            if (KwAt(i - 1) is Kw.Return or Kw.Goto or Kw.Else or Kw.Do or Kw.Case or Kw.Throw or Kw.New or Kw.Delete) continue;
            if (_t[i + 1].Kind is not (Tok.Assign or Tok.Semi or Tok.Comma or Tok.LParen or Tok.LBracket or Tok.LBrace or Tok.Colon or Tok.RParen)) continue;
            if (Find(_t[i].Sym) is { Kind: SK.Var, V: { } v } && v.Pos < _t[from].Pos) continue;
            _poison.Add((_t[i].Sym, error));
        }
    }
}
