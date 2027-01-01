using Ftlc.IR;

namespace Ftlc.Backend;

public sealed partial class Codegen
{
    private Inst?[] _tails = [];        // by block: a call that is a jump
}

/// <summary>Calls whose result the function returns at once are jumps, once its own frame is gone.</summary>
public static class TailJumps
{
    /// <summary>Finds them, by block. Not possible if the callee could still see something of this frame, or gets arguments on
    /// the stack (<paramref name="stack"/>: how many bytes).</summary>
    public static void Find(Function f, Folding fold, bool optimize, Func<Inst[], int> stack, ref Inst?[] tails)
    {
        int n = f.Blocks.Count;
        if (tails.Length < n) tails = new Inst?[n + n / 4];
        Array.Clear(tails, 0, n);
        if (!optimize || f.NoPromote || f.HasLabels) return;
        bool any = false;
        foreach (Block b in f.Blocks)
            if (b.Term.Op is Op.Ret or Op.Br && Last(b, fold, stack) is { } c) { tails[b.Order] = c; any = true; }
        if (any && Seen(f)) Array.Clear(tails, 0, n);
    }

    private static Inst? Last(Block b, Folding fold, Func<Inst[], int> stack)
    {
        Inst t = b.Term, call;
        int k = b.Insts.Count - 2;
        while (k >= 0 && (fold.IsFolded(b.Insts[k]) || b.Insts[k].Uses == 0 && !b.Insts[k].HasEffect)) k--;
        if (k < 0 || (call = b.Insts[k]).Op != Op.Call || call.Volatile) return null;
        if (call.Fn is { } g && (g.Asm is { Inline: true } || g.Name.Contains("setjmp") || g.Name == "vfork")) return null;
        for (int a = 0; a < call.Args!.Length; a++) if (call.Args[a].IsVec) return null;
        if (stack(call.Args) != 0) return null;
        if (t.Op == Op.Ret) return t.A == null || t.A == call ? call : null;
        // Or a block that only returns what it is told.
        Block to = t.Targets![0];
        if (to.Term.Op != Op.Ret) return null;
        if (to.Term.A == null) return to.Insts.Count == 1 ? call : null;
        return to.Insts.Count == 2 && to.Insts[0] is { Op: Op.Phi } p && to.Term.A == p && p.Args![to.Preds.IndexOf(b)] == call ? call : null;
    }

    /// <summary>Whether the address of a local, or of the frame, gets anywhere but into loads and stores.</summary>
    private static bool Seen(Function f)
    {
        static bool Local(Inst? i)
        {
            while (i is { Op: Op.Add or Op.Sub or Op.Copy }) { if (i.B is { Op: not Op.Const } && Local(i.B)) return true; i = i.A; }
            return i is { Op: Op.Alloca };
        }
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                switch (i.Op)
                {
                    case Op.Add or Op.Sub or Op.Copy: continue;        // (looked at where they are used)
                    case Op.Load or Op.MemZero: continue;
                    case Op.Store: if (Local(i.B) || Local(i.C)) return true; continue;
                    case Op.MemCopy: if (Local(i.C)) return true; continue;
                    case Op.AsmOp when (int)(i.Imm & 255) is Front.AsmKind.FrameAddr or Front.AsmKind.ReturnAddr: return true;
                }
                if (Local(i.A) || Local(i.B) || Local(i.C)) return true;
                if (i.Args != null) foreach (Inst a in i.Args) if (Local(a)) return true;
            }
        return false;
    }
}
