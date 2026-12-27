using System.Diagnostics;

namespace Ftlc.Front;

public enum TypeKind : byte
{
    Void, Bool, Char, SChar, UChar, Short, UShort, WChar, Char8, Char16, Char32, Int, UInt, Long, ULong, LLong, ULLong, Int128, UInt128,
    Float, Double, LDouble, Complex, Ptr, Array, Func, Struct,
    // C++: see Cxx/CxxTypes.cs
    NullPtr, Ref, RRef, MemPtr, TParam, TInst, Dep, Expand, Auto, Void1, Overload,
}

[Flags]
public enum Quals : byte { None = 0, Const = 1, Volatile = 2, Atomic = 4, Restrict = 8 }

public sealed class CType
{
    public TypeKind Kind;
    public Quals Q;
    private readonly int _size, _align;
    public CType? Base;             // pointee, element, result
    public long Count = -1;         // of an array; -1: not known (yet)
    public Var? VlaCount;           // of a variable-length array: a local that holds the element count
    public CType[] Params = [];
    public bool Variadic, NoProto;
    public StructDef? Struct;
    public EnumDef? Enum;
    public CType Unq;               // without qualifiers
    public CxxType? X;              // what only C++ types have
    private CType? _ptr;
    internal CType? RefTy, RRefTy;
    private CType?[]? _quals;

    public CType(TypeKind kind, int size = 0, int align = 1) { Kind = kind; _size = size; _align = align; Unq = this; }

    public long Size => Kind switch
    {
        TypeKind.Struct => Struct!.Size,
        TypeKind.Array => Count < 0 ? 0 : Count * Base!.Size,
        _ => _size,
    };
    public int Align => Kind switch
    {
        TypeKind.Struct => (Q & Quals.Atomic) != 0 && Size is 2 or 4 or 8 or 16 ? Math.Max((int)Size, Struct!.Align) : Struct!.Align,
        TypeKind.Array => Base!.Align,
        _ => _align,
    };

    public bool IsInteger => Kind is >= TypeKind.Bool and <= TypeKind.UInt128;
    public bool IsFloat => Kind is TypeKind.Float or TypeKind.Double or TypeKind.LDouble;
    public bool IsArith => Kind is >= TypeKind.Bool and <= TypeKind.LDouble;
    public bool IsPtr => Kind == TypeKind.Ptr;
    public bool IsScalar => IsArith || IsPtr || Kind is TypeKind.NullPtr or TypeKind.MemPtr;
    public bool Is128 => Kind is TypeKind.Int128 or TypeKind.UInt128;
    /// <summary>Lives in memory in the IR: a struct, or a number the machine has no register for.</summary>
    public bool IsMemory => Kind is TypeKind.Struct or TypeKind.Array or TypeKind.Int128 or TypeKind.UInt128 or TypeKind.Complex || IsX87;
    /// <summary>An 80-bit long double. On other targets long double is computed as double.</summary>
    public bool IsX87 => Kind == TypeKind.LDouble && Target.Current.X87;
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
    public bool Volatile => (Q & Quals.Volatile) != 0;

    public CType Ptr => _ptr ??= new CType(TypeKind.Ptr, Target.Current.PtrSize, Target.Current.PtrSize) { Base = this };

    public CType With(Quals q)
    {
        q |= Q;
        if (q == Q) return this;
        // The qualifiers of an array are its elements'.
        if (Kind == TypeKind.Array) return new CType(TypeKind.Array) { Base = Base!.With(q), Count = Count, VlaCount = VlaCount };
        if (Kind == TypeKind.Func) return this;
        CType u = Unq;
        u._quals ??= new CType?[16];
        return u._quals[(int)q] ??= new CType(Kind, _size, _align)
        {
            Base = u.Base, Count = u.Count, Params = u.Params, Variadic = u.Variadic, Struct = u.Struct, Enum = u.Enum, X = u.X, Q = q, Unq = u,
        };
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
        ComplexD = new(TypeKind.Complex, 16, 8) { Base = Double }, ComplexF = new(TypeKind.Complex, 8, 4) { Base = Float },
        ComplexL = new(TypeKind.Complex, 2 * Target.Current.LongDoubleSize, Target.Current.LongDoubleSize) { Base = LDouble };

    public static bool Same(CType a, CType b, bool quals = false)
    {
        if (ReferenceEquals(a, b)) return true;
        if (quals && (a.Q & ~Quals.Restrict) != (b.Q & ~Quals.Restrict)) return false;
        if (ReferenceEquals(a.Unq, b.Unq)) return true;
        if (a.Kind != b.Kind) return false;
        switch (a.Kind)
        {
            case TypeKind.Ptr: return Same(a.Base!, b.Base!, true);
            case TypeKind.Array: return Same(a.Base!, b.Base!, true) && (a.Count == b.Count || a.Count < 0 || b.Count < 0);
            case TypeKind.Struct: return ReferenceEquals(a.Struct, b.Struct);
            case TypeKind.Complex: return ReferenceEquals(a.Base, b.Base);
            case >= TypeKind.NullPtr: return Parser.SameType(a, b);
            case TypeKind.Func:
                if (!Same(a.Base!, b.Base!)) return false;
                if (a.NoProto || b.NoProto) return true;
                if (a.Variadic != b.Variadic || a.Params.Length != b.Params.Length) return false;
                for (int k = 0; k < a.Params.Length; k++) if (!Same(a.Params[k], b.Params[k])) return false;
                return true;
            default: return true;
        }
    }

    public override string ToString()
    {
        string q = ((Q & Quals.Const) != 0 ? "const " : "") + ((Q & Quals.Volatile) != 0 ? "volatile " : "") + ((Q & Quals.Atomic) != 0 ? "_Atomic " : "");
        return Kind switch
        {
            >= TypeKind.NullPtr => Parser.TypeText(this),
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
    public bool IsUnion, Complete;
    public List<Field> Fields = [];
    public long Size;
    public int Align = 1;
    public ClassInfo? X;            // C++
}

public sealed class EnumDef { public string Name = "<anonymous>"; public CType Under = CType.UInt; public bool Complete, Scoped, Fixed; public Scope? Members, Outer; public CType? Promo; }

public sealed class Var
{
    public required string Name;
    public required CType Ty;
    public int Pos;
    public bool Global, Tls, Defined, Static, Runtime, Used, IsString;
    public bool AddrTaken;
    public int Align;               // 0: the type's
    public byte[]? Data;            // a global's initial bytes; null: zeros
    public List<Reloc> Relocs = [];
    public int GlobalIndex = -1;    // in the module
    public IR.Inst? Slot;           // a local's
    public Var? Fallback;           // the runtime's variable that a declaration without a definition means
    public VarInfo? X;              // C++
    public Expr? Place;             // C++: a temporary that is part of another object: that lvalue
    public Var Resolved => !Defined && Fallback != null ? Fallback : this;
}

/// <summary>An address stored in static data: of one of a variable, a function, or a string; plus an addend.</summary>
public readonly record struct Reloc(long Offset, Var? Target, Func? Fn, long Addend, LabelDef? Label = null);

public sealed class Func
{
    public required string Name;
    public required CType Ty;
    public int Pos;
    public int Align;               // of its code, when an attribute asks for more
    public bool Runtime, Static, Inline, NoInline, AlwaysInline, NoReturn, Referenced;
    public bool HasBody => Body != null || LazyStart >= 0;
    public List<Var> Params = [];
    public List<Var> Locals = [];
    public Stmt? Body;
    public int LazyStart = -1;      // the token of the body's '{', until it is parsed
    public int[] ParamNames = [];
    public Var? VaPtr;              // the hidden parameter of a variadic function: its arguments' slots
    public bool UsesVla, UsesAlloca, CallsSetjmp, HasLabelAddr;
    public List<LabelDef> AddrLabels = [];  // those whose address is taken, by AddrId
    public Func? Fallback;          // the runtime's function that a declaration without a definition means
    public FuncInfo? X;             // C++
    public Func Resolved => !HasBody && Fallback != null ? Fallback : this;
}

public enum ExprKind : byte
{
    Int, Float, LdConst, Str, Var, FuncRef, Neg, BitNot, LogNot, Deref, AddrOf, Decay,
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
    public ExprKind Kind = kind;
    public CType Ty = ty;
    public int Pos = pos;
    public ExprKind Op;             // AssignOp: the operation
    public Expr? A, B, C;
    public Expr[] Args = [];
    public long Hi;                 // Int of 128 bits, in C++: the high half
    public long I;                  // Int: the value (sign- or zero-extended from its type); IncDec: the step
    public bool Post;               // IncDec: the value before
    public double F;
    public Ld80 L;
    public CType? Calc;             // AssignOp, IncDec: the type to compute in
    public Var? V;
    public Func? Fn;
    public Field? Fld;
    public Stmt? Body;
    public List<InitItem>? Items;   // Init
    public string Name = "";        // Builtin
    public LabelDef? Label;         // LabelAddr
    public bool XVal, Throws;       // C++: an xvalue; a call after which the exception flag is tested
    public ExprInfo? X;             // C++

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
    public StmtKind Kind = kind;
    public int Pos = pos;
    public Expr? E, Step;
    public Stmt? Init, Body, Else;
    public List<Stmt>? Items;
    public Var? V;
    public long Lo, Hi;             // Case
    public LabelDef? Label;
    public bool HasVla;             // Block: declares a variable-length array
    public List<Stmt>? Cases;       // Switch: its Case and Default statements
    public IR.Block? Block;         // Case, Default: where it starts
    public Stmt? Due;               // C++: the innermost cleanup that is due here (Goto, Cleanup, Decl)
    public Expr? Drop;              // Decl: destroys the variable
}
