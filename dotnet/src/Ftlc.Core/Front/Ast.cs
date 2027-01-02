using System.Diagnostics;

namespace Ftlc.Front;

public enum TypeKind : byte
{
    Void, Bool, Char, SChar, UChar, Short, UShort, WChar, Char8, Char16, Char32, Int, UInt, Long, ULong, LLong, ULLong, Int128, UInt128,
    Float16, BFloat16, Float, Double, LDouble, Float128, Complex, Vector, Ptr, Array, Func, Struct,
    // C++: see Cxx/CxxTypes.cs
    NullPtr, Ref, RRef, MemPtr, TParam, TInst, Dep, Expand, Auto, Void1, Overload,
}

[Flags]
public enum Quals : byte { None = 0, Const = 1, Volatile = 2, Atomic = 4, Restrict = 8 }

public sealed class CType
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Var? VlaCount;
        public EnumDef? Enum;
        public CType? RefTy;
        public CType? RRefTy;
        public int OwnAlign;
        public CType? Ptr, Complex, Const;
        public CType?[]? Quals;
        public Dictionary<long, CType>? Vectors;
    }
    private Rest? _more;
    public TypeKind Kind;
    public Quals Q;
    private readonly int _size, _align;
    public CType? Base;             // pointee, element, result
    public long Count = -1;         // of an array; -1: not known (yet)
    public Var? VlaCount { get => _more != null ? _more.VlaCount : default; set { if (_more != null || value != null) (_more ??= new()).VlaCount = value; } }           // of a variable-length array: a local that holds the element count
    public CType[] Params = [];
    public bool Variadic, NoProto;
    public bool OldStyle;           // of a definition f(a, b) int a, b; {...}: calls convert nothing, as without a prototype
    public StructDef? Struct;
    public EnumDef? Enum { get => _more != null ? _more.Enum : default; set { if (_more != null || value != null) (_more ??= new()).Enum = value; } }
    public CType Unq;               // without qualifiers
    public CxxType? X;              // what only C++ types have
    internal CType? RefTy { get => _more != null ? _more.RefTy : default; set { if (_more != null || value != null) (_more ??= new()).RefTy = value; } }
    internal CType? RRefTy { get => _more != null ? _more.RRefTy : default; set { if (_more != null || value != null) (_more ??= new()).RRefTy = value; } }
    public int Bits;                // of a _BitInt; 0: another type
    public byte Variant;            // 1: _Float32, _Float32x or _Float64x; 2: _Float64; 0: the type without that name
    public int OwnAlign { get => _more != null ? _more.OwnAlign : default; set { if (_more != null || value != 0) (_more ??= new()).OwnAlign = value; } }            // of a typedef with an alignment of its own; 0: the kind's

    public CType(TypeKind kind, int size = 0, int align = 1) { Kind = kind; _size = size; _align = align; Unq = this; }

    public long Size => Kind switch
    {
        TypeKind.Struct => Struct!.Size,
        TypeKind.Array => Count < 0 ? 0 : Count * Base!.Size,
        _ => _size,
    };
    public int Align => OwnAlign != 0 ? OwnAlign : (Q & Quals.Atomic) != 0 && Size is 2 or 4 or 8 or 16 ? Math.Max((int)Size, Unq.Align) : Kind switch
    {
        TypeKind.Struct => Struct!.Align,
        TypeKind.Array => Base!.Align,
        _ => _align,
    };

    public bool IsInteger => Kind is >= TypeKind.Bool and <= TypeKind.UInt128;
    public bool IsFloat => Kind is >= TypeKind.Float16 and <= TypeKind.Float128;
    public bool IsArith => Kind is >= TypeKind.Bool and <= TypeKind.Float128;
    public bool IsPtr => Kind == TypeKind.Ptr;
    public bool IsScalar => IsArith || IsPtr || Kind is TypeKind.NullPtr or TypeKind.MemPtr;
    public bool Is128 => Kind is TypeKind.Int128 or TypeKind.UInt128;
    /// <summary>Lives in memory in the IR: a struct, or a number the machine has no register for.</summary>
    public bool IsMemory => Kind is TypeKind.Struct or TypeKind.Array or TypeKind.Int128 or TypeKind.UInt128 or TypeKind.Complex
        or TypeKind.Vector or TypeKind.Float128 || IsX87;
    /// <summary>An 80-bit long double. On other targets long double is computed as double.</summary>
    public bool IsX87 => Kind == TypeKind.LDouble && Target.Current.X87;
    /// <summary>A half: in the IR a float, rounded when stored, passed or converted.</summary>
    public bool IsHalf => Kind is TypeKind.Float16 or TypeKind.BFloat16;
    public bool IsVector => Kind == TypeKind.Vector;
    public bool IsComplex => Kind == TypeKind.Complex;
    /// <summary>Has members or elements, each with a value of its own in a braced initializer.</summary>
    public bool IsAggregate => Kind is TypeKind.Struct or TypeKind.Array or TypeKind.Vector;
    public bool IsUnsigned => (Kind == TypeKind.Char && !Target.Current.CharSigned) || Kind is TypeKind.Bool or TypeKind.UChar or TypeKind.UShort or TypeKind.Char8 or TypeKind.Char16 or TypeKind.Char32 or TypeKind.UInt or TypeKind.ULong
        or TypeKind.ULLong or TypeKind.UInt128 or TypeKind.Ptr;
    /// <summary>A variable size anywhere in the type, such as behind a pointer.</summary>
    public bool IsVariable => IsVla || (Kind is TypeKind.Ptr or TypeKind.Array or TypeKind.Func && Base!.IsVariable);
    public bool IsVla => Kind == TypeKind.Array && (VlaCount != null || Base!.IsVla);
    public bool IsComplete => Kind switch
    {
        TypeKind.Void or TypeKind.Func => false,
        TypeKind.Array => (Count >= 0 || VlaCount != null) && Base!.IsComplete,
        TypeKind.Struct => Struct!.Complete,
        _ => true,
    };
    public bool Const => (Q & Quals.Const) != 0;
    public bool Volatile => (Q & Quals.Volatile) != 0;

    public CType Ptr => _more?.Ptr ?? ((_more ??= new()).Ptr = new CType(TypeKind.Ptr, Target.Current.PtrSize, Target.Current.PtrSize) { Base = this });

    public CType With(Quals q)
    {
        q |= Q;
        if (q == Q) return this;
        // The qualifiers of an array are its elements'.
        if (Kind == TypeKind.Array) return new CType(TypeKind.Array) { Base = Base!.With(q), Count = Count, VlaCount = VlaCount, OwnAlign = OwnAlign };
        if (Kind == TypeKind.Func) return this;
        if (OwnAlign != 0 && Kind != TypeKind.Array) return Unq.With(q).WithAlign(OwnAlign);
        CType u = Unq;
        Rest more = u._more ??= new();
        if (q == Front.Quals.Const) return more.Const ??= Made();       // nearly all there are
        return (more.Quals ??= new CType?[16])[(int)q] ??= Made();

        CType Made() => new CType(Kind, _size, _align)
        {
            Base = u.Base, Count = u.Count, Params = u.Params, Variadic = u.Variadic, Struct = u.Struct, Enum = u.Enum, X = u.X, Q = q, Unq = u, Bits = u.Bits, Variant = u.Variant,
        };
    }

    /// <summary>The same type for every rule but its alignment.</summary>
    public CType WithAlign(int align)
    {
        if (align == Align || Kind is TypeKind.Void or TypeKind.Func) return this;
        var t = new CType(Kind, _size, _align)
        {
            Base = Base, Count = Count, VlaCount = VlaCount, Struct = Struct, Enum = Enum, Q = Q, Bits = Bits, Variant = Variant, OwnAlign = align,
        };
        if (Kind != TypeKind.Array) t.Unq = Unq;
        return t;
    }

    /// <summary>The complex type of this real one.</summary>
    public CType Complex => (Unq._more ??= new()).Complex ??= new CType(TypeKind.Complex, 2 * (int)Size, Unq.Align) { Base = Unq };

    public CType VectorOf(long n)
    {
        CType e = Unq;
        lock (e)
        {
            Dictionary<long, CType> vectors = (e._more ??= new()).Vectors ??= [];
            if (vectors.TryGetValue(n, out CType? t)) return t;
            int size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(e.Size * n));
            return vectors[n] = new CType(TypeKind.Vector, size, size) { Base = e, Count = n };
        }
    }

    private static readonly Dictionary<int, CType> BitInts = [];

    public static CType BitInt(int bits, bool unsigned)
    {
        lock (BitInts)
        {
            int key = unsigned ? bits : -bits;
            if (BitInts.TryGetValue(key, out CType? t)) return t;
            CType c = bits <= 8 ? unsigned ? UChar : SChar : bits <= 16 ? unsigned ? UShort : Short : bits <= 32 ? unsigned ? UInt : Int
                : bits <= 64 ? unsigned ? ULong : Long : unsigned ? UInt128 : Int128;
            return BitInts[key] = new CType(c.Kind, (int)c.Size, Math.Min((int)c.Size, Target.Current.Arch == Arch.A64 ? 16 : 8)) { Bits = bits };
        }
    }

    public static CType ArrayOf(CType e, long n) => new(TypeKind.Array) { Base = e, Count = n };
    public static CType Function(CType ret, CType[] ps, bool variadic, bool noProto) =>
        new(TypeKind.Func) { Base = ret, Params = ps, Variadic = variadic, NoProto = noProto };

    public static readonly CType Void = new(TypeKind.Void), Bool = new(TypeKind.Bool, 1, 1), Char = new(TypeKind.Char, 1, 1),
        SChar = new(TypeKind.SChar, 1, 1), UChar = new(TypeKind.UChar, 1, 1), Short = new(TypeKind.Short, 2, 2),
        UShort = new(TypeKind.UShort, 2, 2), Int = new(TypeKind.Int, 4, 4), UInt = new(TypeKind.UInt, 4, 4),
        Long = new(TypeKind.Long, 8, 8), ULong = new(TypeKind.ULong, 8, 8), LLong = new(TypeKind.LLong, 8, 8),
        ULLong = new(TypeKind.ULLong, 8, 8), WChar = new(TypeKind.WChar, 4, 4), Char8 = new(TypeKind.Char8, 1, 1),
        Char16 = new(TypeKind.Char16, 2, 2), Char32 = new(TypeKind.Char32, 4, 4), NullPtr = new(TypeKind.NullPtr, 8, 8), Int128 = new(TypeKind.Int128, 16, 16), UInt128 = new(TypeKind.UInt128, 16, 16),
        Float = new(TypeKind.Float, 4, 4), Double = new(TypeKind.Double, 8, 8), LDouble = new(TypeKind.LDouble, Target.Current.LongDoubleSize, Target.Current.LongDoubleSize),
        Float16 = new(TypeKind.Float16, 2, 2), BFloat16 = new(TypeKind.BFloat16, 2, 2), Float128 = new(TypeKind.Float128, 16, 16),
        Float32 = new(TypeKind.Float, 4, 4) { Variant = 1 }, Float32x = new(TypeKind.Double, 8, 8) { Variant = 1 }, Float64 = new(TypeKind.Double, 8, 8) { Variant = 2 },
        Float64x = Target.Current.X87 ? new(TypeKind.LDouble, 16, 16) { Variant = 1 } : new(TypeKind.Float128, 16, 16) { Variant = 1 },
        // What the runtime's functions take for long double _Complex: two doubles.
        ComplexRt = new(TypeKind.Complex, 16, 8) { Base = Double };

    public static readonly CType NullptrT = new(TypeKind.Ptr, Target.Current.PtrSize, Target.Current.PtrSize) { Base = Void, Variant = 9 };

    public static bool Same(CType a, CType b, bool quals = false)
    {
        if (ReferenceEquals(a, b)) return true;
        if (quals && (a.Q & ~Quals.Restrict) != (b.Q & ~Quals.Restrict)) return false;
        if (ReferenceEquals(a.Unq, b.Unq)) return true;
        if (a.Kind != b.Kind || a.Bits != b.Bits || a.Variant != b.Variant) return false;
        switch (a.Kind)
        {
            case TypeKind.Ptr: return Same(a.Base!, b.Base!, true);
            case TypeKind.Array: return Same(a.Base!, b.Base!, true) && (a.Count == b.Count || a.Count < 0 || b.Count < 0);
            case TypeKind.Struct: return ReferenceEquals(a.Struct, b.Struct);
            case TypeKind.Complex: return Same(a.Base!, b.Base!);
            case TypeKind.Vector: return a.Count == b.Count && Same(a.Base!, b.Base!);
            case >= TypeKind.NullPtr: return Parser.SameType(a, b);
            case TypeKind.Func:
                if (!Same(a.Base!, b.Base!)) return false;
                if (a.NoProto || b.NoProto) return true;
                if (a.OldStyle != b.OldStyle) return a.OldStyle ? AsOldStyle(b, a) : AsOldStyle(a, b);
                if (a.Variadic != b.Variadic || a.Params.Length != b.Params.Length) return false;
                for (int k = 0; k < a.Params.Length; k++) if (!Same(a.Params[k], b.Params[k])) return false;
                return true;
            default: return true;
        }
    }

    /// <summary>Whether a prototype declares what an old-style definition defines: its parameters are what the default argument
    /// promotions make of the definition's (as GCC, also the same types before promotion).</summary>
    private static bool AsOldStyle(CType proto, CType old)
    {
        if (proto.Params.Length != old.Params.Length) return false;
        for (int k = 0; k < old.Params.Length; k++)
        {
            CType p = proto.Params[k], o = old.Params[k];
            if (!Same(p, o) && !(o.Kind == TypeKind.Double && p.Kind == TypeKind.Float) && !(o.Kind == TypeKind.Int && p.IsInteger && p.Size < 4)) return false;
        }
        return true;
    }

    public override string ToString()
    {
        string q = ((Q & Quals.Const) != 0 ? "const " : "") + ((Q & Quals.Volatile) != 0 ? "volatile " : "") + ((Q & Quals.Atomic) != 0 ? "_Atomic " : "");
        if (Bits != 0) return $"{q}{(IsUnsigned ? "unsigned " : "")}_BitInt({Bits})";
        if (Variant != 0) return q + (Kind switch { TypeKind.Ptr => "nullptr_t", TypeKind.Float => "_Float32", TypeKind.Double => Variant == 1 ? "_Float32x" : "_Float64", _ => "_Float64x" });
        return Kind switch
        {
            >= TypeKind.NullPtr => Parser.TypeText(this),
            TypeKind.Vector => $"{q}{Base} __vector({Count})", TypeKind.Float16 => q + "_Float16", TypeKind.BFloat16 => q + "__bf16", TypeKind.Float128 => q + "_Float128",
            TypeKind.Ptr => Base + "*" + (q.Length > 0 ? " " + q.TrimEnd() : ""),
            TypeKind.Array => $"{Base}[{(Count < 0 ? "" : Count)}]",
            TypeKind.Func => $"{Base}({string.Join(", ", Params.Select(p => p.ToString()))}{(Variadic ? ", ..." : "")})",
            TypeKind.Struct => $"{q}{(Struct!.IsUnion ? "union" : "struct")} {Struct.Name}",
            TypeKind.UChar => q + "unsigned char", TypeKind.SChar => q + "signed char", TypeKind.UShort => q + "unsigned short",
            TypeKind.UInt => q + "unsigned int", TypeKind.ULong => q + "unsigned long", TypeKind.LLong => q + "long long",
            TypeKind.ULLong => q + "unsigned long long", TypeKind.LDouble => q + "long double", TypeKind.Int128 => q + "__int128",
            TypeKind.UInt128 => q + "unsigned __int128", TypeKind.Complex => $"{q}{Base} _Complex",
            _ => q + Kind.ToString().ToLowerInvariant(),
        };
    }
}

public sealed class Field
{
    public int Name;                // 0: anonymous
    public required CType Ty;
    public long Offset;
    public int BitWidth;            // 0: not a bit-field
    public int BitOffset;           // from the low bit of the unit at Offset
    public int UnitSize;            // of that unit, in bytes
    public FieldInfo? X;            // C++
}

public sealed class StructDef
{
    public string Name = "<anonymous>";
    public bool IsUnion, Complete, Transparent;
    public List<Field> Fields = [];
    public long Size;
    public int Align = 1;
    public int Unit;                // the file it is from
    public ClassInfo? X;            // C++

    /// <summary>An empty class: where it stands as a base may be another member, so its initialization writes nothing.</summary>
    public bool NoBytes => X is { Empty: true };
}

public sealed class EnumDef { public string Name = "<anonymous>"; public CType Under = CType.UInt; public bool Complete, Scoped, Fixed; public Scope? Members, Outer; public CType? Promo; public List<(string Name, long Value)> Values = []; }

public sealed class Var
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public int Align;
        public Expr? Init;
        public Expr? Value;
        public Var? Shadow;
        public byte[]? Data;
        public Var? Fallback;
        public object? Gate;
        public Expr? Place;
        public string? Label;
        public string? AliasName;
        public string? Section;
        public Var? AliasTo;
        public Var? Host;
        public long HostAt;
    }
    private Rest? _more;
    public required string Name;
    public required CType Ty;
    public int Pos;
    public bool Global, Tls, Defined, Static, Runtime, Used, IsString, MaybeUnused, Common;
    public bool AddrTaken;
    public bool Library;            // of the C++ library
    public int Align { get => _more != null ? _more.Align : default; set { if (_more != null || value != 0) (_more ??= new()).Align = value; } }               // 0: the type's
    public bool StackPointer;       // register long sp asm("rsp")
    public Expr? Init { get => _more != null ? _more.Init : default; set { if (_more != null || value != null) (_more ??= new()).Init = value; } }              // of a const local scalar: what static initializers may take for it
    public bool IsConstexpr;
    public Expr? Value { get => _more != null ? _more.Value : default; set { if (_more != null || value != null) (_more ??= new()).Value = value; } }             // of a constexpr scalar
    public Var? Shadow { get => _more != null ? _more.Shadow : default; set { if (_more != null || value != null) (_more ??= new()).Shadow = value; } }             // what holds the bytes of a constexpr object that is not static
    public byte[]? Data { get => _more != null ? _more.Data : default; set { if (_more != null || value != null) (_more ??= new()).Data = value; } }            // a global's initial bytes; null: zeros
    /// <summary>The addresses in its bytes. To add one, <see cref="NewRelocs"/>: this may be the empty list that all share.</summary>
    public List<Reloc> Relocs { get => _relocs ?? NoRelocs; set => _relocs = value; }
    public List<Reloc> NewRelocs => _relocs ??= [];
    private List<Reloc>? _relocs;
    internal static readonly List<Reloc> NoRelocs = [];
    public int GlobalIndex = -1;    // in the module
    public IR.Inst? Slot;           // a local's
    public bool Hidden;             // no pointer to it exists: all accesses name it (found by the optimizer)
    public bool ReadOnly;           // never written
    public bool InAsm;              // inline asm names it
    public Var? Fallback { get => _more != null ? _more.Fallback : default; set { if (_more != null || value != null) (_more ??= new()).Fallback = value; } }           // the runtime's variable that a declaration without a definition means
    public bool Written;           // something else than a load uses its address
    public object? Gate { get => _more != null ? _more.Gate : default; set { if (_more != null || value != null) (_more ??= new()).Gate = value; } }           // what a question of the runtime about the program is about, see Gates; not a variable then
    public VarInfo? X;              // C++
    public Expr? Place { get => _more != null ? _more.Place : default; set { if (_more != null || value != null) (_more ??= new()).Place = value; } }             // C++: a temporary that is part of another object: that lvalue
    public bool Weak, WeakRef;
    public string? Label { get => _more != null ? _more.Label : default; set { if (_more != null || value != null) (_more ??= new()).Label = value; } }   // its name for the linker; what it is an alias of
    public string? AliasName { get => _more != null ? _more.AliasName : default; set { if (_more != null || value != null) (_more ??= new()).AliasName = value; } }
    public string? Section { get => _more != null ? _more.Section : default; set { if (_more != null || value != null) (_more ??= new()).Section = value; } }
    public string LinkName => Label ?? Name;
    public int Unit;                // the file it is from
    public Var? AliasTo { get => _more != null ? _more.AliasTo : default; set { if (_more != null || value != null) (_more ??= new()).AliasTo = value; } }
    public Var? Host { get => _more != null ? _more.Host : default; set { if (_more != null || value != null) (_more ??= new()).Host = value; } }              // the asm data that it is a part of
    public long HostAt { get => _more != null ? _more.HostAt : default; set { if (_more != null || value != 0) (_more ??= new()).HostAt = value; } }
    /// <summary>
    /// Its declared type says that its initial bytes never change. A C++ constant that code initializes or destroys is
    /// written then, and a mutable member at any time.
    /// </summary>
    public bool Frozen
    {
        get
        {
            if (IsString) return true;
            if (Host != null) return false;
            CType t = Ty;
            while (t.Kind == TypeKind.Array) { if (t.Volatile) return false; t = t.Base!; }
            return (t.Q & (Quals.Const | Quals.Volatile)) == Quals.Const && X is not { DynInit: true } && !HasMutable(t);
            static bool HasMutable(CType t)
            {
                while (t.Kind == TypeKind.Array) t = t.Base!;
                if (t.Struct is not { X: not null } d) return false;
                foreach (Field f in d.Fields) if (f.X is { Mutable: true } || HasMutable(f.Ty)) return true;
                return false;
            }
        }
    }
    public Var Resolved => AliasTo != null ? AliasTo.Resolved : !Defined && Fallback != null ? Fallback : this;
}

/// <summary>An address stored in static data: of one of a variable, a function, or a string; plus an addend.</summary>
public readonly record struct Reloc(long Offset, Var? Target, Func? Fn, long Addend, LabelDef? Label = null, LabelDef? Minus = null, int Size = 8, Func? Slot = null);

public sealed class Func
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public (IR.Ty[] Params, IR.Ty Ret)? Passed;
        public int Align;
        public AsmCode? Asm;
        public Func? Host;
        public int HostAt;
        public Token[]? LazyTokens;
        public int[] ParamNames = [];
        public Var? VaPtr;
        public Func? Fallback;
        public ulong Nonnull;
        public string? Label;
        public string? AliasName;
        public int Ctor;
        public int Dtor;
        public Func? AliasTo;
        public Backend.HostNames? OuterNames;
    }
    private Rest? _more;
    /// <summary>Set by lowering: how its parameters and its result are passed.</summary>
    public (IR.Ty[] Params, IR.Ty Ret)? Passed { get => _more != null ? _more.Passed : default; set { if (_more != null || value != null) (_more ??= new()).Passed = value; } }
    public required string Name;
    public required CType Ty;
    public int Pos;
    public int End;                 // of the body: its closing brace
    public int Align { get => _more != null ? _more.Align : default; set { if (_more != null || value != 0) (_more ??= new()).Align = value; } }               // of its code, when an attribute asks for more
    public bool Runtime, Static, Inline, NoInline, AlwaysInline, NoReturn, Referenced;
    public bool HasBody => Body != null || LazyStart >= 0 || Asm != null || Host != null;
    public AsmCode? Asm { get => _more != null ? _more.Asm : default; set { if (_more != null || value != null) (_more ??= new()).Asm = value; } }            // its code, when it is written in assembly
    public Func? Host { get => _more != null ? _more.Host : default; set { if (_more != null || value != null) (_more ??= new()).Host = value; } }              // whose code it is part of, when file-scope asm defines it
    public int HostAt { get => _more != null ? _more.HostAt : default; set { if (_more != null || value != 0) (_more ??= new()).HostAt = value; } }
    private List<Var>? _params, _locals;
    /// <summary>Of a C++ function without a body they are made when something asks: most are never asked for.</summary>
    public List<Var> Params { get => _params ??= X != null ? Unnamed() : []; set => _params = value; }
    public List<Var> Locals { get => _locals ??= []; set => _locals = value; }

    private List<Var> Unnamed()
    {
        var l = new List<Var>();
        if (X!.This != null) l.Add(X.This);
        foreach (CType t in Ty.Params) l.Add(new Var { Name = "", Ty = t, Pos = Pos, X = new VarInfo { Owner = this } });
        return l;
    }
    public Stmt? Body;
    public Token[]? LazyTokens { get => _more != null ? _more.LazyTokens : default; set { if (_more != null || value != null) (_more ??= new()).LazyTokens = value; } }
    public int LazyStart = -1;      // the token of the body's '{', until it is parsed
    public int[] ParamNames { get => _more != null ? _more.ParamNames : []; set { if (_more != null || value.Length != 0) (_more ??= new()).ParamNames = value; } }
    public Var? VaPtr { get => _more != null ? _more.VaPtr : default; set { if (_more != null || value != null) (_more ??= new()).VaPtr = value; } }              // the hidden parameter of a variadic function: its arguments' slots
    public IR.Summary? Sum;         // what its callers may assume (found by the optimizer)
    public bool Allocates;          // returns memory that nothing else points to
    public bool UsesVla, UsesAlloca, CallsSetjmp, HasLabelAddr;
    private List<LabelDef>? _labels;
    public List<LabelDef> AddrLabels { get => _labels ??= []; set => _labels = value; }  // those whose address is taken, by AddrId
    public Func? Fallback { get => _more != null ? _more.Fallback : default; set { if (_more != null || value != null) (_more ??= new()).Fallback = value; } }          // the runtime's function that a declaration without a definition means
    public FuncInfo? X;             // C++
    public bool NoSanitize, ReturnsNonnull;
    public ulong Nonnull { get => _more != null ? _more.Nonnull : default; set { if (_more != null || value != 0) (_more ??= new()).Nonnull = value; } }           // the parameters that an attribute says are not null; with checks
    public bool GnuOnly;            // its body is an extern inline one, which another may replace
    public bool Exported;           // declared once other than as inline alone: its body is for all files
    public bool Weak, WeakRef, HasCleanup;
    public string? Label { get => _more != null ? _more.Label : default; set { if (_more != null || value != null) (_more ??= new()).Label = value; } }    // its name for the linker; what it is an alias of
    public string? AliasName { get => _more != null ? _more.AliasName : default; set { if (_more != null || value != null) (_more ??= new()).AliasName = value; } }
    public string Signature => $"{Name}({(Ty.NoProto ? "" : string.Join(", ", Ty.Params.Select(p => p.ToString())) + (Ty.Variadic ? ", ..." : ""))})";
    public string LinkName => Label ?? Name;
    public int Unit;                // the file it is from
    public int Ctor { get => _more != null ? _more.Ctor : default; set { if (_more != null || value != 0) (_more ??= new()).Ctor = value; } }          // the priority + 1; 0: neither
    public int Dtor { get => _more != null ? _more.Dtor : default; set { if (_more != null || value != 0) (_more ??= new()).Dtor = value; } }
    public Func? AliasTo { get => _more != null ? _more.AliasTo : default; set { if (_more != null || value != null) (_more ??= new()).AliasTo = value; } }
    public Backend.HostNames? OuterNames { get => _more != null ? _more.OuterNames : default; set { if (_more != null || value != null) (_more ??= new()).OuterNames = value; } } // its names outside of the program
    public bool Outside;            // called from where no pass looks: asm, the system
    public Func Resolved => AliasTo != null ? AliasTo.Resolved : !HasBody && Fallback != null && OuterNames is not { Module: not null } and not { Name: not null } ? Fallback.Resolved : this;
}

public enum ExprKind : byte
{
    Int, Float, LdConst, Str, Var, FuncRef, Quad, Make, Neg, BitNot, LogNot, Deref, AddrOf, Decay,
    Add, Sub, Mul, Div, Rem, Shl, Shr, BitAnd, BitOr, BitXor, Eq, Ne, Lt, Le, Gt, Ge, LogAnd, LogOr,
    Assign, AssignOp, IncDec, Cond, Call, Cast, Comma, Member, StmtExpr, Init, CompoundLit, Builtin, VaArg, LabelAddr,
    // C++. Obj: a class prvalue: A builds it in the lvalue B. Full: a full-expression: A, then its temporaries' cleanups;
    // Args: flags to clear first. Live: A, then the cleanup B is due (Label: only when an exception passes, until
    // the end of the enclosing Full or Guard). Guard: A, with B run if an exception leaves it. Unwind: leaves for the
    // nearest handler. RetSlot: the address of the result.
    Obj, Full, Live, Guard, Unwind, RetSlot,
    // Only inside the front end: an overload set, a braced list, a pseudo-destructor.
    Ovl, List, Pseudo,
}

[DebuggerDisplay("{Kind} {Ty}")]
public sealed class Expr(ExprKind kind, CType ty, int pos)
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Expr? C;
        public long Hi;
        public double F;
        public Ld80 L;
        public CType? Calc;
        public Stmt? Body;
        public List<InitItem>? Items;
        public string Name = "";
        public LabelDef? Label;
        public ExprInfo? X;
    }
    private Rest? _more;
    public ExprKind Kind = kind;
    public CType Ty = ty;
    public int Pos = pos;
    public ExprKind Op;             // AssignOp: the operation
    public Expr? A, B;
    public Expr? C { get => _more != null ? _more.C : default; set { if (_more != null || value != null) (_more ??= new()).C = value; } }
    public Expr[] Args = [];
    public long Hi { get => _more != null ? _more.Hi : default; set { if (_more != null || value != 0) (_more ??= new()).Hi = value; } }                 // Int of 128 bits, in C++: the high half
    public long I;                  // Int: the value (sign- or zero-extended from its type); IncDec: the step
    public bool Post;               // IncDec: the value before; a float comparison: quiet, a NaN raises nothing; Add: of &a[i], where i
                                    // may be the number of elements; Call: the arguments after the first I from right to left
    public double F { get => _more != null ? _more.F : default; set { if (_more != null || BitConverter.DoubleToInt64Bits(value) != 0) (_more ??= new()).F = value; } }
    public Ld80 L { get => _more != null ? _more.L : default; set { if (_more != null || !value.Equals(default)) (_more ??= new()).L = value; } }
    public CType? Calc { get => _more != null ? _more.Calc : default; set { if (_more != null || value != null) (_more ??= new()).Calc = value; } }             // AssignOp, IncDec: the type to compute in; Add: the array of a[i], with checks
    public Var? V;
    public Func? Fn;
    public Field? Fld;
    public Stmt? Body { get => _more != null ? _more.Body : default; set { if (_more != null || value != null) (_more ??= new()).Body = value; } }
    public List<InitItem>? Items { get => _more != null ? _more.Items : default; set { if (_more != null || value != null) (_more ??= new()).Items = value; } }   // Init, Make (a complex number or vector of its parts)
    public string Name { get => _more != null ? _more.Name : ""; set { if (_more != null || value.Length != 0) (_more ??= new()).Name = value; } }        // Builtin
    public LabelDef? Label { get => _more != null ? _more.Label : default; set { if (_more != null || value != null) (_more ??= new()).Label = value; } }         // LabelAddr
    public bool XVal, Throws;       // C++: an xvalue; a call after which the exception flag is tested
    public ExprInfo? X { get => _more != null ? _more.X : default; set { if (_more != null || value != null) (_more ??= new()).X = value; } }             // C++

    /// <summary>The bits of a quad constant.</summary>
    public UInt128 Quad { get => new(L.M, (ulong)I); set { I = (long)(ulong)value; L = new Ld80((ulong)(value >> 64), 0); } }

    public bool IsLvalue => Kind is ExprKind.Var or ExprKind.Deref or ExprKind.Str or ExprKind.CompoundLit or ExprKind.Member;
}

/// <summary>One scalar (or whole struct, or string) of an initializer: where it goes, and its value.</summary>
public readonly record struct InitItem(long Offset, CType Ty, Field? Bits, Expr Value);

public enum StmtKind : byte
{
    Block, Expr, Decl, If, While, DoWhile, For, Return, Break, Continue, Switch, Case, Default, Empty, Goto, Label, GotoPtr, Asm,
    Try, Cleanup,                   // C++. Try: Body, Items: handlers. Cleanup: E is due when the block ends (Lo: only by an exception)
}

public sealed class LabelDef { public string Name = ""; public bool Defined; public int Pos; public IR.Block? Block; public int AddrId = -1; public Func? Owner; public Stmt? Due; }

public sealed class Stmt(StmtKind kind, int pos)
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Expr? Step;
        public Expr? Cleanup;
        public Stmt? Init;
        public Stmt? Else;
        public long Lo;
        public long Hi;
        public LabelDef? Label;
        public List<Stmt>? Cases;
        public IR.Block? Block;
        public Stmt? Due;
        public Expr? Drop;
    }
    private Rest? _more;
    public StmtKind Kind = kind;
    public int Pos = pos;
    public Expr? E;
    public Expr? Step { get => _more != null ? _more.Step : default; set { if (_more != null || value != null) (_more ??= new()).Step = value; } }
    public Expr? Cleanup { get => _more != null ? _more.Cleanup : default; set { if (_more != null || value != null) (_more ??= new()).Cleanup = value; } }     // of a Decl: what runs when its block is left
    public Stmt? Body;
    public Stmt? Init { get => _more != null ? _more.Init : default; set { if (_more != null || value != null) (_more ??= new()).Init = value; } }
    public Stmt? Else { get => _more != null ? _more.Else : default; set { if (_more != null || value != null) (_more ??= new()).Else = value; } }
    public List<Stmt>? Items;
    public Var? V;
    public long Lo { get => _more != null ? _more.Lo : default; set { if (_more != null || value != 0) (_more ??= new()).Lo = value; } }             // Case
    public long Hi { get => _more != null ? _more.Hi : default; set { if (_more != null || value != 0) (_more ??= new()).Hi = value; } }
    public LabelDef? Label { get => _more != null ? _more.Label : default; set { if (_more != null || value != null) (_more ??= new()).Label = value; } }
    public bool HasVla;             // Block: declares a variable-length array, or something with a cleanup
    public List<Stmt>? Cases { get => _more != null ? _more.Cases : default; set { if (_more != null || value != null) (_more ??= new()).Cases = value; } }       // Switch: its Case and Default statements
    public IR.Block? Block { get => _more != null ? _more.Block : default; set { if (_more != null || value != null) (_more ??= new()).Block = value; } }         // Case, Default: where it starts
    public Stmt? Due { get => _more != null ? _more.Due : default; set { if (_more != null || value != null) (_more ??= new()).Due = value; } }               // C++: the innermost cleanup that is due here (Goto, Cleanup, Decl)
    public Expr? Drop { get => _more != null ? _more.Drop : default; set { if (_more != null || value != null) (_more ??= new()).Drop = value; } }              // Decl: destroys the variable
}
