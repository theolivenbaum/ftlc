using Ftlc.Support;

namespace Ftlc.Front;

// What noexcept(...) and the traits say of the library's functions. Most are declared without noexcept there; such a
// function counts as one that does not throw when nothing in its body can, except those that programs know to be
// potentially throwing (Parser::lib_noexcept of the original).
public sealed partial class Parser
{
    private bool _asked;
    private int _askDepth;
    private readonly Dictionary<Func, bool> _quietLib = [];

    /// <summary>MayThrow as programs see it.</summary>
    private bool MightThrow(Expr? e)
    {
        bool old = _asked;
        _asked = true;
        try { return MayThrow(e); }
        finally { _asked = old; }
    }

    /// <summary>A call whose function is not noexcept, but is the library's and cannot throw.</summary>
    private bool QuietCall(Expr e)
    {
        if (e is not { Kind: ExprKind.Call, A: { Kind: ExprKind.FuncRef, Fn: { X: { Lib: true, Ctor: false } } f } } || f.Runtime) return false;
        if (_quietLib.TryGetValue(f, out bool known)) return known;
        if (!MayBeQuiet(f) || _askDepth > 6 || f.X.Parsing) return false;
        _quietLib[f] = false;
        _askDepth++;
        try
        {
            BodyNow(f);
            return _quietLib[f] = f.Body != null && !MayThrow(f.Body);
        }
        catch (CompileError) { return false; }
        finally { _askDepth--; }
    }

    private bool MayBeQuiet(Func f)
    {
        FuncInfo x = f.X!;
        string n = _names.Name(x.Name);
        if (n.Contains("throw", StringComparison.Ordinal) || n.Contains("bad_", StringComparison.Ordinal)) return false;
        if (x.Cls == null)
            return n is not ("max" or "min" or "minmax" or "make_pair" or "make_tuple" or "stoi" or "stol" or "stoll" or "stoul" or "stoull" or "stof" or "stod"
                or "stold" or "operator\"\"s" or "sort" or "copy" or "find" or "fill" or "begin" or "end" or "cbegin" or "cend" or "rbegin" or "rend" or "crbegin" or "crend");
        return n is not ("at" or "operator=" or "find" or "rfind" or "find_first_of" or "find_last_of" or "find_first_not_of" or "find_last_not_of" or "contains"
            or "compare" or "copy" or "substr" or "count" or "set" or "flip" or "increment");
    }
}
