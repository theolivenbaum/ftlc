using System.Numerics;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Instruction selection for ARM64 by marking. What can be folded: constants and addresses; a comparison into its jump
/// or select; into a memory access a sum with a constant or an extended, scaled index; into arithmetic a shifted or extended
/// second operand, a product, an inversion; a shift into a mask (ubfx); a truncation whose users read 32 bits anyway.</summary>
public sealed class A64Folding : Folding
{
    public A64Folding(Function f, bool optimize) : base(f)
    {
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                if (Remat(i) && !(optimize && Costly(i))) _folded[i.Id] = true;
        if (optimize) Addresses();
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is Op.CondBr or Op.Select && i.A is { Uses: 1 } c && (c.IsCmp || c.IsFCmp) && c.Block == b) _folded[c.Id] = true;
            }
        if (!optimize) return;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) Operands(i);
        Truncations();
    }

    /// <summary>A constant that takes several instructions and has more than one use, or one in a loop that it is outside of, is
    /// worth a register.</summary>
    private bool Costly(Inst i)
    {
        if (i.Op == Op.Const && (A64Assembler.MovLength(i.Imm, i.Ty == Ty.I64) < 2 || A64.FitsAdd(i.Imm < 0 ? -i.Imm : i.Imm))) return false;
        if (i.Op == Op.FConst && (i.Imm == 0 || A64.Imm8(i.Imm, i.Ty == Ty.F64) >= 0)) return false;
        if (i.Op is Op.Alloca or Op.TlsAddr) return false;
        return i.Uses > 1 || WorthIt(i);
    }

    private HashSet<Inst>? _worth;

    private bool WorthIt(Inst v)
    {
        if (_worth == null)
        {
            _worth = [];
            void Use(Inst? x, Block b) { if (x != null && Remat(x) && x.Block.LoopDepth < b.LoopDepth) _worth.Add(x); }
            foreach (Block b in _f.Blocks)
                foreach (Inst i in b.Insts)
                {
                    if (i.Op == Op.Phi) { for (int k = 0; k < i.Args!.Length; k++) Use(i.Args[k], b.Preds[k]); continue; }
                    Use(i.A, b); Use(i.B, b); Use(i.C, b);
                    // The base of an address with an index: every access through it would make the base again.
                    if (i is { Op: Op.Add, Uses: > 1 } && !i.B!.IsConst) { if (Remat(i.A!)) _worth.Add(i.A!); if (Remat(i.B)) _worth.Add(i.B); }
                    if (i.Args != null) foreach (Inst a in i.Args) Use(a, b);
                }
        }
        return _worth.Contains(v);
    }

    private void Fold(Inst x) => _folded[x.Id] = true;

    // ---- addresses ----

    /// <summary>The logarithm of the bytes an access moves.</summary>
    public static int Size(Mem m) => m switch { Mem.I8 => 0, Mem.I16 => 1, Mem.I32 or Mem.F32 => 2, Mem.V128 => 4, _ => 3 };

    public static bool Fits(long off, int size) => off is >= -256 and < 256 || (off & (1L << size) - 1) == 0 && off >= 0 && off >> size < 4096;

    private void Addresses()
    {
        // For every sum: the accesses it is the address of, whether each can take a constant, and the size of all.
        var uses = new int[_folded.Length];
        var ok = new bool[_folded.Length];
        var size = new sbyte[_folded.Length];
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op is not (Op.Load or Op.Store)) continue;
                Inst p = i.A!;
                if (p.Op != Op.Add) continue;
                int s = Size(i.Mem);
                if (uses[p.Id]++ == 0) { ok[p.Id] = true; size[p.Id] = (sbyte)s; }
                else if (size[p.Id] != s) size[p.Id] = -1;
                if (p.B!.IsConst ? !Fits(i.Imm + p.B.Imm, s) : i.Imm != 0) ok[p.Id] = false;
            }
        var sums = new List<Inst>();
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Op != Op.Add || i.Uses == 0 || uses[i.Id] != i.Uses || !ok[i.Id]) continue;
                if (i.B!.IsConst) { Fold(i); continue; }
                // A symbol as the index has no encoding, and two of them no sense.
                if (IsFolded(i.B) && IsFolded(i.A!)) continue;
                Fold(i);
                sums.Add(i);
            }
        // A shift or an extension that only such sums use goes into all of them.
        Array.Clear(uses);
        foreach (Inst i in sums) if (Index(i).Index is { Op: Op.Shl, B.IsConst: true } x && x.B.Imm == size[i.Id] && x.B.Imm > 0) uses[x.Id]++;
        var extended = new List<Inst>();
        foreach (Inst i in sums)
        {
            Inst x = Index(i).Index;
            if (x.Op == Op.Shl && !IsFolded(x))
            {
                if (uses[x.Id] != x.Uses) continue;
                Fold(x);
                x = x.A!;
            }
            else if (x.Op == Op.Shl) continue;
            if (x.Op is Op.SExt or Op.ZExt && !IsFolded(x)) { uses[x.Id]++; extended.Add(x); }
        }
        foreach (Inst x in extended) if (uses[x.Id] == x.Uses) Fold(x);
    }

    /// <summary>Which part of a folded sum is the index register.</summary>
    public (Inst Base, Inst Index) Index(Inst sum)
    {
        Inst a = sum.A!, b = sum.B!;
        bool swap = Remat(b) && IsFolded(b) || (a.Op is Op.Shl or Op.SExt or Op.ZExt && b.Op is not (Op.Shl or Op.SExt or Op.ZExt) && !(Remat(a) && IsFolded(a)));
        return swap ? (b, a) : (a, b);
    }

    // ---- operands ----

    private bool Free(Inst? x) => x is { Uses: 1 } && !IsFolded(x);

    private static bool ShiftBy(Inst x, Ty t) => x.Op is Op.Shl or Op.Shr or Op.Sar && x.Ty == t && x.B!.IsConst;

    private void Operands(Inst i)
    {
        if (IsFolded(i) && !i.IsCmp || i.Uses == 0 && !i.HasEffect) return;
        switch (i.Op)
        {
            case Op.Add:
                if (i.B!.IsConst) return;
                if (!Sum(i.B, i.Ty) && Sum(i.A!, i.Ty)) (i.A, i.B) = (i.B, i.A);
                return;
            case Op.Sub: if (!i.B!.IsConst) Sum(i.B, i.Ty); return;
            case Op.And:
                // A run of ones from bit 0 after a shift to the right: ubfx.
                if (i.B!.IsConst)
                {
                    if (Free(i.A) && ShiftBy(i.A!, i.Ty) && i.A!.Op != Op.Shl && Field(i, out _, out _)) Fold(i.A);
                    return;
                }
                Logic(i);
                return;
            case Op.Or or Op.Xor: if (!i.B!.IsConst) Logic(i); return;
            case Op.ZExt8 or Op.ZExt16 or Op.SExt8 or Op.SExt16:
                if (Free(i.A) && i.A!.Op is Op.Shr or Op.Sar && i.A.Ty == Ty.I32 && i.A.B!.IsConst && (i.A.B.Imm & 31) + (i.Op is Op.ZExt8 or Op.SExt8 ? 8 : 16) <= 32) Fold(i.A);
                return;
            case >= Op.Eq and <= Op.Uge:
                if (i.B is { IsConst: true, Imm: 0 } && i.Op is Op.Eq or Op.Ne && Free(i.A) && i.A!.Op == Op.And && i.A.Block == i.Block)
                {
                    // tst, or a jump on one bit.
                    Fold(i.A);
                    if (!i.A.B!.IsConst && Free(i.A.B) && ShiftBy(i.A.B, i.A.Ty)) Fold(i.A.B);
                }
                else if (!i.B!.IsConst && Free(i.B) && ShiftBy(i.B, i.B.Ty)) Fold(i.B);
                return;
            case Op.FAdd or Op.FSub: return;            // never fused: the program did not ask for it
        }
    }

    private bool Sum(Inst x, Ty t)
    {
        if (!Free(x)) return false;
        if (ShiftBy(x, t) || x.Op == Op.Mul && x.Ty == t || t == Ty.I64 && x.Op is Op.SExt or Op.ZExt && !IsFolded(x.A!)) { Fold(x); return true; }
        return false;
    }

    private void Logic(Inst i)
    {
        if (!Shifted(i.B!, i.Ty) && Shifted(i.A!, i.Ty)) (i.A, i.B) = (i.B, i.A);
    }

    private bool Shifted(Inst x, Ty t)
    {
        if (!Free(x)) return false;
        if (x.Op == Op.Not && x.Ty == t && !IsFolded(x.A!)) { Fold(x); return true; }
        if (!ShiftBy(x, t)) return false;
        Fold(x);
        return true;
    }

    /// <summary>For <c>(x &gt;&gt; n) &amp; ones</c>: the first bit and the number of bits; within the register.</summary>
    public static bool Field(Inst and, out int first, out int count)
    {
        bool w = and.Ty == Ty.I64;
        ulong m = w ? (ulong)and.B!.Imm : (uint)and.B!.Imm;
        first = (int)and.A!.B!.Imm & (w ? 63 : 31);
        count = BitOperations.TrailingZeroCount(~m);
        return m != 0 && (m & m + 1) == 0 && first + count <= (w ? 64 : 32);
    }

    // ---- truncations ----

    private void Truncations()
    {
        var bad = new bool[_folded.Length];
        static bool Whole(Inst? x) => x is { Op: Op.Trunc };
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
            {
                if (i.Args != null) foreach (Inst a in i.Args) if (Whole(a)) bad[a.Id] = true;
                bool narrow = i.Op switch
                {
                    Op.Store => true,
                    >= Op.Add and <= Op.Ctz or Op.SExt or Op.SExt8 or Op.ZExt8 or Op.SExt16 or Op.ZExt16 or >= Op.Eq and <= Op.Uge or Op.SIToF or Op.UIToF or Op.BitsF
                        or Op.Select or Op.CondBr => true,
                    _ => false,
                };
                if (narrow) continue;
                if (Whole(i.A)) bad[i.A!.Id] = true;
                if (Whole(i.B)) bad[i.B!.Id] = true;
                if (Whole(i.C)) bad[i.C!.Id] = true;
            }
        foreach (Block b in _f.Blocks)
            foreach (Inst i in b.Insts)
                if (i.Op == Op.Trunc && i.Uses > 0 && !bad[i.Id] && !IsFolded(i.A!)) Fold(i);
    }
}
