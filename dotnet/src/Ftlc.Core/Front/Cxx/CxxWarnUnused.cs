using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// Functions that a whole program never calls, and classes that are deprecated (src/front/warnings.cpp, parse_decls.cpp).
public sealed partial class Parser
{
    private Dictionary<Func, Func?>? _onlyUser;         // of a function that is referred to: by whom; null: by several, or not by a function

    private readonly HashSet<int> _discarded = [];      // names in what 'if constexpr' leaves out

    /// <summary>Whether the callers of functions are to be told apart, for <see cref="UnusedFunctions"/>.</summary>
    public bool FollowUsers { get => _onlyUser != null; set => _onlyUser = value ? [] : null; }

    private void NoteUser(Func f)
    {
        if (_sfinae > 0 || f.X == null) return;
        Func? by = _runtime || _lib ? null : _fn;
        if (_onlyUser!.TryGetValue(f, out Func? old) && old != by) by = null;
        _onlyUser[f] = by;
    }

    private static readonly string[] KeepWords = ["used", "__used__", "unused", "__unused__", "maybe_unused", "constructor", "__constructor__", "destructor", "__destructor__", "weak", "__weak__"];

    private bool Callable(Func f)
    {
        FuncInfo x = f.X!;
        if (x.Virtual || x.Friend || (x.Cls == null && x.Scope?.Kind == ScopeKind.Class) || x.Ctor || x.Dtor || x.Conv || x.Defaulted || x.Deleted || x.Constexpr || x.Consteval || x.Actor || x.Synth != Synth.None || f == _prog.Main || _discarded.Contains(x.Name) || IsInstance(f)) return false;
        if (x.Cls is { } c && Info(c).Lambda) return false;
        string n = _names.Name(x.Name);
        return !(n.Length == 0 || n.StartsWith("__", StringComparison.Ordinal) || n.StartsWith("operator", StringComparison.Ordinal) || n.StartsWith("await_", StringComparison.Ordinal) || n.EndsWith("_suspend", StringComparison.Ordinal)
            || n is "main" or "get_return_object" or "return_value" or "return_void" or "yield_value" or "unhandled_exception" or "get");
    }

    /// <summary>One warning for all functions that nothing reached calls.</summary>
    public void UnusedFunctions(HashSet<Func> reached)
    {
        if (_onlyUser == null || Engine is not { Errors: 0 }) return;
        var dead = _prog.Funcs.Where(f => f.X != null && !f.Runtime && !reached.Contains(f) && (f.HasBody || f.X.Body.Has) && Callable(f) && _map.Find(f.Pos) is { System: false } && (!_onlyUser.TryGetValue(f, out Func? by) || by != null)).ToHashSet();
        while (dead.RemoveWhere(f => _onlyUser.TryGetValue(f, out Func? by) && !dead.Contains(by!)) > 0) { }
        var shown = new List<Func>();
        foreach (Func f in dead.OrderBy(f => f.Pos))
        {
            if ((shown.Count > 0 && shown[^1].Pos == f.Pos) || InMacro(f.Pos) || Engine.Ignored(Warn.UnusedFunction, f.Pos)) continue;
            SourceFile file = _map.Find(f.Pos)!;
            int line = file.LineOf(f.Pos).Line;
            string text = Encoding.UTF8.GetString(file.LineText(line));
            if (InHeader(file.Path) || Array.Exists(KeepWords, w => HasWord(text, w)) || (line > 1 && Encoding.UTF8.GetString(file.LineText(line - 1)).Contains("__attribute__", StringComparison.Ordinal))) continue;
            shown.Add(f);
        }
        if (shown.Count == 0) return;
        const int most = 6;
        var d = new Diagnostic(shown[0].Pos, shown.Count == 1 ? $"function '{ShownName(shown[0])}' is never called in the program" : $"{shown.Count} functions are never called in the program");
        SourceFile first = _map.Find(shown[0].Pos)!;
        foreach (Func f in shown.Skip(1).Take(most))
            if (_map.Find(f.Pos) == first) d.Second(f.Pos, _names.Name(f.X!.Name).Length, $"'{ShownName(f)}' is never called either");
            else d.Noted($"'{ShownName(f)}' ({_map.At(f.Pos).File}:{_map.At(f.Pos).Line}) is never called either", f.Pos);
        d.Helped(shown.Count > most + 1 ? $"remove them, or call them ({shown.Count - most - 1} more not shown)" : shown.Count == 1 ? "remove it, or call it" : "remove them, or call them");
        Engine.Warning(Warn.UnusedFunction, d);
    }

    private static bool HasWord(string line, string word)
    {
        for (int at = 0; (at = line.IndexOf(word, at, StringComparison.Ordinal)) >= 0; at += word.Length)
            if ((at == 0 || !(char.IsAsciiLetterOrDigit(line[at - 1]) || line[at - 1] == '_')) && (at + word.Length == line.Length || !(char.IsAsciiLetterOrDigit(line[at + word.Length]) || line[at + word.Length] == '_'))) return true;
        return false;
    }

    // ---- [[deprecated]] on a class ----

    private readonly Dictionary<StructDef, string> _deprecated = [];

    /// <summary>After the specifiers of a declaration, which began at a token.</summary>
    private void DeprecatedUse(CType t, int from)
    {
        if (!_warn || !IsClass(t) || !_deprecated.ContainsKey(t.Struct!)) return;
        for (Scope? s = _scope; s != null; s = s.Parent) if (s.Kind == ScopeKind.Template || (s.Kind == ScopeKind.Class && s.Cls!.Struct == t.Struct)) return;
        int name = Info(t).Name;
        for (int k = from; k < _i; k++)
        {
            if (_t[k].Kind != Tok.Ident || _t[k].Sym != name) continue;
            Tok n = Kind(k + 1);
            if (KwAt(k - 1) is Kw.Struct or Kw.Class && n is Tok.Semi or Tok.LBrace or Tok.Colon) return;
            if (n == Tok.ColonColon) continue;
            if (n is not (Tok.LParen or Tok.LBrace)) DeprecatedClass(t, PosOf(k));
            return;
        }
    }

    private void DeprecatedClass(CType t, int pos)
    {
        if (!IsClass(t) || !_deprecated.TryGetValue(t.Struct!, out string? why) || !Warns(Warn.Deprecated) || InMacro(pos)) return;
        Report(Warn.Deprecated, new Diagnostic(pos, $"'{_names.Name(Info(t).Name)}' is deprecated{(why.Length > 0 ? ": " + why : "")}"));
    }
}
