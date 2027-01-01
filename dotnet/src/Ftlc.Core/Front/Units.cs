using System.Runtime.InteropServices;

namespace Ftlc.Front;

/// <summary>The files of a program: each has its own declarations; the names with external linkage join them.</summary>
public sealed partial class Parser
{
    private bool _joined;
    private readonly List<(int Pos, Support.CompileError E)> _twice = [];

    /// <summary>Every declaration of a name comes to mean its one definition, whatever type the file gives it.</summary>
    private void JoinUnits()
    {
        if (_joined || _unit < 2) return;
        _joined = true;
        var funcs = new Dictionary<string, Func>();
        // A definition for all files counts more than a weak one, and that more than an inline function's body.
        static int Rank(Func f) => !f.HasBody && f.AliasName == null ? 0 : f.Weak ? 2 : f.GnuOnly || f.Inline && !f.Exported ? 1 : 3;
        foreach (Func f in _prog.Funcs)
        {
            if (f.Runtime || f.Static || f.X != null) continue;
            ref Func? d = ref CollectionsMarshal.GetValueRefOrAddDefault(funcs, f.LinkName, out bool had);
            if (had && Rank(f) == 3 && Rank(d!) == 3) { Twice(f.Pos, f.Signature, d!.Pos); continue; }
            if (!had || Rank(f) > Rank(d!)) d = f;
        }
        foreach (Func f in _prog.Funcs)
        {
            // An inline function's file keeps its body: that is what it is there for.
            if (f.Runtime || f.Static || f.X != null || Rank(f) == 1 || !funcs.TryGetValue(f.LinkName, out Func? d) || d == f) continue;
            f.AliasTo = d;
            d.Fallback ??= f.Fallback;
            if (f.Referenced) Refer(d);
        }

        var vars = new Dictionary<string, Var>();
        static int RankV(Var v) => !v.Defined && v.AliasName == null ? 0 : v.Common && v.Data == null ? 1 : v.Weak ? 2 : 3;
        foreach (Var v in _prog.Globals)
        {
            if (v.Runtime || v.Static || v.IsString || v.X != null || v.Name.StartsWith('.')) continue;
            ref Var? d = ref CollectionsMarshal.GetValueRefOrAddDefault(vars, v.LinkName, out bool had);
            if (had && RankV(v) == 3 && RankV(d!) == 3) { Twice(v.Pos, v.Name, d!.Pos); continue; }
            if (!had || RankV(v) > RankV(d!) || (RankV(v) == 1 && RankV(d!) == 1 && v.Ty.Size > d!.Ty.Size)) d = v;
        }
        foreach (Var v in _prog.Globals)
        {
            if (v.Runtime || v.Static || v.IsString || v.X != null || !vars.TryGetValue(v.LinkName, out Var? d) || d == v) continue;
            v.AliasTo = d;
            d.Fallback ??= v.Fallback;
            if (v.Used) UseVar(d);
        }
        foreach (var (_, e) in _twice.OrderBy(t => t.Pos)) Engine!.Error(e.Diagnostic);
    }

    private void Twice(int pos, string what, int first)
    {
        Support.Place p = _map.At(first);
        Support.CompileError e = Err(pos, $"multiple definition of '{what}'").Second(first, 0, $"first defined in {p.File}:{p.Line}");
        if (!Recovers) throw e;
        _twice.Add((pos, e));
    }
}
