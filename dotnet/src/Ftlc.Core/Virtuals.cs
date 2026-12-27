using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc;

/// <summary>Tables of virtual functions in a program that is known as a whole: what is in a slot counts once something calls
/// through that slot.</summary>
internal sealed class Virtuals(Front.Program program, bool all, Action<Func> reach)
{
    private readonly List<(Func Key, Func Fn)> _waiting = [];
    private readonly Dictionary<Func, List<Func>> _targets = [];
    private int _opened;

    /// <summary>A slot of a table that the program uses.</summary>
    public void Slot(in Reloc r)
    {
        if (all || program.Slots.Contains(r.Slot!)) Open(r.Slot!, r.Fn!);
        else _waiting.Add((r.Slot!, r.Fn!));
    }

    private void Open(Func key, Func f)
    {
        (System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_targets, key, out _) ??= []).Add(f.Resolved);
        reach(f);
    }

    /// <summary>After more was parsed: slots that are called now.</summary>
    public void Follow()
    {
        if (program.Slots.Count == _opened) return;
        _opened = program.Slots.Count;
        for (int k = 0; k < _waiting.Count; k++)
        {
            var (key, f) = _waiting[k];
            if (!program.Slots.Contains(key)) continue;
            _waiting.RemoveAt(k--);
            Open(key, f);
        }
    }

    /// <summary>Everything is known: empties the slots that nothing calls, and calls directly where there is one function to call.</summary>
    public void Decide(List<Function> functions, IEnumerable<Var> vars, bool direct)
    {
        foreach (Var v in vars) if (v.Relocs.Count > 0) v.Relocs.RemoveAll(r => r.Slot != null && !all && !program.Slots.Contains(r.Slot));
        foreach (Function f in functions)
        {
            if (f.Virtual == null) continue;
            for (int k = 0; k < f.Virtual.Count; k++)
            {
                var (call, key, _) = f.Virtual[k];
                List<Func> to = [.. _targets.GetValueOrDefault(key, []).Where(t => t.Name != "__ftl_pure_virtual").Distinct()];
                f.Virtual[k] = (call, key, to);
                if (direct && to.Count == 1) (call.Fn, call.A) = (to[0], null);
            }
        }
    }
}
