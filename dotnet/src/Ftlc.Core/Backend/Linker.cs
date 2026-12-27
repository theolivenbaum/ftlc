using System.Buffers.Binary;
using System.Text;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.Backend;

/// <summary>Lays out code and data at fixed addresses, resolves every relocation, and writes a static ELF file.</summary>
public class Linker
{
    protected const long Base = 0x400000;

    protected virtual long Page => 4096;
    protected virtual int Machine => 62;

    private readonly Dictionary<Var, long> _at = [];
    private readonly Dictionary<Func, FuncCode> _code = [];
    private readonly Dictionary<long, long> _pool = [];
    private long _tcb;

    public byte[] Link(IReadOnlyList<FuncCode> code, Func main, Func exit, IEnumerable<Var> extra, bool symbols)
    {
        foreach (FuncCode c in code) if (c.Fn != null) _code[c.Fn] = c;
        List<Var> globals = Reachable(code, extra);

        foreach (FuncCode c in code)
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan()) if (r.Kind == RelocKind.Import) Imported.Add(r.Fn!);

        // Code.
        FuncCode start = Start(main, exit, globals);
        long at = Base + HeaderSize;
        long textStart = Base;
        foreach (FuncCode c in code.Prepend(start))
        {
            at = Align(at, Math.Max(16, c.Fn?.Align ?? 0));
            c.Address = at;
            at += c.Code.Length;
        }
        long textEnd = at;

        // Read-only data: tables, constants, then variables.
        long roStart = NextSegment(textEnd);
        at = Align(roStart, 16);
        var tables = new Dictionary<(FuncCode, int), long>();
        foreach (FuncCode c in code)
        {
            for (int t = 0; t < c.Tables.Length; t++) { tables[(c, t)] = at; at += 8L * c.Tables[t].Length; }
        }
        at = Align(at, 16);
        foreach (FuncCode c in code.Prepend(start))
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
                if (r.Kind == RelocKind.PoolAbs && _pool.TryAdd(r.Addend, at)) at += 16;
        foreach (Var v in globals) if (ReadOnly(v)) Place(v, ref at);
        long roEnd = at;

        long rwStart = NextSegment(roEnd);
        at = Reserve(rwStart);
        foreach (Var v in globals) if (!ReadOnly(v) && !v.Tls && !IsZero(v)) Place(v, ref at);
        int tlsAlign = 64;
        foreach (Var v in globals) if (v.Tls) tlsAlign = Math.Max(tlsAlign, AlignOf(v));
        at = Align(at, tlsAlign);
        long tlsStart = at, tlsInitStart = 0;
        foreach (bool zero in (ReadOnlySpan<bool>)[true, false])
            foreach (Var v in globals)
            {
                if (!v.Tls || IsZero(v) != zero) continue;
                at = Align(at, AlignOf(v));
                if (!zero && tlsInitStart == 0) tlsInitStart = at;
                Place(v, ref at);
            }
        at = Align(at, tlsAlign);
        _tcb = at;
        long tlsSize = _tcb - tlsStart, tlsInit = tlsInitStart != 0 ? _tcb - tlsInitStart : 0;
        at += 64;
        long image = at - (tlsSize - tlsInit);
        at += tlsInit;
        long rwEnd = at;
        foreach (bool big in (ReadOnlySpan<bool>)[false, true])
            foreach (Var v in globals)
                if (!ReadOnly(v) && !v.Tls && IsZero(v) && v.Ty.Size >= 1 << 20 == big) Place(v, ref at);
        long bssEnd = at;
        if (bssEnd > int.MaxValue) throw new CompileError("error: the program's data does not fit below 2 GB");

        // The file: segments one after another, each at the page offset of its address.
        long roOff = textEnd - Base, rwOff = roOff + (roEnd - roStart);
        var file = new byte[rwOff + (rwEnd - rwStart)];
        long Off(long address) => address >= rwStart ? address - rwStart + rwOff : address >= roStart ? address - roStart + roOff : address - Base;

        foreach (FuncCode c in code.Prepend(start))
        {
            Span<byte> o = file.AsSpan((int)Off(c.Address), c.Code.Length);
            c.Code.CopyTo(o);
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
            {
                long v = r.Kind switch
                {
                    >= RelocKind.Branch26 => Relocate(o, r, r.Fn != null ? AddressOf(r.Fn) : r.Sym == null ? _tcb : _at[r.Sym.Resolved], c.Address + r.At, _tcb),
                    RelocKind.Call => AddressOf(r.Fn!) - (c.Address + r.At + 4),
                    RelocKind.FuncAbs => AddressOf(r.Fn!) + r.Addend,
                    RelocKind.Import => ImportAddress(r.Fn!) - (c.Address + r.At + 4),
                    RelocKind.VarAbs => r.Sym == null ? _tcb : _at[r.Sym.Resolved] + r.Addend,
                    RelocKind.TlsOff => _at[r.Sym!.Resolved] + r.Addend - _tcb,
                    RelocKind.PoolAbs => _pool[r.Addend],
                    RelocKind.TableAbs => tables[(c, (int)r.Addend)],
                    _ => c.Address + c.Labels[(int)r.Addend],
                };
                if (r.Kind >= RelocKind.Branch26) continue;
                if (v is < int.MinValue or > int.MaxValue) throw new CompileError($"error: an address in '{c.Name}' is out of range");
                BinaryPrimitives.WriteInt32LittleEndian(o[r.At..], (int)v);
            }
            for (int t = 0; t < c.Tables.Length; t++)
            {
                Span<byte> to = file.AsSpan((int)Off(tables[(c, t)]));
                for (int k = 0; k < c.Tables[t].Length; k++) BinaryPrimitives.WriteInt64LittleEndian(to[(8 * k)..], c.Address + c.Tables[t][k]);
            }
        }
        foreach (var (bits, address) in _pool) BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan((int)Off(address)), bits);
        foreach (Var v in globals)
        {
            if (IsZero(v) && !ReadOnly(v)) continue;
            Span<byte> o = file.AsSpan((int)Off(_at[v]));
            v.Data?.CopyTo(o);
            foreach (Reloc r in v.Relocs)
            {
                long a = r.Label is { } l ? _code[l.Owner!].Address + _code[l.Owner!].Labels[l.AddrId]
                    : r.Fn != null ? AddressOf(r.Fn) : _at[r.Target!.Resolved];
                BinaryPrimitives.WriteInt64LittleEndian(o[(int)r.Offset..], a + r.Addend);
            }
            if (v.Runtime && v.Name == "__ftl_tls_info")
            {
                ReadOnlySpan<long> info = [image, tlsSize, _tcb, tlsAlign, tlsInit];
                for (int k = 0; k < 5; k++) BinaryPrimitives.WriteInt64LittleEndian(o[(8 * k)..], info[k]);
            }
        }
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan((int)Off(_tcb)), _tcb);
        if (tlsInit > 0) file.AsSpan((int)Off(_tcb - tlsInit), (int)tlsInit).CopyTo(file.AsSpan((int)Off(_tcb + 64)));

        return Finish(file, start, code, new Layout(textStart, textEnd, roOff, roStart, roEnd, rwOff, rwStart, rwEnd, bssEnd), symbols);
    }

    protected readonly record struct Layout(long TextStart, long TextEnd, long RoOff, long RoStart, long RoEnd, long RwOff, long RwStart, long RwEnd, long BssEnd);

    protected virtual long HeaderSize => 64 + 4 * 56;

    /// <summary>Where the next segment starts: on a page of its own, at the page offset it has in the file.</summary>
    protected virtual long NextSegment(long end) => end % Page == 0 ? end : Align(end, Page) + end % Page;

    /// <summary>Takes room at the start of the writable data.</summary>
    protected virtual long Reserve(long at) => at;
    /// <summary>The functions of the system that the code calls, in the order of the code.</summary>
    protected List<Func> Imported { get; } = [];

    protected virtual long ImportAddress(Func f) => throw new InvalidOperationException(f.Name);

    /// <summary>Makes the file from the segments: here, writes the headers into the room left for them.</summary>
    protected virtual byte[] Finish(byte[] file, FuncCode start, IReadOnlyList<FuncCode> code, Layout s, bool symbols)
    {
        Headers(file, start.Address,
        [
            (1, 5, 0, s.TextStart, s.TextEnd - s.TextStart, s.TextEnd - s.TextStart, Page),
            (1, 4, s.RoOff, s.RoStart, s.RoEnd - s.RoStart, s.RoEnd - s.RoStart, Page),
            (1, 6, s.RwOff, s.RwStart, s.RwEnd - s.RwStart, s.BssEnd - s.RwStart, Page),
            (0x6474E551, 6, 0, 0, 0, 0, 16),
        ]);
        return symbols ? AddSymbols(file, code.Prepend(start)) : file;
    }

    /// <summary>The variables that the code uses, and those that these point to.</summary>
    internal static List<Var> Reachable(IReadOnlyList<FuncCode> code, IEnumerable<Var> extra)
    {
        var globals = new List<Var>();
        var seen = new HashSet<Var>();
        var work = new Queue<Var>(extra.Where(seen.Add));
        void Need(Var? v) { if (v != null && seen.Add(v = v.Resolved)) work.Enqueue(v); }
        foreach (FuncCode c in code) foreach (ref readonly CodeReloc r in c.Relocs.AsSpan()) Need(r.Sym);
        while (work.TryDequeue(out Var? v))
        {
            globals.Add(v);
            foreach (Reloc r in v.Relocs) Need(r.Target);
        }
        return globals;
    }

    internal static long Align(long v, long a) => (v + a - 1) / a * a;
    internal static int AlignOf(Var v) => Math.Max(Math.Max(v.Align, v.Ty.Align), v.Ty.Kind == TypeKind.Array && v.Ty.Size >= 32 ? 16 : 1);
    internal static long SizeOf(Var v) => Math.Max(v.Ty.Size, v.Data?.Length ?? 0);
    internal static bool IsZero(Var v) => v.Relocs.Count == 0 && (v.Data == null || !v.Data.AsSpan().ContainsAnyExcept((byte)0)) && !(v.Runtime && v.Name == "__ftl_tls_info");

    internal static bool ReadOnly(Var v)
    {
        if (v.Tls) return false;
        if (v.IsString) return true;
        CType t = v.Ty;
        while (t.Kind == TypeKind.Array) t = t.Base!;
        return (t.Q & (Quals.Const | Quals.Volatile)) == Quals.Const && v.Data != null;
    }

    private void Place(Var v, ref long at)
    {
        at = Align(at, AlignOf(v));
        _at[v] = at;
        at += Math.Max(SizeOf(v), 1);
    }

    private long AddressOf(Func f) => _code.TryGetValue(f.Resolved, out FuncCode? c) ? c.Address : throw new CompileError($"error: undefined function '{f.Name}'");

    /// <summary>The program's entry: sets the thread pointer, finds the arguments, calls main, exits.</summary>
    protected virtual FuncCode Start(Func main, Func exit, List<Var> globals)
    {
        var a = new Assembler();
        a.MovRI(R.Rdi, 0x1002);
        a.MovRAddr(R.Rsi, RelocKind.VarAbs, null, null, 0);
        a.MovRI(R.Rax, 158);
        a.Bytes([0x0F, 0x05]);
        a.RR(0x33, R.Rbp, R.Rbp, false);
        a.RM(0x8B, R.Rdi, new MemRef(R.Rsp), false);
        a.Lea(R.Rsi, new MemRef(R.Rsp, 8));
        a.Lea(R.Rdx, new MemRef(R.Rsp, 16) { Index = R.Rdi, Scale = 8 });
        foreach (Var v in globals)
            if (v.Name is "environ" or "__ftl_envp" && v.Ty.Size == 8 && !v.Static)
                a.RM(0x89, R.Rdx, new MemRef(R.None) { HasReloc = true, Kind = RelocKind.VarAbs, Sym = v }, true);
        a.Call(main);
        a.MovRR(R.Rdi, R.Rax, true);
        a.Call(exit);
        a.Bytes([0x0F, 0x0B]);
        return new FuncCode { Name = "_start", Code = a.Code.AsSpan(0, a.Pos).ToArray(), Relocs = [.. a.Relocs] };
    }

    /// <summary>Fills in a relocation of another machine; the result does not matter.</summary>
    protected virtual long Relocate(Span<byte> code, in CodeReloc r, long target, long place, long tcb) => throw new InvalidOperationException(r.Kind.ToString());

    private void Headers(Span<byte> f, long entry, ReadOnlySpan<(uint Type, uint Flags, long Off, long Addr, long File, long Mem, long Align)> segments)
    {
        ((ReadOnlySpan<byte>)[0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1]).CopyTo(f);
        BinaryPrimitives.WriteUInt16LittleEndian(f[16..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(f[18..], (ushort)Machine);
        BinaryPrimitives.WriteUInt32LittleEndian(f[20..], 1);
        BinaryPrimitives.WriteInt64LittleEndian(f[24..], entry);
        BinaryPrimitives.WriteInt64LittleEndian(f[32..], 64);
        BinaryPrimitives.WriteUInt16LittleEndian(f[52..], 64);
        BinaryPrimitives.WriteUInt16LittleEndian(f[54..], 56);
        BinaryPrimitives.WriteUInt16LittleEndian(f[56..], (ushort)segments.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(f[58..], 64);
        for (int k = 0; k < segments.Length; k++)
        {
            Span<byte> p = f[(64 + 56 * k)..];
            var s = segments[k];
            BinaryPrimitives.WriteUInt32LittleEndian(p, s.Type);
            BinaryPrimitives.WriteUInt32LittleEndian(p[4..], s.Flags);
            BinaryPrimitives.WriteInt64LittleEndian(p[8..], s.Off);
            BinaryPrimitives.WriteInt64LittleEndian(p[16..], s.Addr);
            BinaryPrimitives.WriteInt64LittleEndian(p[24..], s.Addr);
            BinaryPrimitives.WriteInt64LittleEndian(p[32..], s.File);
            BinaryPrimitives.WriteInt64LittleEndian(p[40..], s.Mem);
            BinaryPrimitives.WriteInt64LittleEndian(p[48..], s.Align);
        }
    }

    /// <summary>A symbol table of the functions, for objdump and debuggers.</summary>
    private static byte[] AddSymbols(byte[] file, IEnumerable<FuncCode> code)
    {
        using var o = new MemoryStream();
        o.Write(file);
        while (o.Length % 8 != 0) o.WriteByte(0);
        var strings = new MemoryStream();
        strings.WriteByte(0);
        long symAt = o.Length;
        Span<byte> e = stackalloc byte[24];
        e.Clear();
        o.Write(e);
        int locals = 1;
        long lo = long.MaxValue, hi = 0;
        foreach (FuncCode c in code)
        {
            e.Clear();
            BinaryPrimitives.WriteInt32LittleEndian(e, (int)strings.Length);
            e[4] = 2;
            BinaryPrimitives.WriteUInt16LittleEndian(e[6..], 1);
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], c.Address);
            BinaryPrimitives.WriteInt64LittleEndian(e[16..], c.Code.Length);
            o.Write(e);
            strings.Write(Encoding.UTF8.GetBytes(c.Name));
            strings.WriteByte(0);
            locals++;
            lo = Math.Min(lo, c.Address);
            hi = Math.Max(hi, c.Address + c.Code.Length);
        }
        long symSize = o.Length - symAt, strAt = o.Length;
        o.Write(strings.ToArray());
        long namesAt = o.Length;
        o.Write("\0.text\0.symtab\0.strtab\0.shstrtab\0"u8);
        while (o.Length % 8 != 0) o.WriteByte(0);
        long table = o.Length;
        void Section(int name, int type, long flags, long addr, long off, long size, int link, int info, long align, long entry)
        {
            Span<byte> s = stackalloc byte[64];
            BinaryPrimitives.WriteInt32LittleEndian(s, name);
            BinaryPrimitives.WriteInt32LittleEndian(s[4..], type);
            BinaryPrimitives.WriteInt64LittleEndian(s[8..], flags);
            BinaryPrimitives.WriteInt64LittleEndian(s[16..], addr);
            BinaryPrimitives.WriteInt64LittleEndian(s[24..], off);
            BinaryPrimitives.WriteInt64LittleEndian(s[32..], size);
            BinaryPrimitives.WriteInt32LittleEndian(s[40..], link);
            BinaryPrimitives.WriteInt32LittleEndian(s[44..], info);
            BinaryPrimitives.WriteInt64LittleEndian(s[48..], align);
            BinaryPrimitives.WriteInt64LittleEndian(s[56..], entry);
            o.Write(s);
        }
        Section(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Section(1, 1, 6, lo, lo - Base, hi - lo, 0, 0, 16, 0);
        Section(7, 2, 0, 0, symAt, symSize, 3, locals, 8, 24);
        Section(15, 3, 0, 0, strAt, strings.Length, 0, 0, 1, 0);
        Section(23, 3, 0, 0, namesAt, 33, 0, 0, 1, 0);
        byte[] all = o.ToArray();
        BinaryPrimitives.WriteInt64LittleEndian(all.AsSpan(40), table);
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(60), 5);
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(62), 4);
        return all;
    }
}
