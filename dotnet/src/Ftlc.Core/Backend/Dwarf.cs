using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.Backend;

/// <summary>What a debugger needs to know about a function's code, gathered while it is made (-g).</summary>
public sealed class FuncDebug
{
    /// <summary>From an offset on, the code is for a position in the source.</summary>
    public List<(int At, int Pos)> Lines = [];
    /// <summary>From an offset on: the frame's address is Reg + Off (or, when Off is negative, was saved at the stack
    /// pointer - Off - 1), and so many registers are saved.</summary>
    public List<(int At, int Reg, int Off, int Extra, int Saved)> Frame = [];
    /// <summary>The registers saved, in order, by their DWARF numbers: each 8 bytes below the one before.</summary>
    public List<int> Saves = [];
    /// <summary>Variables at an offset from the stack pointer; Through: not -1 when they are so far from the address there.</summary>
    public List<(Var V, long Off, long Through)> Vars = [];
    public int StackReg = 7, ReturnReg = 16;
}

/// <summary>DWARF 4: files and lines, functions, types, variables, and how to unwind (src/os/dwarf.cpp).</summary>
public sealed class Dwarf(SourceMap map, Func<int, string> nameOf, string input)
{
    /// <summary>Knows what functions and types of C++ are called.</summary>
    public required Parser Names { get; init; }
    public bool Cxx { get; init; }

    private readonly List<string> _files = [];
    private readonly Dictionary<string, int> _fileIndex = [];

    private (int File, int Line) SourceOf(int pos)
    {
        if (pos == 0) return default;
        Place p = map.At(pos);
        if (p.File.Length == 0 || p.File[0] == '<') return default;
        return (FileIndex(p.File), p.Line);
    }

    private int FileIndex(string name)
    {
        if (_fileIndex.TryGetValue(name, out int k)) return k;
        _files.Add(name);
        return _fileIndex[name] = _files.Count;
    }

    public List<(string, byte[])> Sections(IReadOnlyList<FuncCode> code, long textStart, long textEnd, IEnumerable<(Var V, long At)> globals)
    {
        FileIndex(input);
        byte[] info = Info(code, textStart, textEnd, globals), lines = Lines(code);
        return [(".debug_info", info), (".debug_abbrev", Abbrevs()), (".debug_line", lines), (".debug_frame", Frames(code))];
    }

    // ---- lines ----

    private byte[] Lines(IReadOnlyList<FuncCode> code)
    {
        var prog = new ByteSink();
        foreach (FuncCode c in code)
        {
            if (c.Debug is not { Lines.Count: > 0 } d) continue;
            bool open = false;
            int file = 1, line = 1, at = 0, rows = 0;
            foreach (var (pos, source) in d.Lines)
            {
                var (f, l) = SourceOf(source);
                if (f == 0) continue;
                // The second row is where the body begins, also on the same line.
                if (open && rows > 1 && f == file && l == line) continue;
                if (!open)
                {
                    prog.U8(0); prog.Uleb(9); prog.U8(2);
                    prog.I64(c.Address + pos);
                    (open, at) = (true, pos);
                }
                if (f != file) { prog.U8(4); prog.Uleb((ulong)f); file = f; }
                if (l != line) { prog.U8(3); prog.Sleb(l - line); line = l; }
                if (pos != at) { prog.U8(2); prog.Uleb((ulong)(pos - at)); at = pos; }
                prog.U8(1);
                rows++;
            }
            if (!open) continue;
            if (c.Code.Length != at) { prog.U8(2); prog.Uleb((ulong)(c.Code.Length - at)); }
            prog.U8(0); prog.Uleb(1); prog.U8(1);
        }
        var o = new ByteSink();
        o.I32(0);
        o.U16(4);
        o.I32(0);
        int header = o.Length;
        o.Bytes([1, 1, 1, 0xFB, 14, 13, 0, 1, 1, 1, 1, 0, 0, 0, 1, 0, 0, 1, 0]);
        foreach (string f in _files) { o.Text(f); o.U8(0); o.U8(0); o.U8(0); }
        o.U8(0);
        o.Patch32(6, o.Length - header);
        o.Bytes(prog.Span);
        o.Patch32(0, o.Length - 4);
        return o.Span.ToArray();
    }

    // ---- unwinding ----

    private static byte[] Frames(IReadOnlyList<FuncCode> code)
    {
        var o = new ByteSink();
        int ra = code.FirstOrDefault(c => c.Debug != null)?.Debug!.ReturnReg ?? 16, sp = ra == 16 ? 7 : 31;
        o.I32(0); o.I32(-1); o.U8(1); o.U8(0);
        o.Uleb(1); o.Sleb(-8); o.U8(ra);
        o.U8(0x0C); o.Uleb((ulong)sp); o.Uleb(ra == 16 ? 8u : 0u);
        if (ra == 16) { o.U8(0x80 | ra); o.Uleb(1); }
        o.Pad(8);
        o.Patch32(0, o.Length - 4);
        foreach (FuncCode c in code)
        {
            if (c.Debug == null && c.Fn != null) continue;
            int start = o.Length;
            o.I32(0); o.I32(0); o.I64(c.Address); o.I64(c.Code.Length);
            if (c.Debug is not { } d) { o.U8(7); o.Uleb((ulong)ra); }    // the start of the program: nobody called it
            else
            {
                int at = 0, saved = 0;
                foreach (var r in d.Frame)
                {
                    if (r.At != at)
                    {
                        int n = r.At - at;
                        if (n < 64) o.U8(0x40 | n);
                        else if (n < 256) { o.U8(2); o.U8(n); }
                        else if (n < 65536) { o.U8(3); o.U16(n); }
                        else { o.U8(4); o.I32(n); }
                        at = r.At;
                    }
                    if (r.Off >= 0) { o.U8(0x0C); o.Uleb((ulong)r.Reg); o.Uleb((ulong)r.Off); }
                    else
                    {
                        var e = new ByteSink();
                        e.U8(0x70 + sp); e.Sleb(-r.Off - 1); e.U8(6); e.U8(0x23); e.Uleb((ulong)r.Extra);
                        o.U8(0x0F); o.Uleb((ulong)e.Length); o.Bytes(e.Span);
                    }
                    for (; saved < r.Saved; saved++) { o.U8(0x80 | d.Saves[saved]); o.Uleb((ulong)(2 + saved)); }
                    for (int k = r.Saved; k < saved; k++) o.U8(0xC0 | d.Saves[k]);
                    saved = r.Saved;
                }
            }
            while ((o.Length - start) % 8 != 0) o.U8(0);
            o.Patch32(start, o.Length - start - 4);
        }
        return o.Span.ToArray();
    }

    // ---- types, functions and variables ----

    private const int CompileUnit = 1, Sub = 2, SubVars = 3, SubTyped = 4, SubVarsTyped = 5, Basic = 6, Pointer = 7, VoidPointer = 8, Struct = 9, Union = 10, Opaque = 11,
        Member = 12, BitMember = 13, Array = 14, Subrange = 15, SubrangeUnknown = 16, Param = 17, Local = 18, Global = 19, Enumeration = 20, Enumerator = 21, Reference = 22, RReference = 23, Inheritance = 24,
        Unnamed = 32;   // the same without a name

    private static byte[] Abbrevs()
    {
        var o = new ByteSink();
        void Abbrev(int code, int tag, bool children, params ReadOnlySpan<(int Attr, int Form)> attrs)
        {
            o.Uleb((ulong)code); o.Uleb((ulong)tag); o.U8(children ? 1 : 0);
            foreach (var (a, f) in attrs) { o.Uleb((ulong)a); o.Uleb((ulong)f); }
            o.U8(0); o.U8(0);
        }
        const int Name = 0x03, ByteSize = 0x0B, Type = 0x49, Location = 0x02, String = 0x08, Addr = 0x01, Data1 = 0x0B, Data2 = 0x05, Data4 = 0x06, Data8 = 0x07, Ref4 = 0x13,
            Udata = 0x0F, Sdata = 0x0D, Flag = 0x0C, FlagPresent = 0x19, Exprloc = 0x18, SecOffset = 0x17;
        Abbrev(CompileUnit, 0x11, true, (0x25, String), (0x13, Data2), (Name, String), (0x1B, String), (0x11, Addr), (0x12, Data8), (0x10, SecOffset));
        foreach (bool vars in (ReadOnlySpan<bool>)[false, true])
        {
            Abbrev(vars ? SubVars : Sub, 0x2E, vars, (Name, String), (0x11, Addr), (0x12, Data8), (0x3A, Udata), (0x3B, Udata), (0x3F, Flag), (0x40, Exprloc));
            Abbrev(vars ? SubVarsTyped : SubTyped, 0x2E, vars, (Name, String), (0x11, Addr), (0x12, Data8), (0x3A, Udata), (0x3B, Udata), (0x3F, Flag), (0x40, Exprloc), (Type, Ref4));
        }
        Abbrev(Basic, 0x24, false, (Name, String), (0x3E, Data1), (ByteSize, Data4));
        Abbrev(Pointer, 0x0F, false, (ByteSize, Data1), (Type, Ref4));
        Abbrev(Reference, 0x10, false, (ByteSize, Data1), (Type, Ref4));
        Abbrev(RReference, 0x42, false, (ByteSize, Data1), (Type, Ref4));
        Abbrev(Inheritance, 0x1C, false, (Type, Ref4), (0x38, Data4));
        Abbrev(VoidPointer, 0x0F, false, (ByteSize, Data1));
        Abbrev(Struct, 0x13, true, (Name, String), (ByteSize, Data4));
        Abbrev(Union, 0x17, true, (Name, String), (ByteSize, Data4));
        Abbrev(Struct | Unnamed, 0x13, true, (ByteSize, Data4));
        Abbrev(Union | Unnamed, 0x17, true, (ByteSize, Data4));
        Abbrev(Opaque, 0x13, false, (Name, String), (0x3C, FlagPresent));
        Abbrev(Member, 0x0D, false, (Name, String), (Type, Ref4), (0x38, Data4));
        Abbrev(Member | Unnamed, 0x0D, false, (Type, Ref4), (0x38, Data4));
        Abbrev(BitMember, 0x0D, false, (Name, String), (Type, Ref4), (0x6B, Data4), (0x0D, Data1));
        Abbrev(Array, 0x01, true, (Type, Ref4));
        Abbrev(Subrange, 0x21, false, (0x37, Data8));
        Abbrev(SubrangeUnknown, 0x21, false);
        Abbrev(Param, 0x05, false, (Name, String), (Type, Ref4), (Location, Exprloc));
        Abbrev(Local, 0x34, false, (Name, String), (Type, Ref4), (Location, Exprloc));
        Abbrev(Global, 0x34, false, (Name, String), (Type, Ref4), (0x3F, FlagPresent), (Location, Exprloc));
        Abbrev(Enumeration, 0x04, true, (Name, String), (ByteSize, Data4), (Type, Ref4));
        Abbrev(Enumeration | Unnamed, 0x04, true, (ByteSize, Data4), (Type, Ref4));
        Abbrev(Enumerator, 0x28, false, (Name, String), (0x1C, Sdata));
        o.U8(0);
        return o.Span.ToArray();
    }

    private readonly ByteSink _o = new();
    private readonly Dictionary<object, int> _typeIndex = [];
    private readonly List<CType> _types = [];
    private readonly List<(int At, int Type)> _refs = [];

    /// <summary>The types that are one for a debugger have one key.</summary>
    private int TypeOf(CType t)
    {
        t = t.Unq;
        if (t.Kind is TypeKind.Void or TypeKind.Func) return -1;
        object key = t.Struct ?? (object?)t.Enum ?? t.Kind switch
        {
            TypeKind.Ptr => ("p", TypeOf(t.Base!)), TypeKind.Ref => ("r", TypeOf(t.Base!)), TypeKind.RRef => ("rr", TypeOf(t.Base!)), TypeKind.Array => ("a", TypeOf(t.Base!), t.Count), _ => t.ToString(),
        };
        if (_typeIndex.TryGetValue(key, out int k)) return k;
        _types.Add(t);
        return _typeIndex[key] = _types.Count - 1;
    }

    private void Ref(int type)
    {
        _refs.Add((_o.Length, type));
        _o.I32(0);
    }

    private byte[] Info(IReadOnlyList<FuncCode> code, long textStart, long textEnd, IEnumerable<(Var V, long At)> globals)
    {
        ByteSink o = _o;
        o.I32(0); o.U16(4); o.I32(0); o.U8(8);
        o.Uleb(CompileUnit);
        o.Text("FTLC (C#)");
        o.U16(Cxx ? 0x21 : 0x0C);
        o.Text(input);
        o.Text(Environment.CurrentDirectory);
        o.I64(textStart); o.I64(textEnd - textStart); o.I32(0);
        foreach (FuncCode c in code)
        {
            if (c.Fn is not { Runtime: false } f || c.Debug is not { Lines.Count: > 0 } d) continue;
            var (file, line) = SourceOf(f.Pos);
            if (file == 0) continue;
            int ret = TypeOf(f.Ty.Base!);
            bool any = d.Vars.Count > 0;
            o.Uleb((ulong)(ret >= 0 ? any ? SubVarsTyped : SubTyped : any ? SubVars : Sub));
            o.Text(Names.DebugName(f));
            o.I64(c.Address); o.I64(c.Code.Length);
            o.Uleb((ulong)file); o.Uleb((ulong)line);
            o.U8(f.Static ? 0 : 1);
            o.Uleb(1); o.U8(0x9C);
            if (ret >= 0) Ref(ret);
            if (!any) continue;
            foreach (var (v, off, through) in d.Vars)
            {
                int t = TypeOf(v.Ty);
                if (t < 0) continue;
                o.Uleb((ulong)(f.Params.Contains(v) || f.X?.InFrame?.Exists(p => p.V == v) == true ? Param : Local));
                o.Text(v.Name);
                Ref(t);
                var e = new ByteSink();
                e.U8(0x70 + d.StackReg); e.Sleb(off);
                if (through >= 0) e.U8(6);
                if (through > 0) { e.U8(0x23); e.Uleb((ulong)through); }
                o.Uleb((ulong)e.Length); o.Bytes(e.Span);
            }
            o.U8(0);
        }
        foreach (var (v, at) in globals)
        {
            if (v.Runtime || (Cxx && SourceOf(v.Pos).File == 0) || v.Tls || v.IsString || v.Name.Length == 0 || v.Name[0] == '.' || TypeOf(v.Ty) is not (>= 0 and var t)) continue;
            o.Uleb(Global);
            o.Text(v.Name);
            Ref(t);
            o.Uleb(9); o.U8(3); o.I64(at);
        }
        var place = new List<int>();
        for (int k = 0; k < _types.Count; k++) { place.Add(o.Length); Describe(_types[k]); }
        o.U8(0);
        foreach (var (at, t) in _refs) o.Patch32(at, place[t]);
        o.Patch32(0, o.Length - 4);
        return o.Span.ToArray();
    }

    private void Describe(CType t)
    {
        ByteSink o = _o;
        void Base(string name, int encoding) { o.Uleb(Basic); o.Text(name); o.U8(encoding); o.I32(t.Size); }
        if (t.Enum is { } e)
        {
            bool named = e.Name[0] != '<';
            o.Uleb((ulong)(Enumeration | (named ? 0 : Unnamed)));
            if (named) o.Text(Cxx ? Parser.DebugName(t) : e.Name);
            o.I32(t.Size);
            Ref(TypeOf(e.Under));
            foreach (var (name, v) in e.Values) { o.Uleb(Enumerator); o.Text(name); o.Sleb(v); }
            o.U8(0);
            return;
        }
        switch (t.Kind)
        {
            case TypeKind.Ptr:
                int to = TypeOf(t.Base!);
                o.Uleb((ulong)(to < 0 ? VoidPointer : Pointer));
                o.U8(Target.Current.PtrSize);
                if (to >= 0) Ref(to);
                return;
            case TypeKind.Ref or TypeKind.RRef when TypeOf(t.Base!) is >= 0 and var of:
                o.Uleb((ulong)(t.Kind == TypeKind.Ref ? Reference : RReference));
                o.U8(Target.Current.PtrSize);
                Ref(of);
                return;
            case TypeKind.Ref or TypeKind.RRef:         // to a function
                o.Uleb(VoidPointer);
                o.U8(Target.Current.PtrSize);
                return;
            case TypeKind.Array when TypeOf(t.Base!) >= 0:
                o.Uleb(Array);
                Ref(TypeOf(t.Base!));
                if (t.Count >= 0) { o.Uleb(Subrange); o.I64(t.Count); } else o.Uleb(SubrangeUnknown);
                o.U8(0);
                return;
            case TypeKind.Struct:
            {
                StructDef d = t.Struct!;
                bool named = d.Name[0] != '<';
                string name = Parser.DebugName(t);
                if (!d.Complete) { o.Uleb(Opaque); o.Text(name); return; }
                o.Uleb((ulong)((d.IsUnion ? Union : Struct) | (named ? 0 : Unnamed)));
                if (named) o.Text(name);
                o.I32(t.Size);
                foreach (var (b, at) in Parser.DebugBases(t)) { o.Uleb(Inheritance); Ref(TypeOf(b)); o.I32((int)at); }
                foreach (Field f in d.Fields)
                {
                    int ft = TypeOf(f.Ty);
                    if (ft < 0) continue;
                    if (f.BitWidth > 0) { o.Uleb(BitMember); o.Text(nameOf(f.Name)); Ref(ft); o.I32(f.Offset * 8 + f.BitOffset); o.U8(f.BitWidth); continue; }
                    o.Uleb((ulong)(Member | (f.Name == 0 ? Unnamed : 0)));
                    if (f.Name != 0) o.Text(nameOf(f.Name));
                    Ref(ft);
                    o.I32(f.Offset);
                }
                o.U8(0);
                return;
            }
            case TypeKind.Bool: Base(Cxx ? "bool" : "_Bool", 2); return;
            case TypeKind.Char: Base("char", Target.Current.CharSigned ? 6 : 8); return;
            case TypeKind.SChar: Base("signed char", 6); return;
            case TypeKind.UChar: Base("unsigned char", 8); return;
            default:
                Base(t.ToString(), t.IsComplex ? 3 : t.IsFloat ? 4 : t.IsInteger && !t.IsUnsigned ? 5 : 7);
                return;
        }
    }
}
