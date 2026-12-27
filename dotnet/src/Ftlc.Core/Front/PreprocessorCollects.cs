using System.Runtime.InteropServices;
using Ftlc.Plugins;

namespace Ftlc.Front;

// __collect(plugin::attribute): the name of a table that Parser.Collect makes after the last file (src/front/lexer_plugins.cpp).
public sealed partial class Preprocessor
{
    private HashSet<Plugin>? _collected;

    private void NoCollects() { if (_names.Find("__collect"u8) >= 0) Collects(); }

    private void Collects()
    {
        // An attribute of a plugin that collects brings its support code.
        Span<Token> t = CollectionsMarshal.AsSpan(_out);
        foreach (Plugin p in Plugin.All)
        {
            int name = p.Collects.Count > 0 ? _names.Find(System.Text.Encoding.UTF8.GetBytes(p.Name)) : -1;
            if (name < 0) continue;
            for (int k = 2; k + 1 < t.Length; k++)
                if (t[k].Kind == Tok.Ident && t[k].Sym == name && t[k + 1].Kind == Tok.ColonColon && t[k - 1].Kind is Tok.LBracket or Tok.Comma && InAttribute(t, k)) { Uses(p); break; }
        }
        int collect = _names.Find("__collect"u8);
        if (collect < 0) return;
        int w = 0;
        t = CollectionsMarshal.AsSpan(_out);
        for (int k = 0; k < t.Length; k++)
        {
            if (t[k].Kind != Tok.Ident || t[k].Sym != collect) { t[w++] = t[k]; continue; }
            int e = k + 1;
            string text = "'__collect' takes one plugin attribute that a plugin collects, written in place: '__collect(plugin::attr)'";
            Plugin? plugin = null;
            string attribute = "";
            if (k + 5 < t.Length && t[k + 1].Kind == Tok.LParen && t[k + 2].Kind == Tok.Ident && t[k + 3].Kind == Tok.ColonColon && t[k + 4].Kind == Tok.Ident && t[k + 5].Kind == Tok.RParen)
            {
                (string name, attribute) = (_names.Name(t[k + 2].Sym), _names.Name(t[k + 4].Sym));
                Plugin? p = Plugin.All.FirstOrDefault(p => p.Name == name);
                if (p == null) text = $"no plugin named '{name}' (for '__collect({name}::{attribute})')";
                else if (p.Collects.Any(c => c.Attribute == attribute)) plugin = p;
                else text = $"plugin '{name}' does not collect '{attribute}' ({(p.Collects.Count == 0 ? "it has no collector" : "it collects " + string.Join(", ", p.Collects.Select(c => $"'{c.Attribute}'")))})";
            }
            if (e < t.Length && t[e].Kind == Tok.LParen)
                for (int d = 0; e < t.Length; e++)
                {
                    if (t[e].Kind == Tok.LParen) d++;
                    if (t[e].Kind == Tok.RParen && --d == 0) { e++; break; }
                }
            Token x = t[k];
            if (plugin == null) Report(x.Pos, text);
            else
            {
                if (_plugins?.Contains(plugin) != true || _collected?.Contains(plugin) != true)
                {
                    // (Headers may move what is in front of -E's text.)
                    int before = _out.Count;
                    Uses(plugin);
                    if (_out.Count != before) { t = CollectionsMarshal.AsSpan(_out); int n = _out.Count - before; (k, e, w) = (k + n, e + n, w + n); }
                    (_collected ??= []).Add(plugin);
                }
                x.Sym = _names.Intern(Plugin.Table(plugin.Name, attribute));
            }
            t[w++] = x;
            k = e - 1;
        }
        _out.RemoveRange(w, _out.Count - w);
    }

    /// <summary>Whether the name is where an attribute's is: in [[...]], after the brackets or a comma.</summary>
    private static bool InAttribute(ReadOnlySpan<Token> t, int k)
    {
        for (int d = 0; --k > 0;)
        {
            if (t[k].Kind is Tok.RParen or Tok.RBracket or Tok.RBrace) d++;
            else if (t[k].Kind == Tok.LBracket && d == 0) return t[k - 1].Kind == Tok.LBracket;
            else if (t[k].Kind is Tok.LParen or Tok.LBracket or Tok.LBrace && --d < 0) return false;
            else if (t[k].Kind == Tok.Semi) return false;
        }
        return false;
    }
}
