using System.Runtime.InteropServices;
using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>Calls of the C library whose arguments say enough: small copies and fills become loads and stores, lengths of literals
/// and comparisons with zero are computed.</summary>
public static class Calls
{
    private const int MaxCopy = 128, MaxZero = 256;

    public static bool Run(Function f)
    {
        bool any = false, counted = false;
        foreach (Block b in f.Blocks)
        {
            InstList? now = null;
            for (int k = 0; k < b.Insts.Count; k++)
            {
                Inst i = b.Insts[k];
                if (i.Op == Op.Call && i.Fn is { Runtime: true } fn && i.Args is { Length: 1 or 3 } a && Known(fn.Name, a))
                {
                    if (!counted) { Users(f); counted = true; }
                    int from = (now ??= [.. CollectionsMarshal.AsSpan(b.Insts)[..k]]).Count;
                    if (Expand(i, fn.Name, a, now) is { } v)
                    {
                        i.Fwd = v;
                        for (int n = from; n < now.Count; n++) now[n].Block = b;
                        any = true;
                        continue;
                    }
                }
                now?.Add(i);
            }
            if (now != null) b.Insts = now;
        }
        if (any) f.ResolveAll();
        return any;
    }

    private static bool Known(string name, Inst[] a) => name switch
    {
        "memcpy" or "memmove" or "memset" or "memcmp" => a.Length == 3 && a[2].IsConst,
        "strlen" => a.Length == 1,
        _ => false,
    };

    /// <summary>Marks the calls whose value is only ever compared with zero.</summary>
    private static void Users(Function f)
    {
        foreach (Block b in f.Blocks) foreach (Inst i in b.Insts) i.Mark = true;
        foreach (Block b in f.Blocks)
            foreach (Inst i in b.Insts)
            {
                bool zero = i.Op is Op.CondBr || i.Op is Op.Eq or Op.Ne && i.B is { IsConst: true, Imm: 0 };
                if (i.A != null && !zero) i.A.Mark = false;
                if (i.B != null) i.B.Mark = false;
                if (i.C != null) i.C.Mark = false;
                foreach (Inst a in i.Args ?? []) a.Mark = false;
            }
    }

    private static Inst? Expand(Inst i, string name, Inst[] a, List<Inst> now)
    {
        Inst New(Inst x) { now.Add(x); return x; }
        Inst K(Ty t, long v) => New(new Inst(Op.Const, t) { Imm = v });
        Inst Load(Inst p, int size, long off) => New(new Inst(Op.Load, size == 8 ? Ty.I64 : Ty.I32) { A = p, Imm = off, Mem = Of(size) });
        void Store(Inst p, Inst v, int size, long off) => New(new Inst(Op.Store, Ty.None) { A = p, B = v, Imm = off, Mem = Of(size) });
        long n = a.Length == 3 ? a[2].Imm : 0;
        switch (name)
        {
            case "strlen": return Length(a[0]) is { } l ? K(i.Ty, l) : i.Mark ? Wide(Load(a[0], 1, 0), i.Ty) : null;
            case "memcpy" or "memmove":
                if (n == 0 || a[0] == a[1]) return a[0];
                if (n is 1 or 2 or 4 or 8) { Store(a[0], Load(a[1], (int)n, 0), (int)n, 0); return a[0]; }
                if (n is < 0 or > MaxCopy) return null;
                if (name == "memmove")
                {
                    if (n > 32 || n % 8 != 0) return null;
                    Span<int> at = stackalloc int[4];
                    int m = (int)n / 8;
                    for (int k = 0; k < m; k++) { at[k] = now.Count; Load(a[1], 8, 8 * k); }
                    for (int k = 0; k < m; k++) Store(a[0], now[at[k]], 8, 8 * k);
                    return a[0];
                }
                New(new Inst(Op.MemCopy, Ty.None) { A = a[0], B = a[1], Imm = n });
                return a[0];
            case "memset":
            {
                if (n == 0) return a[0];
                if (n < 0 || !a[1].IsConst) return null;
                ulong fill = (byte)a[1].Imm * 0x0101010101010101ul;
                if (fill == 0 && n <= MaxZero && n is not (1 or 2 or 4 or 8)) { New(new Inst(Op.MemZero, Ty.None) { A = a[0], Imm = n }); return a[0]; }
                if (n > 64) return null;
                Inst? wide = null, narrow = null;
                for (long at = 0; at < n;)
                {
                    int size = n - at >= 8 ? 8 : n - at >= 4 ? 4 : n - at >= 2 ? 2 : 1;
                    Store(a[0], size == 8 ? wide ??= K(Ty.I64, (long)fill) : narrow ??= K(Ty.I32, (int)fill), size, at);
                    at += size;
                }
                return a[0];
            }
            case "memcmp":
            {
                if (n == 0) return K(Ty.I32, 0);
                if (n == 1) return New(new Inst(Op.Sub, Ty.I32) { A = Load(a[0], 1, 0), B = Load(a[1], 1, 0) });
                if (!i.Mark || n is < 0 or > 16) return null;
                if (n is 2 or 4 or 8) return New(new Inst(Op.Ne, Ty.I32) { A = Load(a[0], (int)n, 0), B = Load(a[1], (int)n, 0) });
                if (n == 3) return null;
                // Two pieces, which overlap when the length is not a power of two.
                int part = n > 8 ? 8 : 4;
                Ty t = part == 8 ? Ty.I64 : Ty.I32;
                Inst x = New(new Inst(Op.Xor, t) { A = Load(a[0], part, 0), B = Load(a[1], part, 0) });
                Inst y = New(new Inst(Op.Xor, t) { A = Load(a[0], part, n - part), B = Load(a[1], part, n - part) });
                return New(new Inst(Op.Ne, Ty.I32) { A = New(new Inst(Op.Or, t) { A = x, B = y }), B = K(t, 0) });
            }
            default: return null;
        }

        Inst Wide(Inst v, Ty t) => t == Ty.I64 ? New(new Inst(Op.ZExt, Ty.I64) { A = v }) : v;
    }

    private static Mem Of(int size) => size switch { 1 => Mem.I8, 2 => Mem.I16, 4 => Mem.I32, _ => Mem.I64 };

    /// <summary>The length of a string that never changes.</summary>
    private static long? Length(Inst p)
    {
        var (g, off) = Alias.Strip(p);
        if (g is not { Op: Op.GlobalAddr, Sym: { Defined: true, Tls: false } v } || !(v.ReadOnly || Summaries.IsConst(v)) || v.Relocs.Count > 0) return null;
        off += g.Imm;
        if (off < 0 || off >= v.Ty.Size) return null;
        ReadOnlySpan<byte> d = v.Data;
        if (off >= d.Length) return 0;
        int n = d[(int)off..].IndexOf((byte)0);
        return n >= 0 ? n : d.Length < v.Ty.Size ? d.Length - off : null;
    }
}
