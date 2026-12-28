using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>GNU vectors of 16 bytes and more in registers, as many at a time as a register holds. False, and nothing done: the
/// operation goes element by element.</summary>
public sealed partial class Lower
{
    private static Mem LaneOf(CType el) => el.Kind switch
    {
        TypeKind.Float => Mem.F32, TypeKind.Double => Mem.F64, _ => el.Size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 },
    };

    private static bool InRegisters(CType t) => Ftlc.Target.Current.VectorBytes >= 16 && t.Size >= 16
        && t.Base! is { Size: <= 8, Bits: 0, IsHalf: false } el && (el.IsInteger || el.Kind is TypeKind.Float or TypeKind.Double);

    /// <summary>The pieces of an object: 32 bytes at a time where registers have them, then 16.</summary>
    private static void Registers(long size, Action<long, Ty> one)
    {
        long off = 0;
        if (Ftlc.Target.Current.VectorBytes >= 32) for (; off + 32 <= size; off += 32) one(off, Ty.V256);
        for (; off < size; off += 16) one(off, Ty.V128);
    }

    private Inst LoadPart(Inst p, long off, Ty t) => _b.Add(new Inst(Op.Load, t) { A = p, Imm = off, Mem = Vec.MemOf(t) });
    private void StorePart(Inst p, long off, Inst v) => _b.Add(new Inst(Op.Store, Ty.None) { A = p, B = v, Imm = off, Mem = Vec.MemOf(v.Ty) });
    private Inst Constant(Ty t, Mem lane, long v) => _b.Add(Vec.Const(t, VecBits.Splat(lane, v)));

    private bool BinaryInRegisters(Expr e, Inst a, Inst b, Inst to)
    {
        CType x = e.A!.Ty.Unq, el = x.Base!;
        if (!InRegisters(x)) return false;
        Mem lane = LaneOf(el);
        bool fl = Vec.IsFloat(lane), swap = e.Kind is ExprKind.Gt or ExprKind.Ge, signed = !el.IsUnsigned;
        Op op = e.Kind switch
        {
            ExprKind.BitAnd => Op.VAnd, ExprKind.BitOr => Op.VOr, ExprKind.BitXor => Op.VXor, ExprKind.Add => Op.VAdd, ExprKind.Sub => Op.VSub,
            ExprKind.Mul when lane != Mem.I8 => Op.VMul, ExprKind.Div when fl => Op.VDiv, ExprKind.Eq => Op.VEq, ExprKind.Ne => Op.VNe,
            ExprKind.Lt or ExprKind.Gt => Op.VLt, ExprKind.Le or ExprKind.Ge => Op.VLe,
            ExprKind.Shl => Op.VShl, ExprKind.Shr => signed ? Op.VSar : Op.VShr, _ => Op.VX86,
        };
        if (op == Op.VX86) return false;
        Inst? count = null;
        if (op is Op.VShl or Op.VShr or Op.VSar)
        {
            // By one number, which was made a vector for this, or by a number for each lane.
            if (b.Op == Op.Alloca && _splats.TryGetValue(b, out Inst? n) && lane != Mem.I8 && !(op == Op.VSar && lane == Mem.I64)) count = n.Ty == Ty.I32 ? n : Emit(Op.Trunc, Ty.I32, n);
            else if (Ftlc.Target.Current.LaneShifts && e.B!.Ty.Base!.Size == el.Size && (lane == Mem.I32 || lane == Mem.I64 && op != Op.VSar))
                op = op == Op.VShl ? Op.VShlV : op == Op.VShr ? Op.VShrV : Op.VSarV;
            else return false;
        }
        Registers(x.Size, (off, t) =>
        {
            Inst p = LoadPart(a, off, t), q = count ?? LoadPart(b, off, t);
            Inst r = EmitVec(op, t, lane, swap ? q : p, swap ? p : q);
            r.Signed = signed && !fl;
            StorePart(to, off, r);
        });
        return true;
    }

    private bool UnaryInRegisters(ExprKind k, CType x, Inst a, Inst to)
    {
        if (!InRegisters(x)) return false;
        Mem lane = LaneOf(x.Base!);
        Registers(x.Size, (off, t) =>
        {
            Inst p = LoadPart(a, off, t);
            StorePart(to, off, k == ExprKind.BitNot ? EmitVec(Op.VXor, t, Mem.I64, p, Constant(t, Mem.I64, -1))
                : Vec.IsFloat(lane) ? EmitVec(Op.VXor, t, lane, p, Constant(t, lane, lane == Mem.F32 ? 0x80000000 : long.MinValue))
                : EmitVec(Op.VSub, t, lane, Constant(t, Mem.I64, 0), p));
        });
        return true;
    }

    private readonly Dictionary<Inst, Inst> _splats = [];

    private bool SplatInRegisters(CType x, Inst a, Inst to)
    {
        if (!InRegisters(x)) return false;
        _splats[to] = a;
        Registers(x.Size, (off, t) => StorePart(to, off, EmitVec(Op.VSplat, t, LaneOf(x.Base!), a)));
        return true;
    }

    private bool SelectInRegisters(Expr e, Inst mask, Inst b, Inst c, Inst to)
    {
        CType x = e.Ty.Unq, m = e.Args[0].Ty.Unq;
        if (!InRegisters(x) || !InRegisters(m) || m.Size != x.Size || m.Base!.IsFloat) return false;
        bool known = e.Args[0].Kind is >= ExprKind.Eq and <= ExprKind.Ge;       // lanes of 0 and -1
        Registers(x.Size, (off, t) =>
        {
            Inst on = LoadPart(mask, off, t);
            if (!known) on = EmitVec(Op.VNe, t, LaneOf(m.Base!), on, Constant(t, Mem.I64, 0));
            StorePart(to, off, EmitVec(Op.VSelect, t, LaneOf(x.Base!), on, LoadPart(b, off, t), LoadPart(c, off, t)));
        });
        return true;
    }

    private bool ConvertInRegisters(CType from, CType x, Inst a, Inst to)
    {
        if (!InRegisters(x) || !InRegisters(from) || from.Size != x.Size) return false;
        Mem f = LaneOf(from.Base!), l = LaneOf(x.Base!);
        bool same = f == l && !Vec.IsFloat(f);
        if (!same && !(f == Mem.I32 && l == Mem.F32 && !from.Base!.IsUnsigned) && !(f == Mem.F32 && l == Mem.I32 && !x.Base!.IsUnsigned)) return false;
        Registers(x.Size, (off, t) =>
        {
            Inst p = LoadPart(a, off, t);
            if (!same) (p = EmitVec(Op.VCvt, t, f, p, imm: (long)l)).Signed = true;
            StorePart(to, off, p);
        });
        return true;
    }
}
