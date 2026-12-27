namespace Ftlc.Backend;

/// <summary>Vector, mask and x87 instructions.</summary>
public sealed partial class AttAssembler
{
    private static readonly int[] s_ppPrefix = [0, 0x66, 0xF3, 0xF2];
    private static readonly string[] s_gathers = ["vpgatherdd", "vpgatherqd", "vgatherdps", "vgatherqps", "vpgatherdq", "vpgatherqq", "vgatherdpd", "vgatherqpd"];

    private void Gather(string name, List<Operand> ops)
    {
        int k = Array.IndexOf(s_gathers, name);
        if (k < 0) throw Invalid($"a vector index register outside a gather ('{name}')");
        bool qi = (k & 1) != 0, wide = k >= 4;
        if (ops.Count != 3 || !ops[0].Vec || ops[1].Kind != 'm' || !ops[2].Vec) throw BadOperands(name);
        int d = ops[2].Cls, ix = ops[1].Cls;
        int a = ops[0].Reg, b = ops[1].Index, c = ops[2].Reg;
        if (ops[0].Cls != d || Math.Max(d, ix) > 32 || (qi == wide ? ix != d : qi ? d != 16 : ix != 16) || a == c || b == a || b == c
            || Math.Max(a, Math.Max(b, c)) > 15) throw BadOperands(name);
        Vex(1, 2, wide, (qi && !wide ? ix : d) == 32, a, 0x90 + (k & 3), c, ops[1]);
    }

    /// <summary>Instructions with an EVEX form; also in the VEX form when nothing needs the other.</summary>
    private bool EvexInstruction(string name, List<Operand> ops, bool ev)
    {
        if (!AttTables.Evex.TryGetValue(name, out EvexOp[]? forms)) return false;
        bool hasImm = ops.Count > 0 && ops[0].Kind == 'i', store = ops.Count > 0 && ops[^1].Kind == 'm';
        int at = -1;
        for (int k = 0; k < forms.Length; k++)
        {
            if (forms[k].Form is 'I' or 'H' != hasImm) continue;
            if (at < 0 || (forms[k].Form == 'S' && store) || (forms[at].Form == 'S' && forms[k].Form == '2' && !store)) at = k;
        }
        void Check(bool ok) { if (!ok) throw BadOperands(name); }
        Check(at >= 0);
        EvexOp e = forms[at];
        bool vx = !ev && e.Vex != 0 && !(e.Form == 'H' && ops.Count == 3 && ops[1].Kind == 'm'), kd = e.K && !vx;
        Check(ops.Count == e.Form switch { 'I' => 4, 'R' or 'H' => 3, _ => 2 });
        int f = hasImm ? 1 : 0, last = ops.Count - 1, rmAt = e.Form == 'S' ? last : f;
        Operand dst = ops[^1], rm = ops[rmAt];
        Operand? src = e.Form == 'S' ? ops[0] : null, vv = e.Form is 'R' or 'I' ? ops[f + 1] : null;
        int cls = dst.Vec ? dst.Cls : src?.Cls ?? vv?.Cls ?? rm.Cls;
        Check(cls is 16 or 32 or 64);
        bool VReg(in Operand o) => o.Vec && o.Cls == cls;
        for (int k = 0; k < ops.Count; k++)
            Check(!((ops[k].Mask != 0 || ops[k].Zero) && k != last) && !(ops[k].Broadcast != 0 && k != rmAt) && !(ops[k].Kind == 'i' && k != 0));
        if (hasImm) Check(!ops[0].HasSym && ops[0].Imm is >= 0 and <= 255);
        Check(kd ? dst is { Kind: 'r', Cls: 9 } : VReg(dst) || (e.Form == 'S' && dst.Kind == 'm'));
        Check(src is not { } s || VReg(s));
        Check(vv is not { } v || VReg(v));
        if (rm.Kind == 'm') Check(rm.Broadcast == 0 || (e.Bc != 0 && rm.Broadcast * e.Bc == cls));
        else Check((e.Tuple == 16 ? rm.Vec && rm.Cls == 16 : VReg(rm)) && rm.Broadcast == 0);
        Check(!dst.Zero || (dst.Mask != 0 && dst.Kind == 'r' && !kd));
        int ll = cls == 64 ? 2 : cls == 32 ? 1 : 0;
        int n = rm.Broadcast != 0 ? e.Bc : e.Tuple != 0 ? e.Tuple : cls;
        int reg = e.Form == 'H' ? e.Ext : src?.Reg ?? dst.Reg, vvvv = e.Form == 'H' ? dst.Reg : vv?.Reg ?? 0;
        if (vx && e.Form == '2' && at + 1 < forms.Length && rm is { Kind: 'r', Reg: >= 8 } && dst.Reg < 8)
            Vex(e.Pp, e.Map, false, ll == 1, 0, forms[at + 1].Opcode, rm.Reg, dst);
        else if (vx) Vex(e.Pp, e.Map, e.Vex == 2, ll == 1, vvvv, e.Opcode, reg, rm);
        else Evex(e.Pp, e.Map, e.W, ll, vvvv, e.Opcode, reg, rm, dst, n);
        if (hasImm) Imm8(ops[0].Imm);
        return true;
    }

    private bool KMask(string name, List<Operand> ops)
    {
        int s = name.Length > 3 && name[0] == 'k' ? "bwdq".IndexOf(name[^1]) : -1;
        if (s < 0) return false;
        int opcode = name[1..^1] switch
        {
            "and" => 0x41, "andn" => 0x42, "or" => 0x45, "xnor" => 0x46, "xor" => 0x47, "add" => 0x4A, "not" => 0x44, "ortest" => 0x98,
            "test" => 0x99, "mov" => 0x90, _ => 0,
        };
        foreach (Operand o in ops) if (o.Mask != 0 || o.Zero || o.Broadcast != 0) opcode = 0;
        int pp = (s & 1) != 0 ? 0 : 1, n = ops.Count;
        bool w = s >= 2, k0 = n > 0 && ops[0] is { Kind: 'r', Cls: 9 }, k1 = n > 1 && ops[1] is { Kind: 'r', Cls: 9 };
        if (opcode == 0x90 && n == 2)
        {
            bool gpr = ops[0].Gpr || ops[1].Gpr;
            int op = (gpr ? 0x92 : 0x90) + (k0 && !k1 ? 1 : 0);
            bool Other(in Operand o) => gpr ? o.Gpr && o.Cls == (s == 3 ? 8 : 4) : o.Kind == 'm';
            if ((k0 && k1) || (k0 ? Other(ops[1]) : k1 && Other(ops[0])))
            {
                if (gpr) (pp, w) = (s >= 2 ? 3 : pp, s == 3);
                Operand reg = ops[(op & 1) != 0 ? 0 : 1], rm = ops[(op & 1) != 0 ? 1 : 0];
                if (op == 0x93) Vex(pp, 1, w, false, 0, op, rm.Reg, reg);
                else Vex(pp, 1, w, false, 0, op, reg.Reg, rm);
                return true;
            }
        }
        else if (opcode is >= 0x41 and < 0x90 and not 0x44 && n == 3 && k0 && k1 && ops[2] is { Kind: 'r', Cls: 9 })
        {
            Vex(pp, 1, w, true, ops[1].Reg, opcode, ops[2].Reg, ops[0]);
            return true;
        }
        else if (opcode is 0x44 or >= 0x98 && n == 2 && k0 && k1)
        {
            Vex(pp, 1, w, false, 0, opcode, ops[1].Reg, ops[0]);
            return true;
        }
        throw BadOperands(name);
    }

    private bool Vector(string name, List<Operand> ops, int size)
    {
        bool any = false, ymm = false, ev = false, v = name.Length > 1 && name[0] == 'v';
        int n = ops.Count;
        foreach (Operand o in ops)
        {
            any |= o.Vec;
            ymm |= o is { Kind: 'r', Cls: 32 };
            ev |= o.Cls == 64 || (o.Vec && o.Reg > 15) || o.Mask != 0 || o.Zero || o.Broadcast != 0 || o is { Kind: 'r', Cls: 9 };
        }
        if (name.StartsWith("vpcmp") && name.Length > 7 && "bwdq".Contains(name[^1]))
        {
            bool u = name[^2] == 'u';
            int p = Array.IndexOf(s_predicates, name[5..^(u ? 2 : 1)]);
            if (p >= (u ? 0 : 1))
            {
                ops.Insert(0, new Operand { Kind = 'i', Imm = p });
                return EvexInstruction((u ? "vpcmpu" : "vpcmp") + name[^1], ops, true);
            }
        }
        if (name.StartsWith("vpbroadcast") && n == 2 && ops[0].Gpr && ops[1].Vec)
        {
            int t = "bwdq".IndexOf(name[^1]);
            if (name.Length != 12 || t < 0 || ops[0].Cls != (t == 3 ? 8 : 4)) throw BadOperands(name);
            Evex(1, 2, t == 3, ops[1].Cls >> 5, 0, 0x7A + Math.Min(t, 2), ops[1].Reg, ops[0], ops[1], 0);
            return true;
        }
        if (v && EvexInstruction(name, ops, ev)) return true;
        if (ev) throw Fail($"'{name}' in its EVEX form");
        string b = v ? name[1..] : name;
        if (b is "movd" or "movq" && any && n == 2) { MoveWord(b, v, ops[0], ops[1]); return true; }
        if (v && n == 4 && b is "blendvps" or "blendvpd" or "pblendvb" && ops[0].Vec && ops[2].Vec && ops[3].Vec)
        {
            if (ops[0].Cls != ops[3].Cls || ops[2].Cls != ops[3].Cls || (ops[1].Kind == 'r' && ops[1].Cls != ops[3].Cls)) throw BadOperands(name);
            Vex(1, 3, false, ymm, ops[2].Reg, b == "blendvps" ? 0x4A : b == "blendvpd" ? 0x4B : 0x4C, ops[3].Reg, ops[1]);
            Imm8((sbyte)(ops[0].Reg << 4));
            return true;
        }
        if (v && b is "maskmovps" or "maskmovpd" or "pmaskmovd" or "pmaskmovq"
            && (n != 3 || (ops[0].Kind == 'm') == (ops[2].Kind == 'm') || ops[1].Kind != 'r' || ops[1].Cls != ops[ops[0].Kind == 'm' ? 2 : 0].Cls))
            throw BadOperands(name);
        bool gprOnly = !any && n == 2 && ops[0].Kind == 'm' && ops[1].Gpr;
        if (!any && !gprOnly) return false;
        bool hasImm = n > 0 && ops[0].Kind == 'i';
        if (hasImm && AttTables.Shift.TryGetValue(b, out var shift))
        {
            if (n < 2 || ops[1].Kind != 'r') throw BadOperands(name);
            if (v && n == 3) Vex(1, 1, false, ymm, ops[2].Reg, shift.Opcode, shift.Ext, ops[1]);
            else if (!v && n == 2) Legacy(0, 0x66, [0x0F, (byte)shift.Opcode], s_none, ops[1], shift.Ext);
            else return false;
            Imm8(ops[0].Imm);
            return true;
        }
        bool found = Operation(b, v, out VecOp op);
        if (b == "pextrw" && n > 0 && ops[^1].Kind == 'm') op = new(1, 3, 0x15, 0, VecOp.Imm | VecOp.Stores);
        if (!found || (gprOnly && !((op.Flags & VecOp.Gpr) != 0 && b.EndsWith("2si")))) return false;
        int first = hasImm ? 1 : 0, regs = n - first;
        if ((op.Flags & VecOp.Imm) != 0 && !hasImm) throw Invalid($"'{name}' needs an immediate");
        void Check(bool ok) { if (!ok) throw BadOperands(name); }
        Check(regs == 2 || (v && regs == 3));
        Operand src = ops[first], dst = ops[^1];
        Check(!(v && dst is { Kind: 'r', Cls: 32 } && b is "cvtpd2ps" or "cvtpd2dq" or "cvttpd2dq"));
        bool w = (op.Flags & VecOp.W) != 0, gprOp = (op.Flags & VecOp.Gpr) != 0;
        if (gprOp)
        {
            w |= size == 8;
            foreach (Operand o in ops)
            {
                Check(!(o.Gpr && (o.Cls < 4 || (size != 0 && o.Cls != size))));
                w |= o is { Gpr: true, Cls: 8 };
            }
        }
        bool store = (op.Flags & VecOp.Stores) != 0 || (dst.Kind == 'm' && op.Store != 0);
        Check(dst.Kind != 'm' || store);
        int opcode = store && op.Store != 0 ? op.Store : op.Opcode;
        Operand reg = store ? src : dst, rm = store ? dst : src;
        Check(reg.Kind == 'r');
        Check(!rm.Gpr || gprOp || b.StartsWith("pinsr") || (store && (b.StartsWith("pextr") || b == "extractps")));
        Check(!reg.Gpr || gprOp || (b == "pextrw" && !store) || b is "movmskps" or "movmskpd" or "pmovmskb");
        Check(regs != 3 || ops[first + 1].Vec);
        if (v) Vex(op.Pp, op.Map, w || (op.Flags & VecOp.VexW) != 0, ymm, regs == 3 ? ops[first + 1].Reg : 0, opcode, reg.Reg, rm);
        else
        {
            ReadOnlySpan<byte> code = op.Map == 1 ? [0x0F, (byte)opcode] : [0x0F, op.Map == 2 ? (byte)0x38 : (byte)0x3A, (byte)opcode];
            Legacy(w ? 8 : 0, s_ppPrefix[op.Pp], code, reg, rm);
        }
        if (hasImm) Imm8(ops[0].Imm);
        return true;
    }

    private static readonly string[] s_predicates = ["eq", "lt", "le", "-", "neq", "nlt", "nle"];

    private void MoveWord(string name, bool v, in Operand src, in Operand dst)
    {
        bool q = name == "movq" || src is { Gpr: true, Cls: 8 } || dst is { Gpr: true, Cls: 8 };
        void Put(int pp, int opcode, bool w, in Operand reg, in Operand rm)
        {
            if (v) Vex(pp, 1, w, false, 0, opcode, reg.Reg, rm);
            else Legacy(w ? 8 : 0, s_ppPrefix[pp], [0x0F, (byte)opcode], reg, rm);
        }
        if (dst.Vec && (src.Gpr || (src.Kind == 'm' && !q))) Put(1, 0x6E, q, dst, src);
        else if (src.Vec && (dst.Gpr || (dst.Kind == 'm' && !q))) Put(1, 0x7E, q, src, dst);
        else if (dst.Vec) Put(2, 0x7E, false, dst, src);
        else Put(1, 0xD6, false, src, dst);
    }

    private static bool Operation(string b, bool v, out VecOp op)
    {
        if ((v && AttTables.Vex.TryGetValue(b, out op)) || AttTables.Vec.TryGetValue(b, out op)) return true;
        if (b.Length <= 2) return false;
        int pp = b[^2..] switch { "ps" => 0, "pd" => 1, "ss" => 2, "sd" => 3, _ => -1 };
        if (pp < 0) return false;
        string stem = b[..^2];
        if (AttTables.Arith.TryGetValue(stem, out var a) && !(a.Ext != 0 && pp >= 2))
        {
            op = new(pp, 1, a.Opcode, 0, 0);
            return true;
        }
        if (!v || stem.Length < 6) return false;
        int f = stem[..^3] switch { "fmadd" => 0, "fmsub" => 1, "fnmadd" => 2, "fnmsub" => 3, _ => -1 };
        int o = stem[^3..] switch { "132" => 0, "213" => 1, "231" => 2, _ => -1 };
        op = new(1, 2, 0x98 + o * 0x10 + f * 2 + (pp >= 2 ? 1 : 0), 0, (pp & 1) != 0 ? VecOp.W : 0);
        return f >= 0 && o >= 0;
    }

    private bool X87(string name, List<Operand> ops)
    {
        int n = ops.Count, st = 0, mem = 0;
        foreach (Operand o in ops)
        {
            if (o is { Kind: 'r', Cls: 10 }) st++;
            if (o.Kind == 'm') mem++;
        }
        AsmError Mismatch() => Invalid($"operand type mismatch for '{name}'");
        if (name[0] != 'f') return st > 0 ? throw Mismatch() : false;
        if (name is "fstsw" or "fstcw" or "fstenv" or "fsave")
        {
            Byte(0x9B);
            // The rest is the instruction without the wait.
            Instruction("fn" + name[1..], ops);
            return true;
        }
        if (n == 1 && mem == 1 && name.Length > 2 && name[^1] is 's' or 'l')
        {
            bool integer = name[1] == 'i', s = name[^1] == 's';
            int k = Array.IndexOf(s_x87Arith, name[(integer ? 2 : 1)..^1]);
            if (k >= 0)
            {
                Legacy(0, 0, [(byte)(integer ? s ? 0xDE : 0xDA : s ? 0xD8 : 0xDC)], s_none, ops[0], k);
                return true;
            }
        }
        if (!AttTables.X87.TryGetValue(name, out X87Op t)) return st > 0 ? throw Mismatch() : false;
        if (t.Form == 'm')
        {
            if (n != 1 || mem != 1) throw Mismatch();
            Legacy(0, 0, [(byte)t.Opcode], s_none, ops[0], t.Ext);
            return true;
        }
        if (mem > 0) throw Invalid($"operand size of '{name}' is not known (add a size suffix)");
        if (n > 2 || st != n) throw Mismatch();
        int a = n > 0 ? ops[0].Reg : 1, opcode = t.Opcode;
        bool toTop = n == 2 && ops[1].Reg == 0, toOther = n == 2 && a == 0;
        bool ok = t.Form switch { '1' => n == 1, '0' => n <= 1, 'c' => n <= 1 || toTop, 'v' => toTop, 'a' => n == 1 || toTop, _ => n <= 1 };
        if (!ok)
        {
            if (!toOther || t.Form is not ('a' or 'p')) throw Mismatch();
            if (t.Form == 'a') opcode |= 4;
            a = ops[1].Reg;
        }
        Byte(opcode);
        Byte(0xC0 | t.Ext << 3 | a);
        return true;
    }

    private static readonly string[] s_x87Arith = ["add", "mul", "com", "comp", "sub", "subr", "div", "divr"];
}
