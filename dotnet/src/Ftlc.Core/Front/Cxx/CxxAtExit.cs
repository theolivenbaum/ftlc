namespace Ftlc.Front;

/// <summary>What happens to static objects at the end of the program.</summary>
public sealed partial class Parser
{
    private readonly List<(Stmt In, Stmt Drop)> _quiet = [];

    /// <summary>Puts the registration of a static object's destructor where its initialization is.</summary>
    private void DropAtExit(Var v, CType t, Expr drop, Stmt with, int pos)
    {
        // The stream objects are never destroyed [iostream.objects.overview]; the runtime writes what they hold.
        if (_lib && IsClass(t) && (InSpace(_std, N("ios_base"))?.Ty is { } ios && IsOrDerives(t, ios) || t.Struct!.Name.EndsWith("buf", StringComparison.Ordinal))) return;
        var s = new Stmt(StmtKind.Expr, pos) { E = AtExit(v, drop, pos) };
        with.Items!.Add(s);
        if (!v.Tls && OnlyFrees(t)) _quiet.Add((with, s));
    }

    private bool IsOrDerives(CType t, CType from) => t.Struct == from.Struct || Contains(t, from);

    /// <summary>Destroying it does nothing but give memory back, which the end of the program does as well.</summary>
    private bool OnlyFrees(CType t)
    {
        t = ElementOf(t);
        if (!IsClass(t) || !Info(t).Laid) return !IsClass(t);
        ClassInfo x = Info(t);
        if (x.TrivialDtor) return true;
        if (x.Tmpl is { Lib: true } l)
            return _names.Name(l.Name) is "basic_string" or "vector" or "deque" or "list" or "forward_list" or "map" or "set" or "multimap" or "multiset"
                or "unordered_map" or "unordered_set" or "unordered_multimap" or "unordered_multiset" or "pair" or "tuple" or "optional" or "array" or "stack" or "queue" or "priority_queue"
                && x.Args.All(Arg);
        if (x.UserDtor || x.Union || x.Lambda || x.Tmpl?.Lib == true) return false;
        return x.Bases.TrueForAll(b => OnlyFrees(b.Ty)) && t.Struct!.Fields.TrueForAll(f => f.X is { IsBase: true } || OnlyFrees(f.Ty));

        bool Arg(TArg a) => a.Pack != null ? a.Pack.All(Arg)
            : a.Ty == null || !IsClass(a.Ty) || (Info(a.Ty) is var y && (y.Tmpl is { Lib: true } g && _names.Name(g.Name) == "allocator" || MemberOf(a.Ty, N("deallocate")) == null && OnlyFrees(a.Ty)));
    }

    /// <summary>All is parsed. A program with its own operator delete may count.</summary>
    private void SettleAtExit()
    {
        if (_prog.Funcs.Exists(f => f is { Runtime: false, HasBody: true } && (f.Name == "free" || f.Name.StartsWith("operator delete", StringComparison.Ordinal) && f.X is { Lib: false, Cls: null }))) return;
        foreach (var (at, s) in _quiet) at.Items!.Remove(s);
    }
}
