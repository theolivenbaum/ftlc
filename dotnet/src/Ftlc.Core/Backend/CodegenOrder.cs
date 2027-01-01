using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>The order in which the blocks are written.</summary>
public sealed partial class Codegen
{
    private const double Rare = 1.0 / 64;
    private int[] _sequence = [];
    private bool _optimize;

    /// <summary>As they are, but what hardly ever runs goes behind the rest.</summary>
    private void Sequence(bool optimize)
    {
        int n = _f.Blocks.Count, hot = 0;
        if (_sequence.Length < n) _sequence = new int[n + n / 4];
        Span<bool> cold = n <= 256 ? stackalloc bool[n] : new bool[n];
        cold.Clear();
        if (optimize)
            for (int k = 1; k < n; k++)
            {
                Block b = _f.Blocks[k];
                bool all = b.Preds.Count > 0;
                foreach (Block p in b.Preds) if (p.Order < k && !cold[p.Order] && b.Freq > p.Freq * Rare) { all = false; break; }
                cold[k] = all;
            }
        for (int k = 0; k < n; k++) if (!cold[k]) _sequence[hot++] = k;
        for (int k = 0; k < n; k++) if (cold[k]) _sequence[hot++] = k;
    }

    /// <summary>Whether a jump back is to a block that only tests something, such as the head of a loop: the test is made in place
    /// of the jump then.</summary>
    private bool Repeats(Block b, Block to, Block? next)
    {
        if (_optimize && to != b && to.Term.Op == Op.IndirectBr && _dbg == null && to.Insts.TrueForAll(i => i.Op == Op.Phi || i.IsTerm)) return true;
        if (!_optimize || to == next || to == b || to.Order > b.Order || to.Term.Op != Op.CondBr || _dbg != null && _before != null || _before != null && _before[to.Order] != _before[b.Order]) return false;
        int n = 0;
        foreach (Inst i in to.Insts)
        {
            if (i.IsTerm || i.Op == Op.Phi || _fold.IsFolded(i) || i.Uses == 0 && !i.HasEffect) continue;
            if (i.Op is not (Op.Load or Op.Add or Op.Sub or Op.And or Op.Or or Op.Shl or Op.Shr or Op.ZExt or Op.SExt or Op.ZExt8 or Op.ZExt16 or Op.Trunc or Op.Const) || i.Volatile || i.IsVec || ++n > 3) return false;
        }
        return true;
    }

    private void Repeat(Block b, Block? next)
    {
        EnterHomes(b.Order);
        foreach (Inst i in b.Insts)
        {
            if (_ra.Homes.Count > 0) MoveHomes(i.Num);
            if (i.IsTerm) Terminator(b, i, next);
            else if (!_fold.IsFolded(i) && i.Op != Op.Phi && (i.Uses > 0 || i.HasEffect)) Emit(i);
        }
    }
}
