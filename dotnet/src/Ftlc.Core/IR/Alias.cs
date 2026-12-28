using Ftlc.Front;

namespace Ftlc.IR;

/// <summary>What the inliner's caller may assume about a function; found by <see cref="Summaries"/>.</summary>
public sealed class Summary
{
    /// <summary>One bit per parameter: the function does not keep the pointer, or anything derived from it.</summary>
    public ulong NoCapture;
    /// <summary>One bit per parameter: it writes through that pointer.</summary>
    public ulong WritesParams;
    /// <summary>It writes memory other than through its parameters and its own locals; it reads any.</summary>
    public bool Writes = true, Reads = true;
    /// <summary>It does not come back.</summary>
    public bool NoReturn;
    /// <summary>It always comes back, and does nothing that the caller could notice but its writes.</summary>
    public bool Ends;
}

/// <summary>The objects that addresses of one function point into. Arithmetic on an address stays inside its object, as C
/// demands; differences of addresses are followed so that arithmetic through integers is not misread.</summary>
public sealed class Alias
{
    private const long Unknown = long.MinValue;
    private const byte NotEscaped = 0, Hidden = 1, Escapes = 2;

    private int[] _cls;                     // by Id; 0: could be anything
    private long[] _off;            // from the start of the object; Unknown
    private List<byte> _escapes;
    private List<Inst?> _base;

    /// <summary>With <paramref name="args"/> every pointer parameter counts as an object of its own, to see what happens to it.</summary>
    public Alias(Function f, bool args = false)
    {
        f.Renumber();
        int n = 0;
        foreach (Block b in f.Blocks) n += b.Insts.Count;
        _count = n;
        (_cls, _off, _escapes, _base) = _spare ?? ([], [], [], []);
        if (_cls.Length < n) (_cls, _off) = (new int[n + n / 4], new long[n + n / 4]);
        _spare = null;
        if (_base.Count == 0) { _escapes.Add(Escapes); _base.Add(null); }
        bool[]? diff = null, notClass = null;
        var phis = new List<Inst>();
        Dictionary<Var, int>? globals = null;
        for (bool again = true; again;)
        {
            again = false;
            Array.Clear(_cls, 0, n);
            Array.Fill(_off, Unknown, 0, n);
            _escapes.RemoveRange(1, _escapes.Count - 1);
            _base.RemoveRange(1, _base.Count - 1);
            globals?.Clear();
            phis.Clear();
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                {
                    int id = i.Id;
                    if (i.Ty == Ty.I64)
                        switch (i.Op)
                        {
                            case Op.Alloca: Own(i, New(i, NotEscaped)); break;
                            case Op.GlobalAddr:
                            {
                                ref int c = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(globals ??= [], i.Sym!, out _);
                                if (c == 0) c = New(i, i.Sym!.Hidden ? Hidden : Escapes);
                                _cls[id] = c;
                                _off[id] = i.Imm;
                                break;
                            }
                            case Op.Call when i.Fn is { Allocates: true }: Own(i, New(i, Escapes)); break;
                            case Op.Add:
                            {
                                if (diff != null && (diff[i.A!.Id] || diff[i.B!.Id])) { diff[id] = true; break; }
                                int x = _cls[i.A!.Id], y = _cls[i.B!.Id];
                                if ((x == 0) == (y == 0)) break;
                                _cls[id] = x | y;
                                if (x != 0 && i.B.IsConst && _off[i.A.Id] != Unknown) _off[id] = _off[i.A.Id] + i.B.Imm;
                                break;
                            }
                            case Op.Sub:
                            {
                                int x = _cls[i.A!.Id], y = _cls[i.B!.Id];
                                if ((y != 0 && x != y) || (diff != null && (diff[i.A.Id] || diff[i.B.Id]))) (diff ??= new bool[n])[id] = true;
                                else if (y == 0) _cls[id] = x;
                                break;
                            }
                            case Op.And when i.B!.IsConst && i.B.Imm < 0: _cls[id] = _cls[i.A!.Id]; break;
                            case Op.Select:
                                if (_cls[i.B!.Id] == _cls[i.C!.Id]) _cls[id] = _cls[i.B.Id];
                                if (diff != null) diff[id] = diff[i.B.Id] || diff[i.C.Id];
                                break;
                            case Op.Phi:
                            {
                                phis.Add(i);
                                if (diff != null) foreach (Inst a in i.Args!) diff[id] |= diff[a.Id];
                                if (notClass != null && notClass[id]) break;
                                int c = 0;
                                foreach (Inst a in i.Args!)
                                    if (a.Id < id && a != i)
                                    {
                                        int x = _cls[a.Id];
                                        if (x == 0 || (c != 0 && x != c)) { c = -1; break; }
                                        c = x;
                                    }
                                if (c > 0) _cls[id] = c;
                                break;
                            }
                            case Op.Arg when args: Own(i, New(i, NotEscaped)); break;
                            case Op.Const or Op.SExt or Op.ZExt or Op.Load or Op.Arg: break;
                            default:
                                if (diff != null) diff[id] = (i.A != null && diff[i.A.Id]) || (i.B != null && diff[i.B.Id]);
                                break;
                        }
                    Escape(i);
                }
            foreach (Inst p in phis)
            {
                foreach (Inst a in p.Args!)
                {
                    if (diff != null && diff[a.Id] && !diff[p.Id]) { diff[p.Id] = true; again = true; }
                    if (_cls[p.Id] != 0 && _cls[a.Id] != _cls[p.Id]) { (notClass ??= new bool[n])[p.Id] = true; again = true; }
                }
                if (!again && _cls[p.Id] == 0) foreach (Inst a in p.Args) _escapes[_cls[a.Id]] = Escapes;
            }
        }
    }

    // Of an earlier one on this thread.
    [ThreadStatic] private static (int[] Cls, long[] Off, List<byte> Escapes, List<Inst?> Base)? _spare;
    private readonly int _count;

    /// <summary>For one that is not used any more: the next one takes its arrays.</summary>
    public void Done()
    {
        _spare = (_cls, _off, _escapes, _base);
        (_cls, _off, _escapes, _base) = ([], [], [], []);
    }

    private int New(Inst b, byte escapes)
    {
        _escapes.Add(escapes);
        _base.Add(b);
        return _escapes.Count - 1;
    }

    private void Own(Inst i, int c) => (_cls[i.Id], _off[i.Id]) = (c, 0);

    /// <summary>What a use of an address lets out.</summary>
    private void Escape(Inst i)
    {
        void Out(Inst? p) { if (p != null && _cls[p.Id] is > 0 and var c) _escapes[c] = Escapes; }
        void Same(Inst? p) { if (p != null && _cls[p.Id] is > 0 and var c && c != _cls[i.Id]) _escapes[c] = Escapes; }
        switch (i.Op)
        {
            case Op.Load or Op.Phi or Op.Const or >= Op.Eq and <= Op.Uge: return;
            case Op.Store: Out(i.B); return;
            case Op.MemCopy or Op.MemZero or Op.VMaskLoad or Op.VMaskStore: return;
            case Op.Sub when _cls[i.A!.Id] == _cls[i.B!.Id]: return;
            case Op.Add or Op.Sub or Op.And: Same(i.A); Same(i.B); return;
            case Op.Select: Same(i.B); Same(i.C); return;
            case Op.Call:
            {
                Out(i.A);
                ulong keep = i.Fn?.Sum is { } s ? s.NoCapture : 0;
                for (int k = 0; k < i.Args!.Length; k++) if (k >= 64 || (keep >> k & 1) == 0 || _escapes[_cls[i.Args[k].Id]] == Hidden) Out(i.Args[k]);
                return;
            }
            default:
                Out(i.A); Out(i.B); Out(i.C);
                if (i.Args != null) foreach (Inst a in i.Args) Out(a);
                return;
        }
    }

    public int Class(Inst p) => p.Id < _count ? _cls[p.Id] : 0;
    /// <summary>A local, or a static whose address stays in loads and stores: no other pointer leads there.</summary>
    public bool Private(int c) => _escapes[c] != Escapes;
    public bool LocalPrivate(int c) => _escapes[c] == NotEscaped;
    public Inst? Base(int c) => _base[c];
    public int Count => _base.Count;

    public static bool Constant(Inst? b) => b is { Op: Op.GlobalAddr, Sym: { } v } && (v.ReadOnly || Summaries.IsConst(v));

    /// <summary>A piece of memory.</summary>
    public readonly record struct Place(Inst Addr, long Imm, long Size, byte Tag)
    {
        public static Place Of(Inst m) => new(m.A!, m.Imm, SizeOf(m.Mem), m.Tag);
    }

    public static int SizeOf(Mem m) => Passes.SizeOf(m);
    private static Place Masked(Inst m) => new(m.A!, m.Imm, 32, 0);

    /// <summary>With <paramref name="types"/>: whether a load may see what a store before it wrote. A store may give memory a new type,
    /// so types say nothing about two stores, or about a store that follows a load.</summary>
    public bool MayOverlap(in Place x, in Place y, bool types = true)
    {
        int a = Class(x.Addr), b = Class(y.Addr);
        if (a != 0 && b != 0)
        {
            if (a != b) return false;
            long p = _off[x.Addr.Id], q = _off[y.Addr.Id];
            if (p != Unknown && q != Unknown) return p + x.Imm < q + y.Imm + y.Size && q + y.Imm < p + x.Imm + x.Size;
        }
        else if (a != b && _escapes[a | b] != Escapes) return false;
        if (types && x.Tag != 0 && y.Tag != 0 && x.Tag != y.Tag) return false;
        var (r, m) = Strip(x.Addr);
        var (s, n) = Strip(y.Addr);
        if (r != s) return true;
        return m + x.Imm < n + y.Imm + y.Size && n + y.Imm < m + x.Imm + x.Size;
    }

    /// <summary>The same bytes for certain.</summary>
    public bool Same(in Place x, in Place y)
    {
        if (x.Size != y.Size) return false;
        if (x.Addr == y.Addr) return x.Imm == y.Imm;
        int a = Class(x.Addr);
        if (a != 0 && a == Class(y.Addr) && _off[x.Addr.Id] is var p && p != Unknown && _off[y.Addr.Id] is var q && q != Unknown) return p + x.Imm == q + y.Imm;
        var (r, m) = Strip(x.Addr);
        var (s, n) = Strip(y.Addr);
        return r == s && m + x.Imm == n + y.Imm;
    }

    /// <summary>How far a place is behind another one, when that is known.</summary>
    public long? Offset(in Place x, in Place from)
    {
        int a = Class(x.Addr);
        if (a != 0 && a == Class(from.Addr) && _off[x.Addr.Id] is var p && p != Unknown && _off[from.Addr.Id] is var q && q != Unknown) return p + x.Imm - q - from.Imm;
        var (r, m) = Strip(x.Addr);
        var (s, n) = Strip(from.Addr);
        return r == s ? m + x.Imm - n - from.Imm : null;
    }

    public static (Inst Base, long Off) Strip(Inst p)
    {
        long off = 0;
        while (p is { Op: Op.Add, B.IsConst: true }) { off += p.B.Imm; p = p.A!; }
        return (p, off);
    }

    /// <summary>Whether an instruction may change what is at a place.</summary>
    public bool Clobbers(Inst i, in Place at, bool types = true)
    {
        switch (i.Op)
        {
            case Op.Store: return MayOverlap(Place.Of(i), at, types);
            case Op.MemCopy or Op.MemZero: return MayOverlap(new Place(i.A!, 0, i.Imm, 0), at);
            case Op.VMaskStore: return MayOverlap(Masked(i), at);
            case Op.Call or Op.Syscall or Op.AsmOp:
            {
                int c = Class(at.Addr);
                if (c != 0 && Constant(_base[c])) return false;
                Summary? s = i.Fn?.Sum;
                if (s is { Writes: false, WritesParams: 0 }) return false;
                if (_escapes[c] != NotEscaped) return true;
                // A local that nobody knows but those it is passed to now.
                if (i.Args != null)
                    for (int k = 0; k < i.Args.Length; k++)
                        if (Class(i.Args[k]) == c && (s == null || k >= 64 || (s.WritesParams >> k & 1) != 0)) return true;
                return (i.A != null && Class(i.A) == c) || (i.B != null && Class(i.B) == c) || (i.C != null && Class(i.C) == c);
            }
            default: return i.WritesMemory;
        }
    }

    /// <summary>Whether an instruction may read what is at a place.</summary>
    public bool Reads(Inst i, in Place at)
    {
        switch (i.Op)
        {
            case Op.Load: return i.Volatile || MayOverlap(Place.Of(i), at);
            case Op.MemCopy: return MayOverlap(new Place(i.B!, 0, i.Imm, 0), at);
            case Op.VMaskLoad: return MayOverlap(Masked(i), at);
            case Op.Store or Op.MemZero or Op.VMaskStore: return false;
            case Op.Call or Op.Syscall or Op.AsmOp:
            {
                int c = Class(at.Addr);
                Summary? s = i.Fn?.Sum;
                if (_escapes[c] != NotEscaped) return s is not { Reads: false };
                if (i.Args != null) foreach (Inst a in i.Args) if (Class(a) == c) return true;
                return (i.A != null && Class(i.A) == c) || (i.B != null && Class(i.B) == c) || (i.C != null && Class(i.C) == c);
            }
            default: return !i.IsPure && i.Op is not (Op.Phi or Op.Br or Op.CondBr or Op.Switch or Op.JumpTable or Op.Arg or Op.Alloca or Op.Unreachable);
        }
    }
}
