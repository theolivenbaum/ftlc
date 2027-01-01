using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Ftlc.Backend;

public enum AsmSectionKind { Text, Data, Tls, Skip }

/// <summary>What one assembly text puts in one section.</summary>
public sealed class AsmSection(AsmSectionKind kind)
{
    public readonly AsmSectionKind Kind = kind;
    public readonly List<byte> Bytes = [];
    public int Align = 1;
    public object? Place;           // the function or variable that has it
}

/// <summary>A label: a place in a section.</summary>
public sealed record AsmLabel(string Name, AsmSection Section, int At, int Statement);

/// <summary>A field that the linker fills: the address of a symbol, or of a place in this text.</summary>
/// <param name="Kind">j, r: 32 bits from the end of the field; a: 32 bits absolute; q: 64 bits absolute; t: thread pointer offset.</param>
public readonly record struct AsmRef(AsmSection Section, int At, char Kind, long Addend, string Name, AsmLabel? Label);

/// <summary>An assembly text that cannot be assembled.</summary>
public sealed class AsmError(string message, bool invalid = false) : Exception(message)
{
    /// <summary>The text is wrong, as opposed to not supported.</summary>
    public readonly bool Invalid = invalid;
}

/// <summary>Assembles AT&amp;T syntax for x86-64: what inline and file-scope asm contain. One use, one text.</summary>
public sealed partial class AttAssembler
{
    private struct Operand()
    {
        public char Kind;               // r, i, m, l (a label or symbol alone)
        public bool High, Star, Rip, Addr32, TpOff, Got, Zero;
        public byte Seg;
        public int Cls, Reg;            // the size of a register in bytes; 9: a mask, 10: x87
        public int Base = -1, Index = -1, Scale = 1, Mask, Broadcast;
        public long Imm, SymAdd;
        public string Label = "", Sym = "", Minus = "";
        public readonly bool Gpr => Kind == 'r' && Cls <= 8;
        public readonly bool Vec => Kind == 'r' && Cls >= 16;
        public readonly bool HasSym => Sym.Length > 0;
    }

    private struct Fixup
    {
        public AsmSection Section;
        public int At, Statement, After;
        public string Name, Minus;
        public long Add;
        public char Kind;               // as AsmRef; s: 8 bits, relative; 1 to 8: a difference of labels, of that many bytes
    }

    public readonly List<AsmSection> Sections = [];
    public readonly List<AsmLabel> Labels = [];
    public readonly List<AsmRef> Refs = [];
    public readonly HashSet<string> Globals = [], Weak = [];
    public readonly Dictionary<string, string> Aliases = [];
    private readonly List<Fixup> _fixups = [];
    private AsmSection _s, _previous;
    private readonly Stack<AsmSection> _pushed = [];
    private int _statement, _dots;
    /// <summary>The line of the text that was being assembled, from 0: where an error is.</summary>
    public int Line { get; private set; }
    private Func<string, byte[]>? _readFile;

    public AttAssembler() => _s = _previous = Section(AsmSectionKind.Text);

    private AsmSection Section(AsmSectionKind k)
    {
        AsmSection? s = Sections.Find(x => x.Kind == k);
        if (s == null) Sections.Add(s = new AsmSection(k));
        return s;
    }

    private static AsmError Fail(string what) => new(what);
    private static AsmError Invalid(string what) => new(what, true);
    private static AsmError BadOperands(string name) => new($"'{name}' with these operands");

    private void Byte(int b) => _s.Bytes.Add((byte)b);
    private void Bytes(ReadOnlySpan<byte> b) => _s.Bytes.AddRange(b);
    private void Imm(long v, int n) { for (int k = 0; k < n; k++) Byte((int)(v >> 8 * k)); }

    // ---- symbols and operands ----

    private static bool NameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '$';
    private static bool IsName(ReadOnlySpan<char> s)
    {
        foreach (char c in s) if (!NameChar(c)) return false;
        return s.Length > 0;
    }

    private static bool Number(ReadOnlySpan<char> s, out long v) => AsmExpr.Evaluate(s, out v);

    /// <summary>symbol + constant - symbol.</summary>
    private static bool Symbol(ReadOnlySpan<char> s, ref Operand o)
    {
        o.Sym = o.Minus = "";
        o.Imm = 0;
        if (s.Length > 1 && s[0] == '(' && s[^1] == ')')
        {
            int k = 0;
            for (int d = 0; k < s.Length && (d += s[k] == '(' ? 1 : s[k] == ')' ? -1 : 0) > 0;) k++;
            if (k + 1 == s.Length) s = s[1..^1];
        }
        for (int b = 0; b < s.Length;)
        {
            bool neg = s[b] == '-';
            if (s[b] is '+' or '-') b++;
            int e = b;
            for (int d = 0; e < s.Length && (d > 0 || e == b || s[e] is not ('+' or '-')); e++) d += s[e] == '(' ? 1 : s[e] == ')' ? -1 : 0;
            ReadOnlySpan<char> t = s[b..e].Trim();
            b = e;
            if (Number(t, out long v)) { o.Imm += neg ? -v : v; continue; }
            if (t.EndsWith("@tpoff", StringComparison.OrdinalIgnoreCase)) { o.TpOff = true; t = t[..^6]; }
            if (t.EndsWith("@plt", StringComparison.OrdinalIgnoreCase)) t = t[..^4];
            if (t.EndsWith("@GOTPCREL")) { o.Got = true; t = t[..^9]; }
            if (!IsName(t) || (neg ? o.Minus : o.Sym).Length > 0) return false;
            if (neg) o.Minus = t.ToString(); else o.Sym = t.ToString();
        }
        return o.HasSym && (o.Minus.Length == 0 || !o.TpOff);
    }

    /// <summary>The label that '.' is here.</summary>
    private string Here(string name)
    {
        if (name != ".") return name;
        Labels.Add(new AsmLabel(".Lftl_dot" + _dots, _s, _s.Bytes.Count, _statement));
        return ".Lftl_dot" + _dots++;
    }

    private void SymFixup(in Operand o, char kind, int bytes = 4)
    {
        char k = o.Minus.Length > 0 ? (char)('0' + bytes) : o.TpOff ? 't' : kind;
        if (k == '4' && kind == 'r') throw Fail("a label difference as a rip-relative address");
        _fixups.Add(new Fixup { Section = _s, At = _s.Bytes.Count, Name = Here(o.Sym), Minus = Here(o.Minus), Statement = _statement, Kind = k, Add = o.SymAdd });
    }

    private static bool RegOperand(ReadOnlySpan<char> s, ref Operand o)
    {
        if (s.Length == 0 || s[0] != '%') return false;
        string r = s[1..].ToString().ToLowerInvariant();
        o.Kind = 'r';
        if (r is "ah" or "ch" or "dh" or "bh")
        {
            (o.Cls, o.High, o.Reg) = (1, true, 4 + "acdb".IndexOf(r[0]));
            return true;
        }
        if (r.StartsWith("st"))
        {
            r = r[2..].Replace(" ", "").Replace("\t", "");
            o.Cls = 10;
            if (r.Length == 3) o.Reg = r[1] - '0';
            return r.Length == 0 || r is ['(', >= '0' and <= '7', ')'];
        }
        return Register(r, out o.Reg, out o.Cls);
    }

    private Operand ParseOperand(ReadOnlySpan<char> s)
    {
        var o = new Operand();
        s = s.Trim();
        for (int b; s.EndsWith("}") && (b = s.LastIndexOf('{')) >= 0; s = s[..b].Trim())
        {
            ReadOnlySpan<char> d = s[(b + 1)..^1].Trim();
            if (d is ['%', 'k', >= '1' and <= '7'] && o.Mask == 0) o.Mask = d[2] - '0';
            else if (d is "z" && !o.Zero) o.Zero = true;
            else if (d.StartsWith("1to") && Number(d[3..], out long n) && n is >= 2 and <= 16 && o.Broadcast == 0) o.Broadcast = (int)n;
            else throw Fail($"the decoration '{{{d}}}'");
        }
        if (s.StartsWith("*")) { o.Star = true; s = s[1..].Trim(); }
        if (s.Length == 0) throw Invalid("missing operand");
        if (s[0] == '$')
        {
            o.Kind = 'i';
            if (Number(s[1..], out o.Imm)) return o;
            if (!Symbol(s[1..], ref o)) throw Fail($"the immediate '{s}'");
            (o.SymAdd, o.Imm) = (o.Imm, 0x10000000);
            return o;
        }
        if (s[0] == '%' && !s.Contains(':'))
            return RegOperand(s, ref o) ? o : throw Invalid($"unknown register '{s}'");
        if (s.Length > 4 && s[0] == '%' && s[3] == ':')
        {
            o.Seg = s[1..3].ToString().ToLowerInvariant() switch
            {
                "fs" => 0x64, "gs" => 0x65, "ds" => 0, "es" => 0x26, "cs" => 0x2E, "ss" => 0, _ => throw Fail($"the segment '{s}'"),
            };
            s = s[4..].Trim();
        }
        int open = -1;
        for (int k = 0; k < s.Length && open < 0; k++)
            if (s[k] == '(' && s[(k + 1)..].TrimStart() is ['%' or ',', ..]) open = k;
        ReadOnlySpan<char> disp = (open < 0 ? s : s[..open]).Trim();
        if (open >= 0 && disp.Length > 1 && disp[^1] == '+') disp = disp[..^1].Trim();
        o.Kind = 'm';
        if (open < 0 && o.Seg == 0)
        {
            o.Label = disp.ToString();
            if (!Number(disp, out o.Imm)) o.Kind = 'l';
            return o;
        }
        if (disp.Length > 0 && !Number(disp, out o.Imm))
        {
            if (!Symbol(disp, ref o)) throw Fail($"the operand '{s}'");
            o.SymAdd = o.Imm;
        }
        if (open < 0) return o;
        if (s[^1] != ')') throw Invalid($"malformed operand '{s}'");
        int part = 0;
        foreach (Range at in s[(open + 1)..^1].Split(','))
        {
            ReadOnlySpan<char> f = s[(open + 1)..^1][at].Trim();
            int p = part++;
            if (f.Length == 0) continue;
            var r = new Operand();
            if (p == 2) o.Scale = Number(f, out long c) && c is 1 or 2 or 4 or 8 ? (int)c : throw Invalid($"bad scale in '{s}'");
            else if (p == 0 && f is "%rip") o.Rip = true;
            else if (p > 2 || !RegOperand(f, ref r)) throw Invalid($"the address register in '{s}'");
            else if (p == 1 && r.Vec) (o.Index, o.Cls) = (r.Reg, r.Cls);
            else if (r.Cls is not (8 or 4) || (p == 1 && o.Base >= 0 && r.Cls != (o.Addr32 ? 4 : 8))) throw Invalid($"the address register in '{s}'");
            else
            {
                if (p == 0) o.Base = r.Reg; else o.Index = r.Reg;
                o.Addr32 = r.Cls == 4;
            }
        }
        if (o.Index == 4 && o.Cls == 0) throw Invalid("rsp cannot be an index register");
        return o;
    }

    // ---- encoding ----

    private bool _disp32;

    private void ModRm(int reg, in Operand m)
    {
        reg &= 7;
        if (m.Kind == 'r') { Byte(0xC0 | reg << 3 | m.Reg & 7); return; }
        bool sym = m.HasSym;
        int sc = System.Numerics.BitOperations.Log2((uint)m.Scale) << 6;
        void Disp(in Operand m, char kind)
        {
            if (sym) SymFixup(m, kind);
            Imm(sym ? 0 : m.Imm, 4);
        }
        if (m.Rip) { Byte(reg << 3 | 5); Disp(m, 'r'); return; }
        if (m.Base < 0)
        {
            if (!sym && m.Imm != (int)m.Imm) throw Invalid("displacement out of range");
            Byte(reg << 3 | 4);
            Byte(sc | (m.Index < 0 ? 4 : m.Index & 7) << 3 | 5);
            Disp(m, 'a');
            return;
        }
        int mod = sym ? 2 : m.Imm == 0 && (m.Base & 7) != 5 ? 0 : m.Imm == (sbyte)m.Imm && !_disp32 ? 1 : 2;
        bool sib = m.Index >= 0 || (m.Base & 7) == 4;
        Byte(mod << 6 | reg << 3 | (sib ? 4 : m.Base & 7));
        if (sib) Byte(sc | (m.Index < 0 ? 4 : m.Index & 7) << 3 | m.Base & 7);
        if (mod == 2) Disp(m, 'a');
        else if (mod == 1) Imm(m.Imm, 1);
    }

    private static int RexBits(in Operand m) => m.Kind == 'r' ? m.Reg >> 3 & 1 : (m.Index >= 8 ? 2 : 0) | (m.Base >= 8 ? 1 : 0);
    private static bool Low8(in Operand o) => o is { Kind: 'r', Cls: 1, High: false, Reg: >= 4 and < 8 };

    private void Prefixes(in Operand m)
    {
        if (m.Kind is not ('r' or 'm')) throw Fail("this operand combination");
        if (m.Kind != 'm') return;
        if (m.Seg != 0) Byte(m.Seg);
        if (m.Addr32) Byte(0x67);
    }

    private static readonly Operand s_none = new();

    /// <summary>A legacy encoding; <paramref name="ext"/>: the opcode's extension, when no register goes there.</summary>
    private void Legacy(int size, int prefix, ReadOnlySpan<byte> opcode, in Operand reg, in Operand m, int ext = -1)
    {
        Prefixes(m);
        if (size == 2) Byte(0x66);
        if (prefix != 0) Byte(prefix);
        bool has = ext < 0;
        int rex = (size == 8 ? 8 : 0) | (has && reg.Reg >= 8 ? 4 : 0) | RexBits(m);
        if (rex != 0 || Low8(m) || (has && Low8(reg)))
        {
            if ((m.Kind == 'r' && m.High) || (has && reg.High)) throw Invalid("ah/bh/ch/dh cannot be used with a REX prefix");
            Byte(0x40 | rex);
        }
        Bytes(opcode);
        ModRm(has ? reg.Reg : ext, m);
    }

    private void Vex(int pp, int map, bool w, bool l, int v, int opcode, int reg, in Operand m)
    {
        Prefixes(m);
        int xb = RexBits(m), last = (~v & 15) << 3 | (l ? 4 : 0) | pp;
        if (map == 1 && !w && xb == 0)
        {
            Byte(0xC5);
            Byte((reg < 8 ? 0x80 : 0) | last);
        }
        else
        {
            Byte(0xC4);
            Byte((reg < 8 ? 0x80 : 0) | (~xb & 3) << 5 | map);
            Byte((w ? 0x80 : 0) | last);
        }
        Byte(opcode);
        ModRm(reg, m);
    }

    private void Evex(int pp, int map, bool w, int ll, int v, int opcode, int reg, in Operand m, in Operand last, int n)
    {
        Prefixes(m);
        int b = m.Kind == 'r' ? m.Reg : Math.Max(m.Base, 0);
        bool x = m.Kind == 'r' ? m.Reg > 15 : m.Index >= 8;
        Byte(0x62);
        Byte(((reg & 8) != 0 ? 0 : 0x80) | (x ? 0 : 0x40) | ((b & 8) != 0 ? 0 : 0x20) | ((reg & 16) != 0 ? 0 : 0x10) | map);
        Byte((w ? 0x80 : 0) | (~v & 15) << 3 | 4 | pp);
        Byte((last.Zero ? 0x80 : 0) | ll << 5 | (m.Broadcast != 0 ? 0x10 : 0) | ((v & 16) != 0 ? 0 : 8) | last.Mask);
        Byte(opcode);
        Operand d = m;
        if (m.Kind == 'm' && m.Base >= 0 && !m.Rip && !m.HasSym && m.Imm != 0)
        {
            _disp32 = m.Imm % n != 0 || m.Imm / n != (sbyte)(m.Imm / n);
            if (!_disp32) d.Imm = m.Imm / n;
        }
        ModRm(reg, d);
        _disp32 = false;
    }

    private void Imm8(long v) => Imm(v is >= -128 and <= 255 ? v : throw Invalid("immediate out of range"), 1);

    private Operand _symImm;            // the operand that is a symbol's address as an immediate, until it is placed
    private bool _hasSymImm;

    private void ImmSized(long v, int size)
    {
        if (_hasSymImm && v == _symImm.Imm && size >= 4)
        {
            SymFixup(_symImm, 'a');
            _hasSymImm = false;
            Imm(0, 4);
            return;
        }
        if (size >= 4 && !Fits32(v, size)) throw Invalid("immediate out of range");
        Imm(v, Math.Min(size, 4));
    }

    private static bool Fits32(long v, int size) => v == (int)v || (size == 4 && v == (uint)v);

    // ---- statements ----

    private void Statement(string line)
    {
        ReadOnlySpan<char> s = line;
        while (true)
        {
            s = s.Trim();
            if (s.Length == 0) return;
            int k = 0;
            while (k < s.Length && NameChar(s[k])) k++;
            if (k > 0 && k < s.Length && s[k] == ':')
            {
                Labels.Add(new AsmLabel(s[..k].ToString(), _s, _s.Bytes.Count, _statement));
                s = s[(k + 1)..];
                continue;
            }
            string name = s[..k].ToString().ToLowerInvariant();
            ReadOnlySpan<char> rest = s[k..].Trim();
            if (name.Length == 0) throw Fail($"the statement '{s}'");
            if (name[0] == '.') { Directive(name, rest); return; }
            if (_s.Kind == AsmSectionKind.Skip) return;
            if (name is "stos" or "lods" or "scas")
                foreach (Range at in rest.Split(','))
                    if (rest[at].Trim() switch { "%al" => 'b', "%ax" => 'w', "%eax" => 'l', "%rax" => 'q', _ => ' ' } is not ' ' and char z) { name += z; break; }
            if (rest.Length == 0 && name is "movsd" or "cmpsd") name = name[..4] + "l";
            bool ret = name is "ret" or "retq";
            if (AttTables.Fixed.TryGetValue(name, out byte[]? bytes) && (rest.Length == 0 || (name != "nop" && !ret)))
            {
                Bytes(bytes);
                if (name is "lock" or "rep" or "repe" or "repz" or "repne" or "repnz" or "data16") { s = rest; continue; }
                if (rest.Length > 0 && !StringOperands(name, rest.ToString())) throw Invalid($"unexpected operands for '{name}'");
                return;
            }
            var ops = new List<Operand>();
            for (int p = 0, depth = 0, start = 0; p <= rest.Length && rest.Length > 0; p++)
            {
                if (p + 2 < rest.Length && rest[p] == '\'' && rest[p + 2] == '\'') p += 2;
                if (p < rest.Length && rest[p] == '(') depth++;
                if (p < rest.Length && rest[p] == ')') depth--;
                if (p < rest.Length && (rest[p] != ',' || depth != 0)) continue;
                ops.Add(ParseOperand(rest[start..p]));
                start = p + 1;
            }
            Instruction(name, ops);
            if (_hasSymImm) throw Fail("a symbol as this instruction's immediate");
            return;
        }
    }

    /// <summary>Whether what is written after a string instruction is what it uses anyway.</summary>
    private static bool StringOperands(string name, string rest)
    {
        if (name.Length != 5 || name[..4] is not ("movs" or "cmps" or "stos" or "lods" or "scas")) return false;
        rest = rest.Replace(" ", "").Replace("\t", "").Replace("%ds:(%rsi)", "(%rsi)").Replace("%es:(%rdi)", "(%rdi)");
        string acc = name[4] switch { 'b' => "%al", 'w' => "%ax", 'l' => "%eax", _ => "%rax" };
        return name[..4] switch
        {
            "movs" => rest == "(%rsi),(%rdi)",
            "cmps" => rest == "(%rdi),(%rsi)",
            "stos" => rest == "(%rdi)" || rest == acc + ",(%rdi)",
            "lods" => rest == "(%rsi)" || rest == "(%rsi)," + acc,
            _ => rest == "(%rdi)" || rest == "(%rdi)," + acc,
        };
    }

    private void Instruction(string name, List<Operand> ops)
    {
        if (name == "sha256rnds2" && ops.Count == 3 && ops[0] is { Vec: true, Reg: 0 }) ops.RemoveAt(0);
        _hasSymImm = false;
        int mems = 0;
        bool gather = false, got = false, vec = false;
        bool jump = name[0] == 'j' || name.StartsWith("call") || name.StartsWith("loop");
        for (int k = 0; k < ops.Count; k++)
        {
            if (ops[k].Kind == 'l' && !jump) ops[k] = SymbolOperand(ops[k]);
            Operand o = ops[k];
            if (o.Kind == 'i' && o.HasSym) (_symImm, _hasSymImm) = (o, true);
            if (o.Kind is 'm' or 'l') mems++;
            gather |= o.Kind == 'm' && o.Cls != 0;
            got |= o.Got;
            vec |= o.Vec;
        }
        if (mems > 1) throw Invalid($"too many memory references for '{name}'");
        if (gather) { Gather(name, ops); return; }
        if (got)
        {
            // Everything is within 2 GB: the address itself, not where it is stored.
            if (name is not ("mov" or "movq") || ops.Count != 2 || !ops[0].Rip || ops[1] is not { Gpr: true, Cls: 8 })
                throw Fail("@GOTPCREL other than in 'movq sym@GOTPCREL(%rip), %reg'");
            name = "leaq";
        }
        if (X87(name, ops) || KMask(name, ops) || Extend(name, ops) || Vector(name, ops, 0)) return;
        if (General(name, 0, ops)) { CheckSizes(name, 0, ops); return; }
        int size = name[^1] switch { 'b' => 1, 'w' => 2, 'l' => 4, 'q' => 8, _ => 0 };
        if (size != 0 && name.Length > 1)
        {
            string stem = name[..^1];
            if ((vec || (ops.Count == 2 && ops[0].Kind == 'm' && ops[1].Gpr)) && Vector(stem, ops, size)) return;
            if (General(stem, size, ops)) { CheckSizes(stem, size, ops); return; }
        }
        throw Fail($"the instruction '{name}'");
    }

    private static void CheckSizes(string name, int size, List<Operand> ops)
    {
        if (IsShift(name) || name == "crc32") return;
        foreach (Operand o in ops)
        {
            if (!o.Gpr) continue;
            if (size == 0) size = o.Cls;
            if (o.Cls != size) throw Invalid($"operand type mismatch for '{name}'");
        }
    }

    // ---- directives ----

    private static int DataWidth(string d) => d switch
    {
        ".byte" => 1, ".word" or ".short" or ".value" or ".2byte" or ".hword" => 2, ".long" or ".int" or ".4byte" => 4, ".quad" or ".8byte" => 8, _ => 0,
    };

    private static long NumberOr(ReadOnlySpan<char> s, string directive) =>
        Number(s.Trim(), out long v) ? v : throw Fail($"'{s.Trim()}' in '{directive}' (not a number)");

    private void Directive(string name, ReadOnlySpan<char> arg)
    {
        string[] args = [.. arg.ToString().Split(',').Select(a => a.Trim())];
        switch (name)
        {
            case ".text": Enter(AsmSectionKind.Text); return;
            case ".data" or ".bss" or ".rodata": Enter(AsmSectionKind.Data); return;
            case ".section" or ".pushsection":
                if (name == ".pushsection") _pushed.Push(_s);
                Enter(SectionKind(args));
                return;
            case ".popsection":
                if (!_pushed.TryPop(out AsmSection? to)) throw Invalid("'.popsection' without '.pushsection'");
                (_previous, _s) = (_s, to);
                return;
            case ".previous": (_previous, _s) = (_s, _previous); return;
            case ".globl" or ".global": foreach (string n in args) Globals.Add(n); return;
            case ".weak": foreach (string n in args) Weak.Add(n); return;
            case ".intel_syntax": throw Fail("Intel syntax");
            case ".type" or ".size" or ".local" or ".symver" or ".file" or ".loc" or ".ident" or ".hidden" or ".internal" or ".protected"
                or ".extern" or ".att_syntax" or ".code64" or ".arch" or ".addrsig": return;
        }
        if (name.StartsWith(".cfi_") || _s.Kind == AsmSectionKind.Skip) return;
        switch (name)
        {
            case ".p2align" or ".align" or ".balign": AlignTo(name, args); return;
            case ".comm" or ".lcomm":
            {
                if (args.Length < 2) throw Invalid($"'{name}' needs a name and a size");
                AsmSection d = Section(AsmSectionKind.Data);
                int a = args.Length > 2 ? (int)Math.Clamp(NumberOr(args[2], name), 1, 4096) : 16;
                d.Align = Math.Max(d.Align, a);
                while (d.Bytes.Count % a != 0) d.Bytes.Add(0);
                Labels.Add(new AsmLabel(args[0], d, d.Bytes.Count, _statement));
                if (name == ".comm") { Globals.Add(args[0]); Weak.Add(args[0]); }
                d.Bytes.AddRange(new byte[Count(args[1], name)]);
                return;
            }
            case ".zero" or ".space" or ".skip" or ".fill":
            {
                bool fill = name == ".fill";
                int n = Count(args[0], name), size = fill && args.Length > 1 ? (int)Math.Min(NumberOr(args[1], name), 8) : 1;
                long v = args.Length > (fill ? 2 : 1) ? NumberOr(args[fill ? 2 : 1], name) : 0;
                Count((n * (long)size).ToString(CultureInfo.InvariantCulture), name);
                for (int k = 0; k < n; k++) Imm(v, size);
                return;
            }
            case ".ascii" or ".asciz" or ".string":
                for (ReadOnlySpan<char> r = arg; ;)
                {
                    Quoted(ref r);
                    if (name != ".ascii") Byte(0);
                    r = r.Trim();
                    if (r.Length == 0) return;
                    if (r[0] != ',') throw Invalid($"'{r}' after a string");
                    r = r[1..].Trim();
                }
            case ".incbin":
            {
                int from = _s.Bytes.Count;
                Quoted(ref arg);
                string path = Encoding.UTF8.GetString([.. _s.Bytes[from..]]);
                _s.Bytes.RemoveRange(from, _s.Bytes.Count - from);
                byte[] all = (_readFile ?? throw Fail("'.incbin' here"))(path);
                string[] more = arg.ToString().Split(',');
                long skip = more.Length > 1 ? NumberOr(more[1], name) : 0, count = more.Length > 2 ? NumberOr(more[2], name) : 0;
                if (count == 0) count = all.Length - skip;
                if (skip < 0 || count < 0 || skip + count > all.Length) throw Invalid($"skip or count beyond the end of '{path}'");
                Bytes(all.AsSpan((int)skip, (int)count));
                return;
            }
            case ".double" or ".float" or ".single":
                foreach (string a in args)
                {
                    if (!double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) throw Fail($"'{a}' in '{name}'");
                    if (name == ".double") Imm(BitConverter.DoubleToInt64Bits(x), 8);
                    else Imm(BitConverter.SingleToInt32Bits(float.Parse(a, CultureInfo.InvariantCulture)), 4);
                }
                return;
        }
        int width = DataWidth(name);
        if (width == 0) throw Fail($"the directive '{name}'");
        foreach (string a in args)
        {
            var o = new Operand();
            if (Number(a, out long v)) Imm(v, width);
            else if (Symbol(a, ref o) && (width >= 4 || o.Minus.Length > 0))
            {
                o.SymAdd = o.Imm;
                SymFixup(o, width == 8 ? 'q' : 'a', width);
                Imm(0, width);
            }
            else throw Fail($"the value '{a}' in '{name}'");
        }
    }

    private void Enter(AsmSectionKind k) => (_previous, _s) = (_s, Section(k));

    private static int Count(string s, string name) => NumberOr(s, name) is >= 0 and <= 1 << 30 and long n ? (int)n : throw Fail($"'{name}' of {s} bytes");

    private static AsmSectionKind SectionKind(string[] args)
    {
        string n = args[0].Trim('"'), flags = args.Length > 1 && args[1].StartsWith('"') ? args[1].Trim('"') : "";
        if (n.StartsWith(".note") || n.StartsWith(".comment") || n.StartsWith(".debug") || n.StartsWith(".eh_frame") || n.StartsWith(".discard")
            || (n.StartsWith(".gnu") && !n.StartsWith(".gnu.linkonce"))) return AsmSectionKind.Skip;
        if (n.StartsWith(".text") || flags.Contains('x')) return AsmSectionKind.Text;
        return n.StartsWith(".tdata") || n.StartsWith(".tbss") || flags.Contains('T') ? AsmSectionKind.Tls : AsmSectionKind.Data;
    }

    private void AlignTo(string name, string[] args)
    {
        long n = NumberOr(args[0].Length == 0 ? "0" : args[0], name);
        long fill = args.Length > 1 && args[1].Length > 0 ? NumberOr(args[1], name) : _s.Kind == AsmSectionKind.Text ? 0x90 : 0;
        long most = args.Length > 2 && args[2].Length > 0 ? NumberOr(args[2], name) : 0;
        if (n < 0 || n > 4096 || args.Length > 3 || (name == ".p2align" ? n > 12 : (n & (n - 1)) != 0)) throw Invalid("bad alignment");
        int to = name == ".p2align" ? 1 << (int)n : (int)Math.Max(n, 1);
        _s.Align = Math.Max(_s.Align, to);
        if (most > 0 && (-_s.Bytes.Count & (to - 1)) > most) return;
        while (_s.Bytes.Count % to != 0) Byte((int)fill);
    }

    /// <summary>Puts the string that <paramref name="s"/> starts with into the section.</summary>
    private void Quoted(ref ReadOnlySpan<char> s)
    {
        if (s.Length == 0 || s[0] != '"') throw Invalid($"'{s}' is not a string");
        int i = 1;
        for (; i < s.Length && s[i] != '"'; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { Byte(c); continue; }
            c = s[++i];
            int n = 0;
            if (c is >= '0' and <= '7')
            {
                for (int k = 0; k < 3 && i < s.Length && s[i] is >= '0' and <= '7'; k++) n = n * 8 + s[i++] - '0';
                i--;
                Byte(n);
            }
            else if (c is 'x' or 'X')
            {
                while (i + 1 < s.Length && char.IsAsciiHexDigit(s[i + 1])) n = n * 16 + Convert.ToInt32(s[++i].ToString(), 16);
                Byte(n);
            }
            else Byte(c switch { 'n' => 10, 't' => 9, 'r' => 13, 'b' => 8, 'f' => 12, 'v' => 11, _ => c });
        }
        if (i >= s.Length) throw Invalid("a string without its end");
        s = s[(i + 1)..];
    }

    // ---- a whole text ----

    /// <summary>Assembles <paramref name="text"/>, whose characters are bytes. Throws <see cref="AsmError"/>.</summary>
    public void Run(string text, Func<string, byte[]>? readFile = null)
    {
        _readFile = readFile;
        if (text.Contains('.') || text.Contains('=')) text = AsmMacros.Expand(text, Aliases);
        var line = new StringBuilder();
        void Flush()
        {
            int from = _fixups.Count;
            Statement(line.ToString());
            foreach (ref Fixup f in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_fixups)[from..])
                if (f.Kind == 'r') f.After = f.Section.Bytes.Count - f.At - 4;
            line.Clear();
            _statement++;
        }
        for (int p = 0; p < text.Length; p++)
        {
            char c = text[p], next = p + 1 < text.Length ? text[p + 1] : '\0';
            if (c == '\'' && next != 0)
            {
                line.Append(c).Append(text[++p]);
                if (text[p] == '\\' && p + 1 < text.Length) line.Append(text[++p]);
                if (p + 1 < text.Length && text[p + 1] == '\'') line.Append(text[++p]);
            }
            else if (c == '#' || (c == '/' && next == '/'))
            {
                while (p < text.Length && text[p] != '\n') p++;
                Flush();
                Line++;
            }
            else if (c == '/' && next == '*')
            {
                int e = text.IndexOf("*/", p + 2, StringComparison.Ordinal);
                Line += text.AsSpan(p, (e < 0 ? text.Length : e) - p).Count('\n');
                p = e < 0 ? text.Length : e + 1;
                line.Append(' ');
            }
            else if (c == '"')
            {
                for (line.Append(c); ++p < text.Length && text[p] != '"';)
                {
                    line.Append(text[p]);
                    if (text[p] == '\\' && p + 1 < text.Length) line.Append(text[++p]);
                }
                line.Append('"');
            }
            else if (c is '\n' or ';')
            {
                Flush();
                if (c == '\n') Line++;
            }
            else line.Append(c);
        }
        Flush();
        Line = 0;
        ResolveFixups();
    }

    private void ResolveFixups()
    {
        ILookup<string, AsmLabel> named = Labels.ToLookup(l => l.Name);
        AsmLabel? Find(string name, int statement)
        {
            if (name.Length < 2 || !char.IsAsciiDigit(name[0]) || name[^1] is not ('b' or 'f')) return named[name].LastOrDefault();
            IEnumerable<AsmLabel> all = named[name[..^1]];
            return name[^1] == 'f' ? all.FirstOrDefault(l => l.Statement > statement) : all.LastOrDefault(l => l.Statement <= statement);
        }
        foreach (Fixup f in _fixups)
        {
            AsmLabel? to = Find(f.Name, f.Statement);
            Span<byte> at = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(f.Section.Bytes)[f.At..];
            if (f.Kind is >= '1' and <= '8')
            {
                AsmLabel? minus = Find(f.Minus, f.Statement);
                if (to == null || minus == null || to.Section != minus.Section)
                {
                    // Against a place in this section: what a relative relocation holds.
                    if (f.Kind != '4' || minus == null || minus.Section != f.Section) throw Fail($"the difference '{f.Name}-{f.Minus}'");
                    Refs.Add(new AsmRef(f.Section, f.At, 'r', f.Add + f.At - minus.At + 4, f.Name, to));
                    continue;
                }
                long v = to.At - minus.At + f.Add;
                for (int k = 0; k < f.Kind - '0'; k++) at[k] = (byte)(v >> 8 * k);
                continue;
            }
            if (to == null || to.Section != f.Section || f.Kind is 'a' or 'q' or 't')
            {
                if (f.Kind == 's') throw Fail($"a short jump to '{f.Name}'");
                if (to == null && char.IsAsciiDigit(f.Name[0])) throw Invalid($"undefined label '{f.Name}'");
                Refs.Add(new AsmRef(f.Section, f.At, f.Kind, f.Add - f.After, f.Name, to));
                continue;
            }
            long rel = to.At + f.Add - (f.At + (f.Kind == 's' ? 1 : 4) + f.After);
            if (f.Kind != 's') BinaryPrimitives.WriteInt32LittleEndian(at, (int)rel);
            else at[0] = rel == (sbyte)rel ? (byte)rel : throw Invalid($"jump target out of range of '{f.Name}'");
        }
    }

    // ---- registers ----

    private static readonly string[] Gpr64 = ["rax", "rcx", "rdx", "rbx", "rsp", "rbp", "rsi", "rdi"];
    private static readonly string[] Gpr8 = ["al", "cl", "dl", "bl", "spl", "bpl", "sil", "dil"];

    public static bool Register(string s, out int num, out int cls)
    {
        (num, cls) = (0, 0);
        if (s is ['k', >= '0' and <= '7']) { (num, cls) = (s[1] - '0', 9); return true; }
        if (s.Length is 4 or 5 && s[0] is 'x' or 'y' or 'z' && s.AsSpan(1, 2) is "mm")
        {
            cls = s[0] == 'x' ? 16 : s[0] == 'y' ? 32 : 64;
            return int.TryParse(s.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out num) && num < 32;
        }
        for (int k = 0; k < 8; k++)
        {
            string r = Gpr64[k];
            cls = s == r ? 8 : s.Length == 3 && s[0] == 'e' && s.AsSpan(1).SequenceEqual(r.AsSpan(1)) ? 4 : s.AsSpan().SequenceEqual(r.AsSpan(1)) ? 2 : s == Gpr8[k] ? 1 : 0;
            if (cls != 0) { num = k; return true; }
        }
        if (s.Length < 2 || s[0] != 'r' || !char.IsAsciiDigit(s[1])) return false;
        int n = s.Length > 2 && char.IsAsciiDigit(s[2]) ? 3 : 2;
        num = int.Parse(s.AsSpan(1, n - 1), CultureInfo.InvariantCulture);
        cls = s[n..] switch { "" => 8, "d" => 4, "w" => 2, "b" => 1, _ => 0 };
        return cls != 0 && num is >= 8 and <= 15;
    }

    public static string RegisterName(int num, int size) => num >= 8
        ? "r" + num + (size == 8 ? "" : size == 4 ? "d" : size == 2 ? "w" : "b")
        : size switch { 8 => Gpr64[num], 4 => "e" + Gpr64[num][1..], 2 => Gpr64[num][1..], _ => Gpr8[num] };
}
