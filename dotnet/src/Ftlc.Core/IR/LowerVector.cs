using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>The vector builtins of the runtime and of the x86 intrinsics. They work on objects in memory; Promote then turns
/// these into values.</summary>
public sealed partial class Lower
{
    private Inst LoadVec(Inst p, Ty t) => _b.Add(new Inst(Op.Load, t) { A = p, Mem = Vec.MemOf(t) });
    private Inst StoreVec(Inst p, Inst v) => _b.Add(new Inst(Op.Store, Ty.None) { A = p, B = v, Mem = Vec.MemOf(v.Ty) });
    private Inst EmitVec(Op op, Ty t, Mem lane, Inst? a, Inst? b = null, Inst? c = null, long imm = 0) =>
        _b.Add(new Inst(op, t) { A = a, B = b, C = c, Mem = lane, Imm = imm, Volatile = Rounding && (lane >= Mem.F32 || op == Op.VCvt) && op is Op.VAdd or Op.VSub or Op.VMul or Op.VDiv or Op.VSqrt or Op.VFma or Op.VCvt or Op.VRound });

    private Inst X86Builtin(Expr e)
    {
        Expr[] x = e.Args!;
        long enc = e.I;
        static Ty Size(bool wide) => wide ? Ty.V256 : Ty.V128;
        Inst LoadAt(Expr p, long wide) => LoadVec(Value(p), Size(wide != 0));
        if (e.Name is "asm_unknown") return Refuse("inline asm with instructions");
        if (e.Name is "vbad") return Refuse("an x86 intrinsic whose immediate argument is not an integer constant");
        if (e.Name is "vmload" or "vmstore" or "zmov" || e.Name is "vop" or "vop3" or "vopk" && (enc & X86Vector.Avx512) != 0) return Refuse("AVX-512");
        switch (e.Name)
        {
            case "vop" or "vop3" or "vopk":
            {
                Inst d = Value(x[0]), a = LoadAt(x[1], enc & X86Vector.X256);
                Inst? b = (enc & (X86Vector.Unary | X86Vector.Group | (e.Name == "vopk" ? X86Vector.Reversed : 0))) != 0 ? null : LoadAt(x[2], enc & X86Vector.Y256);
                Inst? c = e.Name == "vop3" || (enc & X86Vector.DestSource) != 0 ? LoadAt(x[3], enc & X86Vector.Y256) : null;
                if ((enc & X86Vector.Reversed) != 0) b = null;
                StoreVec(d, EmitVec(Op.VX86, Size((enc & X86Vector.D256) != 0), Mem.I8, a, b, c, enc));
                return e.Name == "vopk" ? I64(0) : d;
            }
            case "vtoint":
            {
                Inst v = LoadAt(x[0], enc & 16);
                switch (enc & 15)
                {
                    case <= 2: return Emit(Op.ZExt, Ty.I64, EmitVec(Op.VMask, Ty.I32, (enc & 15) switch { 0 => Mem.I8, 1 => Mem.F32, _ => Mem.F64 }, v));
                    case 3: return EmitVec(Op.VExtract, Ty.I64, Mem.I64, v);
                    case 4: return Emit(Op.SExt, Ty.I64, EmitVec(Op.VExtract, Ty.I32, Mem.I32, v));
                    case >= 7 and <= 10:
                    {
                        // Rounds as the processor is set to.
                        long op = 0x2D | X86Vector.Unary | ((enc & 15) <= 8 ? 2L : 1L) << 10;
                        return (enc & 1) == 0 ? EmitVec(Op.VX86, Ty.I64, Mem.I8, v, imm: op) : Emit(Op.SExt, Ty.I64, EmitVec(Op.VX86, Ty.I32, Mem.I8, v, imm: op));
                    }
                    case 11:
                    {
                        long bytes = enc >> 16 & 15, lane = (enc >> 8 & 255) & (16 / bytes - 1);
                        if (bytes == 8) return EmitVec(Op.VExtract, Ty.I64, Mem.I64, v, imm: lane);
                        return Emit(Op.ZExt, Ty.I64, EmitVec(Op.VExtract, Ty.I32, bytes switch { 1 => Mem.I8, 2 => Mem.I16, _ => Mem.I32 }, v, imm: lane));
                    }
                    default: throw Unsupported(e.Pos, $"vtoint kind {enc}");
                }
            }
            case "vtof":
            {
                Inst v = LoadAt(x[0], 0);
                return enc == 4 ? Emit(Op.FExt, Ty.F64, EmitVec(Op.VExtract, Ty.F32, Mem.F32, v)) : EmitVec(Op.VExtract, Ty.F64, Mem.F64, v);
            }
            case "vstr":
            {
                Inst d = Value(x[0]), a = LoadAt(x[1], 0), b = LoadAt(x[2], 0);
                bool mask = (enc >> 8 & 255) == 1, lengths = x.Length > 3;
                Inst? la = lengths ? Value(x[3]) : null, lb = lengths ? Value(x[4]) : null;
                Inst r = EmitVec(Op.VStr, mask ? Ty.V128 : Ty.I32, Mem.I8, a, b, la, enc);
                if (lengths) r.Args = [lb!];
                if (mask) return StoreVec(d, r);
                return _b.Add(new Inst(Op.Store, Ty.None) { A = d, B = r, Mem = Mem.I32 });
            }
            case "vsplat" or "vsplatf":
            {
                Inst d = Value(x[0]), v = Value(x[1]);
                bool four = (enc & 255) == 4, fp = e.Name == "vsplatf";
                if (four) v = Emit(fp ? Op.FTrunc : Op.Trunc, fp ? Ty.F32 : Ty.I32, v);
                return StoreVec(d, EmitVec((enc & (512 | 1024)) != 0 ? Op.VScalar : Op.VSplat, Size((enc & 256) != 0), Vec.MemOf(v.Ty), v));
            }
            case "vgop":
            {
                Inst a = Value(x[0]), b = Value(x[1]);
                Ty t = (enc >> 4) == 8 ? Ty.I64 : Ty.I32;
                if (t == Ty.I32) (a, b) = (Emit(Op.Trunc, t, a), Emit(Op.Trunc, t, b));
                Inst r = Emit(Op.X86Int, t, a, b, imm: enc);
                return t == Ty.I32 ? Emit(Op.ZExt, Ty.I64, r) : r;
            }
            case "vmaskload":
            {
                Inst d = Value(x[0]), p = Value(x[1]), m = Value(x[2]);
                bool wide = (enc & X86Vector.L256) != 0, w = (enc & X86Vector.W) != 0;
                int op = (int)enc & 255;
                if ((op & 0xF0) != 0x90) return StoreVec(d, EmitVec(Op.VMaskLoad, Size(wide), w || op == 0x2D ? Mem.I64 : Mem.I32, p, LoadVec(m, Size(wide))));
                // A gather: d holds what is not loaded, and the indexes after it.
                Ty t = Size(wide && !((op & 1) != 0 && !w)), it = Size(wide && !((op & 1) == 0 && w));
                Inst mask = LoadVec(m, t), index = LoadVec(Offset(d, Math.Max(Vec.Bytes(t), Vec.Bytes(it))), it);
                Inst other = LoadVec(d, t), g = EmitVec(Op.VGather, t, Mem.I8, p, mask, index, enc);
                g.Args = [other];
                return StoreVec(d, g);
            }
            case "vmaskstore":
            {
                Inst p = Value(x[0]), m = LoadAt(x[1], enc & X86Vector.L256), v = LoadAt(x[2], enc & X86Vector.L256);
                EmitVec(Op.VMaskStore, Ty.None, (enc & X86Vector.W) != 0 || (enc & 255) == 0x2D ? Mem.I64 : Mem.I32, p, v, m);
                return p;
            }
            default: return StoreVec(Value(x[0]), LoadAt(x[1], e.Name == "ymov" ? 1 : 0));
        }

        // An error if it is still there when code is made for it.
        Inst Refuse(string what)
        {
            foreach (Expr a in x) if (a.Ty.Kind != TypeKind.Void) Value(a);
            _b.Add(new Inst(Op.Trap, Ty.None) { Sym = new Var { Name = Unsupported(e.Pos, what).Message, Ty = CType.Void } });
            return I64(0);
        }
    }
}
