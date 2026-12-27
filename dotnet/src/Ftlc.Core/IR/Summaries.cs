using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>What the whole program shows about its functions and static data. Written between the parallel phases only.</summary>
public static class Summaries
{
    /// <summary>A function's effects as its callers see them; its callees come first, else they are taken for the worst.</summary>
    public static void Of(Function f)
    {
        var s = new Summary { Writes = false, Reads = false, Ends = true };
        var alias = new Alias(f, args: true);
        int n = f.Params.Length;
        Span<int> cls = stackalloc int[Math.Min(n, 64)];
        cls.Clear();
        foreach (Block b in f.Blocks)
        {
            if (b.Loop != null) s.Ends = false;
            foreach (Inst i in b.Insts)
            {
                if (i.Op == Op.Arg && i.Imm < cls.Length) cls[(int)i.Imm] = alias.Class(i);
                if (i.Op is Op.AsmOp or Op.Trap or Op.Syscall || i.Volatile || i.Op == Op.Call && i.Fn?.Sum is not { Ends: true }) s.Ends = false;
                if (i.Op is Op.AsmOp or Op.Syscall or Op.IndirectBr || i.Volatile || i.Op == Op.Call && i.Fn?.Sum == null) s.Writes = s.Reads = true;
                else if (i.Op == Op.Call)
                {
                    s.Writes |= i.Fn!.Sum!.Writes;
                    s.Reads |= i.Fn.Sum.Reads;
                }
            }
        }
        for (int k = 0; k < cls.Length; k++) if (cls[k] != 0 && alias.Private(cls[k])) s.NoCapture |= 1ul << k;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
                switch (i.Op)
                {
                    case Op.Store or Op.MemZero or Op.VMaskStore: Write(i.A!, cls); break;
                    case Op.MemCopy: Write(i.A!, cls); Read(i.B); break;
                    case Op.VMaskLoad or Op.Load: Read(i.A); break;
                    case Op.Call:
                        for (int k = 0; k < i.Args!.Length; k++)
                        {
                            int c = alias.Class(i.Args[k]);
                            if (c == 0 || alias.LocalPrivate(c) && alias.Base(c)!.Op == Op.Alloca) continue;
                            if (i.Fn?.Sum is not { } g || k >= 64 || (g.WritesParams >> k & 1) != 0) Write(i.Args[k], cls);
                        }
                        break;
                }
        f.Source.Sum = s;

        void Read(Inst? p)
        {
            if (p == null) return;
            int c = alias.Class(p);
            if (c != 0 && (alias.Base(c)!.Op == Op.Alloca || Alias.Constant(alias.Base(c)))) return;
            s.Reads = true;
        }

        void Write(Inst p, ReadOnlySpan<int> cls)
        {
            int c = alias.Class(p);
            if (c != 0)
            {
                if (alias.Base(c)!.Op == Op.Alloca) return;
                int k = cls.IndexOf(c);
                if (k >= 0 && alias.Private(c)) { s.WritesParams |= 1ul << k; return; }
            }
            s.Writes = true;
        }
    }

    /// <summary>Which static data has no pointers to it, and which is never written.</summary>
    public static void Globals(List<Function> functions, IEnumerable<Var> vars)
    {
        var all = new List<Var>();
        foreach (Var v in vars)
        {
            all.Add(v);
            v.Hidden = v is { Defined: true, Tls: false, InAsm: false, Host: null, Section: null } && v.Name is not ("environ" or "__ftl_envp" or "__ftl_tls_info") && /* the linker writes these */ !v.Ty.Volatile;
            v.ReadOnly = v.Hidden;
        }
        foreach (Var v in all) foreach (Reloc r in v.Relocs) if (r.Target?.Resolved is { } t) t.Hidden = t.ReadOnly = false;
        var seen = new Alias[functions.Count];
        Parallel.For(0, seen.Length, k => seen[k] = new Alias(functions[k]));
        for (int n = 0; n < seen.Length; n++)
        {
            Alias a = seen[n];
            for (int c = 1; c < a.Count; c++) if (a.Base(c) is { Op: Op.GlobalAddr, Sym: { } v } && !a.Private(c)) v.Hidden = v.ReadOnly = false;
            foreach (Block b in functions[n].Blocks)
                foreach (Inst i in b.Insts)
                {
                    if (i.Op == Op.Call) foreach (Inst x in i.Args!) Written(x);
                    else if (i.WritesMemory && i.A != null) Written(i.A);
                }
            void Written(Inst p) { if (a.Class(p) is > 0 and var c && a.Base(c) is { Op: Op.GlobalAddr, Sym: { } v }) v.ReadOnly = false; }
        }
        foreach (Var v in all) v.ReadOnly |= IsConst(v);
    }

    public static bool IsConst(Var v)
    {
        if (v.IsString) return true;
        if (v.Host != null) return false;
        CType t = v.Ty;
        while (t.Kind == TypeKind.Array) { if (t.Volatile) return false; t = t.Base!; }
        return v is { Defined: true, Global: true } && (t.Q & Quals.Const) != 0 && !t.Volatile;
    }

    /// <summary>The value that a load of constant data gives; null when it has to be loaded.</summary>
    public static Inst? Read(Inst load)
    {
        var (g, off) = Alias.Strip(load.A!);
        if (g is not { Op: Op.GlobalAddr, Sym: { } v } || load.Volatile || !(v.ReadOnly || IsConst(v)) || !v.Defined || v.Tls) return null;
        off += g.Imm + load.Imm;
        int size = Alias.SizeOf(load.Mem);
        if (off < 0 || size > 8 || off + size > v.Ty.Size) return null;
        foreach (Reloc r in CollectionsMarshal.AsSpan(v.Relocs))
        {
            if (r.Offset + 8 <= off || r.Offset >= off + size) continue;
            if (r.Offset != off || load.Mem != Mem.I64 || r.Label != null) return null;
            if (r.Fn != null) return r.Addend == 0 ? new Inst(Op.FuncAddr, Ty.I64) { Fn = r.Fn.Resolved } : null;
            return r.Target?.Resolved is { Defined: true, Tls: false } t ? new Inst(Op.GlobalAddr, Ty.I64) { Sym = t, Imm = r.Addend } : null;
        }
        Span<byte> at = stackalloc byte[8];
        at.Clear();
        if (v.Data is { } d && off < d.Length) d.AsSpan((int)off, (int)Math.Min(size, d.Length - off)).CopyTo(at);
        long x = BinaryPrimitives.ReadInt64LittleEndian(at);
        x = load.Mem switch
        {
            Mem.I8 => load.Signed ? (sbyte)x : (byte)x, Mem.I16 => load.Signed ? (short)x : (ushort)x, Mem.I32 or Mem.F32 => (int)x, _ => x,
        };
        return new Inst(load.Ty is Ty.F32 or Ty.F64 ? Op.FConst : Op.Const, load.Ty) { Imm = x };
    }
}
