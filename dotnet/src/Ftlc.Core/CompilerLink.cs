using Ftlc.Backend;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc;

/// <summary>What is used and not defined, over all sources.</summary>
public sealed partial class Compiler
{
    private List<Func> _listed = [];
    private List<string> _shown = [];

    private static bool Listed(Func f) => f is { Runtime: false, HasBody: true, AliasTo: null } && (!f.Inline || f.Exported) && !f.Static;

    private static bool Missing(Func f) => !f.HasBody && !f.Weak && !BackEnd.Current.Provides(f);

    /// <summary>What the code of -fstack-protector calls.</summary>
    private string[] Guard => _o.StackProtector == 0 ? [] : ["__stack_chk_fail", "__ftl_ssp_init"];

    /// <summary>What the code of -fprofile-generate calls. (With -fprofile-use too until the counts are read: the program is to be the same.)</summary>
    private string[] Counting => _o.Profile == ProfileUse.None || _profileRead ? [] : IR.Profile.Roots;
    private bool _profileRead, _profiled;

    private void Profile(List<Function> functions, Func main)
    {
        if (_o.Profile == ProfileUse.None) return;
        var p = new Profile(functions);
        if (_o.Profile == ProfileUse.Generate) foreach (Var v in p.Instrument(functions, main, _prog.Runtime, _o.ProfilePath, _gates.Threads)) ReachVar(v);
        else (_profiled, _profileRead) = (p.Attach(_o.ProfileData), true);
        foreach (Function f in functions) Verify(f, "profile");
    }

    private readonly List<Func> _exported = [];

    /// <summary>What export_name and -Wl,--export name, and the checks of all functions with such names.</summary>
    private List<(string Name, Func Fn)> Exported()
    {
        var l = new List<(string Name, Func Fn)>();
        foreach (Func f in _prog.HostNamed)
        {
            if (f.HasBody ? f.OuterNames!.Export == null : HostNames.Import(f) == null) continue;
            if (HostNames.Fault(f) is { } why) throw _map.Error(f.Pos, why);
            if (f.HasBody) l.Add((f.OuterNames!.Export is { Length: > 0 } name ? name : f.LinkName, f));
        }
        foreach (string name in _o.Exports)
        {
            Func f = _prog.Funcs.Find(f => f is { HasBody: true, Static: false, Runtime: false } && f.Name == name) ?? throw new CompileError($"error: -Wl,--export={name}: no function '{name}' is defined");
            if (HostNames.Fault(f) is { } why) throw _map.Error(f.Pos, why);
            if (!l.Exists(x => x.Name == name)) l.Add((name, f));
        }
        l.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
        foreach (var (_, f) in l) { f.Outside = true; _exported.Add(_parser.Refer(f)); }
        // The host may call from threads of its own.
        if (l.Count > 0 && Target.Current.Os == Os.Windows) foreach (string n in (string[])["__ftl_host_attach", "__ftl_thread_create"]) _exported.Add(_parser.Refer(_prog.Runtime[n]));
        return l;
    }

    private void Report(CompileError e)
    {
        if (_engine == null) throw e;
        _engine.Error(e.Diagnostic);
    }

    private CompileError NeverDefined(int pos, string what) => pos == 0 ? new CompileError($"error: undefined symbol '{what}'") : _map.Error(pos, $"'{what}' is declared but never defined");

    private void UndefinedVars(Lower lower)
    {
        foreach (var (v, (user, _)) in lower.UndefinedVars)
        {
            if (_o.Listing) { v.Defined = true; continue; }
            CompileError e = NeverDefined(v.Pos, v.Name);
            if (!user.Runtime && user.Pos != 0) e = e.Second(user.Pos, 0, $"used in '{user.Signature}'");
            Report(e);
        }
        if (_engine is { Errors: > 0 }) throw new Parser.TooManyErrors();
    }

    /// <summary>Of functions only those that are still called after optimization.</summary>
    private void UndefinedFuncs(Lower lower)
    {
        if (_o.Listing) return;
        foreach (Func f in _order)
        {
            if (!Missing(f)) continue;
            if (AbsentFunctions.Why(f.Name) is { } why) { Report(lower.UndefinedFuncs.TryGetValue(f, out var by) && by.Pos != 0 ? _map.Error(by.Pos, why) : new CompileError("error: " + why)); continue; }
            CompileError e = NeverDefined(f.Pos, f.Signature);
            if (lower.UndefinedFuncs.TryGetValue(f, out var use) && use.Pos != 0 && !use.User.Runtime) e = e.Second(use.Pos, 0, $"used here, in '{use.User.Signature}'");
            if (f.Pos != 0 && Path.GetExtension(_map.At(f.Pos).File).StartsWith(".h", StringComparison.Ordinal))
                e = e.Note("if a library defines it, add the library's sources to the command (FTLC does not link prebuilt libraries)");
            if (_units.Count > 1)
                e = e.Note($"defined by none of the {_units.Count} units linked: {string.Join(", ", _units.Take(4))}{(_units.Count > 4 ? $", and {_units.Count - 4} more" : "")}");
            Report(e);
        }
    }
}
