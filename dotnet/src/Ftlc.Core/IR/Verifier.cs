namespace Ftlc.IR;

/// <summary>Checks what every pass must keep true. On with <c>FTLC_VERIFY=1</c>, and in the tests.</summary>
public static class Verifier
{
    /// <summary>With FTLC_VERIFY=1, FTLC_DUMP=NAME prints that function after every pass.</summary>
    private static readonly string? Dump = Environment.GetEnvironmentVariable("FTLC_DUMP");

    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("FTLC_VERIFY") == "1";

    public static void Check(Function f, string after)
    {
        if (Dump == f.Name) Console.Error.WriteLine($"---- after {after}\n{f}");
        void Fail(string m, Inst? i = null) => throw new InvalidOperationException($"IR of {f.Name} is wrong after {after}: {m}{(i != null ? $" in b{i.Block?.Id}: {i}" : "")}\n{f}");
        f.Renumber();
        f.Dominators();
        var at = new Dictionary<Inst, int>();
        int n = 0;
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) if (!at.TryAdd(i, n++)) Fail("listed twice", i);
        foreach (Block b in f.Blocks)
        {
            if (!b.Closed) Fail($"b{b.Id} has no terminator");
            for (int k = 0; k < b.Insts.Count; k++)
            {
                Inst i = b.Insts[k];
                if (i.Block != b) Fail("wrong Block", i);
                if (i.IsTerm != (k == b.Insts.Count - 1)) Fail("misplaced terminator", i);
                if (i.Op == Op.Phi)
                {
                    if (k > 0 && b.Insts[k - 1].Op != Op.Phi) Fail("phi after another instruction", i);
                    if (i.Args!.Length != b.Preds.Count) Fail("phi operand count", i);
                    for (int p = 0; p < i.Args.Length; p++)
                    {
                        if (!at.ContainsKey(i.Args[p])) Fail("operand not in the function", i);
                        if (i.Args[p].Ty != i.Ty) Fail("phi operand type", i);
                        if (!i.Args[p].Block.Dominates(b.Preds[p])) Fail("phi operand does not dominate", i);
                    }
                    continue;
                }
                Use(i, i.A); Use(i, i.B); Use(i, i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Use(i, a);
                Types(i);
            }
        }

        void Use(Inst i, Inst? o)
        {
            if (o == null) return;
            if (!at.TryGetValue(o, out int oa)) Fail("operand not in the function", i);
            if (o.Ty == Ty.None) Fail("operand without a value", i);
            if (o.Block == i.Block ? oa >= at[i] : !o.Block.Dominates(i.Block)) Fail($"operand %{o.Id} does not dominate", i);
        }

        void Types(Inst i)
        {
            if (i.IsVecOp) { if (!VectorTypes(i)) Fail("types", i); return; }
            bool Same(Inst? x) => x!.Ty == i.Ty;
            switch (i.Op)
            {
                case Op.Add or Op.Sub or Op.Mul or Op.SDiv or Op.UDiv or Op.SRem or Op.URem or Op.And or Op.Or or Op.Xor:
                    if (!Same(i.A) || !Same(i.B) || i.Ty is not (Ty.I32 or Ty.I64)) Fail("types", i);
                    break;
                case Op.Shl or Op.Sar or Op.Shr or Op.Rotl:
                    if (!Same(i.A) || i.B!.Ty != Ty.I32) Fail("types", i);
                    break;
                case >= Op.Eq and <= Op.Uge:
                    if (i.A!.Ty != i.B!.Ty || i.A.Ty is not (Ty.I32 or Ty.I64) || i.Ty != Ty.I32) Fail("types", i);
                    break;
                case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv or Op.FCopysign:
                    if (!Same(i.A) || !Same(i.B) || i.Ty is not (Ty.F32 or Ty.F64)) Fail("types", i);
                    break;
                case >= Op.FEq and <= Op.FLe:
                    if (i.A!.Ty != i.B!.Ty || i.A.Ty is not (Ty.F32 or Ty.F64) || i.Ty != Ty.I32) Fail("types", i);
                    break;
                case Op.SExt or Op.ZExt: if (i.Ty != Ty.I64 || i.A!.Ty != Ty.I32) Fail("types", i); break;
                case Op.Trunc: if (i.Ty != Ty.I32 || i.A!.Ty != Ty.I64) Fail("types", i); break;
                case Op.Select: if (i.Ty is Ty.V128 or Ty.V256 || i.A!.Ty != Ty.I32 || !Same(i.B) || !Same(i.C)) Fail("types", i); break;
                case Op.Load: if (i.A!.Ty != Ty.I64 || i.Mem >= Mem.V128 && i.Ty != (i.Mem == Mem.V256 ? Ty.V256 : Ty.V128)) Fail("types", i); break;
                case Op.Store: if (i.A!.Ty != Ty.I64 || i.B!.Ty != (i.Mem switch { Mem.I64 => Ty.I64, Mem.F64 => Ty.F64, Mem.F32 => Ty.F32, Mem.V128 => Ty.V128, Mem.V256 => Ty.V256, _ => Ty.I32 }) && !(i.B.Ty == Ty.V128 && i.Mem is Mem.I32 or Mem.I64)) Fail("types", i); break;
                case Op.CondBr: if (i.Targets!.Length != 2 || i.A!.Ty != Ty.I32) Fail("types", i); break;
                case Op.Ret: if ((i.A?.Ty ?? Ty.None) != f.Ret) Fail("types", i); break;
            }
        }
    }

    private static bool VectorTypes(Inst i)
    {
        Ty t = i.Ty, a = i.A?.Ty ?? Ty.None, b = i.B?.Ty ?? Ty.None, c = i.C?.Ty ?? Ty.None;
        bool vec = t >= Ty.V128, fl = Vec.IsFloat(i.Mem), two = vec && a == t && b == t && c == Ty.None, one = vec && a == t && b == Ty.None;
        int size = i.Mem < Mem.V128 ? Passes.SizeOf(i.Mem) : 0, lanes = Vec.Bytes(vec ? t : a) / Math.Max(size, 1);
        if (size == 0) return false;
        return i.Op switch
        {
            Op.VConst => vec && i.Bits != null,
            Op.VSplat or Op.VScalar => vec && a == Vec.ScalarOf(i.Mem),
            Op.VInsert => t == Ty.V128 && a == t && b == Vec.ScalarOf(i.Mem) && (ulong)i.Imm < (ulong)lanes,
            Op.VExtract => a >= Ty.V128 && t == Vec.ScalarOf(i.Mem) && (ulong)i.Imm < (ulong)lanes,
            Op.VAdd or Op.VSub or Op.VAnd or Op.VOr or Op.VXor or Op.VAndNot or Op.VReverse => i.Op == Op.VReverse ? one : two,
            Op.VMul => two && i.Mem != Mem.I8,
            Op.VDiv => two && fl,
            Op.VMin or Op.VMax => two && i.Mem != Mem.I64,
            Op.VAbs => one && size <= 4 && !fl,
            Op.VSqrt or Op.VRound => one && fl,
            Op.VFma => fl && vec && a == t && b == t && c == t,
            Op.VMulHi or Op.VMulAdd => two && i.Mem == Mem.I16,
            Op.VMulWide => two && i.Mem == Mem.I64,
            Op.VSad => two && i.Mem == Mem.I8,
            Op.VAvg => two && size <= 2,
            Op.VShl or Op.VShr => vec && a == t && b == Ty.I32 && size > 1 && !fl,
            Op.VSar => vec && a == t && b == Ty.I32 && i.Mem is Mem.I16 or Mem.I32,
            Op.VShlV or Op.VShrV => two && i.Mem is Mem.I32 or Mem.I64,
            Op.VSarV => two && i.Mem == Mem.I32,
            Op.VEq or Op.VNe or Op.VLt or Op.VLe => two,
            Op.VSelect => vec && a == t && b == t && c == t,
            Op.VMask => a >= Ty.V128 && t == Ty.I32,
            Op.VWiden => vec && a >= Ty.V128 && a <= t && !fl && (Mem)i.Imm <= Mem.I64 && size < Passes.SizeOf((Mem)i.Imm),
            Op.VNarrow => two && !fl && size > 1 && i.Imm is >= 0 and <= 2,
            Op.VCvt => vec && a >= Ty.V128,
            Op.VLow => t == Ty.V128 && a == Ty.V256,
            Op.VHigh => t == Ty.V128 && a >= Ty.V128,
            Op.VConcat => t == Ty.V256 && a == Ty.V128 && b == a,
            Op.VSplice => two && (ulong)i.Imm < (ulong)lanes,
            Op.VZip => two,
            Op.VUnzip => two && size >= 4,
            Op.VX86 => vec || t is Ty.I32 or Ty.I64,
            Op.VStr => (t == ((i.Imm >> 8 & 255) == 1 ? Ty.V128 : Ty.I32)) && a == Ty.V128 && b == a && (c == Ty.None && i.Args == null || c == Ty.I32 && i.Args is [{ Ty: Ty.I32 }]),
            Op.VGather => vec && a == Ty.I64 && b == t && c >= Ty.V128 && i.Args is [var other] && other.Ty == t,
            Op.VMaskLoad => vec && a == Ty.I64 && b == t && size >= 4,
            Op.VMaskStore => t == Ty.None && a == Ty.I64 && b >= Ty.V128 && c == b && size >= 4,
            _ => false,
        };
    }
}
