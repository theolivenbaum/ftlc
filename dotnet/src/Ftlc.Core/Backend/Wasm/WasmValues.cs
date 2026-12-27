using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc.Backend.Wasm;

public sealed partial class WasmCodegen
{
    /// <summary>Puts a value on the stack: from its local, or computed here.</summary>
    private void Push(Inst i)
    {
        switch (i.Op)
        {
            case Op.Const: if (i.Ty == Ty.I32) I32((int)i.Imm); else I64(i.Imm); return;
            case Op.FConst:
                if (i.Ty == Ty.F32) { _c.Byte(Wop.F32Const); _c.F32((int)i.Imm); } else { _c.Byte(Wop.F64Const); _c.F64(i.Imm); }
                return;
            case Op.GlobalAddr or Op.TlsAddr: _c.Byte(Wop.I64Const); Reloc(RelocKind.VarAbs, sym: i.Sym, addend: i.Imm); return;
            case Op.FuncAddr: _c.Byte(Wop.I64Const); Reloc(RelocKind.FuncAbs, fn: i.Fn); return;
            case Op.LabelAddr: I64(i.Imm + 1); return;
            case Op.Alloca:
                Get(_fp);
                if (!Wide) _c.Byte(Wop.I64ExtendU);
                if (_allocaAt[i] is not 0 and var at) { I64(at); _c.Byte(Wop.I64Add); }
                return;
        }
        if (_l.IsDeferred(i)) Value(i); else Get(_l.Of(i));
    }

    /// <summary>The low 32 bits of a 64-bit value.</summary>
    private void Low(Inst i)
    {
        switch (i.Op)
        {
            case Op.Const: I32((int)i.Imm); return;
            case Op.GlobalAddr or Op.TlsAddr: _c.Byte(Wop.I32Const); Reloc(RelocKind.VarAbs, sym: i.Sym, addend: i.Imm); return;
            case Op.FuncAddr: _c.Byte(Wop.I32Const); Reloc(RelocKind.FuncAbs, fn: i.Fn); return;
            case Op.LabelAddr: I32((int)i.Imm + 1); return;
            case Op.Alloca when !Wide:
                Get(_fp);
                if (_allocaAt[i] is not 0 and var at) { I32((int)at); _c.Byte(Wop.I32Add); }
                return;
        }
        if (!WasmLocals.Remat(i) && _l.IsDeferred(i))
            switch (i.Op)
            {
                case Op.ZExt or Op.SExt: Push(i.A!); return;
                case Op.Add or Op.Sub or Op.Mul or Op.And or Op.Or or Op.Xor:
                    Low(i.A!);
                    Low(i.B!);
                    _c.Byte(Arith(i.Op));
                    return;
                case Op.Shl when i.B is { IsConst: true, Imm: >= 0 and < 32 }:
                    Low(i.A!);
                    I32((int)i.B.Imm);
                    _c.Byte(Arith(Op.Shl));
                    return;
                case Op.Load when i.Mem == Mem.I64: Memory(Wop.I32Load, Address(i.A!, i.Imm)); return;
            }
        Push(i);
        _c.Byte(Wop.I32Wrap);
    }

    /// <summary>Puts an address on the stack, as wide as the memory's; returns what the instruction adds to it.</summary>
    private long Address(Inst a, long offset)
    {
        while (a is { Op: Op.Add, B: { IsConst: true } c } && _l.IsDeferred(a)) { offset += c.Imm; a = a.A!; }
        if (a.Op is Op.GlobalAddr or Op.TlsAddr)
        {
            _c.Byte(Wide ? Wop.I64Const : Wop.I32Const);
            Reloc(RelocKind.VarAbs, sym: a.Sym, addend: a.Imm + offset);
            return 0;
        }
        if (a.Op == Op.Alloca)
        {
            offset += _allocaAt[a];
            Get(_fp);
        }
        else if (Wide) Push(a);
        else Low(a);
        if (offset is >= 0 and < MaxOffset) return offset;
        AdrConst(offset);
        _c.Byte(Wop.I32Add + AdrArith);
        return 0;
    }

    private void WholeAddress(Inst a)
    {
        if (Address(a, 0) is not 0 and var off) { AdrConst(off); _c.Byte(Wop.I32Add + AdrArith); }
    }

    /// <summary>An i32 that is not zero when the condition holds, or when it does not.</summary>
    private void Condition(Inst c, bool negate)
    {
        if (!WasmLocals.Remat(c) && _l.IsDeferred(c) && c.IsCmp)
        {
            bool zero = c.B is { IsConst: true, Imm: 0 };
            // Not zero is true enough.
            if (zero && c.A!.Ty == Ty.I32 && c.Op == (negate ? Op.Eq : Op.Ne)) { Condition(c.A, false); return; }
            if (zero && c.A!.Ty == Ty.I32 && c.Op == (negate ? Op.Ne : Op.Eq)) { Condition(c.A, true); return; }
            Compare(negate ? Opposite(c.Op) : c.Op, c.A!, c.B!);
            return;
        }
        Push(c);
        if (negate) _c.Byte(Wop.I32Eqz);
    }

    private static Op Opposite(Op o) => o switch
    {
        Op.Eq => Op.Ne, Op.Ne => Op.Eq, Op.Slt => Op.Sge, Op.Sge => Op.Slt, Op.Sgt => Op.Sle, Op.Sle => Op.Sgt,
        Op.Ult => Op.Uge, Op.Uge => Op.Ult, Op.Ugt => Op.Ule, _ => Op.Ugt,
    };

    private void Compare(Op op, Inst a, Inst b)
    {
        bool w = a.Ty == Ty.I64;
        Push(a);
        if (op == Op.Eq && b is { IsConst: true, Imm: 0 }) { _c.Byte(w ? Wop.I64Eqz : Wop.I32Eqz); return; }
        Push(b);
        int n = op switch
        {
            Op.Eq => 0, Op.Ne => 1, Op.Slt => 2, Op.Ult => 3, Op.Sgt => 4, Op.Ugt => 5, Op.Sle => 6, Op.Ule => 7, Op.Sge => 8, _ => 9,
        };
        _c.Byte((w ? Wop.I64Eq : Wop.I32Eq) + n);
    }

    private static int Arith(Op op) => Wop.I32Add + op switch
    {
        Op.Add => 0, Op.Sub => 1, Op.Mul => 2, Op.SDiv => 3, Op.UDiv => 4, Op.SRem => 5, Op.URem => 6, Op.And => 7, Op.Or => 8, Op.Xor => 9,
        Op.Shl => 10, Op.Sar => 11, Op.Shr => 12, Op.Rotl => 13, _ => throw new InvalidOperationException(op.ToString()),
    };

    /// <summary>The code of an instruction; its value, if it has one, is left on the stack. Calls without uses leave nothing.</summary>
    private void Value(Inst i)
    {
        bool w = i.Ty == Ty.I64, d = i.Ty == Ty.F64;
        switch (i.Op)
        {
            case Op.Load: Load(i, i.Ty, i.Signed); return;
            case Op.Store: Store(i); return;
            case Op.Add or Op.Sub or Op.Mul or Op.SDiv or Op.UDiv or Op.SRem or Op.URem or Op.And or Op.Or or Op.Xor:
                Push(i.A!);
                Push(i.B!);
                _c.Byte(Arith(i.Op) + (w ? 0x12 : 0));
                return;
            case Op.Shl or Op.Sar or Op.Shr or Op.Rotl:
                Push(i.A!);
                if (!w) Push(i.B!);
                else if (i.B!.IsConst) I64(i.B.Imm & 63);
                else { Push(i.B); _c.Byte(Wop.I64ExtendU); }
                _c.Byte(Arith(i.Op) + (w ? 0x12 : 0));
                return;
            case Op.Neg:
                if (w) I64(0); else I32(0);
                Push(i.A!);
                _c.Byte(Arith(Op.Sub) + (w ? 0x12 : 0));
                return;
            case Op.Not:
                Push(i.A!);
                if (w) I64(-1); else I32(-1);
                _c.Byte(Arith(Op.Xor) + (w ? 0x12 : 0));
                return;
            case Op.Clz or Op.Ctz or Op.Popcnt:
                Push(i.A!);
                _c.Byte((i.A!.Ty == Ty.I64 ? Wop.I64Clz : Wop.I32Clz) + (i.Op - Op.Clz));
                Resize(i.A.Ty, i.Ty, false);
                return;
            case Op.SExt or Op.ZExt:
                if (i.A is { Op: Op.Load } l && _l.IsDeferred(l) && (l.Mem == Mem.I32 || l.Signed == (i.Op == Op.SExt))) { Load(l, Ty.I64, i.Op == Op.SExt); return; }
                Push(i.A!);
                _c.Byte(i.Op == Op.SExt ? Wop.I64ExtendS : Wop.I64ExtendU);
                return;
            case Op.Trunc: Low(i.A!); return;
            case Op.SExt8 or Op.SExt16 or Op.ZExt8 or Op.ZExt16:
            {
                if (i.A!.Ty == Ty.I64 && i.Ty == Ty.I32) Low(i.A); else Push(i.A);
                bool wide = i.A.Ty == Ty.I64 && w;
                if (i.Op is Op.SExt8 or Op.SExt16) _c.Byte((wide ? Wop.I64Extend8 : Wop.I32Extend8) + (i.Op == Op.SExt16 ? 1 : 0));
                else
                {
                    int m = i.Op == Op.ZExt8 ? 0xFF : 0xFFFF;
                    if (wide) I64(m); else I32(m);
                    _c.Byte(Arith(Op.And) + (wide ? 0x12 : 0));
                }
                if (w && !wide) _c.Byte(i.Op is Op.SExt8 or Op.SExt16 ? Wop.I64ExtendS : Wop.I64ExtendU);
                return;
            }
            case >= Op.Eq and <= Op.Uge: Compare(i.Op, i.A!, i.B!); return;
            case Op.FAdd or Op.FSub or Op.FMul or Op.FDiv:
                Push(i.A!);
                Push(i.B!);
                _c.Byte((d ? Wop.F64Abs : Wop.F32Abs) + 7 + (i.Op - Op.FAdd));
                return;
            case Op.FCopysign: Push(i.A!); Push(i.B!); _c.Byte((d ? Wop.F64Abs : Wop.F32Abs) + 13); return;
            case Op.FAbs: Push(i.A!); _c.Byte(d ? Wop.F64Abs : Wop.F32Abs); return;
            case Op.FNeg: Push(i.A!); _c.Byte((d ? Wop.F64Abs : Wop.F32Abs) + 1); return;
            case Op.FSqrt: Push(i.A!); _c.Byte((d ? Wop.F64Abs : Wop.F32Abs) + 6); return;
            case Op.FRound:
                // The number is that of the x86-64 instruction; 4 is the current direction, which is always to nearest here.
                Push(i.A!);
                _c.Byte((d ? Wop.F64Abs : Wop.F32Abs) + ((i.Imm & 4) != 0 ? 5 : (i.Imm & 3) switch { 0 => 5, 1 => 3, 2 => 2, _ => 4 }));
                return;
            case Op.FEq or Op.FNe or Op.FLt or Op.FLe:
                Push(i.A!);
                Push(i.B!);
                _c.Byte((i.A!.Ty == Ty.F64 ? Wop.F64Eq : Wop.F32Eq) + i.Op switch { Op.FEq => 0, Op.FNe => 1, Op.FLt => 2, _ => 4 });
                return;
            case Op.SIToF or Op.UIToF:
                Push(i.A!);
                _c.Byte((d ? Wop.F64ConvertI32S : Wop.F32ConvertI32S) + (i.A!.Ty == Ty.I64 ? 2 : 0) + (i.Op == Op.UIToF ? 1 : 0));
                return;
            case Op.FToSI or Op.FToUI: ToInteger(i); return;
            case Op.FExt: Push(i.A!); _c.Byte(Wop.F64Promote); return;
            case Op.FTrunc: Push(i.A!); _c.Byte(Wop.F32Demote); return;
            case Op.FBits:
                Push(i.A!);
                _c.Byte(i.A!.Ty == Ty.F64 ? Wop.I64FromF64 : Wop.I32FromF32);
                Resize(i.A.Ty == Ty.F64 ? Ty.I64 : Ty.I32, i.Ty, false);
                return;
            case Op.BitsF:
                Push(i.A!);
                Resize(i.A!.Ty, d ? Ty.I64 : Ty.I32, false);
                _c.Byte(d ? Wop.F64FromI64 : Wop.F32FromI32);
                return;
            case Op.Select:
                Push(i.B!);
                Push(i.C!);
                Condition(i.A!, false);
                _c.Byte(Wop.Select);
                return;
            case Op.Call: Call(i, false); return;
            case Op.AsmOp: Machine(i); return;
            case Op.MemCopy: Copy(i.A!, i.B!, i.Imm); return;
            case Op.MemZero: Zero(i.A!, i.Imm); return;
            case Op.Trap: _c.Byte(Wop.Unreachable); return;
            case Op.Syscall: throw new CompileError($"error: FTLC does not support system calls on WebAssembly (in '{_f.Name}')");
            case Op.VOp or Op.VSplat or Op.VMov or Op.VToInt: throw new CompileError($"error: FTLC does not support vector operations on WebAssembly yet (C# port) (in '{_f.Name}')");
            default: throw new InvalidOperationException($"{_f.Name}: no code for {i}");
        }
    }

    private void Resize(Ty from, Ty to, bool signed)
    {
        if (from == Ty.I64 && to == Ty.I32) _c.Byte(Wop.I32Wrap);
        else if (from == Ty.I32 && to == Ty.I64) _c.Byte(signed ? Wop.I64ExtendS : Wop.I64ExtendU);
    }

    /// <summary>Out of range gives the smallest integer, as on x86-64; so does what is not a number.</summary>
    private void ToInteger(Inst i)
    {
        Ty t = i.A!.Ty;
        bool f64 = t == Ty.F64, w = i.Ty == Ty.I64, u = i.Op == Op.FToUI;
        char ch = Wop.Char(t);
        int x = Scratch(ch);
        Push(i.A);
        _c.Byte(Wop.LocalTee); _c.Uleb(x);
        _c.Byte(Wop.Prefix);
        _c.Uleb((w ? 4 : 0) + (f64 ? 2 : 0) + (u ? 1 : 0));
        if (!u)
        {
            if (w) I64(long.MinValue); else I32(int.MinValue);
            Get(x);
            _c.Byte(f64 ? Wop.F64Abs : Wop.F32Abs);
            double limit = w ? 9223372036854775808.0 : 2147483648.0;
            if (f64) { _c.Byte(Wop.F64Const); _c.F64(BitConverter.DoubleToInt64Bits(limit)); }
            else { _c.Byte(Wop.F32Const); _c.F32(BitConverter.SingleToInt32Bits((float)limit)); }
            _c.Byte(f64 ? Wop.F64Lt : Wop.F32Lt);
            _c.Byte(Wop.Select);
        }
        Release(ch, x);
    }

    // ---- memory ----

    private void Load(Inst i, Ty ty, bool signed)
    {
        long off = Address(i.A!, i.Imm);
        byte op = ty switch
        {
            Ty.F32 => Wop.F32Load,
            Ty.F64 => Wop.F64Load,
            Ty.I32 => i.Mem switch { Mem.I8 => (byte)(signed ? 0x2C : 0x2D), Mem.I16 => (byte)(signed ? 0x2E : 0x2F), Mem.I32 => Wop.I32Load, _ => throw new InvalidOperationException($"{_f.Name}: {i}") },
            _ => i.Mem switch { Mem.I8 => (byte)(signed ? 0x30 : 0x31), Mem.I16 => (byte)(signed ? 0x32 : 0x33), Mem.I32 => (byte)(signed ? 0x34 : 0x35), _ => Wop.I64Load },
        };
        Memory(op, off);
    }

    private void Store(Inst i)
    {
        long off = Address(i.A!, i.Imm);
        Inst v = i.B!;
        bool wide = v.Ty == Ty.I64;
        // The store takes the low bits by itself.
        if (i.Mem <= Mem.I32 && v is { Op: Op.Trunc } && _l.IsDeferred(v)) { v = v.A!; wide = true; }
        Push(v);
        Memory(i.Mem switch
        {
            Mem.I8 => (byte)(wide ? 0x3C : 0x3A), Mem.I16 => (byte)(wide ? 0x3D : 0x3B), Mem.I32 => wide ? (byte)0x3E : Wop.I32Store,
            Mem.I64 => Wop.I64Store, Mem.F32 => Wop.F32Store, _ => Wop.F64Store,
        }, off);
    }

    /// <summary>An address that is used several times: where it is, and what to add.</summary>
    private (int Local, long Offset) Keep(Inst a)
    {
        long off = Address(a, 0);
        int l = Scratch(Adr);
        Set(l);
        return (l, off);
    }

    private static readonly (int Size, byte Load, byte Store)[] Pieces = [(8, Wop.I64Load, Wop.I64Store), (4, Wop.I32Load, Wop.I32Store), (2, 0x2F, 0x3B), (1, 0x2D, 0x3A)];

    private void Copy(Inst to, Inst from, long n)
    {
        if (n <= 0) return;
        if (n > MaxInlineCopy)
        {
            WholeAddress(to);
            WholeAddress(from);
            AdrConst(n);
            _c.Byte(Wop.Prefix); _c.Uleb(Wop.MemoryCopy); _c.Byte(0); _c.Byte(0);
            return;
        }
        var d = Keep(to);
        var s = Keep(from);
        long at = 0;
        foreach (var (size, load, store) in Pieces)
            for (; n - at >= size; at += size)
            {
                Get(d.Local);
                Get(s.Local);
                Memory(load, s.Offset + at);
                Memory(store, d.Offset + at);
            }
        Release(Adr, s.Local);
        Release(Adr, d.Local);
    }

    private void Zero(Inst to, long n)
    {
        if (n <= 0) return;
        if (n > MaxInlineCopy)
        {
            WholeAddress(to);
            I32(0);
            AdrConst(n);
            _c.Byte(Wop.Prefix); _c.Uleb(Wop.MemoryFill); _c.Byte(0);
            return;
        }
        var d = Keep(to);
        long at = 0;
        foreach (var (size, _, store) in Pieces)
            for (; n - at >= size; at += size)
            {
                Get(d.Local);
                if (size == 8) I64(0); else I32(0);
                Memory(store, d.Offset + at);
            }
        Release(Adr, d.Local);
    }

    // ---- calls ----

    private void Argument(Inst? a, char want)
    {
        if (a == null)
        {
            _c.Byte(want switch { 'i' => Wop.I32Const, 'l' => Wop.I64Const, 'f' => Wop.F32Const, _ => Wop.F64Const });
            if (want == 'f') _c.F32(0); else if (want == 'd') _c.F64(0); else _c.Byte(0);
            return;
        }
        if (want == 'i' && a.Ty == Ty.I64) { Low(a); return; }
        Push(a);
        Convert(Wop.Char(a.Ty), want);
    }

    /// <summary>Between what a caller without a prototype passes and what the function takes; only the bits matter.</summary>
    private void Convert(char from, char to)
    {
        if (from == to) return;
        switch (from)
        {
            case 'f': _c.Byte(Wop.I32FromF32); Convert('i', to); return;
            case 'd': _c.Byte(Wop.I64FromF64); Convert('l', to); return;
            case 'i' when to == 'f': _c.Byte(Wop.F32FromI32); return;
            case 'i': _c.Byte(Wop.I64ExtendS); Convert('l', to); return;
            case 'l' when to == 'd': _c.Byte(Wop.F64FromI64); return;
            default: _c.Byte(Wop.I32Wrap); Convert('i', to); return;
        }
    }

    private void Call(Inst i, bool tail)
    {
        Inst[] args = i.Args!;
        string sig;
        // Also a call through a cast of the function's name.
        if ((i.Fn ?? (i.A!.Op == Op.FuncAddr ? i.A.Fn : null)) is { } f)
        {
            f = f.Resolved;
            if (Intrinsic(i, f)) return;
            sig = WasmSig.Of(f);
            int n = sig.IndexOf('>');
            for (int k = 0; k < n; k++) Argument(k < args.Length ? args[k] : null, sig[k]);
            // An argument too many is computed all the same: it may be a load of something volatile.
            for (int k = n; k < args.Length; k++) if (!WasmLocals.Remat(args[k]) && _l.IsDeferred(args[k])) { Push(args[k]); _c.Byte(Wop.Drop); }
            _c.Byte(tail ? Wop.ReturnCall : Wop.Call);
            Reloc(RelocKind.Call, fn: f);
        }
        else
        {
            foreach (Inst a in args) Push(a);
            Low(i.A!);
            sig = string.Concat(args.Select(a => Wop.Char(a.Ty))) + ">" + (i.Ty == Ty.None ? "" : Wop.Char(i.Ty));
            int t = _types.IndexOf(sig);
            if (t < 0) { t = _types.Count; _types.Add(sig); }
            _c.Byte(tail ? Wop.ReturnCallIndirect : Wop.CallIndirect);
            Reloc(RelocKind.TypeIndex, addend: t);
            _c.Byte(0);
        }
        if (tail) return;
        string got = Result(sig);
        if (i.Uses == 0) { if (got != "") _c.Byte(Wop.Drop); }
        else if (got == "") Argument(null, Wop.Char(i.Ty));
        else Convert(got[0], Wop.Char(i.Ty));
    }

    /// <summary>Functions of the runtime that are instructions here.</summary>
    private bool Intrinsic(Inst i, Func f)
    {
        if (!f.Runtime) return false;
        Inst[] a = i.Args!;
        switch (f.Name)
        {
            case "memcpy" or "memmove" or "memset" when a.Length == 3 && i.Uses == 0:
                WholeAddress(a[0]);
                bool set = f.Name == "memset";
                if (set) Argument(a[1], 'i'); else WholeAddress(a[1]);
                Argument(a[2], Adr);
                _c.Byte(Wop.Prefix); _c.Uleb(set ? Wop.MemoryFill : Wop.MemoryCopy); _c.Byte(0);
                if (!set) _c.Byte(0);
                return true;
            case "setjmp" or "sigsetjmp" or "_setjmp":
            {
                var b = Keep(a[0]);
                void Field(byte store, int at, Action value) { Get(b.Local); value(); Memory(store, b.Offset + at); }
                Field(Wide ? Wop.I64Store : Wop.I32Store, JbFrame, () => Get(_fp));
                Field(Wop.I32Store, JbState, () => I32((int)i.Imm));
                Field(Wop.I32Store, JbFunction, FunctionNumber);
                Release(Adr, b.Local);
                return true;
            }
            case "__ftl_wasm_longjmp":
            {
                var b = Keep(a[0]);
                Get(b.Local);
                Argument(a[1], 'i');
                Memory(Wop.I32Store, b.Offset + JbValue);
                Get(b.Local);
                if (b.Offset != 0) { AdrConst(b.Offset); _c.Byte(Wop.I32Add + AdrArith); }
                _c.Byte(Wop.Throw); _c.Byte(0);
                Release(Adr, b.Local);
                return true;
            }
            case "__ftl_wasm_trap": _c.Byte(Wop.Unreachable); return true;
            case "__ftl_wasm_memory_size":
                _c.Byte(Wop.MemorySize); _c.Byte(0);
                if (!Wide) _c.Byte(Wop.I64ExtendU);
                break;
            case "__ftl_wasm_memory_grow":
                Argument(a[0], Adr);
                _c.Byte(Wop.MemoryGrow); _c.Byte(0);
                if (!Wide) _c.Byte(Wop.I64ExtendS);
                break;
            case "__ftl_wasm_heap_base": _c.Byte(Wop.I64Const); Reloc(RelocKind.HeapBase); break;
            default: return false;
        }
        if (i.Uses == 0) _c.Byte(Wop.Drop);
        return true;
    }

    /// <summary>The numbered machine operations of the runtime: one thread, so nothing needs to be atomic. Operands as on
    /// x86-64: A a value, B the address, C another value.</summary>
    private void Machine(Inst i)
    {
        int kind = (int)(i.Imm & 255), size = (int)(i.Imm >> 8);
        bool used = i.Uses > 0;
        if (kind == WasmPasses.JumpState) { Get(_state); if (!used) _c.Byte(Wop.Drop); return; }
        if (kind == WasmPasses.JumpValue)
        {
            // Read on every start; before any longjmp it is what address 0 holds, and nobody looks at it.
            Get(_caught);
            Memory(Wop.I32Load, JbValue);
            if (!used) _c.Byte(Wop.Drop);
            return;
        }
        if (kind == AsmKind.Cas16)
        {
            // Two words: the operands are nothing, the address, where the expected value is, where the new one is.
            var p2 = Keep(i.Args![1]);
            var e = Keep(i.Args[2]);
            int same = Scratch('i');
            for (int k = 0; k < 16; k += 8) { Get(p2.Local); Memory(Wop.I64Load, p2.Offset + k); Get(e.Local); Memory(Wop.I64Load, e.Offset + k); _c.Byte(Wop.I64Eq); }
            _c.Byte(Wop.I32And);
            _c.Byte(Wop.LocalTee); _c.Uleb(same);
            _c.Byte(Wop.If); _c.Byte(Wop.Empty);
            Copy16(p2, Keep(i.Args[3]));
            _c.Byte(Wop.Else);
            Copy16(e, p2);
            _c.Byte(Wop.End);
            if (used) { Get(same); _c.Byte(Wop.I64ExtendU); }
            Release('i', same);
            Release(Adr, e.Local);
            Release(Adr, p2.Local);
            return;

            void Copy16((int Local, long Offset) to, (int Local, long Offset) from)
            {
                for (int k = 0; k < 16; k += 8) { Get(to.Local); Get(from.Local); Memory(Wop.I64Load, from.Offset + k); Memory(Wop.I64Store, to.Offset + k); }
            }
        }
        if (i.Args != null && kind is not (AsmKind.Pause or AsmKind.Mfence or AsmKind.Barrier)) throw Unsupported();
        switch (kind)
        {
            case AsmKind.Pause or AsmKind.Mfence or AsmKind.Lfence or AsmKind.Sfence or AsmKind.Barrier or AsmKind.ReturnAddr: if (used) I64(0); return;
            case AsmKind.Trap: _c.Byte(Wop.Unreachable); return;
            case AsmKind.ThreadPtr: if (used) { _c.Byte(Wop.I64Const); Reloc(RelocKind.VarAbs); } return;
            case AsmKind.FrameAddr: if (used) { Get(WasmModule.StackPointer, true); if (!Wide) _c.Byte(Wop.I64ExtendU); } return;
        }
        if (size is not (1 or 2 or 4 or 8)) throw Unsupported();
        byte load = size switch { 1 => 0x31, 2 => 0x33, 4 => 0x35, _ => Wop.I64Load }, store = size switch { 1 => 0x3C, 2 => 0x3D, 4 => 0x3E, _ => Wop.I64Store };
        switch (kind)
        {
            case AsmKind.AtomicLoad:
                Memory(load, Address(i.B!, 0));
                if (!used) _c.Byte(Wop.Drop);
                return;
            case AsmKind.AtomicStore:
            {
                long at = Address(i.B!, 0);
                Push(i.C!);
                Memory(store, at);
                if (used) I64(0);
                return;
            }
            case AsmKind.Xchg or AsmKind.Xadd or AsmKind.Cas or AsmKind.And or AsmKind.Or or AsmKind.Xor or AsmKind.Nand: break;
            default: throw Unsupported();
        }
        int old = Scratch('l'), v = Scratch('l'), want = Scratch('l');
        if (kind == AsmKind.Cas) { Push(i.A!); Set(want); }
        Push(i.C!);
        Set(v);
        var p = Keep(i.B!);
        Get(p.Local);
        Memory(load, p.Offset);
        Set(old);
        if (kind == AsmKind.Cas)
        {
            Get(old);
            Get(want);
            if (size < 8) { I64((1L << 8 * size) - 1); _c.Byte(Arith(Op.And) + 0x12); }
            _c.Byte(Wop.I64Eq);
            _c.Byte(Wop.If); _c.Byte(Wop.Empty);
        }
        Get(p.Local);
        if (kind is not (AsmKind.Xchg or AsmKind.Cas)) Get(old);
        Get(v);
        switch (kind)
        {
            case AsmKind.Xadd: _c.Byte(Wop.I64Add); break;
            case AsmKind.And or AsmKind.Nand: _c.Byte(Arith(Op.And) + 0x12); break;
            case AsmKind.Or: _c.Byte(Arith(Op.Or) + 0x12); break;
            case AsmKind.Xor: _c.Byte(Arith(Op.Xor) + 0x12); break;
        }
        if (kind == AsmKind.Nand) { I64(-1); _c.Byte(Arith(Op.Xor) + 0x12); }
        Memory(store, p.Offset);
        if (kind == AsmKind.Cas) _c.Byte(Wop.End);
        if (used) Get(old);
        Release(Adr, p.Local);
        Release('l', want);
        Release('l', v);
        Release('l', old);

        CompileError Unsupported() => new($"error: FTLC does not support machine operation {kind} on WebAssembly (in '{_f.Name}')");
    }
}
