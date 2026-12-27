namespace Ftlc.IR;

/// <summary>Numbers that are put together from bytes in memory, or taken apart into them: one load or store, with the bytes
/// reversed if need be.</summary>
public static class Bytes
{
    public static bool Run(Function f)
    {
        int narrow = 0;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (i.Op is Op.Load or Op.Store && i.Mem is Mem.I8 or Mem.I16) narrow++;
        if (narrow < 2) return false;
        f.CountUses();
        bool any = false;
        foreach (Block b in f.Blocks) any |= Loads(b) | Stores(b);
        if (any) f.ResolveAll();
        return any;
    }

    private record struct Leaf(Inst Load, int Shift);

    private static bool Loads(Block b)
    {
        List<Leaf>? leaves = null;
        bool any = false;
        for (int k = b.Insts.Count - 1; k > 2; k--)
        {
            Inst i = b.Insts[k];
            if (i.Op is not (Op.Or or Op.Add or Op.Xor) || i.Fwd != null || i.Ty is not (Ty.I32 or Ty.I64)) continue;
            (leaves ??= []).Clear();
            if (!Collect(i, 0, b, leaves, i.Ty, true) || leaves.Count < 2) continue;
            leaves.Sort((x, y) => x.Shift.CompareTo(y.Shift));
            Inst first = leaves[0].Load;
            // All adjacent, from one end or the other.
            int bits = 0;
            bool little = true, big = true;
            long lo = first.Imm, hi = first.Imm + Passes.SizeOf(first.Mem);
            foreach (var (l, shift) in leaves)
            {
                int size = Passes.SizeOf(l.Mem);
                if (l.A != first.A || shift != bits) { little = big = false; break; }
                little &= l.Imm == first.Imm + bits / 8;
                big &= size == 1 && l.Imm == first.Imm - bits / 8;
                bits += size * 8;
                lo = Math.Min(lo, l.Imm);
                hi = Math.Max(hi, l.Imm + size);
            }
            if (!(little || big) || bits is not (16 or 32 or 64) || bits == 64 && i.Ty == Ty.I32) continue;
            // Nothing is written between the first and the last of them.
            int from = k, to = 0;
            foreach (var (l, _) in leaves) { int at = b.Insts.IndexOf(l); from = Math.Min(from, at); to = Math.Max(to, at); }
            bool clear = true;
            for (int n = from; n < to; n++) clear &= !b.Insts[n].WritesMemory;
            if (!clear) continue;
            Ty t = bits == 64 ? Ty.I64 : Ty.I32;
            var made = new List<Inst>();
            Inst New(Inst x) { x.Block = b; made.Add(x); return x; }
            Inst v = New(new Inst(Op.Load, t) { A = first.A, Imm = lo, Mem = bits switch { 16 => Mem.I16, 32 => Mem.I32, _ => Mem.I64 } });
            b.Insts.Insert(to, v);
            made.Clear();
            if (big)
            {
                v = New(new Inst(Op.Bswap, t) { A = v });
                if (bits == 16) v = New(new Inst(Op.Shr, t) { A = v, B = New(new Inst(Op.Const, Ty.I32) { Imm = 16 }) });
            }
            if (t != i.Ty) v = New(new Inst(Op.ZExt, Ty.I64) { A = v });
            b.Insts.InsertRange(b.Insts.IndexOf(i), made);
            i.Fwd = v;
            b.Insts.Remove(i);
            any = true;
        }
        return any;
    }

    private static bool Collect(Inst v, int shift, Block b, List<Leaf> to, Ty t, bool root = false)
    {
        if (to.Count > 8 || shift >= (t == Ty.I64 ? 64 : 32) || !root && (v.Uses != 1 || v.Block != b)) return false;
        switch (v.Op)
        {
            case Op.Or or Op.Add or Op.Xor: return Collect(v.A!, shift, b, to, t) && Collect(v.B!, shift, b, to, t);
            case Op.Shl when v.B!.IsConst && v.B.Imm is > 0 and < 64 && !(v.Ty == Ty.I32 && t == Ty.I64): return Collect(v.A!, shift + (int)v.B.Imm, b, to, t);
            case Op.ZExt:
            {
                int from = to.Count;
                if (!Collect(v.A!, shift, b, to, t)) return false;
                // (What a 32-bit shift pushed out is gone.)
                for (int k = from; k < to.Count; k++) if (to[k].Shift - shift + 8 * Passes.SizeOf(to[k].Load.Mem) > 32) return false;
                return true;
            }
            case Op.Load when !v.Volatile && !v.Signed | v.Mem == Mem.I32 && v.Mem is Mem.I8 or Mem.I16 or Mem.I32 && v.Ty == Ty.I32: to.Add(new(v, shift)); return true;
            default: return false;
        }
    }

    private static (Inst V, int Shift) Part(Inst v)
    {
        int s = 0;
        while (true)
        {
            if (v.Op is Op.Trunc or Op.ZExt8 or Op.ZExt16 or Op.SExt8 or Op.SExt16 && s == 0) v = v.A!;
            else if (v.Op is Op.Shr or Op.Sar && v.B!.IsConst && s == 0 && v.B.Imm % 8 == 0 && v.B.Imm is > 0 and < 64) { s = (int)v.B.Imm; v = v.A!; }
            else return (v, s);
        }
    }

    private static bool Stores(Block b)
    {
        bool any = false;
        List<Inst> l = b.Insts;
        Span<int> at = stackalloc int[8];
        for (int k = l.Count - 1; k > 0; k--)
        {
            if (!Narrow(l[k])) continue;
            // The run of byte stores that ends here, with nothing else that touches memory in between.
            int n = 0;
            for (int j = k; j >= 0 && n < 8; j--)
            {
                if (Narrow(l[j]) && l[j].A == l[k].A) at[n++] = j;
                else if (l[j].Op == Op.Load || l[j].WritesMemory || l[j].Op == Op.Trap) break;
            }
            foreach (int size in (ReadOnlySpan<int>)[8, 4, 2])
            {
                if (n < size) continue;
                long lo = long.MaxValue;
                for (int j = 0; j < size; j++) lo = Math.Min(lo, l[at[j]].Imm);
                Inst? whole = null;
                bool little = true, big = true;
                uint seen = 0;
                for (int j = 0; j < size && (little || big); j++)
                {
                    Inst s = l[at[j]];
                    long off = s.Imm - lo;
                    if (off >= size || (seen >> (int)off & 1) != 0) { little = big = false; break; }
                    seen |= 1u << (int)off;
                    var (v, shift) = Part(s.B!);
                    if (whole != null && v != whole) { little = big = false; break; }
                    whole = v;
                    little &= shift == 8 * off;
                    big &= shift == 8 * (size - 1 - off);
                }
                if (!little && !big || whole!.IsConst || whole.Ty is not (Ty.I32 or Ty.I64) || size == 8 && whole.Ty == Ty.I32) continue;
                Inst last = l[k];
                var made = new List<Inst>();
                Inst x = whole;
                if (whole.Ty == Ty.I64 && size < 8) made.Add(x = new Inst(Op.Trunc, Ty.I32) { A = x });
                if (big)
                {
                    made.Add(x = new Inst(Op.Bswap, x.Ty) { A = x });
                    if (size == 2)
                    {
                        var c = new Inst(Op.Const, Ty.I32) { Imm = 16 };
                        made.Add(c);
                        made.Add(x = new Inst(Op.Shr, Ty.I32) { A = x, B = c });
                    }
                }
                made.Add(new Inst(Op.Store, Ty.None) { A = last.A, B = x, Imm = lo, Mem = size switch { 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 } });
                foreach (Inst m in made) m.Block = b;
                for (int j = 0; j < size; j++) l[at[j]].Mark = true;
                for (int j = 0; j < size; j++) l.RemoveAt(at[j]);
                l.InsertRange(k - size + 1, made);
                k = k - size + 1;
                any = true;
                break;
            }
        }
        return any;
        static bool Narrow(Inst i) => i is { Op: Op.Store, Mem: Mem.I8, Volatile: false };
    }
}
