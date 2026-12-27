using System.Buffers.Binary;
using System.Numerics;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>An object of the constant evaluator: its bytes, and which of them are pointers to what.</summary>
public sealed class CObj
{
    public byte[] B = [];
    public Dictionary<long, (CObj? O, Func? Fn)>? P;
    public Var? V;                      // the static variable it is
    public bool Loaded = true, Opaque, Dead, Heap, ReadOnly, Array;
}

// Constant evaluation: runs the typed trees over objects made of bytes.
public sealed partial class Parser
{
    private sealed class NotConstant(string why, bool thrown = false) : Exception
    {
        public readonly string Why = why;
        public readonly bool Thrown = thrown;
    }

    private enum Go : byte { Next, Break, Continue, Return }

    private sealed class Frame
    {
        public Func? F;
        public Dictionary<Var, Const> Vars = [];             // where each is: O and the offset
        public Const Ret, Slot;
        public List<Expr> Due = [];
        public List<CObj> Made = [];
    }

    private Frame? _frame;
    private int _depthC, _heapC;
    private long _steps;
    private Stmt? _seek;
    private string _why = "";
    private bool _threw;
    private const long MaxSteps = 40_000_000;

    private CompileError NotConst(int pos, string name = "") => Err(pos, (name.Length > 0 ? $"the initializer of '{name}' is not a constant expression" : "expression is not a constant expression") + (_why.Length > 0 ? $": {_why}" : ""));

    /// <summary>What will not work, seen without running anything.</summary>
    private bool Hopeless(Expr e) => e.Kind switch
    {
        ExprKind.Var => e.V is { Global: false, Place: null } v && v.X?.Owner != null && v.X.Owner == _fn && v.X.Const == null && !e.Ty.IsMemory && e.Ty.Kind is not (TypeKind.Array or TypeKind.Struct) && !IsRef(v.Ty) && v != _fn!.X!.This,
        ExprKind.Call => e.A is { Kind: ExprKind.FuncRef, Fn: { } f } && !Runs(f),
        ExprKind.Unwind or ExprKind.VaArg => true,
        ExprKind.Obj or ExprKind.Neg or ExprKind.Cast or ExprKind.Comma or ExprKind.Full or ExprKind.Live or ExprKind.LogNot => (e.A != null && Hopeless(e.A)) || (e.Kind is ExprKind.Comma && Hopeless(e.B!)),
        >= ExprKind.Add and <= ExprKind.Ge => Hopeless(e.A!) || Hopeless(e.B!),
        ExprKind.Assign => Hopeless(e.B!),
        ExprKind.Deref => Hopeless(e.A!),
        _ => false,
    };

    private static bool Runs(Func f) => f.X is { } x ? x.Constexpr || x.Consteval || x.Synth != Synth.None || (x.Cls?.Struct?.X?.Lambda ?? false) || IsAlloc(f) || Known(f.Name) : f.Runtime && Known(f.Name);

    private static bool Known(string n) => n is "memcpy" or "memmove" or "memset" or "memcmp" or "strlen" or "strcmp" or "strncmp" or "memchr" or "strchr" or "abs" or "labs" or "llabs" or "__ftl_new_array_length" or "__ftl_new_array_init_length" or "wcslen" or "wmemcpy" or "wmemcmp"
        || n is "fabs" or "fabsf" or "floor" or "ceil" or "trunc" or "sqrt" or "fmod" or "round" or "pow" or "exp" or "log" or "sin" or "cos"
        || n is "__ftl_memeq" or "__ftl_memeq_long" or "__ftl_memeq32" or "__ftl_mismatch" or "__ftl_cmp_bytes" or "__ftl_index_of" or "__ftl_memchr_long" or "__ftl_find_raw" or "__ftl_count_bytes" or "__ftl_find_any32" or "__ftl_rfind_any32" or "__ftl_hexval";

    private static bool IsAlloc(Func f) => f.Name.StartsWith("operator ", StringComparison.Ordinal) && f.X is { Cls: null } && f.Name is "operator new" or "operator new[]" or "operator delete" or "operator delete[]";

    /// <summary>The value of a scalar expression, when it has a constant one.</summary>
    private bool ConstEval(Expr e, out Const c)
    {
        c = default;
        CType t = e.Ty.Unq;
        if (e.Kind == ExprKind.Int) { c.I = e.I; c.Hi = e.Post ? e.Hi : t.IsUnsigned ? 0 : e.I >> 63; return true; }
        if (e.Kind == ExprKind.Float) { c.F = e.F; return true; }
        if (e.Kind == ExprKind.LdConst) { c.L = e.L; return true; }
        if (!t.IsScalar) { _why = "not a scalar"; return false; }
        _why = "";
        if (Hopeless(e)) { _why = "it depends on what is known only when the program runs"; return false; }
        Const r = default;
        if (!RunConst(() => { r = Ev(e); if (r.O is { Heap: true }) throw new NotConstant("a pointer to allocated storage"); if (_heapC != 0) throw new NotConstant("allocated storage is not deallocated"); })) return false;
        if (!ToStatic(ref r)) return false;
        c = r;
        return true;
    }

    private bool ToStatic(ref Const r)
    {
        if (r.O == null) return true;
        if (r.O.V is not { Global: true } v || v.Tls) { _why = "a pointer to an object without static storage"; return false; }
        r.Base = v;
        r.O = null;
        return true;
    }

    private bool RunConst(Action run)
    {
        if (_depthC > 40) { _why = "nested too deeply"; return false; }
        Frame? old = _frame;
        long steps = _steps;
        Stmt? seek = _seek;
        int heap = _heapC;
        if (_depthC == 0) _steps = MaxSteps;
        _heapC = 0;
        _seek = null;
        _depthC++;
        _frame = new Frame();
        _threw = false;
        try { run(); RunDue(0); return true; }
        catch (NotConstant n) { _why = n.Why; _threw = n.Thrown; return false; }
        finally { _frame = old; _depthC--; _seek = seek; if (_depthC > 0) _steps = Math.Min(steps, _steps); _heapC = heap; }
    }

    private bool ConstTrue(Expr e)
    {
        int pos = e.Pos;
        if (e is { Kind: ExprKind.Full, A: { } full })
        {
            // Its temporaries are destroyed as well.
            if (full.Kind != ExprKind.Obj) e = new Expr(ExprKind.Full, CType.Bool, pos) { A = Truthy(full, pos), Args = e.Args, X = e.X };
            else e = Truthy(full, pos);
        }
        else if (e.Ty.Kind != TypeKind.Bool || e.Kind != ExprKind.Int) e = Truthy(e, pos);
        return ConstEval(e, out Const c) ? c.IsAddress || c.I != 0 : throw NotConst(pos);
    }

    // ---- static data from what was computed ----

    /// <summary>Runs an initializer now, and makes its result the variable's data. False when that cannot be done.</summary>
    private bool ConstBuild(Var v, Expr code)
    {
        if (v.Tls && v.X is not { Constexpr: true } && Hopeless(code)) return false;
        _why = "";
        if (code.Kind is not (ExprKind.Init or ExprKind.Guard) && Hopeless(code)) { _why = "it depends on what is known only when the program runs"; return false; }
        CType t = v.Ty;
        long size = Math.Max(IsRef(t) ? 8 : t.Size, v.Data?.Length ?? 0);
        if (size > 64 << 20) return code.Kind == ExprKind.Init && code.Items!.Count == 0;
        var o = new CObj { B = new byte[size], V = v };
        CObj? was = v.X?.CVal;
        (v.X ??= new VarInfo()).CVal = o;
        bool ok = RunConst(() =>
        {
            _frame!.Vars[v] = new Const { O = o };
            Run(code);
            RunDue(0);
            if (_heapC != 0) ShortStrings(o, t, 0);
            if (_heapC != 0) throw new NotConstant("allocated storage is not deallocated");
            Settle(o);
        });
        if (!ok) { v.X.CVal = was; return false; }
        o.ReadOnly = true;
        o.Loaded = false;                                   // its data is the truth from now on: it may be variable
        Serialize(o, v);
        return true;
    }

    /// <summary>A constant's strings give up the storage that evaluation gave them: up to 22 characters lie in the object.</summary>
    private void ShortStrings(CObj o, CType t, long at)
    {
        if (t.Kind == TypeKind.Array) { for (long k = 0; k < t.Count; k++) ShortStrings(o, t.Base!, at + k * t.Base!.Size); return; }
        if (!IsClass(t)) return;
        ClassInfo x = Info(t);
        if (x.Tmpl is { } m && m.Name == N("basic_string") && x.Args is [{ Ty.Kind: TypeKind.Char }, ..] && t.Size == 24 && m.Scope == _std)
        {
            Span<byte> b = o.B.AsSpan((int)at, 24);
            long n = BinaryPrimitives.ReadInt64LittleEndian(b[8..]);
            if ((sbyte)b[23] >= 0 || n > 22 || o.P?.GetValueOrDefault(at).O is not { Heap: true, Dead: false } h) return;
            o.P.Remove(at);
            b.Clear();
            h.B.AsSpan(0, (int)n).CopyTo(b);
            b[23] = (byte)n;
            h.Dead = true;
            _heapC--;
            return;
        }
        foreach (Field f in t.Struct!.Fields) if (f.BitWidth == 0) ShortStrings(o, f.Ty, at + f.Offset);
    }

    /// <summary>Checks that all pointers in it are to static objects; temporaries that it refers to become static.</summary>
    private void Settle(CObj o)
    {
        if (o.P == null) return;
        foreach (var (at, p) in o.P.ToArray())
        {
            if (p.O == null || (p.O.V is { Global: true, Tls: false })) continue;
            CObj q = p.O;
            if (q.Heap || q.Dead || q.Opaque) throw new NotConstant("it points to an object that is not static");
            if (q.V != null && q.V.X?.Owner != null) throw new NotConstant("it points to a local variable");
            var v = new Var { Name = ".tmp", Ty = CType.ArrayOf(CType.Char, q.B.Length), Align = 16, Global = true, Static = true, Defined = true, X = new VarInfo { CVal = q } };
            AddGlobal(v);
            q.V = v;
            Settle(q);
            Serialize(q, v);
        }
    }

    /// <summary>The bytes that an address takes in an object. (A reference has eight in all targets.)</summary>
    private static int AdrSize => Target.Current.PtrSize;

    /// <summary>References and 'long' have 8 bytes on every target; the library keeps addresses in a 'long' at times.</summary>
    private static bool HoldsAddress(long size) => size == AdrSize || size == 8;

    private void Serialize(CObj o, Var v)
    {
        v.Data = null;
        foreach (byte b in o.B) if (b != 0) { v.Data = o.B; break; }
        v.Relocs = [];
        if (o.P == null || o.P.Count == 0) return;
        v.Data = (byte[])o.B.Clone();
        foreach (var (at, p) in o.P.OrderBy(k => k.Key))
        {
            long add = AdrSize == 8 ? BinaryPrimitives.ReadInt64LittleEndian(o.B.AsSpan((int)at)) : BinaryPrimitives.ReadInt32LittleEndian(o.B.AsSpan((int)at));
            v.Data.AsSpan((int)at, AdrSize).Clear();
            v.Relocs.Add(new Reloc(at, p.O?.V, p.Fn, add));
            if (p.O?.V != null) { if (v.Used) UseVar(p.O.V); }
            else if (p.Fn != null && _unevaluated == 0) Refer(p.Fn);
        }
    }

    /// <summary>A static object with this value; one for equal values.</summary>
    private Var ConstObject(Expr e, CType t, int pos)
    {
        t = t.Unq;
        var v = new Var { Name = ".const", Ty = t.With(Quals.Const), Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = true } };
        Expr to = new(ExprKind.Var, t, pos) { V = v };
        Expr code = e.Kind == ExprKind.Obj ? BuildInto(e, to, pos) : CopyObj(to, e, pos);
        if (!ConstBuild(v, code)) throw NotConst(pos);
        var key = new System.Text.StringBuilder().Append(TypeHash(t)).Append(':').Append(Convert.ToHexString(v.Data ?? []));
        foreach (Reloc r in v.Relocs) key.Append('+').Append(r.Offset).Append(r.Target?.Name ?? r.Fn?.Name).Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode((object?)r.Target ?? r.Fn!));
        string k = key.ToString();
        if (_constObjects.TryGetValue(k, out List<Var>? l)) { foreach (Var o in l) if (SameType(o.Ty.Unq, t) && o.Relocs.Zip(v.Relocs).All(r => r.First.Target == r.Second.Target && r.First.Fn == r.Second.Fn && r.First.Addend == r.Second.Addend)) return o; } else _constObjects[k] = l = [];
        l.Add(v);
        AddGlobal(v);
        return v;
    }

    private readonly Dictionary<string, List<Var>> _constObjects = [];

    // ---- immediate functions ----

    private bool InConsteval() => _state is { Consteval: > 0 } || _fn?.X is { Consteval: true };

    private Expr Immediate(Expr r, int pos)
    {
        CType t = r.Ty.Unq;
        CompileError Bad() => NotConst(pos);
        if (r.Kind == ExprKind.Obj)
        {
            Var v = new() { Name = ".imm", Ty = t, Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = true } };
            Expr code = BuildInto(r, new Expr(ExprKind.Var, t, pos) { V = v }, pos);
            if (!ConstBuild(v, code)) { if (Escalates()) return MakeObj(t, pos, to => { Retarget(code, v, null!); throw Unsupported(pos, "an immediate call in a constexpr function whose arguments are not constant yet (C# port)"); }); throw Bad(); }
            AddGlobal(v);
            UseVar(v);
            return MakeObj(t, pos, to => new Expr(ExprKind.Assign, t, pos) { A = to, B = new Expr(ExprKind.Var, t, pos) { V = v } });
        }
        if (t.Kind == TypeKind.Void)
        {
            if (!RunConst(() => Run(r))) return Escalates() && !_threw ? r : throw Bad();
            return ToVoid(IntLit(0, pos), pos);
        }
        if (r is { Kind: ExprKind.Deref, X.RefTy: { } rt })
        {
            if (!ConstEval(r.A!, out Const a)) return Escalates() && !_threw ? r : throw Bad();
            Expr p = ArgValue(new TArg { VTy = r.A!.Ty.Unq, C = a }, pos);
            return new Expr(ExprKind.Deref, r.Ty, pos) { A = p, XVal = r.XVal, X = r.X };
        }
        if (!t.IsScalar) return r;
        if (!ConstEval(r, out Const c)) return Escalates() && !_threw ? r : throw Bad();
        return ArgValue(new TArg { VTy = t, C = c }, pos);
    }

    private bool Escalates() => _fn?.X is { } x && (x.Constexpr || x.Tmpl != null || (x.Cls != null && Info(x.Cls).Lambda));

    /// <summary>What a consteval constructor makes, as a copy of a static object. Null when that is not known now.</summary>
    private Expr? ImmediateObject(Expr call, Expr to, int pos)
    {
        CType t = to.Ty.Unq;
        var v = new Var { Name = ".imm", Ty = t, Pos = pos, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = true } };
        Expr c = Again(call);
        c.Args = [new Expr(ExprKind.Cast, call.Args[0].Ty, pos) { A = AddrOfVar(v, pos) }, .. c.Args.AsSpan(1)];
        if (!ConstBuild(v, c)) return _threw ? throw NotConst(pos) : null;
        AddGlobal(v);
        UseVar(v);
        return ToVoid(CopyObj(to, new Expr(ExprKind.Var, t, pos) { V = v }, pos), pos);
    }

    // ---- objects ----

    private void Step() { if (--_steps < 0) throw new NotConstant("it takes too many steps"); }

    private CObj ObjectOf(Var v)
    {
        if (v.X?.CVal is { } o) return o;
        o = new CObj { V = v, Loaded = false };
        (v.X ??= new VarInfo()).CVal = o;
        return o;
    }

    /// <summary>Makes the contents of a static object available.</summary>
    private void Load(CObj o)
    {
        if (o.Opaque) throw new NotConstant(o.V != null ? $"the value of '{o.V.Name}' is not known" : "an object that is not known");
        if (o.Dead) throw new NotConstant("an object outside its lifetime");
        if (o.Loaded) return;
        Var v = o.V!;
        if (v.X is { LazyInit: true }) NeedInit(v);
        if (v.X is { Tmpl: not null, Initing: false }) NeedInit(v);
        bool fixedNow = v.IsString || v.X is { Constexpr: true } || (CvOf(v.Ty) & (Quals.Const | Quals.Volatile)) == Quals.Const || v.Name is "vtable" or "typeinfo" or ".tmp" or ".il" || (IsRef(v.X?.Declared ?? v.Ty) && v.Relocs.Count > 0);
        if (!fixedNow) throw new NotConstant($"the value of '{v.Name}' is not usable in a constant expression");
        if (v.X is { DynInit: true, Constexpr: false } or { Initing: true } || !v.Defined) throw new NotConstant($"'{v.Name}' was not initialized with a constant expression");
        long size = IsRef(v.Ty) ? 8 : v.Ty.Size;
        o.B = new byte[size];
        v.Data?.AsSpan(0, (int)Math.Min(size, v.Data.Length)).CopyTo(o.B);
        o.P = null;
        foreach (Reloc r in v.Relocs)
        {
            Span<byte> to = o.B.AsSpan((int)r.Offset, AdrSize);
            if (AdrSize == 8) BinaryPrimitives.WriteInt64LittleEndian(to, r.Addend); else BinaryPrimitives.WriteInt32LittleEndian(to, (int)r.Addend);
            (o.P ??= [])[r.Offset] = (r.Target != null ? ObjectOf(r.Target) : null, r.Fn);
        }
        o.Loaded = true;
        o.ReadOnly = true;
    }

    private CObj NewObj(long size, Var? v = null)
    {
        if (size is < 0 or > 1 << 28) throw new NotConstant("an object too large");
        var o = new CObj { B = new byte[size], V = v is { Global: true } ? v : null };
        _frame!.Made.Add(o);
        return o;
    }

    private Const WhereIs(Var v)
    {
        if (v.Place != null) return Lv(v.Place);
        if (_frame!.Vars.TryGetValue(v, out Const at)) return at;
        if (v.Global) return new Const { O = ObjectOf(v) };
        if (v.X?.Const is { } c && c.Ty.IsScalar && !v.X.RefConst) { Const k = NewSlot(v); Store(k, v.Ty.Unq, Ev(c)); return k; }
        // Of the function that is being read, or a temporary of this expression.
        if (v.X?.Owner != null || v == _fn?.X?.This || v.X is { Param: true })
        {
            CType t = v.Ty;
            var unknown = new CObj { Opaque = true, V = v };
            Const r = new() { O = unknown };
            if (IsRef(t) || v == _fn?.X?.This)
            {
                // What a reference or 'this' refers to is not known, but it is something.
                Const slot = NewSlot(v, 8);
                Store(slot, CType.Void.Ptr, new Const { O = new CObj { Opaque = true, V = v } });
                return slot;
            }
            _frame.Vars[v] = r;
            return r;
        }
        return NewSlot(v);
    }

    private Const NewSlot(Var v, long size = -1)
    {
        var c = new Const { O = NewObj(size >= 0 ? size : IsRef(v.Ty) ? 8 : v.Ty.Size, v) };
        _frame!.Vars[v] = c;
        return c;
    }

    private Span<byte> Bytes(in Const at, long size, bool write)
    {
        CObj o = at.O ?? throw new NotConstant(at.Fn != null ? "a function as an object" : at.I == 0 ? "dereferencing a null pointer" : "an address that is no object's");
        Load(o);
        if (write && o.ReadOnly) throw new NotConstant("modifying a constant object, or one that is not part of this evaluation");
        if (at.I < 0 || at.I + size > o.B.Length) throw new NotConstant("access outside the bounds of an object");
        return o.B.AsSpan((int)at.I, (int)size);
    }

    private Const Read(in Const at, CType t)
    {
        long n = IsRef(t) ? 8 : t.Size;
        Span<byte> b = Bytes(at, n, false);
        Const c = default;
        switch (t.Kind)
        {
            case TypeKind.Float or TypeKind.Double: Read(b, t, ref c); return c;
            case TypeKind.LDouble when !t.IsX87: c.F = BinaryPrimitives.ReadDoubleLittleEndian(b); return c;      // as in WriteScalar
            case TypeKind.LDouble: c.L = new Ld80(BinaryPrimitives.ReadUInt64LittleEndian(b), BinaryPrimitives.ReadUInt16LittleEndian(b[8..])); return c;
            case TypeKind.Int128 or TypeKind.UInt128 or TypeKind.Float128: c.I = BinaryPrimitives.ReadInt64LittleEndian(b); c.Hi = BinaryPrimitives.ReadInt64LittleEndian(b[8..]); return c;
            case TypeKind.Void or TypeKind.Struct or TypeKind.Array or TypeKind.Complex or TypeKind.Vector: throw new NotConstant("a value of that type");
        }
        Read(b, IsRef(t) ? CType.ULong : t, ref c);
        if (HoldsAddress(n) && at.O!.P != null && at.O.P.TryGetValue(at.I, out var p)) { c.O = p.O; c.Fn = p.Fn; if (AdrSize == 4) c.I = (int)c.I; }
        return c;
    }

    private void Store(in Const at, CType t, in Const v)
    {
        long n = IsRef(t) ? 8 : t.Size;
        Span<byte> b = Bytes(at, n, true);
        CObj o = at.O!;
        Unpoint(o, at.I, n);
        switch (t.Kind)
        {
            case TypeKind.Float: BinaryPrimitives.WriteSingleLittleEndian(b, (float)v.F); return;
            case TypeKind.Double: BinaryPrimitives.WriteDoubleLittleEndian(b, v.F); return;
            case TypeKind.Float16 or TypeKind.BFloat16 or TypeKind.Float128: WriteScalar(b, t, v); return;
            case TypeKind.LDouble when !t.IsX87: BinaryPrimitives.WriteDoubleLittleEndian(b, v.F); return;
            case TypeKind.LDouble: BinaryPrimitives.WriteUInt64LittleEndian(b, v.L.M); BinaryPrimitives.WriteUInt16LittleEndian(b[8..], v.L.Se); return;
            case TypeKind.Int128 or TypeKind.UInt128: BinaryPrimitives.WriteInt64LittleEndian(b, v.I); BinaryPrimitives.WriteInt64LittleEndian(b[8..], v.Hi); return;
        }
        Const w = v;
        if (w.Base != null) { w.O = ObjectOf(w.Base); w.Base = null; }
        Span<byte> x = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(x, w.O == null && w.Fn == null || AdrSize == 8 ? w.I : (uint)w.I);
        x[..(int)n].CopyTo(b);
        if (w.O != null || w.Fn != null)
        {
            if (!HoldsAddress(n)) throw new NotConstant("part of an address");
            (o.P ??= [])[at.I] = (w.O, w.Fn);
        }
    }

    private static void Unpoint(CObj o, long at, long n)
    {
        if (o.P is not { Count: > 0 } p) return;
        if (n <= 64) { for (long k = at - AdrSize + 1; k < at + n; k++) p.Remove(k); return; }
        foreach (long k in p.Keys.ToArray()) if (k > at - AdrSize && k < at + n) p.Remove(k);
    }

    private void CopyBytes(in Const to, in Const from, long n)
    {
        if (n == 0) return;
        byte[] b = Bytes(from, n, false).ToArray();
        List<(long, (CObj?, Func?))>? p = null;
        if (from.O!.P is { } fp)
        {
            if (n <= 256) { for (long k = 0; k + AdrSize <= n; k += 1) if (fp.TryGetValue(from.I + k, out var q)) (p ??= []).Add((k, q)); }
            else foreach (var (k, q) in fp) if (k >= from.I && k + AdrSize <= from.I + n) (p ??= []).Add((k - from.I, q));
        }
        b.CopyTo(Bytes(to, n, true));
        Unpoint(to.O!, to.I, n);
        if (p != null) foreach (var (k, q) in p) (to.O!.P ??= [])[to.I + k] = q;
    }

    private Const ReadBits(in Const at, Field f, CType t)
    {
        Const u = Read(at, UnitTy(f));
        int s = 64 - f.BitWidth;
        long v = u.I << (s - f.BitOffset);
        v = t.IsUnsigned || t.Kind == TypeKind.Bool ? (long)((ulong)v >> s) : v >> s;
        return new Const { I = v, Hi = v >> 63 };
    }

    private void WriteBits(in Const at, Field f, in Const v)
    {
        CType ut = UnitTy(f);
        ulong m = (f.BitWidth == 64 ? ~0UL : (1UL << f.BitWidth) - 1) << f.BitOffset;
        ulong u = (ulong)Read(at, ut).I;
        Store(at, ut, new Const { I = (long)((u & ~m) | (((ulong)v.I << f.BitOffset) & m)) });
    }

    private static CType UnitTy(Field f) => f.UnitSize switch { 1 => CType.UChar, 2 => CType.UShort, 4 => CType.UInt, _ => CType.ULong };

    // ---- expressions ----

    /// <summary>Where an lvalue is.</summary>
    private Const Lv(Expr e)
    {
        switch (e.Kind)
        {
            case ExprKind.Var: return WhereIs(e.V!);
            case ExprKind.Str: return new Const { O = ObjectOf(e.V!) };
            case ExprKind.Member: { Const c = Lv(e.A!); c.I += e.Fld!.Offset; return c; }
            case ExprKind.Deref: { Const p = Ev(e.A!); if (p.Base != null) { p.O = ObjectOf(p.Base); p.Base = null; } if (p is { O: null, Fn: null, I: 0 } && e.Ty.Kind != TypeKind.Func) throw new NotConstant("dereferencing a null pointer"); return p; }
            case ExprKind.CompoundLit: { Const c = WhereIs(e.V!); if (e.A != null) Run(e.A); else if (e.Items != null) RunInit(c, e.V!.Ty, e.Items); return c; }
            case ExprKind.Obj: Run(e.A!); return WhereIs(e.V!);
            case ExprKind.Comma: Run(e.A!); return Lv(e.B!);
            case ExprKind.Full: { int d = _frame!.Due.Count; Const c = Lv(e.A!); RunDue(d); return c; }
            case ExprKind.Cond: return Lv(Ev(e.A!).I != 0 ? e.B! : e.C!);
            case ExprKind.Live: { Const c = Lv(e.A!); if (!e.Post) _frame!.Due.Add(e.B!); return c; }
            case ExprKind.Cast when Aggregates(e.Ty) && Aggregates(e.A!.Ty) && e.Ty.Size == e.A.Ty.Size: return Lv(e.A);
            case ExprKind.Make or ExprKind.Call or ExprKind.StmtExpr when e.Ty.Kind is TypeKind.Struct or TypeKind.Complex or TypeKind.Vector:
            {
                Const c = new() { O = NewObj(e.Ty.Size) };
                Into(e, c);
                return c;
            }
            case ExprKind.Assign when Aggregates(e.Ty): { Const c = Lv(e.A!); Into(e.B!, c); return c; }
        }
        throw new NotConstant("an expression that is not known at compile time");
    }

    private static bool Aggregates(CType t) => t.Kind is TypeKind.Struct or TypeKind.Array or TypeKind.Complex or TypeKind.Vector;

    /// <summary>The value of an aggregate, into an object.</summary>
    private void Into(Expr e, in Const to)
    {
        switch (e.Kind)
        {
            case ExprKind.Make: { var v = new Const[e.Items!.Count]; for (int k = 0; k < v.Length; k++) v[k] = Ev(e.Items[k].Value); for (int k = 0; k < v.Length; k++) { Const at = to; at.I += e.Items[k].Offset; Store(at, e.Items[k].Ty.Unq, v[k]); } return; }
            case ExprKind.Call: Call(e, to); return;
            case ExprKind.StmtExpr: RunStmtExpr(e, to); return;
            case ExprKind.Comma: Run(e.A!); Into(e.B!, to); return;
            case ExprKind.Cond: Into(Ev(e.A!).I != 0 ? e.B! : e.C!, to); return;
            case ExprKind.Full: { int d = _frame!.Due.Count; Into(e.A!, to); RunDue(d); return; }
        }
        CopyBytes(to, Lv(e), e.Ty.Size);
    }

    /// <summary>For its effects.</summary>
    private void Run(Expr e)
    {
        Step();
        switch (e.Kind)
        {
            case ExprKind.Cast when e.Ty.Kind == TypeKind.Void: Run(e.A!); return;
            case ExprKind.Comma: Run(e.A!); Run(e.B!); return;
            case ExprKind.Full or ExprKind.Guard: { int d = _frame!.Due.Count; Run(e.A!); RunDue(d); return; }
            case ExprKind.Live: Run(e.A!); if (!e.Post) _frame!.Due.Add(e.B!); return;
            case ExprKind.Obj: Run(e.A!); return;
            case ExprKind.Cond: Run(Truthful(Ev(e.A!)) ? e.B! : e.C!); return;
            case ExprKind.Init: RunInitExpr(e); return;
            case ExprKind.StmtExpr: RunStmtExpr(e, default); return;
            case ExprKind.Call: Call(e, default); return;
            case ExprKind.Assign when Aggregates(e.A!.Ty): Into(e.B!, Lv(e.A!)); return;
            case ExprKind.Var or ExprKind.Str or ExprKind.FuncRef or ExprKind.Int: return;
            case ExprKind.Deref or ExprKind.Member: _ = e.Kind == ExprKind.Deref ? Ev(e.A!) : Lv(e.A!); return;
            case ExprKind.Unwind: throw new NotConstant("an exception is thrown", true);
            case ExprKind.CompoundLit: Lv(e); return;
            case ExprKind.Builtin when e.Name is "asm_barrier": return;
        }
        if (Aggregates(e.Ty)) { Lv(e); return; }
        Ev(e);
    }

    private static bool Truthful(in Const c) => c.IsAddress || c.I != 0;

    private void RunInitExpr(Expr e)
    {
        if (e.A == null)
        {
            Const t = Ev(e.B!);
            CopyBytes(t, Ev(e.C!), e.I);
            return;
        }
        RunInit(Lv(e.A), e.A.Ty, e.Items!);
    }

    private void RunInit(in Const to, CType t, List<InitItem> items)
    {
        if (t.Size == 0) return;
        Bytes(to, t.Size, true).Clear();
        Unpoint(to.O!, to.I, t.Size);
        foreach (InitItem i in items)
        {
            Const at = to;
            at.I += i.Offset;
            if (i.Value.Ty.Kind == TypeKind.Void) { Run(i.Value); continue; }
            if (i.Bits != null) { WriteBits(at, i.Bits, Ev(i.Value)); continue; }
            if (i.Value.Kind == ExprKind.Str && i.Ty.Kind == TypeKind.Array)
            {
                ReadOnlySpan<byte> d = i.Value.V!.Data;
                int n = (int)Math.Min(d.Length, to.O!.B.Length - at.I);
                d[..n].CopyTo(Bytes(at, n, true));
                continue;
            }
            if (Aggregates(i.Ty)) Into(i.Value, at);
            else Store(at, i.Ty.Unq, Ev(i.Value));
        }
    }

    private void RunDue(int to)
    {
        List<Expr> d = _frame!.Due;
        while (d.Count > to) { Expr e = d[^1]; d.RemoveAt(d.Count - 1); int n = d.Count; Run(e); if (d.Count > n) RunDue(n); }
    }

    private Const RunStmtExpr(Expr e, in Const to)
    {
        int d = _frame!.Due.Count;
        foreach (Stmt s in e.Body!.Items!) if (Exec(s) != Go.Next) throw new NotConstant("a jump out of a statement expression");
        Const r = default;
        if (e.A != null) { if (Aggregates(e.A.Ty)) { if (to.O != null) Into(e.A, to); else Run(e.A); } else r = Ev(e.A); }
        RunDue(d);
        return r;
    }

    private Const Ev(Expr e)
    {
        Const c = default;
        CType t = e.Ty.Unq;
        switch (e.Kind)
        {
            case ExprKind.Int: c.I = e.I; c.Hi = e.Post ? e.Hi : t.IsUnsigned ? 0 : e.I >> 63; return c;
            case ExprKind.Float: c.F = e.F; return c;
            case ExprKind.LdConst: c.L = e.L; return c;
            case ExprKind.FuncRef: c.Fn = e.Fn; return c;
            case ExprKind.Decay or ExprKind.AddrOf: return Lv(e.A!);
            case ExprKind.Var when e.V!.X is { Const: { } k, RefConst: false } && k.Ty.IsScalar && !_frame!.Vars.ContainsKey(e.V): return Ev(k);
            case ExprKind.Var or ExprKind.Deref or ExprKind.Str:
                if (t.Volatile) throw new NotConstant("a volatile object is read");
                return Read(Lv(e), t);
            case ExprKind.Member:
            {
                if ((e.Ty.Q & Quals.Volatile) != 0) throw new NotConstant("a volatile object is read");
                Const at = Lv(e);
                return e.Fld!.BitWidth > 0 ? ReadBits(at, e.Fld, t) : Read(at, t);
            }
            case ExprKind.Cond: return Ev(Truthful(Ev(e.A!)) ? e.B! : e.C!);
            case ExprKind.Comma: Run(e.A!); return Ev(e.B!);
            case ExprKind.Full: { int d = _frame!.Due.Count; c = Ev(e.A!); RunDue(d); return c; }
            case ExprKind.Guard: return Ev(e.A!);
            case ExprKind.Live: c = Ev(e.A!); if (!e.Post) _frame!.Due.Add(e.B!); return c;
            case ExprKind.StmtExpr: return RunStmtExpr(e, default);
            case ExprKind.LogNot: c.I = Truthful(Ev(e.A!)) ? 0 : 1; return c;
            case ExprKind.LogAnd: c.I = Truthful(Ev(e.A!)) && Truthful(Ev(e.B!)) ? 1 : 0; return c;
            case ExprKind.LogOr: c.I = Truthful(Ev(e.A!)) || Truthful(Ev(e.B!)) ? 1 : 0; return c;
            case ExprKind.Neg:
                c = Ev(e.A!);
                if (c.IsAddress) break;
                if (t.IsX87) c.L = c.L.Negate();
                else if (t.IsFloat) c.F = -c.F;
                else { if (!t.IsUnsigned && !t.Is128 && c.I == (t.Size == 4 ? int.MinValue : long.MinValue)) throw new NotConstant("overflow in constant expression"); Set(ref c, -Get(c), t); }
                return c;
            case ExprKind.BitNot: c = Ev(e.A!); if (c.IsAddress) break; Set(ref c, ~Get(c), t); return c;
            case ExprKind.Cast:
            {
                if (t.Kind == TypeKind.Void) { Run(e.A!); return c; }
                if (Aggregates(e.A!.Ty)) break;
                return Conv(Ev(e.A!), e.A!.Ty.Unq, t);
            }
            case ExprKind.Assign:
            {
                if (Aggregates(e.A!.Ty)) break;
                Const at;
                if (e.B!.Kind is ExprKind.Int) { at = Lv(e.A); c = Ev(e.B); } else { c = Ev(e.B); at = Lv(e.A); }
                Put(e.A, at, c);
                return e.A is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f } ? ReadBits(at, f, t) : c;
            }
            case ExprKind.AssignOp:
            {
                Const b = Ev(e.B!);
                Const at = Lv(e.A!);
                Const v = Conv(Get(e.A!, at), e.A!.Ty.Unq, e.Calc!);
                v = Conv(Bin(e.Op, v, b, e.Calc!), e.Calc!, e.A.Ty.Unq);
                Put(e.A, at, v);
                return v;
            }
            case ExprKind.IncDec:
            {
                Const at = Lv(e.A!);
                Const old = Get(e.A!, at), v;
                if (e.Calc!.IsFloat) { v = Conv(old, e.A!.Ty.Unq, e.Calc); v.F += e.I; v = Conv(v, e.Calc, e.A.Ty.Unq); }
                else v = Conv(Bin(ExprKind.Add, Conv(old, e.A!.Ty.Unq, e.Calc), new Const { I = e.I, Hi = e.I >> 63 }, e.Calc), e.Calc, e.A.Ty.Unq);
                Put(e.A!, at, v);
                return e.Post ? old : v;
            }
            case ExprKind.Call: return Call(e, default);
            case ExprKind.RetSlot: return _frame!.Slot.O != null ? _frame.Slot : throw new NotConstant("no result");
            case ExprKind.Builtin: return Built(e, t);
            case ExprKind.Unwind: throw new NotConstant("an exception is thrown", true);
            case ExprKind.Init or ExprKind.Obj: Run(e); return c;
        }
        if (e.Kind is >= ExprKind.Add and <= ExprKind.Ge) return Bin(e.Kind, Ev(e.A!), Ev(e.B!), e.A!.Ty.Unq);
        throw new NotConstant("an expression that is not known at compile time");
    }

    private Const Get(Expr l, in Const at) => l is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f } ? ReadBits(at, f, l.Ty.Unq) : Read(at, l.Ty.Unq);

    private void Put(Expr l, in Const at, in Const v)
    {
        if (l is { Kind: ExprKind.Member, Fld: { BitWidth: > 0 } f }) WriteBits(at, f, v);
        else Store(at, l.Ty.Unq, v);
    }

    private Const Conv(Const a, CType f, CType t)
    {
        if (a.IsAddress && a.O != null && (t.IsPtr || t.Kind is TypeKind.MemPtr or TypeKind.NullPtr || (t.IsInteger && t.Size == 8 && t.Kind != TypeKind.Bool))) return a;
        if (t.Kind is TypeKind.MemPtr or TypeKind.NullPtr || f.Kind is TypeKind.MemPtr or TypeKind.NullPtr) return t.Kind == TypeKind.Bool ? new Const { I = Truthful(a) ? 1 : 0 } : a;
        if (!ConvertConst(a, f, t, out Const c)) throw new NotConstant("a conversion that has no constant result");
        return c;
    }

    private Const Bin(ExprKind op, in Const x, in Const y, CType t)
    {
        if (x.O != null && y.O != null && x.O != y.O && op is ExprKind.Eq or ExprKind.Ne) return new Const { I = op == ExprKind.Ne ? 1 : 0 };
        if (x.IsAddress && y.IsAddress && (x.Fn != y.Fn) && op is ExprKind.Eq or ExprKind.Ne) return new Const { I = op == ExprKind.Ne ? 1 : 0 };
        if (t.IsFloat && !t.IsX87 && op == ExprKind.Div && y.F == 0) throw new NotConstant("division by zero is not a constant expression");
        if (t.IsInteger && !t.IsUnsigned && !t.Is128 && op is ExprKind.Add or ExprKind.Sub or ExprKind.Mul && !x.IsAddress && !y.IsAddress)
        {
            Int128 r = op == ExprKind.Add ? (Int128)x.I + y.I : op == ExprKind.Sub ? (Int128)x.I - y.I : (Int128)x.I * y.I;
            if (r != Wrap((long)(ulong)(UInt128)r, t) ) throw new NotConstant("overflow in constant expression");
        }
        if (t.Kind is TypeKind.MemPtr or TypeKind.NullPtr) t = CType.ULong;
        if (!EvalBinary(op, x, y, t, out Const c)) throw new NotConstant(op is ExprKind.Div or ExprKind.Rem ? "division by zero is not a constant expression" : op is ExprKind.Shl or ExprKind.Shr ? "a shift count out of range" : "an operation without a constant result");
        return c;
    }

    private Const Built(Expr e, CType t)
    {
        Const c = default;
        Const A(int k) => Ev(e.Args[k]);
        bool narrow = e.Args.Length > 0 && e.Args[0].Ty.Size == 4;
        switch (e.Name)
        {
            case "is_consteval": c.I = 1; return c;
            case "clz": { ulong v = (ulong)A(0).I; if (v == 0) break; c.I = BitOperations.LeadingZeroCount(v) - (narrow ? 32 : 0); return c; }
            case "ctz": { ulong v = (ulong)A(0).I; if (v == 0) break; c.I = BitOperations.TrailingZeroCount(v); return c; }
            case "popcnt": c.I = BitOperations.PopCount((ulong)A(0).I); return c;
            case "bswap": { ulong v = BinaryPrimitives.ReverseEndianness((ulong)A(0).I); c.I = Wrap((long)(t.Size == 4 ? v >> 32 : v), t); return c; }
            case "mulhu": c.I = (long)Math.BigMul((ulong)A(0).I, (ulong)A(1).I, out _); return c;
            case "mulhs": c.I = Math.BigMul(A(0).I, A(1).I, out _); return c;
            case "fabs": c.F = Math.Abs(A(0).F); return c;
            case "sqrt": { double v = A(0).F; if (v < 0) break; c.F = t.Kind == TypeKind.Float ? MathF.Sqrt((float)v) : Math.Sqrt(v); return c; }
            case "copysign": c.F = Math.CopySign(A(0).F, A(1).F); return c;
            case "round": { double v = A(0).F; c.F = (e.I & 7) switch { 1 => Math.Floor(v), 2 => Math.Ceiling(v), 3 => Math.Truncate(v), _ => Math.Round(v, MidpointRounding.ToEven) }; return c; }
            case "fma": c.F = t.Kind == TypeKind.Float ? MathF.FusedMultiplyAdd((float)A(0).F, (float)A(1).F, (float)A(2).F) : Math.FusedMultiplyAdd(A(0).F, A(1).F, A(2).F); return c;
            case "bits": { double v = A(0).F; c.I = narrow ? Wrap(BitConverter.SingleToInt32Bits((float)v), t) : BitConverter.DoubleToInt64Bits(v); return c; }
            case "frombits": { long v = A(0).I; c.F = t.Kind == TypeKind.Float ? BitConverter.Int32BitsToSingle((int)v) : BitConverter.Int64BitsToDouble(v); return c; }
            case "unreachable": throw new NotConstant("unreachable code is reached");
        }
        throw new NotConstant("a builtin that has no constant value");
    }

    // ---- calls ----

    private Const Call(Expr e, in Const into)
    {
        Step();
        Func f;
        Const callee = e.A!.Kind == ExprKind.FuncRef ? new Const { Fn = e.A.Fn } : Ev(e.A);
        f = callee.Fn ?? throw new NotConstant("a call through a pointer that is not known");
        Expr[] a = e.Args;
        if (!Runs(f)) throw new NotConstant($"call to non-'constexpr' function '{(f.X != null ? Pretty(f) : f.Name)}'");
        if ((IsAlloc(f) || (f.Runtime || f.X is { Constexpr: false }) && Known(f.Name)) && Library(f, a, out Const r)) return r;
        if (f.Runtime) throw new NotConstant($"call to '{f.Name}'");
        if (f.Name is "__ftl_contract_violation" or "__ftl_contract_stop")
        {
            if (ContractMode == 2) return default;
            throw new NotConstant("a contract assertion is false");
        }
        if (f.Ty.Variadic) throw new NotConstant("a call with '...'");
        if (f.Body == null) { if (f.X!.Parsing) throw new NotConstant($"'{Pretty(f)}' is used before its definition"); int due = _frame!.Due.Count; BodyNow(f); _ = due; }
        if (f.Body == null) throw new NotConstant($"'{Pretty(f)}' is used before its definition");
        if (_calls >= 900) throw new NotConstant("constexpr evaluation is nested too deeply");
        var n = new Frame { F = f };
        List<Var> ps = f.Params;
        if (ps.Count != a.Length) throw new NotConstant("a call with other arguments");
        for (int k = 0; k < a.Length; k++)
        {
            Expr x = a[k];
            Var p = ps[k];
            if (Aggregates(x.Ty))
            {
                if (x.Kind == ExprKind.Obj) { n.Vars[p] = Lv(x); continue; }
                var o = new Const { O = NewObj(x.Ty.Size) };
                Into(x, o);
                n.Vars[p] = o;
                continue;
            }
            Const v = Ev(x);
            var s = new Const { O = new CObj { B = new byte[IsRef(p.Ty) ? 8 : p.Ty.Size] } };
            Store(s, IsRef(p.Ty) ? CType.ULong : p.Ty.Unq, v);
            n.Made.Add(s.O);
            n.Vars[p] = s;
        }
        CType rt = f.Ty.Base!;
        Const res = default;
        bool agg = !IsRef(rt) && Aggregates(rt);
        if (agg) { res = e.C != null ? Lv(e.C) : into.O != null ? into : new Const { O = NewObj(rt.Size) }; n.Slot = res; }
        Frame old = _frame!;
        _frame = n;
        _calls++;
        try
        {
            Stmt? seek = _seek;
            _seek = null;
            Go g = Exec(f.Body);
            if (g != Go.Return && f.X?.Post is { } post) AtReturn(post);
            _seek = seek;
            if (g != Go.Return && rt.Kind != TypeKind.Void && !agg && f.X is not { Ctor: true } and not { Dtor: true }) throw new NotConstant($"'{Pretty(f)}' ends without returning a value");
            if (!agg) res = n.Ret;
        }
        finally { _frame = old; _calls--; }
        foreach (CObj o in n.Made) o.Dead = true;
        return res;
    }

    /// <summary>The postconditions, with the result where they name it.</summary>
    private void AtReturn(Stmt post)
    {
        RunDue(0);
        if (_frame!.F!.X!.Result is { Place: null } r && _frame.Ret is var v)
        {
            CType t = IsRef(r.Ty) ? CType.ULong : r.Ty.Unq;
            var at = new Const { O = new CObj { B = new byte[t.Size] } };
            Store(at, t, v);
            _frame.Vars[r] = at;
        }
        Exec(post);
    }

    private int _calls;

    /// <summary>What library functions in C do that constant expressions need.</summary>
    private bool Library(Func f, Expr[] a, out Const c)
    {
        c = default;
        Const A(int k) => Ev(a[k]);
        if (IsAlloc(f))
        {
            if (f.Ty.Params.Length != 1 && f.Name.StartsWith("operator new", StringComparison.Ordinal) && !(f.Ty.Params.Length == 2 && f.Ty.Params[1].Enum != null)) return false;
            if (f.Name.StartsWith("operator new", StringComparison.Ordinal))
            {
                long n = A(0).I;
                if (n is < 0 or > 1 << 28) throw new NotConstant("allocation too large");
                c.O = new CObj { B = new byte[n], Heap = true };
                _heapC++;
                return true;
            }
            Const p = A(0);
            if (!p.IsAddress && p.I == 0) return true;
            if (p.O is not { Heap: true, Dead: false } h || p.I != 0) throw new NotConstant("deallocation of storage that was not allocated");
            h.Dead = true;
            _heapC--;
            return true;
        }
        byte At(in Const p, long k) { Const q = p; q.I += k; return Bytes(q, 1, false)[0]; }
        switch (f.Name)
        {
            case "__ftl_new_array_length": return true;
            case "__ftl_new_array_init_length": return true;
            case "memcpy" or "memmove": { c = A(0); Const s = A(1); long n = A(2).I; CopyBytes(c, s, n); return true; }
            case "memset": { c = A(0); long v = A(1).I, n = A(2).I; if (n > 0) { Bytes(c, n, true).Fill((byte)v); Unpoint(c.O!, c.I, n); } return true; }
            case "memcmp": { Const x = A(0), y = A(1); long n = A(2).I; if (n > 0) c.I = Bytes(x, n, false).SequenceCompareTo(Bytes(y, n, false)); return true; }
            case "strlen": { Const x = A(0); while (At(x, c.I) != 0) c.I++; return true; }
            case "strcmp" or "strncmp":
            {
                Const x = A(0), y = A(1);
                long n = f.Name == "strcmp" ? long.MaxValue : A(2).I;
                for (long k = 0; k < n; k++) { byte p = At(x, k), q = At(y, k); if (p != q) { c.I = p < q ? -1 : 1; break; } if (p == 0) break; }
                return true;
            }
            case "__ftl_memeq" or "__ftl_memeq_long" or "__ftl_memeq32" or "__ftl_mismatch":
            {
                Const x = A(0), y = A(1);
                long n = A(2).I, same = n <= 0 ? 0 : Bytes(x, n, false).CommonPrefixLength(Bytes(y, n, false));
                c.I = f.Name == "__ftl_mismatch" ? same : same == n ? 1 : 0;
                return true;
            }
            case "__ftl_cmp_bytes":
            {
                Const x = A(0);
                long an = A(1).I;
                Const y = A(2);
                long n = A(3).I, m = Math.Min(an, n);
                int d = m <= 0 ? 0 : Bytes(x, m, false).SequenceCompareTo(Bytes(y, m, false));
                c.I = d != 0 ? Math.Sign(d) : Math.Sign(an - n);
                return true;
            }
            case "__ftl_index_of":
            {
                Const h = A(0);
                long from = A(1).I, n = A(2).I;
                byte v = (byte)A(3).I;
                h.I += from;
                int k = from >= n ? -1 : Bytes(h, n - from, false).IndexOf(v);
                c.I = k < 0 ? -1 : from + k;
                return true;
            }
            case "__ftl_find_raw":
            {
                Const h = A(0);
                long hn = A(1).I;
                Const p = A(2);
                long n = A(3).I, from = A(4).I;
                h.I += from;
                int k = from < 0 || from > hn || n > hn - from ? -1 : n == 0 ? 0 : Bytes(h, hn - from, false).IndexOf(Bytes(p, n, false));
                c.I = k < 0 ? -1 : from + k;
                return true;
            }
            case "__ftl_count_bytes":
            {
                Const h = A(0);
                byte v = (byte)A(1).I;
                long n = A(2).I;
                c.I = n <= 0 ? 0 : Bytes(h, n, false).Count(v);
                return true;
            }
            case "__ftl_find_any32" or "__ftl_rfind_any32":
            {
                bool back = f.Name[6] == 'r';
                Const h = A(0);
                long pos = A(1).I, n = back ? 0 : A(2).I;
                Const set = A(back ? 2 : 3);
                long m = A(back ? 3 : 4).I;
                c.I = -1;
                if (m > 0)
                    for (; back ? pos >= 0 : pos < n; pos += back ? -1 : 1) if (Bytes(set, m, false).Contains(At(h, pos))) { c.I = pos; break; }
                return true;
            }
            case "__ftl_hexval": { long v = A(0).I; c.I = v is >= 0 and < 128 && char.IsAsciiHexDigit((char)v) ? Convert.ToInt32(((char)v).ToString(), 16) : -1; return true; }
            case "memchr" or "strchr" or "__ftl_memchr_long":
            {
                Const x = A(0);
                byte v = (byte)A(1).I;
                long n = f.Name == "strchr" ? long.MaxValue : A(2).I;
                for (long k = 0; k < n; k++) { byte p = At(x, k); if (p == v) { c = x; c.I += k; return true; } if (p == 0 && n == long.MaxValue) break; }
                return true;
            }
            case "abs" or "labs" or "llabs": { long v = A(0).I; if (v == (f.Name == "abs" ? int.MinValue : long.MinValue)) throw new NotConstant("overflow in constant expression"); c.I = Math.Abs(v); return true; }
            case "fabs" or "fabsf": c.F = Math.Abs(A(0).F); return true;
            case "floor": c.F = Math.Floor(A(0).F); return true;
            case "ceil": c.F = Math.Ceiling(A(0).F); return true;
            case "trunc": c.F = Math.Truncate(A(0).F); return true;
            case "sqrt": { double v = A(0).F; if (v < 0) return false; c.F = Math.Sqrt(v); return true; }
            case "fmod": { double x = A(0).F, y = A(1).F; if (y == 0) return false; c.F = Math.IEEERemainder(x, y); c.F = x % y; return true; }
        }
        return false;
    }

    // ---- statements ----

    private Go Exec(Stmt? s)
    {
        if (s == null) return Go.Next;
        Step();
        if (_seek != null)
        {
            if (s == _seek) _seek = null;
            else if (s.Kind is not (StmtKind.Block or StmtKind.Case or StmtKind.Default or StmtKind.Label or StmtKind.If)) return Go.Next;
        }
        switch (s.Kind)
        {
            case StmtKind.Block:
            {
                int d = _frame!.Due.Count;
                Go g = Go.Next;
                foreach (Stmt x in s.Items!) if ((g = Exec(x)) != Go.Next) break;
                RunDue(d);
                return g;
            }
            case StmtKind.Expr: Run(s.E!); return Go.Next;
            case StmtKind.Decl:
            {
                Var v = s.V!;
                if (v.Place == null)
                {
                    if (v.Ty.IsVla) throw new NotConstant("a variable-length array");
                    _frame!.Vars.Remove(v);
                    NewSlot(v);
                }
                if (s.E != null)
                {
                    if (s.E.Ty.Kind == TypeKind.Void) Run(s.E);
                    else if (Aggregates(v.Ty)) Into(s.E, WhereIs(v));
                    else Store(WhereIs(v), v.Ty.Unq, Ev(s.E));
                }
                if (s.Drop != null && s.Hi == 0) _frame!.Due.Add(s.Drop);
                return Go.Next;
            }
            case StmtKind.Cleanup: if (s.Lo == 0) _frame!.Due.Add(s.E!); return Go.Next;
            case StmtKind.If:
                if (_seek != null) { Go g = Exec(s.Body); return _seek != null ? Exec(s.Else) : g; }
                return Exec(Truthful(Ev(s.E!)) ? s.Body : s.Else);
            case StmtKind.While:
                while (Truthful(Ev(s.E!))) { Go g = Exec(s.Body); if (g == Go.Break) break; if (g == Go.Return) return g; }
                return Go.Next;
            case StmtKind.DoWhile:
                do { Go g = Exec(s.Body); if (g == Go.Break) break; if (g == Go.Return) return g; } while (Truthful(Ev(s.E!)));
                return Go.Next;
            case StmtKind.For:
            {
                int d = _frame!.Due.Count;
                Go r = Go.Next;
                if (s.Init != null) foreach (Stmt x in s.Init.Items ?? [s.Init]) Exec(x);
                while (s.E == null || Truthful(Ev(s.E)))
                {
                    Go g = Exec(s.Body);
                    if (g == Go.Break) break;
                    if (g == Go.Return) { r = g; break; }
                    if (s.Step != null) Run(s.Step);
                }
                RunDue(d);
                return r;
            }
            case StmtKind.Switch:
            {
                Const v = Ev(s.E!);
                bool u = s.E!.Ty.IsUnsigned;
                Stmt? to = s.Cases!.Find(c => c.Kind == StmtKind.Case && (u ? (ulong)v.I >= (ulong)c.Lo && (ulong)v.I <= (ulong)c.Hi : v.I >= c.Lo && v.I <= c.Hi)) ?? s.Cases!.Find(c => c.Kind == StmtKind.Default);
                if (to == null) return Go.Next;
                _seek = to;
                Go g = Exec(s.Body);
                if (_seek != null) throw new NotConstant("a jump into a statement");
                return g == Go.Break ? Go.Next : g;
            }
            case StmtKind.Case or StmtKind.Default or StmtKind.Label: return Exec(s.Body);
            case StmtKind.Return:
                if (s.E != null) { if (s.E.Ty.Kind == TypeKind.Void) Run(s.E); else if (Aggregates(s.E.Ty)) Into(s.E, _frame!.Slot); else _frame!.Ret = Ev(s.E); }
                if (_frame!.F?.X?.Post is { } post) AtReturn(post);
                return Go.Return;
            case StmtKind.Break: return Go.Break;
            case StmtKind.Continue: return Go.Continue;
            case StmtKind.Empty: return Go.Next;
            case StmtKind.Try: return Exec(s.Body);
        }
        throw new NotConstant("a statement that constant evaluation does not know");
    }
}
