using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Instruction selection by marking: a folded instruction emits nothing itself; its user emits it as an
/// immediate, an address, a memory operand or a condition.</summary>
public class Folding
{
    protected readonly bool[] _folded;
    protected readonly Function _f;

    public bool IsFolded(Inst i) => i.Id < _folded.Length && _folded[i.Id];

    public static bool Remat(Inst i) => i.Op is Op.Const or Op.FConst or Op.VConst or Op.GlobalAddr or Op.FuncAddr or Op.TlsAddr or Op.LabelAddr or Op.Alloca;

    /// <summary>Nothing folded yet: for the selection of another machine.</summary>
    protected Folding(Function f)
    {
        _f = f;
        f.Renumber();
        f.CountUses();
        int n = 0;
        foreach (Block b in f.Blocks) n += b.Insts.Count;
        _folded = new bool[n];
    }

    public Folding(Function f, bool optimize) : this(f)
    {
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (Remat(i)) _folded[i.Id] = true;
        if (optimize) Mark();
        else
            foreach (Block b in f.Blocks) Conditions(b);
    }

    private void Conditions(Block b)
    {
        // A comparison that only the jump at the end of its block (or a select) uses.
        foreach (Inst i in b.Insts)
        {
            if (i.Op is Op.CondBr or Op.Select && i.A is { Uses: 1 } c && (c.IsCmp || c.IsFCmp) && c.Block == b) _folded[c.Id] = true;
        }
    }

    private void Mark()
    {
        // A vector constant that a deeper loop uses gets a register in front of it (or a slot, which is no worse than its own place).
        foreach (Block b in _f.Blocks)
            if (b.LoopDepth > 0)
                foreach (Inst i in b.Insts)
                {
                    Hoisted(i.A, b);
                    Hoisted(i.B, b);
                    Hoisted(i.C, b);
                }
        void Hoisted(Inst? v, Block at)
        {
            if (v is { Op: Op.VConst } && v.Block.LoopDepth < at.LoopDepth && !Codegen.Easy(v)) _folded[v.Id] = false;
        }
        // Addresses: sums that only loads and stores use.
        var asAddress = new int[_folded.Length];
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op is Op.Load or Op.Store or Op.VMaskLoad or Op.VMaskStore or Op.VGather) asAddress[i.A!.Id]++;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Add && i.Uses > 0 && asAddress[i.Id] == i.Uses && (!i.B!.IsConst || i.B.Imm is >= int.MinValue / 2 and <= int.MaxValue / 2) && !BothSpecial(i))
                    _folded[i.Id] = true;
        // Scaled indexes that only such sums use.
        var asIndex = new int[_folded.Length];
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Add && _folded[i.Id])
                {
                    if (Scaled(i.B!)) asIndex[i.B!.Id]++;
                    else if (Scaled(i.A!)) asIndex[i.A!.Id]++;
                }
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Uses > 0 && asIndex[i.Id] == i.Uses) _folded[i.Id] = true;
        foreach (Block b in _f.Blocks)
        {
            Conditions(b);
            Loads(b);
        }
    }

    private static bool Scaled(Inst i) => i is { Op: Op.Shl, Ty: Ty.I64, B: { IsConst: true, Imm: >= 1 and <= 3 } };

    // An address of two symbols has no encoding.
    private static bool BothSpecial(Inst i) => Remat(i.A!) && Remat(i.B!) && !i.B!.IsConst || i.A!.Op is Op.TlsAddr or Op.FuncAddr or Op.LabelAddr || i.B!.Op is Op.TlsAddr or Op.FuncAddr or Op.LabelAddr;

    /// <summary>Loads used once, by an instruction that takes a memory operand, with nothing written in between.</summary>
    private void Loads(Block b)
    {
        List<Inst> l = b.Insts;
        for (int k = l.Count - 1; k >= 0; k--)
        {
            Inst u = l[k];
            if (_folded[u.Id] && !(u.IsCmp || u.IsFCmp)) continue;
            Inst? x = Candidate(u);
            if (x == null) continue;
            int end = k;
            if (_folded[u.Id])
            {
                // The comparison happens at its user.
                end = l.FindIndex(k + 1, i => i.A == u);
                if (end < 0) continue;
            }
            bool ok = false;
            for (int j = end - 1; j >= 0; j--)
            {
                if (l[j] == x) { ok = true; break; }
                if (l[j].WritesMemory) break;
            }
            if (ok) _folded[x.Id] = true;
        }
    }

    private Inst? Candidate(Inst u)
    {
        bool Can(Inst? x, Ty t) => x is { Op: Op.Load, Uses: 1, Volatile: false } && x.Block == u.Block && x.Ty == t
            && x.Mem == Vec.MemOf(t);
        switch (u.Op)
        {
            case Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor or Op.FAdd or Op.FMul:
                if (Can(u.B, u.Ty)) return u.B;
                if (Can(u.A, u.Ty) && !Remat(u.B!)) { (u.A, u.B) = (u.B, u.A); return u.B; }
                return null;
            case Op.Sub or Op.FSub or Op.FDiv: return Can(u.B, u.Ty) ? u.B : null;
            case >= Op.Eq and <= Op.Uge: return Can(u.B, u.B!.Ty) ? u.B : Can(u.A, u.A!.Ty) && u.B!.IsConst && Fits32(u.B) ? u.A : null;
            case Op.FEq or Op.FNe or Op.FSqrt: return u.Op == Op.FSqrt ? Can(u.A, u.Ty) ? u.A : null : Can(u.B, u.B!.Ty) ? u.B : null;
            case Op.SExt or Op.FExt: return Can(u.A, u.A!.Ty) ? u.A : null;
            case Op.VMul or Op.VAdd or Op.VAnd or Op.VOr or Op.VXor or Op.VMin or Op.VMax or Op.VEq or Op.VSad or Op.VMulWide or Op.VAvg:
                if (Can(u.B, u.B!.Ty)) return u.B;
                // Two operands of a floating-point minimum are not equal.
                if (Can(u.A, u.A!.Ty) && !Remat(u.B) && !(u.Op is Op.VMin or Op.VMax && Vec.IsFloat(u.Mem))) { (u.A, u.B) = (u.B, u.A); return u.B; }
                return null;
            case Op.VSub or Op.VDiv or Op.VMulHi or Op.VMulAdd or Op.VConcat or Op.VAndNot or Op.VX86 when u.C == null && !(u.Op == Op.VX86 && X86Vector.PicksFromRegister(u.Imm)):
                return u.B != null && Can(u.B, u.B.Ty) ? u.B : null;
            case Op.VLt or Op.VLe when Vec.IsFloat(u.Mem): return Can(u.B, u.B!.Ty) ? u.B : null;
            case Op.VFma or Op.VSelect: return Can(u.B, u.B!.Ty) ? u.B : null;
            case Op.VCvt or Op.VSqrt: return Can(u.A, u.A!.Ty) ? u.A : null;
            case Op.VSplat: return u.A!.Op == Op.Load && Can(u.A, u.A.Ty) && u.A.Mem == u.Mem ? u.A : null;
            // Reads as many bytes as the load, or fewer.
            case Op.VWiden:
                return u.A is { Op: Op.Load, Uses: 1, Volatile: false } x && x.Block == u.Block && Vec.Bytes(u.Ty) * Passes.SizeOf(u.Mem) / Passes.SizeOf((Mem)u.Imm) is var need
                    && need <= Passes.SizeOf(x.Mem) ? x : null;
            default: return null;
        }
    }

    public static bool Fits32(Inst c) => c.Imm is >= int.MinValue and <= int.MaxValue;

    /// <summary>The unfolded values that an instruction reads, through what is folded into it.</summary>
    public void VisitUses(Inst i, Action<Inst> visit)
    {
        if (i.A != null) VisitValue(i.A, visit);
        if (i.B != null) VisitValue(i.B, visit);
        if (i.C != null) VisitValue(i.C, visit);
        if (i.Args != null) foreach (Inst a in i.Args) VisitValue(a, visit);
    }

    public void VisitValue(Inst v, Action<Inst> visit)
    {
        if (!IsFolded(v)) { visit(v); return; }
        if (!Remat(v)) VisitUses(v, visit);
    }
}
