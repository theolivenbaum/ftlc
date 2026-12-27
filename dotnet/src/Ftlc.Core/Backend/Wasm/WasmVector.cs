using Ftlc.IR;

namespace Ftlc.Backend.Wasm;

/// <summary>Vector instructions: the simd128 of WebAssembly, by the numbers of its opcodes. The operands are pushed in order,
/// each of them once.</summary>
public sealed partial class WasmCodegen
{
    private const int V128Load = 0, V128Store = 11, V128Const = 12, Shuffle = 13, Not = 77, And = 78, AndNot = 79, Or = 80, Xor = 81, Bitselect = 82,
        StoreLane32 = 90, LoadZero32 = 92;

    private void Simd(int op) { _c.Byte(0xFD); _c.Uleb(op); }
    private void SimdConst(VecBits b) { Simd(V128Const); _c.F64(b.A); _c.F64(b.B); }
    private void SplatConst(Mem lane, long v) => SimdConst(VecBits.Splat(lane, v));

    /// <summary>Byte k of the result is byte f(k) of the two operands.</summary>
    private void ShuffleBytes(Func<int, int> f) { Simd(Shuffle); for (int k = 0; k < 16; k++) _c.Byte(f(k)); }

    private int Kept(Inst v) { Push(v); int l = Scratch('v'); Set(l); return l; }

    private void Twice(Inst v)
    {
        Push(v);
        int l = Scratch('v');
        _c.Byte(Wop.LocalTee); _c.Uleb(l);
        Get(l);
        Release('v', l);
    }

    private void VectorLoad(Inst i)
    {
        long off = Address(i.A!, i.Imm);
        Simd(i.Mem switch { Mem.V128 => V128Load, Mem.I32 or Mem.F32 => LoadZero32, Mem.I64 or Mem.F64 => LoadZero32 + 1, _ => throw No(i) });
        _c.Byte(0);
        _c.Uleb((ulong)off);
    }

    private void VectorStore(Inst i)
    {
        long off = Address(i.A!, i.Imm);
        Push(i.B!);
        Simd(i.Mem switch { Mem.V128 => V128Store, Mem.I32 => StoreLane32, Mem.I64 => StoreLane32 + 1, _ => throw No(i) });
        _c.Byte(0);
        _c.Uleb((ulong)off);
        if (i.Mem != Mem.V128) _c.Byte(0);
    }

    private InvalidOperationException No(Inst i) => new($"{_f.Name}: no WebAssembly code for {i}");

    private void Vector(Inst i)
    {
        Inst a = i.A!, b = i.B!;
        Mem m = i.Mem;
        bool s = i.Signed, fl = Vec.IsFloat(m);
        // The logarithm of a lane's bytes; which floating-point type; the group of an integer type.
        int n = m switch { Mem.I8 => 0, Mem.I16 => 1, Mem.I32 or Mem.F32 => 2, _ => 3 }, d = n == 3 ? 1 : 0, u = s ? 0 : 1, g = 96 + 32 * n, size = 1 << n;
        void Both(int op) { Push(a); Push(b); Simd(op); }
        switch (i.Op)
        {
            case Op.VConst: SimdConst(i.Bits!); return;
            case Op.VAdd: Both(fl ? 228 + 12 * d : g + 14); return;
            case Op.VSub: Both(fl ? 229 + 12 * d : g + 17); return;
            case Op.VMul: Both(fl ? 230 + 12 * d : g + 21); return;
            case Op.VDiv: Both(231 + 12 * d); return;
            // The machine has b < a ? b : a and a < b ? b : a.
            case Op.VMin or Op.VMax when fl: Push(b); Push(a); Simd((i.Op == Op.VMin ? 234 : 235) + 12 * d); return;
            case Op.VMin: Both(g + 22 + u); return;
            case Op.VMax: Both(g + 24 + u); return;
            case Op.VAbs: Push(a); Simd(g); return;
            case Op.VSqrt: Push(a); Simd(227 + 12 * d); return;
            case Op.VRound:
            {
                int how = (i.Imm & 4) != 0 ? 0 : (int)(i.Imm & 3);
                Push(a);
                Simd(d == 0 ? how switch { 0 => 106, 1 => 104, 2 => 103, _ => 105 } : how switch { 0 => 148, 1 => 117, 2 => 116, _ => 122 });
                return;
            }
            case Op.VMulHi:
            {
                int x = Kept(a), y = Kept(b);
                Get(x); Get(y); Simd(188 + 2 * u);
                Get(x); Get(y); Simd(189 + 2 * u);
                ShuffleBytes(k => 2 * (k & ~1) + 2 + (k & 1));
                Release('v', x); Release('v', y);
                return;
            }
            case Op.VMulWide:
                foreach (Inst v in (ReadOnlySpan<Inst>)[a, b]) { Twice(v); ShuffleBytes(k => (k & 4) * 2 + (k & 3)); }
                Simd(220 + 2 * u);
                return;
            case Op.VMulAdd: Both(186); return;
            case Op.VSad:
            {
                int x = Kept(a), y = Kept(b);
                Get(x); Get(y); Simd(121);
                Get(x); Get(y); Simd(119);
                Simd(113);
                Simd(125); Simd(127);
                _c.Byte(Wop.LocalTee); _c.Uleb(x);
                SplatConst(Mem.I64, 0xFFFFFFFF); Simd(And);
                Get(x); I32(32); Simd(205);
                Simd(206);
                Release('v', x); Release('v', y);
                return;
            }
            case Op.VAvg: Both(n == 0 ? 123 : 155); return;
            case Op.VAnd: Both(And); return;
            case Op.VOr: Both(Or); return;
            case Op.VXor: Both(Xor); return;
            case Op.VAndNot: Push(b); Push(a); Simd(AndNot); return;
            case Op.VShl or Op.VShr or Op.VSar:
            {
                // The machine takes a count modulo the size.
                int op = g + (i.Op == Op.VShl ? 11 : i.Op == Op.VSar ? 12 : 13), bits = 8 << n;
                if (b.IsConst)
                {
                    uint c = (uint)b.Imm;
                    if (c >= bits && i.Op != Op.VSar) { SimdConst(new(0, 0, 0, 0)); return; }
                    Push(a);
                    if (c == 0) return;
                    I32((int)Math.Min(c, (uint)bits - 1));
                    Simd(op);
                    return;
                }
                Push(a);
                Push(b);
                int t = Scratch('i');
                _c.Byte(Wop.LocalTee); _c.Uleb(t);
                if (i.Op == Op.VSar)
                {
                    I32(bits - 1);
                    Get(t); I32(bits); _c.Byte(Wop.I32LtU);
                    _c.Byte(Wop.Select);
                    Simd(op);
                }
                else
                {
                    Simd(op);
                    I32(0); Get(t); I32(bits); _c.Byte(Wop.I32LtU); _c.Byte(Wop.I32Add + 1);
                    Simd(17);
                    Simd(And);
                }
                Release('i', t);
                return;
            }
            case Op.VEq or Op.VNe or Op.VLt or Op.VLe:
            {
                int which = i.Op switch { Op.VEq => 0, Op.VNe => 1, Op.VLt => 2, _ => 4 };
                if (fl) Both(65 + 6 * d + which);
                else if (n < 3) Both(35 + 10 * n + (which < 2 ? which : (which == 2 ? 2 : 6) + u));
                else
                {
                    foreach (Inst v in (ReadOnlySpan<Inst>)[a, b])
                    {
                        Push(v);
                        if (which >= 2 && !s) { SplatConst(Mem.I64, long.MinValue); Simd(Xor); }
                    }
                    Simd(214 + which);
                }
                return;
            }
            case Op.VSelect: Push(b); Push(i.C!); Push(a); Simd(Bitselect); return;
            // Two bits for each lane of a mask of I16: those of its bytes.
            case Op.VMask: Push(a); Simd(n switch { 0 or 1 => 100, 2 => 164, _ => 196 }); return;
            case Op.VSplat: Push(a); Simd((fl ? 17 : 15) + n); return;
            case Op.VScalar: SimdConst(new(0, 0, 0, 0)); Push(a); Simd(Replace()); _c.Byte(0); return;
            case Op.VInsert: Both(Replace()); _c.Byte((int)i.Imm); return;
            case Op.VExtract: Push(a); Simd(n < 2 ? 21 + 3 * n + u : Replace() - 1); _c.Byte((int)i.Imm); return;
            case Op.VWiden:
                Push(a);
                for (int k = n; k < (Mem)i.Imm switch { Mem.I16 => 1, Mem.I32 => 2, _ => 3 }; k++) Simd(135 + 32 * k + 2 * u);
                return;
            case Op.VNarrow:
                if (i.Imm != 0 && n < 3) { Both(101 + 32 * (n - 1) + (i.Imm == 1 ? 1 : 0)); return; }
                Push(a);
                Push(b);
                ShuffleBytes(k => 2 * (k & -(size / 2)) + (k & size / 2 - 1));
                return;
            case Op.VCvt:
                Push(a);
                Simd((m, (Mem)i.Imm) switch
                {
                    (Mem.I32, Mem.F32) => 250 + u, (Mem.F32, Mem.I32) => 248 + u, (Mem.I32, Mem.F64) => 254 + u, (Mem.F64, Mem.I32) => 252 + u,
                    (Mem.F32, Mem.F64) => 95, (Mem.F64, Mem.F32) => 94, _ => throw No(i),
                });
                return;
            case Op.VHigh: Twice(a); ShuffleBytes(k => 8 + (k & 7)); return;
            case Op.VReverse: Twice(a); ShuffleBytes(k => (16 - size - (k & -size)) + (k & size - 1)); return;
            case Op.VSplice: { int by = (int)i.Imm << n; Push(a); Push(b); ShuffleBytes(k => k + by); return; }
            case Op.VZip: { int from = i.Imm == 0 ? 0 : 8; Push(a); Push(b); ShuffleBytes(k => from + (k / size / 2) * size + (k & size - 1) + ((k & size) != 0 ? 16 : 0)); return; }
            case Op.VUnzip: { int odd = i.Imm == 0 ? 0 : size; Push(a); Push(b); ShuffleBytes(k => 2 * (k & -size) + (k & size - 1) + odd); return; }
            default: throw No(i);
        }

        int Replace() => fl ? 32 + 2 * d : n switch { 0 => 23, 1 => 26, 2 => 28, _ => 30 };
    }
}
