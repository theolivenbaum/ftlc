using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Fuzz;
using Ftlc.IR;
using Xunit;

namespace Ftlc.Tests;

/// <summary>Every vector instruction of the IR, with operands in registers, in memory and constant, against a model of it.</summary>
public sealed class VectorTests
{
    private sealed record Case(Op Op, Ty Ty, Mem Mem, Ty A, Ty B = Ty.None, Ty C = Ty.None, long Imm = 0, bool Signed = false);

    private static readonly Mem[] Ints = [Mem.I8, Mem.I16, Mem.I32, Mem.I64], Floats = [Mem.F32, Mem.F64], All = [.. Ints, .. Floats];

    private static IEnumerable<Case> Cases()
    {
        foreach (Ty t in (Ty[])[Ty.V128, Ty.V256])
        {
            int bytes = Vec.Bytes(t);
            foreach (Mem m in All)
            {
                Ty s = Vec.ScalarOf(m);
                int size = Passes.SizeOf(m), lanes = bytes / size;
                bool fl = Vec.IsFloat(m);
                yield return new(Op.VSplat, t, m, s);
                yield return new(Op.VScalar, t, m, s);
                for (int k = 0; k < lanes; k++)
                {
                    if (t == Ty.V128) yield return new(Op.VInsert, t, m, t, s, Imm: k);
                    yield return new(Op.VExtract, s, m, t, Imm: k, Signed: (k & 1) != 0);
                    yield return new(Op.VSplice, t, m, t, t, Imm: k);
                }
                foreach (Op o in (Op[])[Op.VAdd, Op.VSub, Op.VMul, Op.VDiv, Op.VAnd, Op.VOr, Op.VXor, Op.VAndNot])
                    if (!(o == Op.VMul && m == Mem.I8) && !(o == Op.VDiv && !fl)) yield return new(o, t, m, t, t);
                yield return new(Op.VSelect, t, m, t, t, t);
                yield return new(Op.VMask, Ty.I32, m, t);
                yield return new(Op.VReverse, t, m, t);
                for (int k = 0; k < 2; k++)
                {
                    yield return new(Op.VZip, t, m, t, t, Imm: k);
                    if (size >= 4) yield return new(Op.VUnzip, t, m, t, t, Imm: k);
                }
                foreach (bool sg in (bool[])[false, true])
                {
                    if (fl && sg) continue;
                    foreach (Op o in (Op[])[Op.VEq, Op.VNe, Op.VLt, Op.VLe]) yield return new(o, t, m, t, t, Signed: sg);
                    if (m != Mem.I64) { yield return new(Op.VMin, t, m, t, t, Signed: sg); yield return new(Op.VMax, t, m, t, t, Signed: sg); }
                    if (!fl)
                        foreach (Mem to in Ints)
                            if (to > m)
                            {
                                yield return new(Op.VWiden, t, m, t, Imm: (long)to, Signed: sg);
                                yield return new(Op.VWiden, t, m, Ty.V128, Imm: (long)to, Signed: sg);
                            }
                }
                if (fl)
                {
                    yield return new(Op.VSqrt, t, m, t);
                    foreach (int mode in (int[])[8, 9, 10, 11]) yield return new(Op.VRound, t, m, t, Imm: mode);
                    yield return new(Op.VFma, t, m, t, t, t);
                }
                else
                {
                    if (size <= 4) yield return new(Op.VAbs, t, m, t);
                    if (size > 1)
                    {
                        foreach (int k in (int[])[0, 1, 7, 8, 15, 16, 31, 32, 63, 64, 200])
                        {
                            yield return new(Op.VShl, t, m, t, Ty.I32, Imm: k);
                            yield return new(Op.VShr, t, m, t, Ty.I32, Imm: k);
                            if (size <= 4) yield return new(Op.VSar, t, m, t, Ty.I32, Imm: k);
                        }
                        for (int k = 0; k < 3; k++) yield return new(Op.VNarrow, t, m, t, t, Imm: k);
                    }
                    if (size >= 4) { yield return new(Op.VShlV, t, m, t, t); yield return new(Op.VShrV, t, m, t, t); }
                    if (size == 4) yield return new(Op.VSarV, t, m, t, t);
                    if (size <= 2) yield return new(Op.VAvg, t, m, t, t);
                }
            }
            foreach (bool sg in (bool[])[false, true])
            {
                yield return new(Op.VMulHi, t, Mem.I16, t, t, Signed: sg);
                yield return new(Op.VMulWide, t, Mem.I64, t, t, Signed: sg);
            }
            yield return new(Op.VMulAdd, t, Mem.I16, t, t);
            yield return new(Op.VSad, t, Mem.I8, t, t);
            yield return new(Op.VHigh, Ty.V128, Mem.I8, t);
            yield return new(Op.VCvt, t, Mem.I32, t, Imm: (long)Mem.F32);
            yield return new(Op.VCvt, t, Mem.F32, t, Imm: (long)Mem.I32);
            yield return new(Op.VCvt, t, Mem.I32, Ty.V128, Imm: (long)Mem.F64);
            yield return new(Op.VCvt, t, Mem.F32, Ty.V128, Imm: (long)Mem.F64);
            yield return new(Op.VCvt, Ty.V128, Mem.F64, t, Imm: (long)Mem.I32);
            yield return new(Op.VCvt, Ty.V128, Mem.F64, t, Imm: (long)Mem.F32);
        }
        yield return new(Op.VLow, Ty.V128, Mem.I8, Ty.V256);
        yield return new(Op.VConcat, Ty.V256, Mem.I8, Ty.V128, Ty.V128);
    }

    // ---- the model ----

    private static long GetI(ReadOnlySpan<byte> v, Mem m, int k, bool sg) => m switch
    {
        Mem.I8 => sg ? (sbyte)v[k] : v[k],
        Mem.I16 => sg ? BitConverter.ToInt16(v[(2 * k)..]) : BitConverter.ToUInt16(v[(2 * k)..]),
        Mem.I32 or Mem.F32 => sg ? BitConverter.ToInt32(v[(4 * k)..]) : BitConverter.ToUInt32(v[(4 * k)..]),
        _ => BitConverter.ToInt64(v[(8 * k)..]),
    };

    private static double GetF(ReadOnlySpan<byte> v, Mem m, int k) => m == Mem.F32 ? BitConverter.ToSingle(v[(4 * k)..]) : BitConverter.ToDouble(v[(8 * k)..]);

    private static void PutI(Span<byte> v, Mem m, int k, long x)
    {
        int n = Passes.SizeOf(m);
        for (int b = 0; b < n; b++) v[n * k + b] = (byte)(x >> 8 * b);
    }

    private static void PutF(Span<byte> v, Mem m, int k, double x)
    {
        if (m == Mem.F32) BitConverter.TryWriteBytes(v[(4 * k)..], (float)x); else BitConverter.TryWriteBytes(v[(8 * k)..], x);
    }

    private static byte[] Model(Case c, byte[] a, byte[] b, byte[] z)
    {
        int bytes = Vec.Bytes(c.Ty), size = Passes.SizeOf(c.Mem), lanes = bytes / size, bits = 8 * size;
        var r = new byte[c.Ty >= Ty.V128 ? bytes : 8];
        bool fl = Vec.IsFloat(c.Mem), sg = c.Signed;
        Mem m = c.Mem, to = (Mem)c.Imm;
        void I(Func<long, long, long> f, bool s = false) { for (int k = 0; k < lanes; k++) PutI(r, m, k, f(GetI(a, m, k, s), GetI(b, m, k, s))); }
        void F(Func<double, double, double> f) { for (int k = 0; k < lanes; k++) PutF(r, m, k, f(GetF(a, m, k), GetF(b, m, k))); }
        void Bitwise(Func<int, int, int> f) { for (int k = 0; k < bytes; k++) r[k] = (byte)f(a[k], b[k]); }
        switch (c.Op)
        {
            case Op.VSplat: for (int k = 0; k < bytes; k++) r[k] = a[k % size]; break;
            case Op.VScalar: a.AsSpan(0, size).CopyTo(r); break;
            case Op.VInsert: a.AsSpan(0, bytes).CopyTo(r); b.AsSpan(0, size).CopyTo(r.AsSpan(size * (int)c.Imm)); break;
            case Op.VExtract: BitConverter.TryWriteBytes(r, GetI(a, m, (int)c.Imm, sg) & (size == 8 ? -1 : 0xFFFFFFFF)); break;
            case Op.VAdd: if (fl) F((x, y) => x + y); else I((x, y) => x + y); break;
            case Op.VSub: if (fl) F((x, y) => x - y); else I((x, y) => x - y); break;
            case Op.VMul: if (fl) F((x, y) => x * y); else I((x, y) => x * y); break;
            case Op.VDiv: F((x, y) => x / y); break;
            case Op.VAnd: Bitwise((x, y) => x & y); break;
            case Op.VOr: Bitwise((x, y) => x | y); break;
            case Op.VXor: Bitwise((x, y) => x ^ y); break;
            case Op.VAndNot: Bitwise((x, y) => ~x & y); break;
            case Op.VMin: if (fl) F((x, y) => x < y ? x : y); else I(Math.Min, sg); break;
            case Op.VMax: if (fl) F((x, y) => x > y ? x : y); else I(Math.Max, sg); break;
            case Op.VAbs: I((x, _) => x < 0 ? -x : x, true); break;
            case Op.VSqrt: F((x, _) => Math.Sqrt(x)); break;
            case Op.VRound: F((x, _) => (c.Imm & 3) switch { 0 => Math.Round(x, MidpointRounding.ToEven), 1 => Math.Floor(x), 2 => Math.Ceiling(x), _ => Math.Truncate(x) }); break;
            case Op.VFma:
                for (int k = 0; k < lanes; k++)
                    if (m == Mem.F32) PutF(r, m, k, MathF.FusedMultiplyAdd((float)GetF(a, m, k), (float)GetF(b, m, k), (float)GetF(z, m, k)));
                    else PutF(r, m, k, Math.FusedMultiplyAdd(GetF(a, m, k), GetF(b, m, k), GetF(z, m, k)));
                break;
            case Op.VMulHi: I((x, y) => x * y >> 16, sg); break;
            case Op.VMulWide: I((x, y) => sg ? (long)(int)x * (int)y : (long)((ulong)(uint)x * (uint)y)); break;
            case Op.VMulAdd: for (int k = 0; k < lanes; k += 2) PutI(r, Mem.I32, k / 2, GetI(a, m, k, true) * GetI(b, m, k, true) + GetI(a, m, k + 1, true) * GetI(b, m, k + 1, true)); break;
            case Op.VSad: for (int k = 0; k < bytes; k += 8) PutI(r, Mem.I64, k / 8, Enumerable.Range(k, 8).Sum(j => Math.Abs(a[j] - b[j]))); break;
            case Op.VAvg: I((x, y) => x + y + 1 >> 1); break;
            case Op.VShl: I((x, _) => c.Imm >= bits ? 0 : x << (int)c.Imm); break;
            case Op.VShr: I((x, _) => c.Imm >= bits ? 0 : (long)((ulong)x >> (int)c.Imm)); break;
            case Op.VSar: I((x, _) => x >> (int)Math.Min(c.Imm, bits - 1), true); break;
            case Op.VShlV: I((x, y) => (ulong)y >= (ulong)bits ? 0 : x << (int)y); break;
            case Op.VShrV: I((x, y) => (ulong)y >= (ulong)bits ? 0 : (long)((ulong)x >> (int)y)); break;
            case Op.VSarV: I((x, y) => (int)x >> (int)Math.Min((uint)y, 31u)); break;
            case Op.VEq or Op.VNe or Op.VLt or Op.VLe:
                for (int k = 0; k < lanes; k++)
                {
                    bool eq, lt;
                    if (fl) { double x = GetF(a, m, k), y = GetF(b, m, k); (eq, lt) = (x == y, x < y); }
                    else { long x = GetI(a, m, k, sg), y = GetI(b, m, k, sg); (eq, lt) = (x == y, sg ? x < y : (ulong)x < (ulong)y); }
                    PutI(r, m, k, c.Op switch { Op.VEq => eq, Op.VNe => !eq, Op.VLt => lt, _ => lt || eq } ? -1 : 0);
                }
                break;
            case Op.VSelect: for (int k = 0; k < lanes; k++) (GetI(a, m, k, true) < 0 ? b : z).AsSpan(size * k, size).CopyTo(r.AsSpan(size * k)); break;
            case Op.VMask:
            {
                uint x = 0;
                int n = size == 2 ? 1 : size, vb = Vec.Bytes(c.A);
                for (int k = 0; k < vb / n; k++) if (a[size == 2 ? k | 1 : n * k + n - 1] >= 128) x |= 1u << k;
                BitConverter.TryWriteBytes(r, x);
                break;
            }
            case Op.VWiden: for (int k = 0; k < bytes / Passes.SizeOf(to); k++) PutI(r, to, k, GetI(a, m, k, sg)); break;
            case Op.VNarrow:
                for (int k = 0; k < 2 * lanes; k++)
                    PutI(r, m - 1, k, k < lanes ? GetI(a, m, k, false) : GetI(b, m, k - lanes, false));
                break;
            case Op.VCvt:
            {
                int n = Math.Min(Vec.Bytes(c.A) / size, bytes / Passes.SizeOf(to));
                for (int k = 0; k < n; k++)
                    if (!fl) PutF(r, to, k, GetI(a, m, k, true));
                    else if (to == Mem.I32) { double x = GetF(a, m, k); PutI(r, to, k, x > -2147483649.0 && x < 2147483648.0 ? (long)x : int.MinValue); }
                    else PutF(r, to, k, GetF(a, m, k));
                break;
            }
            case Op.VLow: a.AsSpan(0, 16).CopyTo(r); break;
            case Op.VHigh: if (c.A == Ty.V256) a.AsSpan(16, 16).CopyTo(r); else { a.AsSpan(8, 8).CopyTo(r); a.AsSpan(8, 8).CopyTo(r.AsSpan(8)); } break;
            case Op.VConcat: a.AsSpan(0, 16).CopyTo(r); b.AsSpan(0, 16).CopyTo(r.AsSpan(16)); break;
            case Op.VReverse: for (int k = 0; k < lanes; k++) a.AsSpan(size * k, size).CopyTo(r.AsSpan(size * (lanes - 1 - k))); break;
            case Op.VSplice: for (int k = 0; k < bytes; k++) { int j = k + size * (int)c.Imm; r[k] = j < bytes ? a[j] : b[j - bytes]; } break;
            case Op.VZip or Op.VUnzip:
                for (int k = 0; k < lanes; k++)
                {
                    int j = c.Op == Op.VZip ? (k + lanes * (int)c.Imm) / 2 + ((k & 1) != 0 ? lanes : 0) : 2 * k + (int)c.Imm;
                    (j < lanes ? a : b).AsSpan(size * (j % lanes), size).CopyTo(r.AsSpan(size * k));
                }
                break;
            default: throw new InvalidOperationException(c.Op.ToString());
        }
        return r;
    }

    // ---- the test ----

    private static byte[] Operand(Random g, Mem m, Case c, int which)
    {
        var b = new byte[32];
        g.NextBytes(b);
        int size = Passes.SizeOf(m);
        for (int k = 0; k < 32 / size; k++)
        {
            Span<byte> at = b.AsSpan(size * k);
            if (Vec.IsFloat(m))
            {
                // No quiet NaN on both sides: whose payload wins is not specified. No denormals in or out.
                double x = g.Next(10) switch { 0 => 0.0, 1 => -0.0, 2 => 2147483648.0, 3 => -2147483648.5, 4 => 1e30, 5 => which == 0 ? double.NaN : 2.5, 6 => double.PositiveInfinity, var r => (g.NextDouble() - 0.5) * (r == 7 ? 10 : 1e5) };
                if (c.Op is not (Op.VEq or Op.VNe or Op.VLt or Op.VLe or Op.VMin or Op.VMax or Op.VCvt) && (double.IsNaN(x) || double.IsInfinity(x))) x = 1.5;
                if (c.Op is Op.VSqrt) x = Math.Abs(x);
                if (c.Op is Op.VDiv && x == 0) x = 3;
                if (m == Mem.F32) BitConverter.TryWriteBytes(at, (float)x); else BitConverter.TryWriteBytes(at, x);
            }
            else if (g.Next(3) == 0) at[..size].Fill((byte)(g.Next(2) * 255));
        }
        if (c.Op is Op.VShlV or Op.VShrV or Op.VSarV && which == 1) for (int k = 0; k < 32 / size; k++) PutI(b, m, k, g.Next(8) == 0 ? g.Next() : g.Next(8 * size + 2));
        if (which == 0 && (c.Op == Op.VSelect || c.Op == Op.VMask && m == Mem.I16)) for (int k = 0; k < 32 / size; k++) PutI(b, m, k, -g.Next(2));
        if (c.Op == Op.VNarrow && c.Imm != 0) for (int k = 0; k < 32 / size; k++) PutI(b, m, k, size == 8 ? g.NextInt64() : c.Imm == 1 ? g.Next(1 << 4 * size) : g.Next(1 << 4 * size) - (1 << 4 * size - 1));
        return b;
    }

    /// <summary>0: operands from registers; 1: from memory, folded; 2: spilled; 3: a or b constant.</summary>
    private static void Build(Function f, Case c, byte[] a, byte[] b, int form)
    {
        Block e = f.Entry;
        List<Inst> args = [];
        e.Insts = [];
        for (int k = 0; k < 4; k++) args.Add(e.Add(new Inst(Op.Arg, Ty.I64) { Imm = k }));
        Inst Load(Inst p, Ty t, long off = 0) => e.Add(new Inst(Op.Load, t) { A = p, Mem = Vec.MemOf(t), Imm = off });
        Inst? Operand(int k, Ty t, byte[]? constant)
        {
            if (t == Ty.None) return null;
            if (constant != null && t >= Ty.V128) return e.Add(Vec.Const(t, VecBits.Of(constant)));
            return Load(args[k], t);
        }
        bool shift = c.B == Ty.I32 && c.Op != Op.VInsert;
        Inst x = Operand(1, c.A, form == 3 ? a : null)!;
        Inst? y = shift ? e.Add(new Inst(Op.Const, Ty.I32) { Imm = c.Imm }) : Operand(2, c.B, form == 4 ? b : null), z = Operand(3, c.C, null);
        if (shift && form == 1) y = Load(e.Add(new Inst(Op.GlobalAddr, Ty.I64) { Sym = Counts, Imm = 4 * c.Imm }), Ty.I32);
        var extra = new List<Inst>();
        if (form == 2) for (int k = 0; k < 18; k++) extra.Add(Load(args[3], Ty.V256, 32 * k));
        Inst r = e.Add(new Inst(c.Op, c.Ty) { A = x, B = y, C = z, Mem = c.Mem, Imm = shift ? 0 : c.Imm, Signed = c.Signed });
        Inst? sum = null;
        foreach (Inst i in extra) sum = sum == null ? i : e.Add(new Inst(Op.VXor, Ty.V256) { A = sum, B = i });
        if (sum != null)
        {
            // Everything lived at once: now all of it again.
            foreach (Inst i in extra) sum = e.Add(new Inst(Op.VAdd, Ty.V256) { A = sum, B = i });
            e.Add(new Inst(Op.Store, Ty.None) { A = args[0], B = sum, Mem = Mem.V256, Imm = 32 });
        }
        e.Add(new Inst(Op.Store, Ty.None) { A = args[0], B = r, Mem = Vec.MemOf(c.Ty) });
        e.Add(new Inst(Op.Ret, Ty.None));
        f.Rebuild();
        Verifier.Check(f, "the test");
    }

    private static Ftlc.Front.Var? Counts;

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public async Task InstructionsMatchTheirModel(int form)
    {
        Case[] cases = [.. Cases()];
        var g = new Random(form + 1);
        var text = new StringBuilder("#include <stdio.h>\nstatic int counts[256]; static unsigned char out[96];\n");
        var operands = new List<byte[][]>();
        foreach (Case c in cases)
        {
            Mem second = c.Mem;
            operands.Add([Operand(g, c.Mem, c, 0), Operand(g, second, c, 1), Operand(g, c.Mem, c, 2)]);
        }
        for (int k = 0; k < cases.Length; k++)
        {
            text.Append($"__attribute__((noinline)) void op{k}(void* d, void* a, void* b, void* c) {{ *(int*)d = counts[1]; }}\nstatic unsigned char in{k}[3][640] = {{");
            foreach (byte[] v in operands[k]) text.Append('{').Append(string.Join(",", v)).Append("},");
            text.Append("};\n");
        }
        text.Append("static void show(int n) { for (int k = 0; k < n; k++) printf(\"%02x\", out[k]); puts(\"\"); }\nint main(void) { for (int k = 0; k < 256; k++) counts[k] = k;\n");
        for (int k = 0; k < cases.Length; k++) text.Append($"for (int j = 0; j < 96; j++) out[j] = 0; op{k}(out, in{k}[0], in{k}[1], in{k}[2]); show({(cases[k].Ty >= Ty.V128 ? Vec.Bytes(cases[k].Ty) : 8)});\n");
        text.Append("return 0; }\n");
        byte[] image = Compiler.Compile([new Source("p.c", Encoding.UTF8.GetBytes(text.ToString()))], new CompileOptions
        {
            Level = 1, Threads = 1,
            Dump = f =>
            {
                if (!f.Name.StartsWith("op", StringComparison.Ordinal) || !int.TryParse(f.Name[2..], out int k)) return;
                Counts = f.Blocks.SelectMany(b => b.Insts).First(i => i.Op == Op.GlobalAddr).Sym;
                Build(f, cases[k], operands[k][0], operands[k][1], form);
            },
        });
        Outcome o = await CompilerTests.RunAsync(image);
        Assert.True(o.Ok, o.Text);
        string[] lines = o.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var bad = new List<string>();
        for (int k = 0; k < cases.Length; k++)
        {
            byte[] want = Model(cases[k], operands[k][0], operands[k][1], operands[k][2]);
            if (Convert.ToHexStringLower(want) != lines[k]) bad.Add($"{cases[k]}\n a {Convert.ToHexStringLower(operands[k][0])}\n b {Convert.ToHexStringLower(operands[k][1])}\n c {Convert.ToHexStringLower(operands[k][2])}\n want {Convert.ToHexStringLower(want)}\n got  {lines[k]}");
        }
        Assert.True(bad.Count == 0, $"{bad.Count} of {cases.Length}\n{string.Join('\n', bad.Take(12))}");
    }
}
