using Ftlc.Support;

namespace Ftlc.Front;

// Modules: only the library's. 'import std;' shows all of the library's sections (CxxHeaders.Wanted sees it before the
// parser starts), so here it is a line to skip; every other module line is an error.
public sealed partial class Parser
{
    /// <summary>Whether a file has 'import std' at the start of a line.</summary>
    internal static bool ImportsStd(Token[] t, Interner names)
    {
        int import = names.Intern("import"), std = names.Intern("std");
        for (int i = 0; i + 1 < t.Length; i++)
            if (t[i].Sym == import && t[i].Kind == Tok.Ident && t[i + 1].Kind == Tok.Ident && t[i + 1].Sym == std && (i == 0 || t[i].LineStart || t[i - 1].Kind == Tok.Semi)) return true;
        return false;
    }

    private bool ModuleLine()
    {
        string w = _names.Name(_t[_i].Sym);
        if (w is not ("import" or "module" or "export")) return false;
        bool import = w == "import";
        if (Find(_t[_i].Sym) != null) return false;
        Tok k = Peek();
        if (import && k == Tok.Ident && _names.Name(_t[_i + 1].Sym) == "std")
        {
            int n = _t[_i + 2].Kind == Tok.Dot && _t[_i + 3].Kind == Tok.Ident && _names.Name(_t[_i + 3].Sym) == "compat" ? 4 : 2;
            if (_t[_i + n].Kind == Tok.Semi)
            {
                GoTo(new Src(_t, _i + n + 1), _scope);
                return true;
            }
        }
        bool name = k is Tok.Ident or Tok.Colon;
        if (import ? !name && k is not (Tok.Lt or Tok.Str) : w == "module" && !name && k != Tok.Semi) return false;
        throw Unsupported(P, "modules (only 'import std;' and 'import std.compat;')");
    }
}
