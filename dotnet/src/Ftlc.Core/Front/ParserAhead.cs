using Ftlc.Support;

namespace Ftlc.Front;

// What a file defines further down, for names that would else mean the library's.
public sealed partial class Parser
{
    private Token[]? _aheadOf;
    private readonly HashSet<int> _ownTags = [], _ownFuncs = [];

    /// <summary>The structs and functions that this file defines itself, here or further down. A struct's name then never means
    /// the library's, whose header the file cannot include. Old-style definitions are not found.</summary>
    private (HashSet<int> Tags, HashSet<int> Funcs) Own()
    {
        if (_aheadOf == _t) return (_ownTags, _ownFuncs);
        _aheadOf = _t;
        _ownTags.Clear();
        _ownFuncs.Clear();
        // tag: the last name after struct; -1: the name is still to come, after attributes maybe. func: the name before the
        // first parenthesis of a declaration.
        int depth = 0, tag = 0, inner = 0, func = 0, last = 0;
        foreach (ref readonly Token t in _t.AsSpan())
        {
            if (t.Kind == Tok.LBrace)
            {
                if (depth++ == 0) { if (tag > 0) _ownTags.Add(tag); else if (func != 0) _ownFuncs.Add(func); }
                tag = 0;
                continue;
            }
            if (t.Kind == Tok.RBrace) { depth--; (tag, func) = (0, 0); continue; }
            bool name = t.Kind == Tok.Ident && t.Sym >= (int)Kw.Count;
            if (t.Kind is Tok.Semi or Tok.Assign) func = 0;
            else if (t.Kind == Tok.LParen && func == 0) func = last;
            last = name ? t.Sym : 0;
            if (t.Kind == Tok.Ident && t.Sym is (int)Kw.Struct or (int)Kw.Union) (tag, inner) = (-1, 0);
            else if (tag != -1) tag = 0;
            else if (t.Kind is Tok.LParen or Tok.LBracket) inner++;
            else if (t.Kind is Tok.RParen or Tok.RBracket) { if (--inner < 0) tag = 0; }
            else if (inner == 0 && name) tag = t.Sym;
        }
        return (_ownTags, _ownFuncs);
    }
}
