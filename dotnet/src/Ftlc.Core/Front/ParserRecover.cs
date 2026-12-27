using Ftlc.Support;

namespace Ftlc.Front;

// After an error in the user's code: it is reported, and parsing goes on after the statement or declaration it is in
// (src/front/recover.cpp). Names that a skipped declaration would have declared are remembered, and errors that they
// cause are only counted.
public sealed partial class Parser
{
    /// <summary>Gets the errors and warnings of the user's code. Without one the first error ends the compilation.</summary>
    public DiagnosticEngine? Engine { get; set; }

    private readonly List<(int Sym, int Error)> _poison = [];

    private bool Recovers => Engine != null && !_runtime;

    /// <summary>Thrown to end the parsing when enough errors were reported.</summary>
    public sealed class TooManyErrors : Exception;

    private void GuardedItem(Stmt block)
    {
        int start = _i, marks = _marks.Count, loops = _loops, unevaluated = _unevaluated, paramDepth = _paramDepth, switches = _switches.Count, items = block.Items!.Count;
        Func? fn = _fn;
        try { BlockItem(block); }
        catch (CompileError e)
        {
            Failed(e, start);
            block.Items.RemoveRange(items, block.Items.Count - items);
            (_loops, _unevaluated, _fn, _pendingVla, _paramDepth) = (loops, unevaluated, fn, null, paramDepth);
            while (_switches.Count > switches) { _switches.Pop(); _switchTypes.Pop(); _switchScopes.Pop(); }
            Resume(start, marks, false);
        }
    }

    private void GuardedDecl()
    {
        int start = _i, marks = _marks.Count, poison = _poison.Count;
        try
        {
            ExternalDecl();
            _poison.RemoveRange(poison, _poison.Count - poison);
        }
        catch (CompileError e)
        {
            Failed(e, start);
            _poison.RemoveRange(poison, _poison.Count - poison);
            (_loops, _unevaluated, _fn, _pendingVla, _paramDepth) = (0, 0, null, null, -1);
            Resume(start, marks, true);
        }
    }

    /// <summary>An error after which parsing can go on where it is.</summary>
    private void Soft(CompileError e)
    {
        if (!Recovers) throw e;
        Engine!.Error(e.Diagnostic);
        if (Engine.LimitReached) throw new TooManyErrors();
    }

    private void Failed(CompileError e, int start)
    {
        if (Cascade(e.Diagnostic.Message, start) is var cause and > 0) { Engine!.FollowOn(cause); return; }
        Engine!.Error(e.Diagnostic);
        if (Engine.LimitReached) throw new TooManyErrors();
    }

    private void Resume(int start, int marks, bool top)
    {
        while (_marks.Count > marks) Leave();
        int end = SkipErroneous(start, top);
        if (end == start && _t[end].Kind != Tok.Eof) end++;
        PoisonDeclared(start, end);
        for (int k = start; k < end; k++) if (_t[k].Kind == Tok.PragmaPack && k >= _i) ApplyPack(_t[k].Sym);
        _i = end;
        if (top) _defining.Clear();
        while (_t[_i].Kind == Tok.PragmaPack) ApplyPack(_t[_i++].Sym);
    }

    private bool Word(int i, Kw k) => _t[i].Kind == Tok.Ident && _t[i].Sym < (int)Kw.Count && Keywords.Canonical(_t[i].Sym) == k;

    /// <summary>The token after the statement or declaration at <paramref name="from"/>.</summary>
    private int SkipErroneous(int from, bool top)
    {
        bool isDo = Word(from, Kw.Do);
        bool semi = isDo || (top && (Word(from, Kw.Struct) || Word(from, Kw.Union) || Word(from, Kw.Enum) || Word(from, Kw.Typedef)));
        var open = new Stack<Tok>();
        int braces = 0, first = 0, i = from;
        bool assign = false, saw = false;
        for (; _t[i].Kind != Tok.Eof; i++)
        {
            Tok k = _t[i].Kind;
            int d = open.Count;
            if (braces == 0 && Word(i, Kw.For)) saw = true;
            if (k is Tok.LParen or Tok.LBracket or Tok.LBrace)
            {
                if (k == Tok.LBrace && d == 0) first = i;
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
                bool init = first > from && _t[i + 1].Kind != Tok.Semi && _t[first - 1].Kind == Tok.Ident && _t[first - 1].Sym >= (int)Kw.Count;
                if (open.Count > 0 || semi || assign || init) continue;
                if (Word(i + 1, Kw.Else)) continue;
                return _t[i + 1].Kind == Tok.Semi ? i + 2 : i + 1;
            }
            else if (k == Tok.Semi && (d == 0 || (braces == 0 && !saw)))
            {
                if (Word(i + 1, Kw.Else) || (isDo && Word(i + 1, Kw.While))) continue;
                return i + 1;
            }
            else if (k == Tok.Assign && d == 0) assign = true;
        }
        return i;
    }

    private bool PlainName(int i) => _t[i].Kind == Tok.Ident && _t[i].Sym >= (int)Kw.Count;

    private void PoisonDeclared(int from, int to)
    {
        int error = Engine!.Errors;
        // The type that the declaration begins with, when there is no such.
        if (PlainName(from) && Lookup(_t[from].Sym) == null) _poison.Add((_t[from].Sym, error));
        for (int i = from + 1; i < to && _t[i].Kind != Tok.Eof; i++)
        {
            if (!PlainName(i)) continue;
            Token p = _t[i - 1];
            if (p.Kind is not (Tok.Ident or Tok.Star) || _t[i + 1].Kind is not (Tok.Assign or Tok.Semi or Tok.Comma or Tok.LParen or Tok.LBracket or Tok.LBrace or Tok.Colon or Tok.RParen)) continue;
            if (Word(i - 1, Kw.Return) || Word(i - 1, Kw.Goto) || Word(i - 1, Kw.Else) || Word(i - 1, Kw.Do) || Word(i - 1, Kw.Case)) continue;
            if (p.Kind == Tok.Star && (i < 2 || _t[i - 2].Kind is not (Tok.Ident or Tok.Star or Tok.LParen or Tok.Comma))) continue;
            if (Lookup(_t[i].Sym) is { Kind: SymKind.Var, V: { } v } && !v.Runtime && v.Pos < _t[from].Pos) continue;
            _poison.Add((_t[i].Sym, error));
        }
    }

    /// <summary>The number of the error that explains this one; 0 when none does.</summary>
    private int Cascade(string message, int from)
    {
        if (_poison.Count == 0) return 0;
        int Poisoned(int sym)
        {
            for (int k = _poison.Count - 1; k >= 0; k--) if (_poison[k].Sym == sym) return _poison[k].Error;
            return 0;
        }
        for (int q = message.IndexOf('\''); q >= 0;)
        {
            int e = message.IndexOf('\'', q + 1);
            if (e < 0) break;
            if (e > q + 1 && Poisoned(_names.Intern(message[(q + 1)..e])) is var n and > 0) return n;
            q = message.IndexOf('\'', e + 1);
        }
        for (int i = from; i <= _i && i < _t.Length; i++) if (PlainName(i) && Poisoned(_t[i].Sym) is var n and > 0) return n;
        return 0;
    }
}
