namespace Ftlc.Backend;

/// <summary>Instructions on general registers.</summary>
public sealed partial class AttAssembler
{
    private static readonly string[] s_alu = ["add", "or", "adc", "sbb", "and", "sub", "xor", "cmp"];
    private static readonly string[] s_shifts = ["rol", "ror", "rcl", "rcr", "shl", "shr", "sal", "sar"];
    private static readonly string[] s_unary = ["", "", "not", "neg", "mul", "imul", "div", "idiv"];
    private static readonly string[] s_bitTests = ["bt", "bts", "btr", "btc"];

    private static bool IsShift(string n) => n is "shld" or "shrd" || Array.IndexOf(s_shifts, n) >= 0;

    private static int SizeOf(char c) => c switch { 'b' => 1, 'w' => 2, 'l' => 4, 'q' => 8, _ => 0 };

    /// <summary>movz and movs, with one or two suffixes.</summary>
    private bool Extend(string name, List<Operand> ops)
    {
        if (ops.Count != 2 || ops[1].Kind != 'r' || !(name.StartsWith("movz") || name.StartsWith("movs"))) return false;
        bool sign = name[3] == 's';
        string rest = name[4..];
        int from = 0, to = ops[1].Cls, a = rest.Length > 0 ? SizeOf(rest[0]) : 0;
        if (rest is "x" or "xd") from = ops[0].Kind == 'r' ? ops[0].Cls : rest == "xd" ? 4 : 0;
        else if (rest.Length == 2 && a != 0 && SizeOf(rest[1]) != 0) (from, to) = (a, SizeOf(rest[1]));
        else if (rest.Length == 1 && a != 0 && ops[0].Kind == 'm') from = a;
        else if (rest.Length == 1 && a != 0 && ops[0].Kind == 'r' && ops[0].Cls < ops[1].Cls)
        {
            (from, to) = (ops[0].Cls, a);
            if (from >= to) (from, to) = (a, ops[1].Cls);
        }
        else return false;
        if (from == 0 || from >= to || (from == 4 && !sign)) throw BadOperands(name);
        if (from == 4) Legacy(to, 0, [0x63], ops[1], ops[0]);
        else Legacy(to, 0, [0x0F, (byte)((sign ? 0xBE : 0xB6) + (from == 2 ? 1 : 0))], ops[1], ops[0]);
        return true;
    }

    private bool General(string name, int size, List<Operand> ops)
    {
        int n = ops.Count;
        if (size == 0)
        {
            if (n > 0 && ops[^1].Gpr) size = ops[^1].Cls;
            else
                for (int k = n > 1 && ops[0] is { Kind: 'r', Cls: 1, Reg: 1 } && IsShift(name) ? 1 : 0; k < n; k++)
                    if (ops[k].Gpr && size == 0) size = ops[k].Cls;
        }
        void Sized() { if (size == 0) throw Invalid($"operand size of '{name}' is not known (add a b/w/l/q suffix)"); }
        byte Op(int opcode) => (byte)(size == 1 ? opcode - 1 : opcode);
        Operand a = n > 0 ? ops[0] : s_none, b = n > 1 ? ops[1] : s_none, last = n > 0 ? ops[^1] : s_none;
        bool Is8(long v) => v == (sbyte)v;

        int alu = Array.IndexOf(s_alu, name);
        if (alu >= 0 && n == 2)
        {
            Sized();
            if (a.Kind == 'i')
            {
                bool b8 = size != 1 && Is8(a.Imm);
                Legacy(size, 0, [(byte)(size == 1 ? 0x80 : b8 ? 0x83 : 0x81)], s_none, b, alu);
                if (b8) Imm(a.Imm, 1); else ImmSized(a.Imm, size);
            }
            else if (a.Kind == 'r') Legacy(size, 0, [Op(alu * 8 + 1)], a, b);
            else Legacy(size, 0, [Op(alu * 8 + 3)], b, a);
            return true;
        }
        if (name is "mov" or "movabs" && n == 2) { Sized(); Move(name, size, a, b); return true; }
        if (name == "test" && n == 2)
        {
            Sized();
            if (a.Kind == 'i') { Legacy(size, 0, [Op(0xF7)], s_none, b, 0); ImmSized(a.Imm, size); }
            else if (a.Kind == 'r') Legacy(size, 0, [Op(0x85)], a, b);
            else Legacy(size, 0, [Op(0x85)], b, a);
            return true;
        }
        if (n == 1 && Array.IndexOf(s_unary, name) is >= 2 and var un) { Sized(); Legacy(size, 0, [Op(0xF7)], s_none, a, un); return true; }
        if (n == 1 && name is "inc" or "dec") { Sized(); Legacy(size, 0, [Op(0xFF)], s_none, a, name == "dec" ? 1 : 0); return true; }
        if (n is 1 or 2 && Array.IndexOf(s_shifts, name) is >= 0 and var sh)
        {
            Sized();
            int ext = sh == 6 ? 4 : sh;
            if (n == 1 || a is { Kind: 'i', Imm: 1 }) Legacy(size, 0, [Op(0xD1)], s_none, last, ext);
            else if (a.Kind == 'i') { Legacy(size, 0, [Op(0xC1)], s_none, b, ext); Imm8(a.Imm); }
            else if (a is { Kind: 'r', Cls: 1, Reg: 1, High: false }) Legacy(size, 0, [Op(0xD3)], s_none, b, ext);
            else throw Invalid("this shift count");
            return true;
        }
        if (name is "shld" or "shrd" && n == 3)
        {
            Sized();
            int opcode = name == "shld" ? 0xA4 : 0xAC;
            bool cl = a.Kind == 'r';
            Legacy(size, 0, [0x0F, (byte)(cl ? opcode + 1 : opcode)], b, ops[2]);
            if (!cl) Imm8(a.Imm);
            return true;
        }
        if (name == "imul" && n is 2 or 3)
        {
            Sized();
            if (a.Kind == 'i')
            {
                bool b8 = Is8(a.Imm);
                Legacy(size, 0, [b8 ? (byte)0x6B : (byte)0x69], last, b);
                if (b8) Imm(a.Imm, 1); else ImmSized(a.Imm, size);
            }
            else Legacy(size, 0, [0x0F, 0xAF], b, a);
            return true;
        }
        switch (name)
        {
            case "lea" when n == 2 && a.Kind == 'm' && b.Kind == 'r': Legacy(b.Cls, 0, [0x8D], b, a); return true;
            case "int" when n == 1 && a.Kind == 'i':
                if (a.Imm == 3) Byte(0xCC);
                else { Byte(0xCD); Imm8(a.Imm); }
                return true;
            case "push" or "pop" when n == 1: Stack(name == "push", size, a, name); return true;
            case "xchg" when n == 2:
                Sized();
                if (a.Kind == 'r') Legacy(size, 0, [Op(0x87)], a, b); else Legacy(size, 0, [Op(0x87)], b, a);
                return true;
            case "xadd" or "cmpxchg" when n == 2 && a.Kind == 'r':
                Sized();
                Legacy(size, 0, [0x0F, Op(name == "xadd" ? 0xC1 : 0xB1)], a, b);
                return true;
            case "crc32" when n == 2 && b.Kind == 'r':
            {
                int src = a.Kind == 'r' ? a.Cls : size;
                Legacy(b.Cls == 8 ? 8 : src == 2 ? 2 : 0, 0xF2, [0x0F, 0x38, src == 1 ? (byte)0xF0 : (byte)0xF1], b, a);
                return true;
            }
            case "movnti" when n == 2 && a.Gpr && a.Cls >= 4 && b.Kind == 'm': Legacy(a.Cls == 8 ? 8 : 0, 0, [0x0F, 0xC3], a, b); return true;
            case "movbe" when n == 2:
                Sized();
                if (b.Kind == 'r') Legacy(size, 0, [0x0F, 0x38, 0xF0], b, a); else Legacy(size, 0, [0x0F, 0x38, 0xF1], a, b);
                return true;
            case "bswap" when n == 1 && a.Kind == 'r':
                if (a.Cls == 8 || a.Reg >= 8) Byte(0x40 | (a.Cls == 8 ? 8 : 0) | a.Reg >> 3);
                Byte(0x0F);
                Byte(0xC8 | a.Reg & 7);
                return true;
            case "jmp" or "call" when n == 1:
                if (a.Star) Legacy(0, 0, [0xFF], s_none, a.Kind == 'l' ? SymbolOperand(a) : a, name == "jmp" ? 4 : 2);
                else if (IsLabel(a)) Jump(a, [name == "jmp" ? (byte)0xE9 : (byte)0xE8]);
                else throw Fail("this jump target");
                return true;
            case "ret" when n == 1 && a.Kind == 'i': Byte(0xC2); Imm(a.Imm, 2); return true;
            case "fnstsw" when n == 0 || (n == 1 && a.Kind == 'r'):
                if (n > 0 && (a.Cls != 2 || a.Reg != 0)) throw Invalid("operand type mismatch for 'fnstsw'");
                Bytes([0xDF, 0xE0]);
                return true;
        }
        if (n == 2 && Array.IndexOf(s_bitTests, name) is >= 0 and var bt)
        {
            Sized();
            if (a.Kind == 'i') { Legacy(size, 0, [0x0F, 0xBA], s_none, b, 4 + bt); Imm8(a.Imm); }
            else Legacy(size, 0, [0x0F, (byte)(0xA3 + bt * 8)], a, b);
            return true;
        }
        if (n == 2 && b.Kind == 'r' && AttTables.Reg.TryGetValue(name, out RegOp ro)) { Sized(); Legacy(size, ro.Prefix, ro.Opcode, b, a); return true; }
        if (AttTables.Bmi.TryGetValue(name, out BmiOp bmi) && n == (bmi.Form >= 3 ? 2 : 3) && last.Kind == 'r')
        {
            bool w = last.Cls == 8;
            if (last.Cls is not (8 or 4)) throw Invalid($"'{name}' needs a 32- or 64-bit register");
            if (bmi.Form == 0 && a.Kind == 'r') Vex(bmi.Pp, bmi.Map, w, false, a.Reg, bmi.Opcode, last.Reg, b);
            else if (bmi.Form == 1 && b.Kind == 'r') Vex(bmi.Pp, bmi.Map, w, false, b.Reg, bmi.Opcode, last.Reg, a);
            else if (bmi.Form == 2 && a.Kind == 'i') { Vex(bmi.Pp, bmi.Map, w, false, 0, bmi.Opcode, last.Reg, b); Imm8(a.Imm); }
            else if (bmi.Form >= 3) Vex(bmi.Pp, bmi.Map, w, false, last.Reg, bmi.Opcode, bmi.Form - 2, a);
            else throw BadOperands(name);
            return true;
        }
        if (n == 2 && a.Kind == 'r' && b.Kind == 'm' && AttTables.Store.TryGetValue(name, out var so))
        {
            Legacy(a.Cls == 8 || size == 8 ? 8 : 0, so.Prefix, [0x0F, 0x38, (byte)so.Opcode], a, b);
            return true;
        }
        if (n == 2 && a.Kind == 'm' && b.Kind == 'r' && AttTables.Load.TryGetValue(name, out var lo))
        {
            Legacy(0, lo.Prefix, [0x0F, 0x38, (byte)lo.Opcode], b, a);
            return true;
        }
        if (n == 1 && name.StartsWith("set") && AttTables.Condition(name.AsSpan(3)) is >= 0 and var sc)
        {
            Legacy(0, 0, [0x0F, (byte)(0x90 + sc)], s_none, a, 0);
            return true;
        }
        if (n == 2 && b.Kind == 'r' && name.StartsWith("cmov") && AttTables.Condition(name.AsSpan(4)) is >= 0 and var cc)
        {
            Sized();
            Legacy(size, 0, [0x0F, (byte)(0x40 + cc)], b, a);
            return true;
        }
        if (n == 1 && IsLabel(a))
        {
            if (name[0] == 'j' && AttTables.Condition(name.AsSpan(1)) is >= 0 and var jc) { Jump(a, [0x0F, (byte)(0x80 + jc)]); return true; }
            ReadOnlySpan<byte> code = name switch
            {
                "loopne" or "loopnz" => [0xE0], "loope" or "loopz" => [0xE1], "loop" => [0xE2], "jrcxz" => [0xE3], "jecxz" => [0x67, 0xE3], _ => [],
            };
            if (code.Length > 0)
            {
                Bytes(code);
                _fixups.Add(new Fixup { Section = _s, At = _s.Bytes.Count, Name = Here(a.Label), Minus = "", Statement = _statement, Kind = 's' });
                Byte(0);
                return true;
            }
        }
        if (n == 1 && AttTables.Ext.TryGetValue(name, out ExtOp e))
        {
            if ((e.Flags & 1) != 0 && a.Kind != 'm') throw Invalid($"'{name}' needs a memory operand");
            if ((e.Flags & 2) != 0 && a.Kind != 'r') throw Invalid($"'{name}' needs a register operand");
            int s = (e.Flags & 4) != 0 ? 8 : a.Kind == 'm' ? size : (e.Flags & 8) == 0 ? a.Cls : 0;
            if (s == 2) { Byte(0x66); s = 0; }
            Legacy(s == 8 ? 8 : 0, e.Prefix, e.Opcode, s_none, a, e.Ext);
            return true;
        }
        return false;
    }

    /// <summary>A symbol alone, as a place in memory at an absolute address.</summary>
    private static Operand SymbolOperand(in Operand o)
    {
        var m = new Operand { Kind = 'm', Star = o.Star };
        if (!Symbol(o.Label, ref m)) throw Fail($"the operand '{o.Label}'");
        m.SymAdd = m.Imm;
        return m;
    }

    private void Move(string name, int size, in Operand a, in Operand b)
    {
        bool abs = name == "movabs";
        bool Direct(in Operand m, in Operand r) => m is { Kind: 'm', Base: < 0, Index: < 0, HasSym: false, Rip: false } && r is { Kind: 'r', Reg: 0, Cls: <= 8 }
            && (abs || m.Imm != (int)m.Imm);
        bool store = Direct(b, a);
        if (store || Direct(a, b))
        {
            Operand m = store ? b : a;
            if (m.Seg != 0) Byte(m.Seg);
            if (size == 2) Byte(0x66);
            if (size == 8) Byte(0x48);
            Byte((store ? 0xA2 : 0xA0) | (size != 1 ? 1 : 0));
            Imm(m.Imm, 8);
        }
        else if (a.Kind == 'i' && b.Kind == 'r' && (abs || (size == 8 && !Fits32(a.Imm, 8))))
        {
            Byte(0x48 | b.Reg >> 3);
            Byte(0xB8 | b.Reg & 7);
            if (_hasSymImm) { SymFixup(_symImm, 'q', 8); _hasSymImm = false; }
            Imm(a.HasSym ? 0 : a.Imm, 8);
        }
        else if (a.Kind == 'i' && b.Kind == 'r' && size == 4)
        {
            if (b.Reg >= 8) Byte(0x41);
            Byte(0xB8 | b.Reg & 7);
            ImmSized(a.Imm, size);
        }
        else if (a.Kind == 'i')
        {
            Legacy(size, 0, [size == 1 ? (byte)0xC6 : (byte)0xC7], s_none, b, 0);
            ImmSized(a.Imm, size);
        }
        else if (a.Kind == 'r') Legacy(size, 0, [size == 1 ? (byte)0x88 : (byte)0x89], a, b);
        else Legacy(size, 0, [size == 1 ? (byte)0x8A : (byte)0x8B], b, a);
    }

    private void Stack(bool push, int size, in Operand o, string name)
    {
        if (size is 1 or 4) throw Invalid($"operand type mismatch for '{name}'");
        if (o.Kind == 'r')
        {
            if (size == 2) Byte(0x66);
            if (o.Reg >= 8) Byte(0x41);
            Byte((push ? 0x50 : 0x58) | o.Reg & 7);
        }
        else if (o.Kind == 'i' && push)
        {
            if (size == 2) Byte(0x66);
            bool b8 = o.Imm == (sbyte)o.Imm;
            Byte(b8 ? 0x6A : 0x68);
            if (b8) Imm(o.Imm, 1); else ImmSized(o.Imm, size == 2 ? 2 : 8);
        }
        else Legacy(size == 2 ? 2 : 0, 0, [push ? (byte)0xFF : (byte)0x8F], s_none, o, push ? 6 : 0);
    }

    private static bool IsLabel(in Operand o) => o.Kind == 'l' || o is { Kind: 'm', Star: false, Rip: false, Seg: 0, Base: < 0, Index: < 0, Label.Length: > 0 };

    private void Jump(in Operand o, ReadOnlySpan<byte> opcode)
    {
        Bytes(opcode);
        var t = new Operand();
        if (!Symbol(o.Label, ref t))
        {
            t.Sym = o.Label;        // a local label, as 1f
            t.Imm = 0;
        }
        _fixups.Add(new Fixup { Section = _s, At = _s.Bytes.Count, Name = Here(t.Sym), Minus = "", Statement = _statement, Kind = 'j', Add = t.Imm });
        Imm(0, 4);
    }
}
