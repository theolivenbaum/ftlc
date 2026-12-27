namespace Ftlc.IR;

/// <summary>Checks what every pass must keep true. On with <c>FTLC_VERIFY=1</c>, and in the tests.</summary>
public static class Verifier
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("FTLC_VERIFY") == "1";

    public static void Check(Function f, string after)
    {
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
                case Op.Select: if (i.A!.Ty != Ty.I32 || !Same(i.B) || !Same(i.C)) Fail("types", i); break;
                case Op.Load: if (i.A!.Ty != Ty.I64) Fail("types", i); break;
                case Op.Store: if (i.A!.Ty != Ty.I64 || i.B!.Ty != (i.Mem switch { Mem.I64 => Ty.I64, Mem.F64 => Ty.F64, Mem.F32 => Ty.F32, _ => Ty.I32 })) Fail("types", i); break;
                case Op.CondBr: if (i.Targets!.Length != 2 || i.A!.Ty != Ty.I32) Fail("types", i); break;
                case Op.Ret: if ((i.A?.Ty ?? Ty.None) != f.Ret) Fail("types", i); break;
            }
        }
    }
}
