using System.Numerics;
using System.Text;
using Ftlc.Backend;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>The machine code of a function that is written in assembly.</summary>
public sealed class AsmCode
{
    public byte[] Bytes = [];
    public CodeReloc[] Relocs = [];
    public int Align;
    /// <summary>May stand in the caller in place of the call: nothing in it depends on where it is.</summary>
    public bool Inline;
    /// <summary>Why it cannot be assembled: an error only when it is reached.</summary>
    public CompileError? Error;
}

// Inline and file-scope asm. The statement becomes a function of its own: it takes the operands from where the C calling
// convention or a buffer has them, runs the text, and gives the results back.
public sealed partial class Parser
{
    private sealed class AsmOperand
    {
        public required string Constraint, Name;
        public required Expr E;
        public bool Out, In;
        public char Kind;               // r, x, k (registers), m (memory), i (constant), f (flag), t (x87)
        public int Reg = -1, Match = -1, Slot;
        public bool Abcd;
        public long Imm;
        public string Symbol = "", Condition = "";
    }

    private sealed class AsmText
    {
        public required AttAssembler Text;
        public required Func? Code;
        public required int Unit, Pos;
        public Dictionary<string, Const> Operands = [];
    }

    private readonly List<AsmText> _asm = [];
    private readonly Dictionary<(string, int), Func> _asmFuncs = [];

    private string AsmString()
    {
        if (K != Tok.Str) throw Err($"expected a string before {Shown()}");
        Expr s = StringLiteral();
        return Encoding.Latin1.GetString(s.V!.Data.AsSpan(0, s.V.Data!.Length - 1));
    }

    private Stmt AsmStatement()
    {
        int pos = P;
        Advance();
        while (AcceptKw(Kw.Volatile) || AcceptKw(Kw.Inline) || AcceptKw(Kw.Goto)) { }
        Expect(Tok.LParen);
        string text = AsmString();
        var ops = new List<AsmOperand>();
        var clobbers = new List<string>();
        var labels = new List<LabelDef>();
        for (int part = 0; K != Tok.RParen;)
        {
            if (Accept(Tok.ColonColon)) part += 2;
            else if (Accept(Tok.Colon)) part++;
            else throw Err($"expected ':' or ')' before {Shown()}");
            if (K is Tok.Colon or Tok.ColonColon or Tok.RParen) continue;
            do
            {
                if (part == 3) clobbers.Add(AsmString());
                else if (part > 3) labels.Add(LabelNamed(Ident(), P));
                else ops.Add(AsmOperandOf(part == 1));
            } while (Accept(Tok.Comma));
        }
        Expect(Tok.RParen);
        Expect(Tok.Semi);
        int outs = ops.FindIndex(o => !o.Out);
        if (outs < 0) outs = ops.Count;
        // A named matching constraint means the output's number.
        foreach (AsmOperand o in ops)
            for (int b; (b = o.Constraint.IndexOf('[')) >= 0;)
            {
                int e = o.Constraint.IndexOf(']', b), k = e < 0 ? -1 : ops.FindIndex(x => x.Out && x.Name == o.Constraint[(b + 1)..e]);
                if (k < 0) throw Err(pos, "undefined named operand in an asm constraint");
                o.Constraint = o.Constraint[..b] + k + o.Constraint[(e + 1)..];
            }
        if (labels.Count == 0 && text.AsSpan().Trim().Length == 0 && AsmBarrier(ops, outs, pos) is { } barrier) return barrier;
        if (_runtime && text == "divq %4") return DivQ(ops, pos);
        if (Target.Current.Arch != Arch.X64) return OtherMachine(text, pos);
        return AsmCall(text, ops, clobbers, labels, pos);
    }

    /// <summary>Only x86-64 has an assembler. Of ARM64's instructions, those without operands that programs write.</summary>
    private Stmt OtherMachine(string text, int pos)
    {
        string t = Target.Current.Arch != Arch.A64 ? "" : string.Join(' ', text.ToLowerInvariant().Split([' ', '\t', '\n', ';'], StringSplitOptions.RemoveEmptyEntries));
        if (t is "nop" or "yield") return AsmBarrier([], 0, pos)!;
        if (t is not ("brk" or "brk #0" or "brk 0" or ".inst 0xd4200000" or "dmb ish" or "dmb sy" or "dsb ish" or "dsb sy")) return AsmRefused(NoAsm(pos), pos);
        return new Stmt(StmtKind.Expr, pos)
        {
            E = t switch
            {
                "brk" or "brk #0" or "brk 0" or ".inst 0xd4200000" => Special("trap", CType.Void, pos),
                _ => Cast(Asm(AsmKind.Mfence, 0, pos), CType.Void),
            },
        };
    }

    private CompileError NoAsm(int pos) => Err(pos, $"FTLC does not support inline assembly for the target {Target.Current.Name}");

    private AsmOperand AsmOperandOf(bool isOut)
    {
        string name = "";
        if (Accept(Tok.LBracket)) { name = _names.Name(Ident()); Expect(Tok.RBracket); }
        string c = AsmString();
        Expect(Tok.LParen);
        int pos = P;
        Expr e = Expression();
        Expect(Tok.RParen);
        if (isOut)
        {
            if (c.AsSpan().IndexOfAny('=', '+') < 0) throw Err(pos, "an output constraint without '='");
            if (!e.IsLvalue) throw Err(pos, "an asm output must be an lvalue");
        }
        else
        {
            if (c.AsSpan().IndexOfAny('=', '+') >= 0) throw Err(pos, "an input constraint with '=' or '+'");
            if (!(e.IsLvalue && e.Ty.Kind != TypeKind.Array && c.AsSpan().IndexOfAny("moV") >= 0)) e = Rvalue(e);
        }
        return new AsmOperand { Constraint = c, Name = name, E = e, Out = isOut, In = !isOut || c.Contains('+') };
    }

    private Stmt BlockOf(int pos) => new(StmtKind.Block, pos) { Items = [] };
    private static void Do(Stmt block, Expr e) => block.Items!.Add(new Stmt(StmtKind.Expr, e.Pos) { E = e });

    /// <summary>An empty template: nothing moves, but the values pass through what the optimizer cannot see. Null: needs the general way.</summary>
    private Stmt? AsmBarrier(List<AsmOperand> ops, int outs, int pos)
    {
        var tied = new Expr?[outs];
        for (int k = 0; k < ops.Count; k++)
        {
            AsmOperand o = ops[k];
            if (o.Constraint.Contains('@') || (o.Constraint.AsSpan().IndexOfAny("tu") >= 0 && o.E.Ty.IsFloat)) return null;
            if (k < outs) { MakeAddrOfAny(o.E); continue; }
            if (int.TryParse(o.Constraint, out int n))
            {
                if ((uint)n >= (uint)outs) throw Err(pos, "a matching constraint without its output");
                tied[n] = o.E;
            }
            else if (o.Constraint is "i" or "n" && !TryConstInt(o.E, out _) && !(Eval(o.E, out Const c) && c.IsAddress)) return null;
        }
        var b = BlockOf(pos);
        for (int k = 0; k < outs; k++) if (tied[k] is { } t) Do(b, MakeAssign(ops[k].E, CastFor(t, ops[k].E.Ty.Unq), pos));
        List<Expr> inputs = [.. ops.Skip(outs).Where(o => !char.IsAsciiDigit(o.Constraint.Length > 0 ? o.Constraint[0] : ' ')).Select(o => o.E)];
        b.Items!.Add(new Stmt(StmtKind.Asm, pos)
        {
            E = new Expr(ExprKind.Builtin, CType.Void, pos) { Name = "asm_barrier", Args = [.. ops.Take(outs).Select(o => o.E), .. inputs] },
        });
        return b;
    }

    /// <summary>What a register that holds <paramref name="e"/> holds as a value of another type.</summary>
    private Expr CastFor(Expr e, CType t) => CType.Same(e.Ty.Unq, t) ? e : Cast(e, t, true);

    private Stmt DivQ(List<AsmOperand> ops, int pos)
    {
        var b = BlockOf(pos);
        Expr Op(int k) { var (s, v) = Once(Cast(ops[k].E, CType.ULong)); Do(b, s); return VarRef(v, pos); }
        Expr lo = Op(2), hi = Op(3), by = Op(4);
        var (set, q) = Once(new Expr(ExprKind.Builtin, CType.Long, pos)
        {
            Name = "asm_op", I = AsmKind.DivQ, Args = [Cast(lo, CType.Long), Cast(hi, CType.Long), Cast(by, CType.Long)],
        });
        Do(b, set);
        Do(b, MakeAssign(ops[0].E, Cast(VarRef(q, pos), ops[0].E.Ty.Unq), pos));
        Expr rem = Binary(ExprKind.Sub, lo, Binary(ExprKind.Mul, Cast(VarRef(q, pos), CType.ULong), by, pos), pos);
        Do(b, MakeAssign(ops[1].E, Cast(rem, ops[1].E.Ty.Unq), pos));
        return b;
    }

    // ---- constraints ----

    private sealed class AsmRegisters
    {
        public uint Gpr = 1u << 4, Xmm, Mask = 1;

        public static int Take(ReadOnlySpan<int> order, ref uint used)
        {
            foreach (int r in order)
                if ((used >> r & 1) == 0) { used |= 1u << r; return r; }
            throw new AsmError("too many register operands");
        }
    }

    private static bool AsmRegister(string name, out int num, out int cls)
    {
        name = name.TrimStart('%').ToLowerInvariant();
        num = name is "ah" or "ch" or "dh" or "bh" ? "acdb".IndexOf(name[0]) : -1;
        cls = 1;
        return num >= 0 || AttAssembler.Register(name, out num, out cls);
    }

    private static bool InRange(string c, long v)
    {
        foreach (char l in c)
            if (l switch
                {
                    'I' => v is >= 0 and <= 31, 'J' => v is >= 0 and <= 63, 'K' => v is >= -128 and <= 127, 'L' => v is 0xFF or 0xFFFF or 0xFFFFFFFF,
                    'M' => v is >= 0 and <= 3, 'N' => v is >= 0 and <= 255, 'O' => v is >= 0 and <= 127, 'i' or 'n' or 'e' or 'g' or 'X' => v == (int)v,
                    'Z' => v == (uint)v, _ => false,
                }) return true;
        return false;
    }

    private void Classify(AsmOperand x, List<AsmOperand> before, AsmRegisters used)
    {
        string c = "";
        foreach (char ch in x.Constraint)
        {
            if (ch == ',') break;
            if (!"=+&%? !*#^".Contains(ch)) c += ch;
        }
        CType t = x.E.Ty;
        if (c.StartsWith("@cc"))
        {
            (x.Kind, x.Condition, x.In) = ('f', c[3..], false);
            return;
        }
        if (int.TryParse(c, out int n))
        {
            if ((uint)n >= (uint)before.Count || !before[n].Out) throw new AsmError("a matching constraint without its output", true);
            if (before[n].Kind is 'm' or 'f' or 'i') throw new AsmError($"the matching constraint \"{x.Constraint}\"");
            (x.Kind, x.Match) = (before[n].Kind, n);
            return;
        }
        bool gpr = false, mem = false, imm = false, xmm = false, constant = TryConstInt(x.E, out long v);
        for (int k = 0; k < c.Length; k++)
            switch (c[k])
            {
                case 'a' or 'A': x.Reg = 0; break;
                case 'c': x.Reg = 1; break;
                case 'd': x.Reg = 2; break;
                case 'b': x.Reg = 3; break;
                case 'S': x.Reg = 6; break;
                case 'D': x.Reg = 7; break;
                case 'Q': x.Abcd = c.AsSpan().IndexOfAny("rqRlg") < 0; gpr = true; break;
                case 'r' or 'q' or 'R' or 'l' or 'p' or 'U': gpr = true; break;
                case 'g' or 'X': gpr = imm = mem = true; break;
                case 'm' or 'o' or 'V' or '<' or '>': mem = true; break;
                case 'x' or 'v': xmm = true; break;
                case 'k': x.Kind = 'k'; break;
                case 't': (x.Kind, x.Reg) = ('t', 0); return;
                case 'u': (x.Kind, x.Reg) = ('t', 1); return;
                case 'Y' when k + 1 < c.Length:
                    k++;
                    if (c[k] == 'k') x.Kind = 'k';
                    else xmm = true;
                    if (c[k] == 'z') (x.Kind, x.Reg) = ('x', 0);
                    break;
                case 'i' or 'n' or 'e' or 'E' or 'F' or 's' or 'Z' or (>= 'I' and <= 'O'): imm = true; break;
                default: throw new AsmError($"the constraint \"{x.Constraint}\"");
            }
        if (x.Kind == 'k') return;
        bool scalar = t.IsInteger && !t.Is128 || t.IsPtr;
        if (imm && !x.Out && constant && (InRange(c, v) || (!gpr && x.Reg < 0 && !mem && !xmm)))
        {
            if (!InRange(c, v) && c.AsSpan().IndexOfAny("IJKLMNO") >= 0) throw new AsmError("impossible constraint in 'asm'", true);
            (x.Kind, x.Imm, x.Reg) = ('i', v, -1);
            return;
        }
        if (imm && !x.Out && !gpr && x.Reg < 0 && !mem && !xmm)
        {
            if (!Eval(x.E, out Const a) || (a.Base == null && a.Fn == null)) throw new AsmError("impossible constraint in 'asm'", true);
            x.Kind = 'i';
            x.Imm = 0;
            x.Symbol = ".Lftl_op";
            return;
        }
        if (x.Reg >= 0) x.Kind = x.Kind == 0 ? 'r' : x.Kind;
        else if (x.E is { Kind: ExprKind.Var, V: { Global: false, Label: { } reg } } && (gpr || xmm) && AsmRegister(reg, out int num, out int cls))
            (x.Kind, x.Reg) = (cls >= 16 ? 'x' : 'r', num);
        else if (gpr && (scalar || (t.Size is 1 or 2 or 4 or 8 && !xmm && !mem))) x.Kind = 'r';
        else if (xmm) x.Kind = 'x';
        else if (mem) x.Kind = 'm';
        else throw new AsmError($"the constraint \"{x.Constraint}\" for a '{t}'");
        if (x.Kind == 'r' && t.Size > 8) throw new AsmError($"the constraint \"{x.Constraint}\" for a '{t}'");
        if (x.Kind == 'r' && x.Reg >= 0) used.Gpr |= 1u << x.Reg;
        if (x.Kind == 'x' && x.Reg >= 0) used.Xmm |= 1u << x.Reg;
    }

    private static readonly int[] s_free = [0, 7, 6, 2, 10, 8, 9, 1, 11, 3, 12, 13, 14, 15];
    private static readonly int[] s_saved = [3, 12, 13, 14, 15, 0, 7, 11, 10, 9, 8, 6, 1, 2];
    private static readonly int[] s_arguments = [7, 6, 2, 1, 8, 9];
    private const uint CalleeSaved = 1u << 3 | 1u << 5 | 1u << 12 | 1u << 13 | 1u << 14 | 1u << 15;

    // ---- the statement as a function ----

    private Stmt AsmCall(string template, List<AsmOperand> ops, List<string> clobbers, List<LabelDef> labels, int pos)
    {
        try { return AsmCallOf(template, ops, clobbers, labels, pos); }
        catch (AsmError e)
        {
            var error = e.Invalid ? Err(pos, $"invalid inline assembly: {e.Message}") : Unsupported(pos, $"{e.Message} in inline assembly");
            // An operand that would be a constant if this were inlined, or what nobody calls in a header: only wrong when it runs.
            if (e.Invalid && !e.Message.StartsWith("impossible constraint")) throw error;
            return AsmRefused(error, pos);
        }
    }

    /// <summary>A statement that is an error if the program reaches it.</summary>
    private Stmt AsmRefused(CompileError error, int pos)
    {
        var f = new Func { Name = ".asm", Ty = CType.Function(CType.Void, [], false, false), Pos = pos, Static = true, NoInline = true, Asm = new AsmCode { Error = error } };
        return new Stmt(StmtKind.Expr, pos) { E = MakeCall(FuncPtr(f, pos), [], pos) };
    }

    private Stmt AsmCallOf(string template, List<AsmOperand> ops, List<string> clobbers, List<LabelDef> labels, int pos)
    {
        var used = new AsmRegisters();
        int x87Popped = 0;
        void Use(string name)
        {
            if (name.StartsWith("st") && name.Length is 2 or 5) x87Popped++;
            else if (AsmRegister(name, out int num, out int cls))
            {
                if (cls >= 16) used.Xmm |= 1u << num;
                else if (cls == 9) used.Mask |= 1u << num;
                else if (cls <= 8) used.Gpr |= 1u << num;
            }
        }
        foreach (string c in clobbers) Use(c);
        for (int p = 0; (p = template.IndexOf("%%", p, StringComparison.Ordinal)) >= 0;)
        {
            int e = p += 2;
            while (e < template.Length && char.IsAsciiLetterOrDigit(template[e])) e++;
            if (!template.AsSpan(p, e - p).StartsWith("st")) Use(template[p..e]);
        }
        for (int k = 0; k < ops.Count; k++) Classify(ops[k], ops[..k], used);
        if (ops.Exists(o => o.Abcd) || HighByte(template))
            foreach (AsmOperand o in ops)
                if (o is { Kind: 'r', Reg: < 0, Match: < 0 } && (used.Gpr & 15) != 15) o.Reg = AsmRegisters.Take([0, 2, 1, 3], ref used.Gpr);
        bool calls = template.Contains("call");

        // With few operands, all in registers: a plain function of them.
        bool direct = labels.Count == 0 && (used.Gpr & CalleeSaved) == 0;
        int inputs = 0, results = 0;
        foreach (AsmOperand o in ops)
        {
            if (o.Kind == 'i') continue;
            if (o.Kind is not ('r' or 'm') || o.E.Ty.IsMemory && o.Kind == 'r') direct = false;
            if (o.Kind == 'r' && o.Out) results++;
            if (o.Kind == 'm' || o.In) inputs++;
        }
        direct &= inputs <= 6 && results <= 1;
        var argument = new Dictionary<AsmOperand, int>();
        foreach (AsmOperand o in ops)
        {
            if (o.Kind is 'i' or 'f' or 't') continue;
            bool takes = o.Kind == 'm' || o.In;
            if (o.Match >= 0) o.Reg = ops[o.Match].Reg;
            else if (o.Reg < 0)
                o.Reg = o.Kind switch
                {
                    'x' => AsmRegisters.Take([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], ref used.Xmm),
                    'k' => AsmRegisters.Take([1, 2, 3, 4, 5, 6, 7], ref used.Mask),
                    _ => AsmRegisters.Take(direct && takes && (used.Gpr >> s_arguments[argument.Count] & 1) == 0 ? [s_arguments[argument.Count]] : s_free, ref used.Gpr),
                };
            if (takes && direct) argument.Add(o, argument.Count);
        }
        direct &= (used.Gpr & CalleeSaved) == 0;

        var s = new StringBuilder();
        int slots = 0, gotoSlot = 0, baseReg = -1;
        string At(int slot) => $"{slot * 8}(%{AttAssembler.RegisterName(baseReg, 8)})";
        string R64(int r) => "%" + AttAssembler.RegisterName(r, 8);
        var saved = new List<int>();
        bool align = false;
        if (direct)
        {
            align = calls;
            if (align) s.Append("subq $8, %rsp\n");
            MoveArguments(s, [.. argument.Select(a => (s_arguments[a.Value], a.Key.Reg)).Where(m => m.Item1 != m.Reg)]);
        }
        else
        {
            foreach (AsmOperand o in ops)
            {
                if (o.Kind == 'i') continue;
                if (o.E.Ty.Size > 8) slots += slots & 1;
                o.Slot = slots;
                slots += o.Kind is 'x' or 't' ? (int)(o.E.Ty.Size + 7) / 8 : 1;
            }
            gotoSlot = slots;
            if (labels.Count > 0) slots++;
            if (slots > 0) baseReg = AsmRegisters.Take(calls ? s_saved : s_free, ref used.Gpr);
            for (int r = 0; r < 16; r++) if ((used.Gpr & CalleeSaved) >> r << 31 != 0) saved.Add(r);
            foreach (int r in saved) s.Append($"pushq {R64(r)}\n");
            align = calls && (saved.Count & 1) == 0;
            if (align) s.Append("subq $8, %rsp\n");
            if (slots > 0 && baseReg != 7) s.Append($"movq %rdi, {R64(baseReg)}\n");
            foreach (AsmOperand o in ops)
            {
                if (o.Kind == 'm' || (o.Kind == 'r' && o.In)) s.Append($"movq {At(o.Slot)}, {R64(o.Reg)}\n");
                if (o.Kind == 'x' && o.In) XmmMove(s, o, At(o.Slot), true);
                if (o.Kind == 'k' && o.In) s.Append($"kmovq {At(o.Slot)}, %k{o.Reg}\n");
            }
        }
        int x87 = 0;
        foreach (AsmOperand o in ops.Where(o => o.Kind == 't' && o.In).OrderByDescending(o => o.Match >= 0 ? ops[o.Match].Reg : o.Reg))
        {
            s.Append($"fld{X87Suffix(o.E.Ty)} {At(o.Slot)}\n");
            if (o.Match < 0 && !o.Out) x87++;
        }

        var symbols = new Dictionary<string, Const>();
        Substitute(s, template, ops, labels, symbols);
        s.Append('\n');

        if (labels.Count > 0)
        {
            s.Append($"movq $0, {At(gotoSlot)}\njmp .Lftl_out\n");
            for (int k = 0; k < labels.Count; k++) s.Append($".Lftl_goto{k}: movq ${k + 1}, {At(gotoSlot)}\njmp .Lftl_out\n");
            s.Append(".Lftl_out:\n");
        }
        if (direct)
        {
            if (ops.Find(o => o is { Kind: 'r', Out: true, Reg: not 0 }) is { } o) s.Append($"movq {R64(o.Reg)}, %rax\n");
        }
        else
        {
            foreach (AsmOperand o in ops) if (o.Kind == 'f') s.Append($"set{o.Condition} {At(o.Slot)}\n");
            foreach (AsmOperand o in ops)
            {
                if (o.Kind == 'r' && o.Out) s.Append($"movq {R64(o.Reg)}, {At(o.Slot)}\n");
                if (o.Kind == 'x' && o.Out) XmmMove(s, o, At(o.Slot), false);
                if (o.Kind == 'k' && o.Out) s.Append($"kmovq %k{o.Reg}, {At(o.Slot)}\n");
            }
            foreach (AsmOperand o in ops.Where(o => o.Kind == 't' && o.Out).OrderBy(o => o.Reg)) s.Append($"fstp{X87Suffix(o.E.Ty)} {At(o.Slot)}\n");
            for (; x87 > x87Popped; x87--) s.Append("fstp %st(0)\n");
        }
        if (align) s.Append("addq $8, %rsp\n");
        for (int k = saved.Count; k-- > 0;) s.Append($"popq {R64(saved[k])}\n");
        s.Append("ret\n");

        Func f = AsmFunction(s.ToString(), direct ? inputs : slots > 0 ? 1 : 0, symbols, pos);
        return direct ? DirectCall(f, ops, argument, pos) : BufferCall(f, ops, slots, gotoSlot, labels, pos);
    }

    /// <summary>Whether the template names the second byte of a register.</summary>
    private static bool HighByte(string t)
    {
        for (int p = 0; p + 2 < t.Length; p++)
            if (t[p] == '%' && ((t[p + 1] == 'h' && (char.IsAsciiDigit(t[p + 2]) || t[p + 2] == '['))
                                || (t[p + 1] == '%' && p + 3 < t.Length && t[p + 3] == 'h' && "abcd".Contains(t[p + 2])))) return true;
        return false;
    }

    private static string X87Suffix(CType t) => t.Size switch { 4 => "s", 8 => "l", _ => "t" };

    private static void XmmMove(StringBuilder s, AsmOperand o, string at, bool load)
    {
        long size = o.E.Ty.Size;
        string reg = (size == 64 ? "%zmm" : size == 32 ? "%ymm" : "%xmm") + o.Reg;
        string op = size switch
        {
            4 => "movd", 8 => "movq", 16 => "movups", 32 or 64 => "vmovups", _ => throw new AsmError($"a vector operand of {size} bytes"),
        };
        s.Append(load ? $"{op} {at}, {reg}\n" : $"{op} {reg}, {at}\n");
    }

    /// <summary>Moves between registers, all at once.</summary>
    private static void MoveArguments(StringBuilder s, List<(int From, int To)> moves)
    {
        while (moves.Count > 0)
        {
            int k = moves.FindIndex(m => !moves.Exists(o => o.From == m.To));
            if (k >= 0)
            {
                s.Append($"movq %{AttAssembler.RegisterName(moves[k].From, 8)}, %{AttAssembler.RegisterName(moves[k].To, 8)}\n");
                moves.RemoveAt(k);
                continue;
            }
            (int from, int to) = moves[0];
            s.Append($"xchgq %{AttAssembler.RegisterName(from, 8)}, %{AttAssembler.RegisterName(to, 8)}\n");
            moves.RemoveAt(0);
            for (int j = 0; j < moves.Count; j++) if (moves[j].From == to) moves[j] = (from, moves[j].To);
            moves.RemoveAll(m => m.From == m.To);
        }
    }

    private int _asmCount;

    /// <summary>Appends the template with its operands.</summary>
    private void Substitute(StringBuilder s, string t, List<AsmOperand> ops, List<LabelDef> labels, Dictionary<string, Const> symbols)
    {
        List<AsmOperand> plus = [.. ops.Where(o => o.Out && o.In)];
        bool alt = false, quote = false;
        for (int p = 0; p < t.Length; p++)
        {
            char c = t[p];
            if (c == '"' && (p == 0 || t[p - 1] != '\\')) quote = !quote;
            if (!quote && (c == '{' || (alt && c == '}'))) { alt = c == '{'; continue; }
            if (alt && c == '|')
            {
                p = t.IndexOf('}', p);
                if (p < 0) throw new AsmError("unterminated dialect alternative", true);
                alt = false;
                continue;
            }
            if (c != '%' || p + 1 >= t.Length) { s.Append(c); continue; }
            c = t[++p];
            if (c is '%' or '{' or '|' or '}') { s.Append(c); continue; }
            if (c == '=') { s.Append(++_asmCount); continue; }
            char mod = '\0';
            if (char.IsAsciiLetter(c) && p + 1 < t.Length && (char.IsAsciiDigit(t[p + 1]) || t[p + 1] == '[')) (mod, c) = (c, t[++p]);
            int n = -1;
            if (c == '[')
            {
                int e = t.IndexOf(']', p);
                if (e < 0) throw new AsmError("unterminated operand name", true);
                string name = t[(p + 1)..e];
                n = ops.FindIndex(o => o.Name == name);
                if (n < 0 && labels.FindIndex(l => l.Name == name) is >= 0 and var l) n = ops.Count + l;
                p = e;
            }
            else if (char.IsAsciiDigit(c))
            {
                n = c - '0';
                if (p + 1 < t.Length && char.IsAsciiDigit(t[p + 1])) n = n * 10 + t[++p] - '0';
                // An output that is read counts as an input too, after the others.
                if (n >= ops.Count && n < ops.Count + plus.Count) n = ops.IndexOf(plus[n - ops.Count]);
                else if (n >= ops.Count) n -= plus.Count;
            }
            if (n < 0 || n >= ops.Count + labels.Count) throw new AsmError("operand number out of range", true);
            if (n >= ops.Count) s.Append(".Lftl_goto").Append(n - ops.Count);
            else Print(s, ops[n], n, mod, symbols);
        }
    }

    private void Print(StringBuilder s, AsmOperand x, int n, char mod, Dictionary<string, Const> symbols)
    {
        long size = x.E.Ty.Kind is TypeKind.Array ? 8 : x.E.Ty.Size;
        if (mod == 'z') { s.Append(size switch { 1 => 'b', 2 => 'w', 4 => 'l', _ => 'q' }); return; }
        switch (x.Kind)
        {
            case 'r':
                if (mod == 'h' && x.Reg < 4) s.Append('%').Append("acdb"[x.Reg]).Append('h');
                else if (mod == 'a') s.Append("(%").Append(AttAssembler.RegisterName(x.Reg, 8)).Append(')');
                else
                    s.Append('%').Append(AttAssembler.RegisterName(x.Reg,
                        mod switch { 'b' => 1, 'w' => 2, 'k' => 4, 'q' => 8, _ => size <= 1 ? 1 : size == 2 ? 2 : size <= 4 ? 4 : 8 }));
                return;
            case 'x':
                s.Append(mod == 'g' || (mod == 0 && size == 64) ? "%zmm" : mod == 't' || (mod != 'x' && size >= 32) ? "%ymm" : "%xmm").Append(x.Reg);
                return;
            case 'k': s.Append("%k").Append(x.Reg); return;
            case 't': s.Append(x.Match >= 0 || x.Reg == 0 ? "%st" : "%st(1)"); return;
            case 'm': s.Append(mod == 'H' ? "8(%" : "(%").Append(AttAssembler.RegisterName(x.Reg, 8)).Append(')'); return;
            case 'i':
                if (mod is not ('c' or 'P' or 'p' or 'a' or 'n')) s.Append('$');
                if (x.Symbol.Length == 0) { s.Append(mod == 'n' ? -x.Imm : x.Imm); return; }
                Eval(x.E, out Const c);
                symbols[x.Symbol + n] = c;
                s.Append(x.Symbol).Append(n);
                if (mod == 'a') s.Append("(%rip)");
                return;
            default: throw new AsmError("a flag output used in the template", true);
        }
    }

    private Func AsmFunction(string text, int parameters, Dictionary<string, Const> symbols, int pos)
    {
        if (symbols.Count == 0 && _asmFuncs.TryGetValue((text, parameters), out Func? f)) return f;
        var a = new AttAssembler();
        a.Run(text, AsmFile);
        CType[] ps = new CType[parameters];
        Array.Fill(ps, CType.Long);
        f = new Func { Name = ".asm", Ty = CType.Function(CType.Long, ps, false, false), Pos = pos, Static = true, NoInline = true, Runtime = _runtime, Unit = _unit };
        AddAsm(a, f, symbols, pos);
        if (a.Refs.Count == 0 && a.Labels.TrueForAll(l => l.Name.StartsWith(".L") || char.IsAsciiDigit(l.Name[0])))
        {
            f.Asm!.Inline = f.Asm.Bytes.Length <= 64 && f.Asm.Align <= 1;
            if (symbols.Count == 0) _asmFuncs.Add((text, parameters), f);
        }
        return f;
    }

    private byte[] AsmFile(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new AsmError($"cannot read '{path}'", true); }
    }

    private Expr DirectCall(Func f, Dictionary<AsmOperand, int> argument, Stmt b, int pos)
    {
        var args = new Expr[argument.Count];
        foreach (var (o, k) in argument)
        {
            var (set, v) = Once(o.Kind == 'm' ? Cast(AsmAddress(o.E, b), CType.Long, true) : Cast(o.E, CType.Long, true));
            Do(b, set);
            args[k] = VarRef(v, pos);
        }
        return MakeCall(FuncPtr(f, pos), [.. args], pos);
    }

    /// <summary>The address of a memory operand; a value gets a place first.</summary>
    private Expr AsmAddress(Expr e, Stmt b)
    {
        if (e.IsLvalue) return MakeAddr(e, e.Pos);
        var (set, v) = Once(e);
        Do(b, set);
        return MakeAddr(VarRef(v, e.Pos), e.Pos);
    }

    /// <summary>The outputs, each evaluated once, before the asm runs.</summary>
    private void PinOutputs(List<AsmOperand> ops, Stmt b)
    {
        foreach (AsmOperand o in ops)
        {
            if (!o.Out || o.Kind == 'm') continue;
            var first = new List<Expr>();
            o.E = StableLvalue(o.E, first);
            foreach (Expr e in first) Do(b, e);
        }
    }

    private Stmt DirectCall(Func f, List<AsmOperand> ops, Dictionary<AsmOperand, int> argument, int pos)
    {
        var b = BlockOf(pos);
        PinOutputs(ops, b);
        Expr call = DirectCall(f, argument, b, pos);
        AsmOperand? o = ops.Find(o => o is { Kind: 'r', Out: true });
        Do(b, o == null ? Cast(call, CType.Void) : MakeAssign(o.E, FromRegister(call, o.E.Ty.Unq), pos));
        return b;
    }

    private Expr FromRegister(Expr v, CType t) => Cast(t.Kind == TypeKind.Bool ? Cast(v, CType.UChar) : v, t, true);

    private Stmt BufferCall(Func f, List<AsmOperand> ops, int slots, int gotoSlot, List<LabelDef> labels, int pos)
    {
        var b = BlockOf(pos);
        PinOutputs(ops, b);
        Var? buf = slots > 0 ? NewTemp(new CType(TypeKind.Array) { Base = CType.Long, Count = slots }, pos) : null;
        if (buf != null) buf.Align = 16;
        Expr Slot(int k, CType t) => MakeDeref(Cast(Binary(ExprKind.Add, Rvalue(VarRef(buf!, pos)), IntLit(k, pos), pos), t.Ptr, true), pos);
        foreach (AsmOperand o in ops)
        {
            if (o.Kind == 'm') Do(b, MakeAssign(Slot(o.Slot, CType.Long), Cast(AsmAddress(o.E, b), CType.Long, true), pos));
            else if (o.In && o.Kind is 'r' or 'k' && !o.E.Ty.IsMemory && !o.E.Ty.IsFloat)
                Do(b, MakeAssign(Slot(o.Slot, CType.Long), Cast(o.E, CType.Long, true), pos));
            else if (o.In && o.Kind != 'i') Do(b, MakeAssign(Slot(o.Slot, o.E.Ty.Unq), Rvalue(o.E), pos));
        }
        Do(b, MakeCall(FuncPtr(f, pos), buf == null ? [] : [Cast(MakeAddr(VarRef(buf, pos), pos), CType.Long, true)], pos));
        foreach (AsmOperand o in ops)
        {
            if (!o.Out || o.Kind is 'm' or 'i') continue;
            CType t = o.E.Ty.Unq;
            Expr v = o.Kind == 'f' ? Cast(Slot(o.Slot, CType.UChar), t) : o.Kind is 'r' or 'k' && !t.IsMemory && !t.IsFloat ? FromRegister(Slot(o.Slot, CType.Long), t) : Slot(o.Slot, t);
            Do(b, MakeAssign(o.E, Rvalue(v), pos));
        }
        for (int k = 0; k < labels.Count; k++)
            b.Items!.Add(new Stmt(StmtKind.If, pos)
            {
                E = Truth(Binary(ExprKind.Eq, Rvalue(Slot(gotoSlot, CType.Long)), IntLit(k + 1, pos, CType.Long), pos)),
                Body = new Stmt(StmtKind.Goto, pos) { Label = labels[k] },
            });
        return b;
    }

    // ---- file scope, and symbols ----

    private void FileScopeAsm()
    {
        int pos = P;
        Advance();
        while (AcceptKw(Kw.Volatile) || AcceptKw(Kw.Inline)) { }
        Expect(Tok.LParen);
        int first = _i;
        string text = AsmString();
        Expect(Tok.RParen);
        Expect(Tok.Semi);
        if (Target.Current.Arch != Arch.X64) throw NoAsm(pos);
        var a = new AttAssembler();
        try { a.Run(text, AsmFile); }
        catch (AsmError e)
        {
            // The string that has the line.
            for (int k = first, line = 0; a.Line > 0 && _t[k].Kind == Tok.Str; k++)
            {
                pos = _t[k].Pos;
                if ((line += _names.Name(_t[k].Sym).Split("\\n").Length - 1) > a.Line) break;
            }
            throw e.Invalid ? Err(pos, $"invalid file-scope asm: {e.Message}") : Unsupported(pos, $"{e.Message} in file-scope asm");
        }
        AddAsm(a, null, [], pos);
    }

    /// <summary>A naked function is its asm statements and nothing else: as if a file-scope asm defined it.</summary>
    private void NakedBody(Func f)
    {
        int pos = P;
        if (Target.Current.Arch != Arch.X64) throw NoAsm(pos);
        var text = new StringBuilder();
        if (!f.Static) text.Append(".globl ").Append(f.LinkName).Append('\n');
        if (f.Weak) text.Append(".weak ").Append(f.LinkName).Append('\n');
        text.Append(f.LinkName).Append(":\n");
        Expect(Tok.LBrace);
        while (!Accept(Tok.RBrace))
        {
            if (!AcceptKw(Kw.Asm)) throw Err("the body of a naked function can contain only basic asm statements");
            while (AcceptKw(Kw.Volatile) || AcceptKw(Kw.Inline)) { }
            Expect(Tok.LParen);
            text.Append(AsmString()).Append('\n');
            if (K != Tok.RParen) throw Err("the asm of a naked function cannot have operands");
            Advance();
            Expect(Tok.Semi);
        }
        var a = new AttAssembler();
        try { a.Run(text.ToString(), AsmFile); }
        catch (AsmError e) { throw e.Invalid ? Err(pos, $"invalid inline assembly: {e.Message}") : Unsupported(pos, $"{e.Message} in inline assembly"); }
        AddAsm(a, null, [], pos);
    }

    /// <summary>Gives each section of an assembled text a place: code in a function, data in a variable.</summary>
    private void AddAsm(AttAssembler a, Func? code, Dictionary<string, Const> operands, int pos)
    {
        AsmSection text = a.Sections[0];
        if (code == null && text.Bytes.Count + a.Labels.Count(l => l.Section == text) > 0)
            code = new Func { Name = ".asm", Ty = CType.Function(CType.Void, [], false, false), Pos = pos, Static = true, NoInline = true, Unit = _unit };
        if (code != null) code.Asm = new AsmCode { Bytes = [.. text.Bytes], Align = text.Align };
        if (a.Sections.Count == 1 && a.Refs.Count == 0 && a.Labels.Count == 0) return;
        _asm.Add(new AsmText { Text = a, Code = code, Unit = _unit, Pos = pos, Operands = operands });
        foreach (AsmSection s in a.Sections)
            if (s.Kind is AsmSectionKind.Data or AsmSectionKind.Tls)
            {
                Var v = NewStatic(".asm", new CType(TypeKind.Array) { Base = CType.Char, Count = s.Bytes.Count }, pos);
                (v.Data, v.Align, v.Tls, s.Place) = ([.. s.Bytes], Math.Max(s.Align, 1), s.Kind == AsmSectionKind.Tls, v);
            }
            else if (s.Kind == AsmSectionKind.Text) s.Place = code;
    }

    private readonly record struct AsmPlace(object? At, long Offset, bool Weak);

    /// <summary>After all files: C declarations of what asm defines get that definition.</summary>
    private void DefineAsmSymbols()
    {
        if (_asm.Count == 0) return;
        foreach (AsmText t in _asm)
            foreach (AsmLabel l in t.Text.Labels)
            {
                if (l.Name.StartsWith(".L") || char.IsAsciiDigit(l.Name[0]) || l.Section.Place == null) continue;
                var place = new AsmPlace(l.Section.Place, l.At, t.Text.Weak.Contains(l.Name));
                bool global = t.Text.Globals.Contains(l.Name) || place.Weak;
                AddSymbol(_unitSymbols, (t.Unit, l.Name), place, t.Pos);
                if (global || _asm.TrueForAll(x => !x.Text.Globals.Contains(l.Name))) _asmSymbols.TryAdd(l.Name, place);
                if (global && !place.Weak) _asmSymbols[l.Name] = place;
            }
        foreach (AsmText t in _asm)
            foreach (var (name, value) in t.Text.Aliases)
                if (_unitSymbols.TryGetValue((t.Unit, value), out AsmPlace p)) { _unitSymbols.TryAdd((t.Unit, name), p); _asmSymbols.TryAdd(name, p); }
        var between = new List<Func>();
        foreach (Func f in _prog.Funcs)
        {
            if (f.Runtime || !Defined(f.LinkName, f.Unit, out AsmPlace p) || p.At is not Func host) continue;
            if (f.HasBody)
            {
                if (!p.Weak && !f.Weak) throw Err(f.Pos, $"multiple definition of '{f.Name}': file-scope asm defines it too");
                if (!f.Weak) continue;
            }
            // A variadic one gets what stands between at each call.
            if (!f.Ty.Variadic && Backend.SysV.Differs(f.Ty))
            {
                var real = new Func { Name = f.Name, Ty = CType.Function(CType.Void, [], false, false), Pos = f.Pos, Static = true, NoInline = true, Unit = f.Unit, Host = host, HostAt = (int)p.Offset };
                f.Asm = Backend.SysV.Between(real, f.Ty.Base!, f.Ty.Params, false, t => IR.Lower.PartsOf(t, MayMove)) ?? throw Unsupported(f.Pos, $"a type in the declaration of '{f.Name}', which asm defines");
                between.Add(real);
            }
            else (f.Host, f.HostAt) = (host, (int)p.Offset);
        }
        _prog.Funcs.AddRange(between);
        foreach (Var v in _prog.Globals)
        {
            if (v.Runtime || v.Static || !Defined(v.LinkName, v.Unit, out AsmPlace p)) continue;
            if (v.Defined)
            {
                if (!p.Weak && !v.Weak) throw Err(v.Pos, $"multiple definition of '{v.Name}': file-scope asm defines it too");
                if (!v.Weak) continue;
            }
            if (p.At is Func) throw Unsupported(v.Pos, $"the variable '{v.Name}' in a code section of asm");
            (v.Host, v.HostAt, v.Defined) = ((Var)p.At!, p.Offset, true);
        }
    }

    private readonly Dictionary<(int, string), AsmPlace> _unitSymbols = [];
    private readonly Dictionary<string, AsmPlace> _asmSymbols = [];

    private void AddSymbol(Dictionary<(int, string), AsmPlace> to, (int, string) key, AsmPlace p, int pos)
    {
        if (!to.TryAdd(key, p) && !p.Weak && !to[key].Weak) throw Err(pos, $"asm defines '{key.Item2}' twice");
    }

    private bool Defined(string name, int unit, out AsmPlace p) => _unitSymbols.TryGetValue((unit, name), out p) || _asmSymbols.TryGetValue(name, out p);

    /// <summary>After all files: what the symbols in asm mean.</summary>
    private void ResolveAsmReferences()
    {
        if (_asm.Count == 0) return;
        var funcs = new Dictionary<string, Func>();
        var vars = new Dictionary<string, Var>();
        foreach (Func f in _prog.Funcs)
            if (!f.Runtime) { if (f.HasBody || f.AliasTo != null) funcs[f.LinkName] = f; else funcs.TryAdd(f.LinkName, f); }
        foreach (Var v in _prog.Globals)
            if (!v.Runtime && v.Name != ".asm") { if (v.Defined || v.AliasTo != null) vars[v.LinkName] = v; else vars.TryAdd(v.LinkName, v); }
        foreach (AsmText t in _asm)
        {
            var relocs = new List<CodeReloc>();
            foreach (AsmRef r in t.Text.Refs)
            {
                long add = r.Addend;
                object to = r.Label is { } l ? Place(l.Section.Place, l.At, ref add) : Symbol(t, r.Name, ref add);
                if (to is Func f) Refer(f);
                else UseVar((Var)to);
                bool relative = r.Kind is 'j' or 'r';
                if (to is Var { Resolved.Tls: var tls } && tls != (r.Kind == 't')) throw Err(t.Pos, $"asm refers to '{r.Name}' as if it were {(tls ? "not " : "")}thread-local");
                if (r.Section.Kind != AsmSectionKind.Text)
                {
                    if (r.Section.Place == null) continue;
                    if (r.Kind != 'q') throw Unsupported(t.Pos, $"a reference to '{r.Name}' in data that is not 8 bytes");
                    ((Var)r.Section.Place).NewRelocs.Add(new Reloc(r.At, to as Var, to as Func, add));
                    continue;
                }
                relocs.Add(new CodeReloc
                {
                    At = r.At, Fn = to as Func, Sym = to as Var, Addend = relative ? add - 4 : add,
                    Kind = relative ? RelocKind.Relative : r.Kind == 'q' ? RelocKind.Abs64 : r.Kind == 't' ? RelocKind.TlsOff : to is Func ? RelocKind.FuncAbs : RelocKind.VarAbs,
                });
            }
            if (relocs.Count > 0) t.Code!.Asm!.Relocs = [.. relocs];
        }

        object Symbol(AsmText t, string name, ref long add)
        {
            if (t.Operands.TryGetValue(name, out Const c)) { add += c.I; return (object?)c.Base ?? c.Fn!; }
            if (Defined(name, t.Unit, out AsmPlace p)) return Place(p.At, p.Offset, ref add);
            Func? f = _prog.Funcs.Find(x => x.Static && x.Unit == t.Unit && x.LinkName == name && !x.Runtime) ?? funcs.GetValueOrDefault(name);
            Var? v = f != null ? null : _prog.Globals.Find(x => x.Static && x.Unit == t.Unit && x.LinkName == name && !x.Runtime) ?? vars.GetValueOrDefault(name);
            if (f == null && v == null) _prog.Runtime.TryGetValue(name, out f);
            if (f is { Ty.Variadic: true } || (f != null && (f.Ty.Base!.IsMemory || f.Ty.Params.Any(x => x.IsMemory))))
                throw Unsupported(t.Pos, $"a use in asm of '{name}', which has variable arguments, or takes or returns a structure or a wide number");
            return (object?)f ?? v ?? throw Err(t.Pos, $"asm refers to the undefined symbol '{name}'");
        }

        static object Place(object? at, long offset, ref long add)
        {
            add += offset;
            return at ?? throw new CompileError("error: asm refers to a label in a section that is not kept");
        }
    }
}
