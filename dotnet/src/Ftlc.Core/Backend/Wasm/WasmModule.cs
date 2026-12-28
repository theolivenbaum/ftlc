using Ftlc.IR;
using System.Buffers.Binary;
using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.Backend.Wasm;

/// <summary>Lays out the data, numbers functions, types and the function table, and writes the module. Memory from the
/// bottom: a page that is never used, the stack, data, zeroed data, the heap.</summary>
public sealed class WasmModule
{
    public const int StackPointer = 0, StackFloor = 1;          // globals
    private const long Floor = 0x10000, StackTop = Floor + (8 << 20), Page = 65536;
    private const int ZeroRun = 64, MaxSegments = 4096;

    private static readonly int PtrSize = Target.Current.PtrSize;
    private readonly Dictionary<Var, long> _at = [];
    private readonly Dictionary<Func, int> _index = [];
    private readonly Dictionary<Func, int> _slot = [];          // in the function table; 0 stays empty: the null pointer
    private readonly List<Func> _table = [];
    private readonly Dictionary<string, int> _typeIndex = [];
    private readonly List<string> _types = [];
    private readonly Dictionary<string, int> _part = [];        // of the table, by the type that a call names
    private long _tcb;

    /// <param name="maxMemory">In bytes; 0: no limit.</param>
    public byte[] Write(LinkInput p, long maxMemory)
    {
        List<FuncCode> code = [Start(p), .. p.Code];
        var globals = new List<Var>();
        var seen = new HashSet<Var>();
        var work = new Queue<Var>(p.Extra.Where(seen.Add));
        var imports = new List<Func>();
        void Need(Var? v) { if (v != null && seen.Add(v = v.Resolved)) work.Enqueue(v); }
        void Point(Func f) { f = f.Resolved; if (_slot.TryAdd(f, _table.Count + 1)) _table.Add(f); }
        foreach (FuncCode c in code)
            foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
            {
                Need(r.Sym);
                if (r.Fn == null) continue;
                if (WasmSig.Import(r.Fn) != null && _index.TryAdd(r.Fn, imports.Count)) imports.Add(r.Fn);
                if (r.Kind == RelocKind.FuncAbs) Point(r.Fn);
            }
        while (work.TryDequeue(out Var? v))
        {
            globals.Add(v);
            foreach (Reloc r in v.Relocs)
            {
                Need(r.Target);
                if (r.Fn == null) continue;
                Point(r.Fn);
                if (WasmSig.Import(r.Fn) != null && _index.TryAdd(r.Fn, imports.Count)) imports.Add(r.Fn);
            }
        }
        for (int k = 0; k < code.Count; k++) if (code[k].Fn is { } f) _index[f] = imports.Count + k;
        int[] table = Adapt(code, imports.Count);

        // Data: constants, variables, thread-locals and the block after them, zeroed variables with the big ones last.
        long at = StackTop;
        foreach (bool ro in (ReadOnlySpan<bool>)[true, false])
            foreach (Var v in globals) if (!v.Tls && !Linker.IsZero(v) && Linker.ReadOnly(v) == ro) Place(v, ref at);
        foreach (Var v in globals) if (v.Tls) Place(v, ref at);
        _tcb = at = Align(at, 64);
        at += 64;
        var data = new byte[at - StackTop];
        foreach (bool big in (ReadOnlySpan<bool>)[false, true])
            foreach (Var v in globals) if (!v.Tls && Linker.IsZero(v) && v.Ty.Size >= 1 << 20 == big) Place(v, ref at);
        long heap = Align(at, Page), limit = PtrSize == 4 ? int.MaxValue : 1L << 32;
        if (heap > limit) throw new CompileError($"error: static data too large: WASI needs it below {(PtrSize == 4 ? "2 GiB" : "4 GiB")}");
        if (maxMemory > 0 && maxMemory < heap)
            throw new CompileError($"error: -Wl,--max-memory={maxMemory}: the program needs {heap} bytes before it allocates any");
        foreach (Var v in globals)
        {
            if (Linker.IsZero(v)) continue;
            Span<byte> o = data.AsSpan((int)(_at[v] - StackTop));
            v.Data?.CopyTo(o);
            foreach (Reloc r in v.Relocs)
                if (r.Minus is { } m)
                {
                    long d = r.Label!.AddrId - m.AddrId + r.Addend;
                    if (r.Size == 8) BinaryPrimitives.WriteInt64LittleEndian(o[(int)r.Offset..], d);
                    else BinaryPrimitives.WriteInt32LittleEndian(o[(int)r.Offset..], (int)d);
                }
                else Pointer(o[(int)r.Offset..], (r.Label != null ? r.Label.AddrId + 1 : r.Fn != null ? _slot[r.Fn.Resolved] : _at[r.Target!.Resolved]) + r.Addend);
        }
        Pointer(data.AsSpan((int)(_tcb - StackTop)), _tcb);

        // Bodies first: they number the types they use.
        var bodies = new WasmBuffer();
        bodies.Uleb(code.Count);
        var body = new WasmBuffer();
        foreach (FuncCode c in code) { Body((WasmCode)c, body, heap); bodies.Sized(body); }
        var importTypes = imports.Select(f => TypeIndex(WasmSig.Of(f))).ToArray();
        var funcTypes = code.Select(c => TypeIndex(((WasmCode)c).Sig)).ToArray();
        int jump = TypeIndex(WasmSig.Address + ">");
        bool jumps = code.Exists(c => c.Name == "longjmp");

        var o2 = new WasmBuffer();
        o2.Append([0, (byte)'a', (byte)'s', (byte)'m', 1, 0, 0, 0]);
        var s = new WasmBuffer();
        void Section(int id) { o2.Byte(id); o2.Sized(s); s.Clear(); }
        s.Uleb(_types.Count);
        foreach (string t in _types)
        {
            int n = t.IndexOf('>');
            s.Byte(0x60);
            s.Uleb(n);
            foreach (char x in t.AsSpan(0, n)) s.Byte(Wop.TypeOf(x));
            s.Uleb(t.Length - n - 1);
            foreach (char x in t.AsSpan(n + 1)) s.Byte(Wop.TypeOf(x));
        }
        Section(1);
        s.Uleb(imports.Count);
        for (int k = 0; k < imports.Count; k++)
        {
            var (module, name) = WasmSig.Import(imports[k])!.Value;
            s.Name(module);
            s.Name(name);
            s.Byte(0);
            s.Uleb(importTypes[k]);
        }
        Section(2);
        s.Uleb(funcTypes.Length);
        foreach (int t in funcTypes) s.Uleb(t);
        Section(3);
        s.Uleb(1);
        s.Append([0x70, 1]);
        s.Uleb(table.Length);
        s.Uleb(table.Length);
        Section(4);
        s.Uleb(1);
        s.Byte((PtrSize == 8 ? 4 : 0) | (maxMemory > 0 ? 1 : 0));
        s.Uleb((ulong)(heap / Page));
        if (maxMemory > 0) s.Uleb((ulong)(maxMemory / Page));
        Section(5);
        if (jumps)
        {
            s.Append([1, 0]);
            s.Uleb(jump);
            Section(13);
        }
        s.Uleb(2);
        foreach (var (value, mutable) in (ReadOnlySpan<(long, byte)>)[(StackTop, 1), (Floor, 0)])
        {
            s.Byte(Wop.TypeOf(WasmSig.Address));
            s.Byte(mutable);
            Address(s, value);
        }
        Section(6);
        s.Uleb(2 + p.Exports.Count);
        s.Name(p.Reactor ? "_initialize" : "_start");
        s.Byte(0);
        s.Uleb(imports.Count);
        foreach (var (name, f) in p.Exports)
        {
            s.Name(name);
            s.Byte(0);
            s.Uleb(IndexOf(f));
        }
        s.Name("memory");
        s.Append([2, 0]);
        Section(7);
        if (_table.Count > 0)
        {
            // Without the empty entries.
            var runs = new List<(int From, int To)>();
            for (int k = 1; k < table.Length; k++)
                if (table[k] < 0) continue;
                else if (runs.Count > 0 && runs[^1].To == k) runs[^1] = (runs[^1].From, k + 1);
                else runs.Add((k, k + 1));
            s.Uleb(runs.Count);
            foreach (var (from, to) in runs)
            {
                s.Append([0, Wop.I32Const]);
                s.Sleb(from);
                s.Byte(Wop.End);
                s.Uleb(to - from);
                for (int k = from; k < to; k++) s.Uleb(table[k]);
            }
            Section(9);
        }
        o2.Byte(10);
        o2.Sized(bodies);
        Data(s, data);
        Section(11);
        if (p.Symbols)
        {
            s.Name("name");
            var names = new WasmBuffer();
            names.Uleb(imports.Count + code.Count);
            for (int k = 0; k < imports.Count + code.Count; k++)
            {
                names.Uleb(k);
                names.Name(k < imports.Count ? imports[k].Name : code[k - imports.Count].Name);
            }
            s.Byte(1);
            s.Sized(names);
            Section(0);
        }
        return o2.Bytes.ToArray();
    }

    /// <summary>The function table: one part with every function whose address is taken, and one more for each type that
    /// calls name while there are functions of a similar type: C programs do call through cast pointers. There such
    /// functions stand behind an adapter; what is of a quite different type stays a trap. The runtime's own calls of its own
    /// functions have the right types.</summary>
    private int[] Adapt(List<FuncCode> code, int imports)
    {
        int size = _table.Count + 1;
        var table = new List<int>(size) { -1 };
        foreach (Func f in _table) table.Add(IndexOf(f));
        var calls = new List<string>();
        var user = new HashSet<string>();
        foreach (FuncCode c in code)
            foreach (string t in ((WasmCode)c).Types)
            {
                if (_part.TryAdd(t, 0)) calls.Add(t);
                if (c.Fn is { Runtime: false }) user.Add(t);
            }
        var made = new Dictionary<(string, Func), int>();
        foreach (string t in calls)
        {
            int[]? part = null;
            for (int k = 0; k < _table.Count; k++)
            {
                Func f = _table[k];
                string own = WasmSig.Of(f);
                if (own == t || (f.Runtime && !user.Contains(t)) || !Similar(own, t)) continue;
                if (part == null)
                {
                    part = new int[size];
                    Array.Fill(part, -1);
                    for (int j = 0; j < _table.Count; j++) if (WasmSig.Of(_table[j]) == t) part[j + 1] = IndexOf(_table[j]);
                }
                part[k + 1] = imports + code.Count;
                code.Add(Adapter(t, own, f));
            }
            if (part == null) continue;
            _part[t] = table.Count;
            table.AddRange(part);
        }
        return [.. table];
    }

    /// <summary>One takes the first parameters of the other, up to the width of integers.</summary>
    private static bool Similar(string x, string y)
    {
        for (int k = 0; x[k] != '>' && y[k] != '>'; k++)
            if (x[k] is 'f' or 'd' ? x[k] != y[k] : y[k] is 'f' or 'd') return false;
        return true;
    }

    private static WasmCode Adapter(string from, string to, Func f)
    {
        var c = new WasmBuffer();
        c.Byte(0);
        int n = from.IndexOf('>'), m = to.IndexOf('>');
        for (int k = 0; k < m; k++)
        {
            if (k >= n) { c.Zero(to[k]); continue; }
            c.Byte(Wop.LocalGet);
            c.Uleb(k);
            c.Convert(from[k], to[k]);
        }
        c.Byte(Wop.Call);
        var call = new CodeReloc { At = c.Length, Kind = RelocKind.Call, Fn = f };
        bool gives = to.Length > m + 1, wants = from.Length > n + 1;
        if (gives && wants) c.Convert(to[m + 1], from[n + 1]);
        else if (gives) c.Byte(Wop.Drop);
        else if (wants) c.Zero(from[n + 1]);
        c.Byte(Wop.End);
        return new WasmCode { Name = f.Name + "." + from, Sig = from, Code = c.Bytes.ToArray(), Relocs = [call] };
    }

    private static long Align(long v, long a) => (v + a - 1) / a * a;

    private void Place(Var v, ref long at)
    {
        at = Align(at, Linker.AlignOf(v));
        _at[v] = at;
        at += Math.Max(Linker.SizeOf(v), 1);
    }

    private static void Pointer(Span<byte> to, long v)
    {
        if (PtrSize == 8) BinaryPrimitives.WriteInt64LittleEndian(to, v); else BinaryPrimitives.WriteInt32LittleEndian(to, (int)v);
    }

    private static void Address(WasmBuffer s, long v)
    {
        s.Byte(PtrSize == 8 ? Wop.I64Const : Wop.I32Const);
        s.Sleb(PtrSize == 8 ? v : (int)v);
        s.Byte(Wop.End);
    }

    private int TypeIndex(string sig)
    {
        if (!_typeIndex.TryGetValue(sig, out int k)) { _typeIndex[sig] = k = _types.Count; _types.Add(sig); }
        return k;
    }

    private int IndexOf(Func f) => _index.TryGetValue(f.Resolved, out int k) ? k : throw new CompileError($"error: undefined function '{f.Name}'");

    private void Body(WasmCode c, WasmBuffer o, long heap)
    {
        o.Clear();
        int from = 0;
        foreach (ref readonly CodeReloc r in c.Relocs.AsSpan())
        {
            o.Append(c.Code.AsSpan(from, r.At - from));
            // An address right after i32.const has 32 bits: those of a value that is written as a signed number.
            bool narrow = r.At > 0 && c.Code[r.At - 1] == Wop.I32Const;
            from = r.At;
            switch (r.Kind)
            {
                case RelocKind.Call when !narrow: o.Uleb(IndexOf(r.Fn!)); break;
                case RelocKind.TypeIndex: o.Uleb(TypeIndex(c.Types[(int)r.Addend])); break;
                default:
                    long v = r.Kind switch
                    {
                        RelocKind.Call => IndexOf(r.Fn!),
                        RelocKind.FuncAbs => _slot[r.Fn!.Resolved],
                        RelocKind.HeapBase => heap,
                        RelocKind.TypeTable => _part[c.Types[(int)r.Addend]],
                        _ => r.Sym == null ? _tcb : _at[r.Sym.Resolved] + r.Addend,
                    };
                    o.Sleb(narrow ? (int)v : v);
                    break;
            }
        }
        o.Append(c.Code.AsSpan(from));
    }

    /// <summary>The data in pieces, without long runs of zeros.</summary>
    private static void Data(WasmBuffer s, ReadOnlySpan<byte> data)
    {
        int last = data.LastIndexOfAnyExcept((byte)0) + 1;
        var parts = new List<(int From, int To)>();
        for (int at = 0; at < last;)
        {
            at += data[at..].IndexOfAnyExcept((byte)0);
            int end = at;
            if (parts.Count + 1 == MaxSegments) end = last;
            else
                while (end < last)
                {
                    int zero = data[end..last].IndexOf((byte)0);
                    if (zero < 0) { end = last; break; }
                    end += zero;
                    int run = data[end..last].IndexOfAnyExcept((byte)0);
                    if (run < 0 || run >= ZeroRun) break;
                    end += run;
                }
            parts.Add((at, end));
            at = end;
        }
        s.Uleb(parts.Count);
        foreach (var (from, to) in parts)
        {
            s.Byte(0);
            Address(s, StackTop + from);
            s.Uleb(to - from);
            s.Append(data[from..to]);
        }
    }

    /// <summary>The entry: sets the runtime up, calls main, exits. A longjmp that nobody waits for is a trap.</summary>
    private static WasmCode Start(LinkInput p)
    {
        var c = new WasmBuffer();
        var relocs = new List<CodeReloc>();
        void Call(Func f) { c.Byte(Wop.Call); relocs.Add(new CodeReloc { At = c.Length, Kind = RelocKind.Call, Fn = f }); }
        bool wide = PtrSize == 8, jumps = p.Code.Any(x => x.Name == "longjmp");
        c.Byte(0);
        Call(p.Runtime("__ftl_wasi_init"));
        if (p.Reactor)
        {
            Call(p.Main);
            c.Byte(Wop.End);
            return new WasmCode { Name = "_initialize", Sig = ">", Code = c.Bytes.ToArray(), Relocs = [.. relocs] };
        }
        if (jumps)
        {
            c.Append([Wop.Block, Wop.TypeOf(WasmSig.Address), Wop.TryTable, Wop.Empty, 1, 0, 0, 0]);
        }
        string sig = WasmSig.Of(p.Main);
        int n = sig.IndexOf('>');
        for (int k = 0; k < n; k++)
        {
            Var? v = k < 3 ? Array.Find(p.Extra, x => x.Name == WasmBackEnd.MainArguments[k]) : null;
            if (v == null) { c.Append(sig[k] switch { 'i' => [Wop.I32Const, 0], 'l' => [Wop.I64Const, 0], _ => throw new CompileError("error: main has a parameter that is neither a number nor a pointer") }); continue; }
            c.Byte(wide ? Wop.I64Const : Wop.I32Const);
            relocs.Add(new CodeReloc { At = c.Length, Kind = RelocKind.VarAbs, Sym = v });
            // argc is an int, the others are pointers.
            bool narrow = k == 0 || !wide;
            c.Append(narrow ? [sig[k] == 'i' ? Wop.I32Load : (byte)0x35, 2, 0] : [Wop.I64Load, 3, 0]);
            if (!narrow && sig[k] == 'i') c.Byte(Wop.I32Wrap);
        }
        Call(p.Main);
        switch (sig[(n + 1)..])
        {
            case "": c.Append([Wop.I32Const, 0]); break;
            case "l": c.Byte(Wop.I32Wrap); break;
            case "i": break;
            default: c.Append([Wop.Drop, Wop.I32Const, 0]); break;
        }
        Call(p.Exit);
        if (jumps) c.Append([Wop.End, Wop.Unreachable, Wop.End, Wop.Drop]);
        c.Append([Wop.Unreachable, Wop.End]);
        return new WasmCode { Name = "_start", Sig = ">", Code = c.Bytes.ToArray(), Relocs = [.. relocs] };
    }
}

public sealed class WasmBackEnd : BackEnd
{
    public static readonly string[] MainArguments = ["__ftl_argc", "__ftl_argv", "environ"];
    private static readonly string[] Intrinsics = ["__ftl_wasm_memory_size", "__ftl_wasm_memory_grow", "__ftl_wasm_heap_base", "__ftl_wasm_trap", "__ftl_wasm_longjmp"];

    public override ICodeGen NewGenerator(in CodeOptions o) => new WasmCodegen();
    public override bool Provides(Func f) => IsBulk(f) || (!f.HasBody && (WasmSig.Import(f) != null || (f.Runtime && (Array.IndexOf(Intrinsics, f.Name) >= 0 || IsSetjmp(f)))));
    public override string[] Roots => ["__ftl_wasi_init"];
    public override string[] RootVars => MainArguments;
    public override void Prepare(IR.Function f) => WasmPasses.Prepare(f);

    private static bool IsBulk(Func f) => f is { Runtime: true, Name: "memcpy" or "memmove" or "memset" };
    private static bool IsSetjmp(Func f) => f.Name is "setjmp" or "sigsetjmp" or "_setjmp";

    /// <summary>The copying functions, for calls through a pointer or that use the result.</summary>
    public override FuncCode? Make(Func f, Func<string, Func> runtime)
    {
        if (!IsBulk(f)) return null;
        bool set = f.Name == "memset", wide = Target.Current.PtrSize == 8;
        var c = new WasmBuffer();
        c.Byte(0);
        for (int k = 0; k < 3; k++)
        {
            c.Append([Wop.LocalGet, (byte)k]);
            if (!wide && !(set && k == 1)) c.Byte(Wop.I32Wrap);
        }
        c.Append(set ? [Wop.Prefix, Wop.MemoryFill, 0] : [Wop.Prefix, Wop.MemoryCopy, 0, 0]);
        c.Append([Wop.LocalGet, 0, Wop.End]);
        return new WasmCode { Name = f.Name, Fn = f, Sig = WasmSig.Of(f), Code = c.Bytes.ToArray() };
    }

    public override byte[] Link(LinkInput p) => new WasmModule().Write(p, p.MaxMemory);
}
