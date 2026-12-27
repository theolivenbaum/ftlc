using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>The vector builtins of the runtime and of the x86 intrinsics. They work on objects in memory; Promote then turns
/// these into values.</summary>
public sealed partial class Lower
{
    private Inst LoadVec(Inst p, Ty t) => _b.Add(new Inst(Op.Load, t) { A = p, Mem = Vec.MemOf(t) });
    private Inst StoreVec(Inst p, Inst v) => _b.Add(new Inst(Op.Store, Ty.None) { A = p, B = v, Mem = Vec.MemOf(v.Ty) });
    private Inst EmitVec(Op op, Ty t, Mem lane, Inst? a, Inst? b = null, Inst? c = null, long imm = 0) =>
        _b.Add(new Inst(op, t) { A = a, B = b, C = c, Mem = lane, Imm = imm });

    private Inst VectorBuiltin(Expr e)
    {
        Expr[] x = e.Args!;
        switch (e.Name)
        {
            case "vop":
            {
                long enc = e.I;
                static Ty Size(bool wide) => wide ? Ty.V256 : Ty.V128;
                Inst d = Value(x[0]), a = LoadVec(Value(x[1]), Size((enc & X86Vector.X256) != 0));
                Inst b = Value(x[2]);
                bool one = (enc & (X86Vector.Unary | X86Vector.Group)) != 0;
                return StoreVec(d, EmitVec(Op.VX86, Size((enc & X86Vector.D256) != 0), Mem.I8, a, one ? null : LoadVec(b, Size((enc & X86Vector.Y256) != 0)), imm: enc));
            }
            case "vtoint":
            {
                Inst v = LoadVec(Value(x[0]), (e.I & 16) != 0 ? Ty.V256 : Ty.V128);
                if ((e.I & 15) != 0) throw Unsupported(e.Pos, $"vtoint kind {e.I}");
                return Emit(Op.SExt, Ty.I64, EmitVec(Op.VMask, Ty.I32, Mem.I8, v));
            }
            case "vsplat":
            {
                Inst d = Value(x[0]), v = Value(x[1]);
                Mem lane = (e.I & 255) == 8 ? Mem.I64 : Mem.I32;
                if (lane == Mem.I32) v = Emit(Op.Trunc, Ty.I32, v);
                return StoreVec(d, EmitVec((e.I & 512) != 0 ? Op.VScalar : Op.VSplat, (e.I & 256) != 0 ? Ty.V256 : Ty.V128, lane, v));
            }
            default:
            {
                Inst d = Value(x[0]);
                return StoreVec(d, LoadVec(Value(x[1]), e.Name == "vmov" ? Ty.V128 : Ty.V256));
            }
        }
    }
}
