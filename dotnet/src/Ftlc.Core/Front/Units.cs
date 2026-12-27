using System.Runtime.InteropServices;

namespace Ftlc.Front;

/// <summary>The files of a program: each has its own declarations; the names with external linkage join them.</summary>
public sealed partial class Parser
{
    private bool _joined;

    /// <summary>Every declaration of a name comes to mean its one definition, whatever type the file gives it.</summary>
    private void JoinUnits()
    {
        if (_joined || _unit < 2) return;
        _joined = true;
        var funcs = new Dictionary<string, Func>();
        // A definition for all files counts more than a weak one, and that more than an inline function's body.
        static int Rank(Func f) => !f.HasBody && f.AliasName == null ? 0 : f.Weak ? 2 : f.Inline && !f.Exported ? 1 : 3;
        foreach (Func f in _prog.Funcs)
        {
            if (f.Runtime || f.Static) continue;
            ref Func? d = ref CollectionsMarshal.GetValueRefOrAddDefault(funcs, f.LinkName, out bool had);
            if (had && Rank(f) == 3 && Rank(d!) == 3) throw Twice(f.Pos, f.Signature, d!.Pos);
            if (!had || Rank(f) > Rank(d!)) d = f;
        }
        foreach (Func f in _prog.Funcs)
        {
            // An inline function's file keeps its body: that is what it is there for.
            if (f.Runtime || f.Static || Rank(f) == 1 || !funcs.TryGetValue(f.LinkName, out Func? d) || d == f) continue;
            f.AliasTo = d;
            d.Fallback ??= f.Fallback;
            if (f.Referenced) Refer(d);
        }

        var vars = new Dictionary<string, Var>();
        static int RankV(Var v) => !v.Defined && v.AliasName == null ? 0 : v.Weak ? 1 : 2;
        foreach (Var v in _prog.Globals)
        {
            if (v.Runtime || v.Static || v.IsString || v.Name.StartsWith('.')) continue;
            ref Var? d = ref CollectionsMarshal.GetValueRefOrAddDefault(vars, v.LinkName, out bool had);
            if (had && RankV(v) == 2 && RankV(d!) == 2) throw Twice(v.Pos, v.Name, d!.Pos);
            if (!had || RankV(v) > RankV(d!)) d = v;
        }
        foreach (Var v in _prog.Globals)
        {
            if (v.Runtime || v.Static || v.IsString || !vars.TryGetValue(v.LinkName, out Var? d) || d == v) continue;
            v.AliasTo = d;
            d.Fallback ??= v.Fallback;
            if (v.Used) UseVar(d);
        }
    }

    private Support.CompileError Twice(int pos, string what, int first)
    {
        Support.Place p = _map.At(first);
        return Err(pos, $"multiple definition of '{what}'").Second(first, 0, $"first defined in {p.File}:{p.Line}");
    }
}
