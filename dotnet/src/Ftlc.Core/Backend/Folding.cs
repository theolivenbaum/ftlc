using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Instruction selection by marking: a folded instruction emits nothing itself; its user emits it as an
/// immediate, an address, a memory operand or a condition.</summary>
public class Folding
{
    protected readonly bool[] _folded;
    protected readonly Function _f;

    public void InPlace(Inst i) => _folded[i.Id] = true;

    public bool IsFolded(Inst i) => i.Id < _folded.Length && _folded[i.Id];

    public static bool Remat(Inst i) => i.Op is Op.Const or Op.FConst or Op.VConst or Op.GlobalAddr or Op.FuncAddr or Op.TlsAddr or Op.LabelAddr or Op.Alloca;

    /// <summary>Some narrow values are read as wide ones: their upper halves are zero in memory too.</summary>
    public bool Extends;

    /// <summary>The value that an instruction shares its place with: a truncation, or an extension of what has zeros above already.</summary>
    public Inst Value(Inst i)
    {
        while (i.Op is Op.Trunc or Op.ZExt && IsFolded(i)) i = i.A!;
        return i;
    }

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
        // A vector constant, or one that no instruction takes, that a deeper loop uses gets a register in front of it (or a slot, which is no worse than its own place).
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
            if (v != null && v.Block.LoopDepth < at.LoopDepth && (v.Op == Op.VConst ? !Codegen.Easy(v) : v is { Op: Op.Const, Ty: Ty.I64 } && !Fits32(v))) _folded[v.Id] = false;
        }
        // Addresses: sums that only loads and stores use.
        var asAddress = new int[_folded.Length];
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op is Op.Load or Op.Store or Op.VMaskLoad or Op.VMaskStore) asAddress[i.A!.Id]++;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Add && i.Uses > 0 && asAddress[i.Id] == i.Uses && (!i.B!.IsConst || i.B.Imm is >= int.MinValue / 2 and <= int.MaxValue / 2) && (!BothSpecial(i) || Threads(i)))
                    _folded[i.Id] = true;
        // Scaled indexes that only such sums use.
        var asIndex = new int[_folded.Length];
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Add && (_folded[i.Id] || Sum(i)))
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
            Tests(b);
            Updates(b);
            Loads(b);
        }
        Aliases();
    }

    /// <summary>x &amp; y compared with zero, and the operands of the instructions that do two things: ~x &amp; y, x &amp; -x, x &amp; x - 1.</summary>
    private void Tests(Block b)
    {
        foreach (Inst i in b.Insts)
        {
            if (i.IsCmp && i.B is { IsConst: true, Imm: 0 } && i.A is { Op: Op.And, Uses: 1 } t && !_folded[t.Id] && t.Block == b && (!_folded[t.B!.Id] || Remat(t.B))) _folded[t.Id] = true;
            if (i.Op != Op.And || _folded[i.Id]) continue;
            if (Not(i.A!) && !i.B!.IsConst) (i.A, i.B) = (i.B, i.A);
            Inst x = i.A!, y = i.B!;
            if (Low(x, y)) (i.A, i.B) = (y, x);
            else if (!Low(y, x) && !Not(y)) continue;
            _folded[i.B!.Id] = true;
        }
        static bool Not(Inst y) => y is { Op: Op.Not, Uses: 1 };
        static bool Low(Inst y, Inst x) => y.Uses == 1 && y.A == x && (y.Op == Op.Neg || y is { Op: Op.Add, B: { IsConst: true, Imm: -1 } });
    }

    /// <summary>Loads, changes and stores of one place: one instruction with the operand in memory.</summary>
    private void Updates(Block b)
    {
        List<Inst> l = b.Insts;
        for (int k = 0; k < l.Count; k++)
        {
            if (l[k] is not { Op: Op.Store, Volatile: false, Mem: <= Mem.I64, B: { Uses: 1 } v } s || v.Block != b || _folded[v.Id]) continue;
            bool Same(Inst? x) => x is { Op: Op.Load, Volatile: false, Uses: 1 } && x.Block == b && x.A == s.A && x.Imm == s.Imm && x.Mem == s.Mem && !_folded[x.Id];
            Inst x;
            if (v.Op is Op.Add or Op.And or Op.Or or Op.Xor && Same(v.B) && !Same(v.A)) (v.A, v.B) = (v.B, v.A);
            if (v.Op is Op.Add or Op.Sub or Op.And or Op.Or or Op.Xor && Same(v.A) && (!v.B!.IsConst || Fits32(v.B))) x = v.A!;
            else if (v.Op is Op.Neg or Op.Not && Same(v.A)) x = v.A!;
            else if (v.Op == Op.Shl && Same(v.A) && v.B!.IsConst && s.Mem >= Mem.I32) x = v.A!;
            else continue;
            if (v.Op is Op.And or Op.Add && _folded[v.B!.Id] && !Remat(v.B)) continue;
            int j = k - 1;
            while (j >= 0 && l[j] != x && !l[j].WritesMemory) j--;
            if (j >= 0 && l[j] == x) _folded[v.Id] = _folded[x.Id] = true;
        }
    }

    /// <summary>Truncations, and extensions of values whose instruction clears the upper half, take no code.</summary>
    private void Aliases()
    {
        bool[]? dirty = null;
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (_folded[i.Id] || i.Uses == 0 || i.Op is not (Op.Trunc or Op.ZExt) || _folded[i.A!.Id] && Value(i.A) == i.A) continue;
                if (i.Op == Op.ZExt) { if (Dirty(i.A!)) continue; Extends = true; }
                _folded[i.Id] = true;
            }

        Inst Under(Inst x) { while (x.Op == Op.Copy) x = Value(x.A!); return x; }

        bool Dirty(Inst x)
        {
            while (x.Op == Op.Copy) x = Value(x.A!);
            if (x.Op != Op.Phi) return x.Op is Op.Arg or Op.Call or Op.Syscall or Op.AsmOp or Op.Trunc;
            if (dirty == null)
            {
                dirty = new bool[_folded.Length];
                for (bool again = true; again;)
                {
                    again = false;
                    foreach (Block b in _f.Blocks)
                        foreach (Inst p in b.Insts)
                        {
                            if (p.Op != Op.Phi) break;
                            if (p.Ty != Ty.I32 || dirty[p.Id]) continue;
                            foreach (Inst a in p.Args!) if (Under(a) is { Op: Op.Phi } q ? dirty[q.Id] : Dirty(a)) { again = dirty[p.Id] = true; break; }
                        }
                }
            }
            return dirty[x.Id];
        }
    }

    /// <summary>Whether x + (y &lt;&lt; n) can be one instruction that is not an address.</summary>
    private static bool Sum(Inst i) => i.Uses > 0 && !(Scaled(i.A!) && Remat(i.B!) && !Fits32(i.B!)) && !BothSpecial(i) && !(i.Ty == Ty.I32 && (Remat(i.A!) || Remat(i.B!)));

    private bool HasScaled(Inst i) => i.Op == Op.Add && (_folded[i.A!.Id] && Scaled(i.A!) || _folded[i.B!.Id] && Scaled(i.B!));

    private static bool Scaled(Inst i) => i is { Op: Op.Shl, B: { IsConst: true, Imm: >= 1 and <= 3 } };

    // An address of two symbols has no encoding.
    // A place in an array of the thread: the segment has its address.
    private static bool Threads(Inst i) => Target.Current.Os == Os.Linux && (i.A!.Op == Op.TlsAddr && !Remat(i.B!) || i.B!.Op == Op.TlsAddr && !Remat(i.A!));

    private static bool BothSpecial(Inst i) => Remat(i.A!) && Remat(i.B!) && !i.B!.IsConst || i.A!.Op is Op.TlsAddr or Op.FuncAddr or Op.LabelAddr || i.B!.Op is Op.TlsAddr or Op.FuncAddr or Op.LabelAddr;

    /// <summary>Loads used once, by an instruction that takes a memory operand, with nothing written in between.</summary>
    private void Loads(Block b)
    {
        List<Inst> l = b.Insts;
        for (int k = l.Count - 1; k >= 0; k--)
        {
            Inst u = l[k];
            if (_folded[u.Id] && !(u.IsCmp || u.IsFCmp || u.Op == Op.And)) continue;
            Inst? x = u.Op == Op.And && _folded[u.Id] ? null : Candidate(u);
            if (x == null && u.Op != Op.And) continue;
            // A comparison happens at its user, and the test that is its operand too.
            int end = k;
            for (Inst v = u; end < l.Count && _folded[v.Id]; v = l[end])
            {
                do end++; while (end < l.Count && l[end].A != v);
                if (end == l.Count) break;
                if (v.Op == Op.And) x = l[end].IsCmp ? Tested(v, l[end].Op is Op.Eq or Op.Ne) : null;
            }
            if (end == l.Count || x == null) continue;
            bool ok = false;
            for (int j = end - 1; j >= 0; j--)
            {
                if (l[j] == x) { ok = true; break; }
                if (l[j].WritesMemory) break;
            }
            if (ok) _folded[x.Id] = true;
        }
    }

    /// <summary>The operand of a test that can stay in memory: of a narrow one the low byte is looked at.</summary>
    private static Inst? Tested(Inst t, bool equal)
    {
        static bool Can(Inst? x, Inst t) => x is { Op: Op.Load, Uses: 1, Volatile: false } && x.Block == t.Block;
        if (t.B!.IsConst) return Can(t.A, t) && (t.A!.Mem == Vec.MemOf(t.Ty) ? Fits32(t.B) : Narrow(t.A) && equal && t.B.Imm is >= 0 and <= 255) ? t.A : null;
        return Can(t.A, t) && t.A!.Mem == Vec.MemOf(t.Ty) ? t.A : Can(t.B, t) && t.B.Mem == Vec.MemOf(t.Ty) ? t.B : null;
    }

    public static bool Narrow(Inst x) => x is { Op: Op.Load, Mem: Mem.I8 or Mem.I16, Ty: Ty.I32 or Ty.I64 };

    /// <summary>Whether a comparison of a byte or two in memory says the same as that of the extended value.</summary>
    private static bool Narrow(Inst u, Inst a, Inst b)
    {
        if (!Narrow(a) || a is not { Uses: 1, Volatile: false } || a.Block != u.Block) return false;
        if (b.IsConst) return a.Signed ? b.Imm is >= -128 and <= 127 : b.Imm is >= 0 && b.Imm <= (a.Mem == Mem.I8 ? 255 : 127);
        return b.Op == Op.Load && b != a && b.Mem == a.Mem && b.Signed == a.Signed;
    }

    private Inst? Candidate(Inst u)
    {
        bool Can(Inst? x, Ty t) => x is { Op: Op.Load, Uses: 1, Volatile: false } && x.Block == u.Block && x.Ty == t
            && x.Mem == Vec.MemOf(t);
        switch (u.Op)
        {
            case Op.Add when HasScaled(u): return null;
            case Op.Add or Op.Mul or Op.And or Op.Or or Op.Xor or Op.FAdd or Op.FMul:
                if (Can(u.B, u.Ty)) return u.B;
                if (Can(u.A, u.Ty) && !_folded[u.B!.Id]) { (u.A, u.B) = (u.B, u.A); return u.B; }
                return null;
            case Op.Sub or Op.FSub or Op.FDiv: return Can(u.B, u.Ty) ? u.B : null;
            case Op.CondBr: return Narrow(u.A!) && u.A is { Uses: 1, Volatile: false } && u.A.Block == u.Block || Can(u.A, u.A!.Ty) ? u.A : null;
            case >= Op.Eq and <= Op.Uge when Narrow(u, u.A!, u.B!): return u.A;
            case >= Op.Eq and <= Op.Uge when Narrow(u, u.B!, u.A!):
                (u.A, u.B, u.Op) = (u.B, u.A, Simplify.Mirror(u.Op));
                return u.A;
            case >= Op.Eq and <= Op.Uge when Can(u.A, u.A!.Ty) && !Can(u.B, u.B!.Ty) && !_folded[u.B!.Id] && Value(u.B) == u.B:
                (u.A, u.B, u.Op) = (u.B, u.A, Simplify.Mirror(u.Op));
                return u.B;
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
