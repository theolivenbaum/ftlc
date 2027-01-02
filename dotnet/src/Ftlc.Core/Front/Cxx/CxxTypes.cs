using System.Text;

namespace Ftlc.Front;

// The C++ side of the front end: what types, functions, variables and classes know beyond C. See dotnet/CXX.md.

/// <summary>What only C++ types have.</summary>
public sealed class CxxType
{
    public CType? Class;                // MemPtr: the class
    public Quals FnQ;                   // Func: of a member function's type
    public byte FnRef;                  // Func: 1: &, 2: &&
    public bool NoThrow, Abominable;    // Func
    public int Index, Depth;            // TParam: a template parameter that is not known yet
    public bool Pack;                   // TParam
    public Template? Tmpl;              // TInst: a class template with dependent arguments; TParam: a template template parameter's own
    public TArg[] Args = [];            // TInst
    public string Key = "";             // Dep: what it was spelled like
    public bool Decltype;               // Auto: decltype(auto)
    public int ConceptAt = -1;          // Auto: the type-constraint before it
    public Token[]? ConceptT;
    public int BitWidth;                // of _BitInt: not used yet
}

public enum SK : byte { Var, Func, Type, Tag, Value, Template, Namespace, Field, Pack }

/// <summary>What a name means in one scope.</summary>
public sealed class Sym
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Expr? Val;
        public Template? T;
        public Scope? Ns;
        public CType? InClass;
        public TArg[]? Elems;
        public TParam[]? Head;
        public Var[]? VElems;
        public Sym[]? SElems;
        public CType? Tag;
    }
    private Rest? _more;
    public SK Kind;
    public int Name;
    public Scope Owner = null!;
    public Var? V;
    public CType? Ty;                   // Type, Tag; of an enumerator its type
    public Expr? Val { get => _more != null ? _more.Val : default; set { if (_more != null || value != null) (_more ??= new()).Val = value; } }                   // Value: an enumerator or a non-type template argument
    public TParam[]? Head { get => _more?.Head; set { if (_more != null || value != null) (_more ??= new()).Head = value; } }                    // of a template that stands for a template parameter: the parameter's own parameters
    public List<Func>? Fns;             // Func: the overload set
    public List<Template>? Tmpls;       // Func: its templates
    public Template? T { get => _more != null ? _more.T : default; set { if (_more != null || value != null) (_more ??= new()).T = value; } }                 // Template: of a class, an alias, a variable, or a concept
    public Scope? Ns { get => _more != null ? _more.Ns : default; set { if (_more != null || value != null) (_more ??= new()).Ns = value; } }
    public Field? Fld;
    public CType? InClass { get => _more != null ? _more.InClass : default; set { if (_more != null || value != null) (_more ??= new()).InClass = value; } }              // Field: the class that has it (anonymous unions inside included)
    public TArg[]? Elems { get => _more != null ? _more.Elems : default; set { if (_more != null || value != null) (_more ??= new()).Elems = value; Changes++; } }               // Pack of template arguments
    public bool Types;                  // Pack: of types, also when it is empty
    public Var[]? VElems { get => _more != null ? _more.VElems : default; set { if (_more != null || value != null) (_more ??= new()).VElems = value; } }               // Pack of function parameters
    public Sym[]? SElems { get => _more != null ? _more.SElems : default; set { if (_more != null || value != null) (_more ??= new()).SElems = value; } }               // Pack: structured bindings, init-captures
    private int _cur = -1;
    public int Cur { get => _cur; set { if (_cur == value) return; _cur = value; Changes++; } }     // Pack: the element an expansion is at
    /// <summary>Counts what can give a name another meaning.</summary>
    [ThreadStatic] internal static int Changes;
    public CType? Tag { get => _more != null ? _more.Tag : default; set { if (_more != null || value != null) (_more ??= new()).Tag = value; } }                  // a class or enumeration that this name hides
    public byte Access;                 // 0: public, 1: protected, 2: private
    public bool Using;                  // from a using-declaration
    public bool User;                   // declared by the program, not by the library
    public bool Soft;                   // of the library, in no header that the program names: its own definition replaces it
    public bool Hidden;                 // of the library, in a header that is not included
    public int PackSize => Elems?.Length ?? VElems?.Length ?? SElems!.Length;
}

public enum ScopeKind : byte { Namespace, Class, Template, Params, Block, Enum }

/// <summary>A scope lives as long as anything declared in it: templates and lazily parsed bodies resume in theirs.</summary>
public sealed class Scope(ScopeKind kind, Scope? parent)
{
    public readonly ScopeKind Kind = kind;
    public Scope? Parent = parent;
    public SymMap? Map;
    public CType? Cls;                  // Class
    public string Name = "";
    public bool Inline, Root;           // Root: the global namespace
    public List<Scope>? Used;           // using-directives
    public List<Scope>? InlineKids;
    public Func? Fn;                    // Params: whose
    public string? Prefix;              // std::ranges and std::views: how the library spells their names
    public LibraryNames? Lazy;          // Namespace: declarations of the library not parsed yet
    public Dictionary<int, Scope>? Aliases;

    public Sym? Find(int name) => Map != null && Map.TryGetValue(name, out Sym? s) ? s : null;

    public Sym Put(int name, Sym s)
    {
        s.Name = name;
        s.Owner = this;
        (Map ??= new())[name] = s;
        return s;
    }

    public Scope Space { get { Scope s = this; while (s.Kind != ScopeKind.Namespace) s = s.Parent!; return s; } }
}

/// <summary>A place in some token array.</summary>
public readonly record struct Src(Token[]? T, int I)
{
    public bool Has => T != null;
}

public enum Synth : byte { None, DefaultCtor, CopyCtor, MoveCtor, CopyAssign, MoveAssign, Dtor, Compare, Thunk, InheritCtor, Invoker, Eq, Body }

/// <summary>What C++ knows about a function.</summary>
public sealed class FuncInfo
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Src[]? Defaults;
        public Src ExplicitAt;
        public Src ReqAt;
        public Constraint? Normal;
        public CType? RetWant;
        public Func? Of;
        public long Adjust;
        public CType? RetAdjust;
        public Scope? PrettyIn;
        public Stmt? BodyMaker;
        public Contracts? Contracts;
        public Stmt? Post;
        public Var? Result;
        public List<(Var V, long At)>? InFrame;
    }
    private Rest? _more;
    public CType? Cls;                  // the class it is a member of
    public Scope Scope = null!;         // where its declarator and body are read
    public Scope? ParamScope;           // with the parameters' names
    public Src Body;                    // at '{', ':' or 'try'; not parsed yet when it Has
    public Src[]? Defaults { get => _more != null ? _more.Defaults : default; set { if (_more != null || value != null) (_more ??= new()).Defaults = value; } }             // default arguments, by parameter
    public Src NoexceptAt;
    public Src ExplicitAt { get => _more != null ? _more.ExplicitAt : default; set { if (_more != null || !value.Equals(default)) (_more ??= new()).ExplicitAt = value; } }
    public Src ReqAt { get => _more != null ? _more.ReqAt : default; set { if (_more != null || !value.Equals(default)) (_more ??= new()).ReqAt = value; } }
    public bool Ctor, Dtor, Virtual, Pure, Override, Final, Explicit, Deleted, Defaulted, Constexpr, Consteval, Static, Conv;
    public bool AutoRet, Friend, Parsing, InClass, NoThrowKnown, TrivialBody, Xobj, UserProvided, CLinkage, Lib, ReqChecked, ReqOk, Broken, WasAuto, Actor;           // Actor: of the coroutine Of
    public Constraint? Normal { get => _more != null ? _more.Normal : default; set { if (_more != null || value != null) (_more ??= new()).Normal = value; } }          // of ReqAt, when it was asked for
    public CType? RetWant { get => _more != null ? _more.RetWant : default; set { if (_more != null || value != null) (_more ??= new()).RetWant = value; } }              // the result as declared, with 'auto'
    public byte Access;
    public int Name;                    // the interned name; of an operator its spelling
    public int VSlot = -1;
    public Template? Tmpl;              // instantiated from
    public TArg[]? Args;
    public Synth Synth;
    public Func? Of { get => _more != null ? _more.Of : default; set { if (_more != null || value != null) (_more ??= new()).Of = value; } }                    // Thunk: the target; InheritCtor: the base's constructor
    public long Adjust { get => _more != null ? _more.Adjust : default; set { if (_more != null || value != 0) (_more ??= new()).Adjust = value; } }                 // Thunk
    public CType? RetAdjust { get => _more != null ? _more.RetAdjust : default; set { if (_more != null || value != null) (_more ??= new()).RetAdjust = value; } }            // Thunk: of a covariant result
    public CType? CallTy;               // with 'this' among the parameters
    public Var? This;
    public Scope? PrettyIn { get => _more != null ? _more.PrettyIn : default; set { if (_more != null || value != null) (_more ??= new()).PrettyIn = value; } }
    public Stmt? BodyMaker { get => _more != null ? _more.BodyMaker : default; set { if (_more != null || value != null) (_more ??= new()).BodyMaker = value; } }
    public Action<Func>? Make;          // builds the body of a synthesized function
    public Scope? DefaultScope;
    public int Seq;                     // when it was declared, among templates and functions
    public int Sees;                    // of an instance: up to when what its template can name was declared
    public Contracts? Contracts { get => _more != null ? _more.Contracts : default; set { if (_more != null || value != null) (_more ??= new()).Contracts = value; } }
    public Stmt? Post { get => _more != null ? _more.Post : default; set { if (_more != null || value != null) (_more ??= new()).Post = value; } }                  // postconditions: run at each return, with the result here
    public Var? Result { get => _more != null ? _more.Result : default; set { if (_more != null || value != null) (_more ??= new()).Result = value; } }
    public List<(Var V, long At)>? InFrame { get => _more != null ? _more.InFrame : default; set { if (_more != null || value != null) (_more ??= new()).InFrame = value; } }    // Actor: the parameters, for a debugger
}

public sealed class VarInfo
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Expr? Const;
        public int Priority;
        public Src Init;
        public Scope? Scope;
        public CType? Cls;
        public Scope? Home;
        public CObj? CVal;
        public Var? Guard;
        public Func? TlsInit;
        public Template? CtadOf;
        public Template? Tmpl;
        public TArg[]? Args;
        public Spec2? Decl;
    }
    private Rest? _more;
    public Expr? Alias;                 // the lvalue the name stands for: a reference's referent, a returned object, a capture
    public Expr? Const { get => _more != null ? _more.Const : default; set { if (_more != null || value != null) (_more ??= new()).Const = value; } }                 // the value in constant expressions
    public int Priority { get => _more != null ? _more.Priority : default; set { if (_more != null || value != 0) (_more ??= new()).Priority = value; } }                // init_priority
    public bool Constexpr, Inline, LazyInit, Initing, DynInit, Kept, Extern, NeedsInit;           // Kept: a temporary that lives as long as what refers to it
    public Src Init { get => _more != null ? _more.Init : default; set { if (_more != null || !value.Equals(default)) (_more ??= new()).Init = value; } }
    public Scope? Scope { get => _more != null ? _more.Scope : default; set { if (_more != null || value != null) (_more ??= new()).Scope = value; } }
    public CType? Cls { get => _more != null ? _more.Cls : default; set { if (_more != null || value != null) (_more ??= new()).Cls = value; } }                  // a static data member
    public Scope? Home { get => _more != null ? _more.Home : default; set { if (_more != null || value != null) (_more ??= new()).Home = value; } }                 // the namespace it is a member of
    public Func? Owner;                 // a local's function
    public CObj? CVal { get => _more != null ? _more.CVal : default; set { if (_more != null || value != null) (_more ??= new()).CVal = value; } }                  // what the constant evaluator holds
    public Var? Guard { get => _more != null ? _more.Guard : default; set { if (_more != null || value != null) (_more ??= new()).Guard = value; } }
    public Func? TlsInit { get => _more != null ? _more.TlsInit : default; set { if (_more != null || value != null) (_more ??= new()).TlsInit = value; } }               // thread_local: runs the initializer when this thread has not yet
    public bool RefConst, Param;
    public CType? Declared;             // what decltype says of it, where the type is another
    public Template? CtadOf { get => _more != null ? _more.CtadOf : default; set { if (_more != null || value != null) (_more ??= new()).CtadOf = value; } }
    public Template? Tmpl { get => _more != null ? _more.Tmpl : default; set { if (_more != null || value != null) (_more ??= new()).Tmpl = value; } }
    public TArg[]? Args { get => _more != null ? _more.Args : default; set { if (_more != null || value != null) (_more ??= new()).Args = value; } }
    public Spec2? Decl { get => _more != null ? _more.Decl : default; set { if (_more != null || value != null) (_more ??= new()).Decl = value; } }
}

public sealed class Spec2 { public CType Ty = null!; }

public sealed class FieldInfo
{
    public bool Checked;                // a capture that only contract assertions of the lambda name
    public byte Access;
    public bool Mutable, NoUnique, IsBase;
    public Src Init;
    public int Pos, Align;
    public bool IsVptr, Packed;
    public long Wide;                  // of a bit-field wider than its type: its width
    public string? Unnamed;             // the unnamed bit-fields before it
}

public sealed class BaseInfo
{
    public required CType Ty;
    public long Offset;                 // of a virtual base in an object of exactly this class
    public bool Virtual, Dependent;     // Dependent: names a template's parameter: its members are not found by their names alone
    public byte Access;
    public Field? Ptr;                  // Virtual: the hidden field that points at it
}

/// <summary>What C++ knows about a class.</summary>
public sealed class ClassInfo
{
    public required CType Ty;           // the unqualified type
    public Scope Scope = null!;
    public int Name;
    public List<BaseInfo> Bases = [];
    public List<BaseInfo> VBases = [];  // all virtual bases, once each, in order of construction
    public List<Func> Ctors = [];
    public List<Template> CtorTmpls = [];
    public Func? Dtor;
    public List<Func> Convs = [];
    public List<Template> ConvTmpls = [];
    public List<Func> VTable = [];      // the slots of the primary table
    public Field? Vptr;                 // its own, at offset 0
    public Template? Tmpl;              // instantiated from
    public Template? Spec;              // the partial specialization or primary that was used
    public TArg[] Args = [];
    public Scope? ArgScope;
    public Src Body;                    // at '{' or ':', until it is needed
    public string? Text;                // see ClassText
    public bool Union, Polymorphic, Abstract, Final, Lambda, Captures, Aggregate = true, Laid, Empty = true, Completing, User, Local;
    public bool TrivialCopy = true, TrivialMove = true, TrivialAssign = true, TrivialMoveAssign = true, TrivialDtor = true, TrivialDefault = true;
    public bool UserCtor, UserCopy, UserMove, UserCopyAssign, UserMoveAssign, UserDtor, StdLayout = true;
    public bool DefaultDone, CopyDone, DtorDone, AssignDone;
    public long NvSize;                 // without virtual bases and tail padding
    public int NvAlign = 1;
    public List<Func> Bodies = [];      // members whose bodies wait for the end of the class
    public HashSet<object>? Friends;
    public Dictionary<ClassPath, Var>? Tables;
    public Var? TypeInfo;
    public CType? Outer;                // the class it is nested in
    public Dictionary<Var, Field>? Caps; // Lambda: the fields that captured variables live in
    public Field? ThisCap;
    public bool ConvDone;
    public Func? LambdaIn;
    public List<Src>? Pending;
    public int Order;
    public List<(int Name, Field F, CType Of)>? AnonNames;
    public bool Explicit, PrivateFirst, HasVptr, HasRef, FromC;
    internal Parser.Attrs? LazyAttrs;        // of a class of the library whose definition is still to be read
    public BaseInfo? Primary;           // shares its table pointer
    public long EmptyTail;
    public Support.CompileError? Broken;
    public int Pos;
    public HashSet<object>? Opened;          // using-declarations that gave more access
    public Can?[] Specials = new Can?[6];
    public Func? Deleting, CopyAssign, MoveAssign;
    public TArg[]? SpecArgs;            // of the specialization's own parameters
}

public readonly record struct ClassPath(CType Of, long Offset);

public sealed class ExprInfo
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Expr? Drop;
        public (Expr C, Expr A, Expr B)? Bits;
        public CType? Named;
        public int[]? Desig;
        public CType? DtorOf;
        public CType? MemberOf;
        public Func? Conv;
        public List<Stmt>? Pre;
    }
    private Rest? _more;
    public List<Func>? Fns;             // Ovl
    public List<Template>? Tmpls;
    public Expr? Obj;                   // Ovl: the object of a member
    public Expr? Drop { get => _more != null ? _more.Drop : default; set { if (_more != null || value != null) (_more ??= new()).Drop = value; } }                  // Ovl: the object before a static member, only evaluated
    public Expr? Value;                 // of a captured constant: reading it is still constant
    public (Expr C, Expr A, Expr B)? Bits { get => _more != null ? _more.Bits : default; set { if (_more != null || value != null) (_more ??= new()).Bits = value; } }  // the value of ?: between bit-fields, which can also be assigned to
    public CType? Named { get => _more != null ? _more.Named : default; set { if (_more != null || value != null) (_more ??= new()).Named = value; } }                // Ovl: the class it was found in
    public TArg[]? Targs;               // Ovl: explicit template arguments
    public bool Qualified, NoAdl, Implicit;
    public int Name;
    public bool Embed;                  // Str: bytes of #embed
    public int[]? Desig { get => _more != null ? _more.Desig : default; set { if (_more != null || value != null) (_more ??= new()).Desig = value; } }                // List: the designators, or null
    public CType? DtorOf { get => _more != null ? _more.DtorOf : default; set { if (_more != null || value != null) (_more ??= new()).DtorOf = value; } }               // Pseudo
    public Var? Temp;                   // Obj: where it goes when nobody says otherwise
    public bool Dtor;                   // Obj: must be destroyed if it stays a temporary
    public CType? RefTy;                // the reference type an expression had (decltype)
    public bool Paren, Direct, IdExpr, NullLit, StrLit, FromList;
    public bool Lv;                     // an assignment, ?: or comma whose result is the lvalue that Lvalued() makes of it
    public bool IsThrow, Addressed;
    public CType? MemberOf { get => _more != null ? _more.MemberOf : default; set { if (_more != null || value != null) (_more ??= new()).MemberOf = value; } }             // C::m, which '&' makes a pointer to member of C
    public Func? Conv { get => _more != null ? _more.Conv : default; set { if (_more != null || value != null) (_more ??= new()).Conv = value; } }
    public List<Stmt>? Pre { get => _more != null ? _more.Pre : default; set { if (_more != null || value != null) (_more ??= new()).Pre = value; } }
}

public sealed record ClassAttrs(int Align, bool Packed);

/// <summary>What one special member of a class can do: exists and is not deleted, is trivial, throws nothing, takes const.</summary>
public sealed record Can(bool Ok, bool Trivial, bool NoThrow, bool Const = true);

public enum TK : byte { Class, Func, Alias, Var, Concept, Param }

public sealed class TParam
{
    public int Name;
    public byte Kind;                   // 0: a type, 1: a value, 2: a template
    public bool Pack;
    public Src Default, TypeAt, ConceptAt;
    public Scope? DefaultScope;
    public TParam[]? Inner;
}

/// <summary>A template: where its tokens are, and the scope they are read in. Nothing of it is typed until it is
/// instantiated, but for the patterns that arguments are deduced from.</summary>
public sealed class Template
{
    public TK Kind;
    public int Name, Pos, Depth;
    public Scope Scope = null!;
    public TParam[] Params = [];
    public Src HeadReq, Decl;           // the requires-clause of the head; the declaration after the head
    public Src Body;                    // Class: at the class head's ':' or '{'. Alias: the type. Concept, Var: the expression
    public Template? Primary;
    public List<Template> Partials = [];
    public TArg[]? Pattern;             // of a partial specialization
    public Src PatternAt;
    public Dictionary<TArg[], object> Insts = new(TArgs.Eq);
    public List<Template>? OutDefs;     // members defined outside the class
    public int[] Path = [];             // such a member: the nested classes that it is in
    public CType? Owner;                // the class it is a member of
    public bool Union, Ctor, Static, Conv, Friend, Lambda, Lib, Deleted, User;
    public byte Access;
    // Func: read once, as patterns
    public bool SigDone;
    public CType[] ParamPats = [];
    public bool Variadic, PackLast;
    public CType? RetPat;
    public Quals ThisQ;
    public byte ThisRef;
    public Src TrailReq;
    public int MinArgs;
    public bool[]? HasDefault;
    public FuncInfo? Proto;
    public CType? FixedClass;           // a guide's class
    public Template? Def;               // the declaration with the body, when it is another one
    public Dictionary<int, Template>? Members;
    public Dictionary<TArg[], bool>? Sat;
    public CType? Self;                 // the pattern type of the class inside itself
    public Constraint? Normal;
    public bool NormalDone;
    public CType? ParamType;            // Kind Param: a template template parameter as a pattern
    public int Seq;
    public bool Xobj, Constexpr;
    public Template? InheritedFrom;
    public CType? InheritOf;
    public List<Template>? OutGuides;   // Class: the deduction guides
    public List<Template>? CtorGuides;  // Class: what its constructors give
    public Template? DefaultsFrom;
    public List<Func>? PlainGuides;     // Class: guides that are no templates
    public Scope? BodyPattern;
    public bool NoCtors;
    public ClassAttrs? ClassAttrs;
}

/// <summary>A constraint in normal form: an atom, or a conjunction or disjunction.</summary>
public sealed class Constraint
{
    public byte Kind;                   // 0: atom, 1: and, 2: or
    public Constraint? L, R;
    public Token[]? T;
    public int At;
    public string Map = "";
}

/// <summary>A template argument: a type, a value, a template, or a pack of them.</summary>
public sealed class TArg
{
    // What few of them have is in an object of its own.
    private sealed class Rest
    {
        public Template? T;
        public TArg[]? Pack;
        public CType? VTy;
        public Const C;
        public Expr? Raw;
        public CType? Pat;
    }
    private Rest? _more;
    public CType? Ty;
    public Template? T { get => _more != null ? _more.T : default; set { if (_more != null || value != null) (_more ??= new()).T = value; } }
    public TArg[]? Pack { get => _more != null ? _more.Pack : default; set { if (_more != null || value != null) (_more ??= new()).Pack = value; } }
    public CType? VTy { get => _more != null ? _more.VTy : default; set { if (_more != null || value != null) (_more ??= new()).VTy = value; } }                  // a value: its type
    public Const C { get => _more != null ? _more.C : default; set { if (_more != null || true) (_more ??= new()).C = value; } }                     // a value
    public Expr? Raw { get => _more != null ? _more.Raw : default; set { if (_more != null || value != null) (_more ??= new()).Raw = value; } }                   // as written, not converted to the parameter's type yet
    public CType? Pat { get => _more != null ? _more.Pat : default; set { if (_more != null || value != null) (_more ??= new()).Pat = value; } }                  // a value that depends on a parameter: a TParam or a Dep
    public bool IsValue => VTy != null || Pat != null;

    public static TArg Of(CType t) => new() { Ty = t };
    public static TArg Value(CType t, long v) => new() { VTy = t, C = new Const { I = v, Hi = t.IsUnsigned ? 0 : v >> 63 } };
}

public static class TArgs
{
    public static readonly IEqualityComparer<TArg[]> Eq = new Comparer();

    private sealed class Comparer : IEqualityComparer<TArg[]>
    {
        public bool Equals(TArg[]? a, TArg[]? b) => ReferenceEquals(a, b) || (a != null && b != null && Same(a, b));
        public int GetHashCode(TArg[] a) { var h = new HashCode(); foreach (TArg x in a) h.Add(Hash(x)); return h.ToHashCode(); }
    }

    private static int Hash(TArg a)
    {
        if (a.Pack != null) { int h = 17; foreach (TArg x in a.Pack) h = h * 31 + Hash(x); return h; }
        if (a.Ty != null) return Parser.TypeHash(a.Ty);
        if (a.T != null) return TmplHash(a.T);
        return a.Pat != null ? Parser.TypeHash(a.Pat) : HashCode.Combine(a.C.I, a.C.F);
    }

    public static bool Same(ReadOnlySpan<TArg> a, ReadOnlySpan<TArg> b)
    {
        if (a.Length != b.Length) return false;
        for (int k = 0; k < a.Length; k++) if (!Same(a[k], b[k])) return false;
        return true;
    }

    /// <summary>The same template; a template parameter is told by its place, as two declarations of one template have their own.</summary>
    public static bool SameTmpl(Template? a, Template? b) => a == b || (a is { Kind: TK.Param, ParamType: { } x } && b is { Kind: TK.Param, ParamType: { } y } && x.X!.Index == y.X!.Index && x.X.Depth == y.X.Depth);

    public static int TmplHash(Template t) => t is { Kind: TK.Param, ParamType: { } p } ? 7919 + p.X!.Index : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t);

    public static bool Same(TArg a, TArg b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Pack != null || b.Pack != null) return a.Pack != null && b.Pack != null && Same(a.Pack, b.Pack);
        if (a.Ty != null || b.Ty != null) return a.Ty != null && b.Ty != null && Parser.SameType(a.Ty, b.Ty);
        if (a.T != null || b.T != null) return SameTmpl(a.T, b.T);
        if (a.Pat != null || b.Pat != null) return a.Pat != null && b.Pat != null && Parser.SameType(a.Pat, b.Pat);
        return a.C.I == b.C.I && a.C.Hi == b.C.Hi && BitConverter.DoubleToInt64Bits(a.C.F) == BitConverter.DoubleToInt64Bits(b.C.F) && a.C.Base == b.C.Base && a.C.Fn == b.C.Fn
            && a.C.L == b.C.L && Parser.SameType(a.VTy!.Unq, b.VTy!.Unq);
    }
}

public sealed partial class Parser
{
    // ---- types ----

    private static bool IsRef(CType t) => t.Kind is TypeKind.Ref or TypeKind.RRef;
    private static bool IsClass(CType t) => t.Kind == TypeKind.Struct;
    private static ClassInfo Info(CType t) => t.Struct!.X is { } x && (x.Laid || !x.FromC || !t.Struct.Complete) ? x : Adopt(t);
    private static CType NoRef(CType t) => IsRef(t) ? t.Base! : t;
    private static bool IsDependent(CType t) => t.Kind switch
    {
        TypeKind.TParam or TypeKind.TInst or TypeKind.Dep or TypeKind.Expand => true,
        TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef => IsDependent(t.Base!),
        TypeKind.Array => IsDependent(t.Base!) || t.X != null,
        TypeKind.MemPtr => IsDependent(t.Base!) || IsDependent(t.X!.Class!),
        TypeKind.Func => IsDependent(t.Base!) || Array.Exists(t.Params, IsDependent),
        _ => false,
    };
    private static bool IsDependent(TArg a) => a.Pack != null ? Array.Exists(a.Pack, IsDependent) : a.Pat != null || (a.Ty != null && IsDependent(a.Ty)) || a.T is { Kind: TK.Param };

    private static CType RefTo(CType t, bool rvalue)
    {
        if (IsRef(t)) return rvalue || t.Kind == TypeKind.Ref ? t : RefTo(t.Base!, false);
        if (rvalue) return t.RRefTy ??= new CType(TypeKind.RRef, 8, 8) { Base = t };
        return t.RefTy ??= new CType(TypeKind.Ref, 8, 8) { Base = t };
    }

    private static CType MemPtrTo(CType cls, CType t) => new(TypeKind.MemPtr, 8, 8) { Base = t, X = new CxxType { Class = cls.Unq } };

    private static CType FnType(CType ret, CType[] ps, bool variadic, Quals q = 0, byte r = 0, bool noThrow = false)
    {
        CType t = CType.Function(ret, ps, variadic, false);
        if (q != 0 || r != 0 || noThrow) t.X = new CxxType { FnQ = q, FnRef = r, NoThrow = noThrow };
        return t;
    }

    private static bool SameFnX(CType a, CType b) => (a.X?.FnQ ?? 0) == (b.X?.FnQ ?? 0) && (a.X?.FnRef ?? 0) == (b.X?.FnRef ?? 0);

    /// <summary>The same type, qualifiers included, as C++ sees it.</summary>
    public static bool SameType(CType a, CType b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Kind != b.Kind || a.Q != b.Q || (a.Enum != b.Enum && !SameInProgram(a, b)) || (a.Variant != b.Variant && a.Kind != TypeKind.Ptr)) return false;
        switch (a.Kind)
        {
            case TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef or TypeKind.Expand: return SameType(a.Base!, b.Base!);
            case TypeKind.Complex: return SameType(a.Base!, b.Base!);
            case TypeKind.Vector: return a.Count == b.Count && SameType(a.Base!, b.Base!);
            case TypeKind.Array: return a.Count == b.Count && SameType(a.Base!, b.Base!) && a.VlaCount == b.VlaCount
                && (a.X?.Class == null) == (b.X?.Class == null) && (a.X?.Class == null || SameType(a.X.Class, b.X!.Class!));
            case TypeKind.Struct: return a.Struct == b.Struct || SameInProgram(a, b);
            case TypeKind.Func: return SameSig(a, b) && (a.X?.NoThrow ?? false) == (b.X?.NoThrow ?? false);
            case TypeKind.MemPtr: return SameType(a.X!.Class!, b.X!.Class!) && SameType(a.Base!, b.Base!);
            case TypeKind.TParam: return a.X!.Index == b.X!.Index && a.X.Depth == b.X.Depth;
            case TypeKind.TInst: return TArgs.SameTmpl(a.X!.Tmpl, b.X!.Tmpl) && TArgs.Same(a.X.Args, b.X.Args);
            case TypeKind.Dep: return a.X!.Key == b.X!.Key;
            case TypeKind.Auto: return a.X!.Decltype == b.X!.Decltype;
            default: return a.Bits == b.Bits && a.Variant == b.Variant;
        }
    }

    /// <summary>Function types, without what noexcept adds.</summary>
    private static bool SameSig(CType a, CType b, bool ret = true)
    {
        if (a.Params.Length != b.Params.Length || a.Variadic != b.Variadic || !SameFnX(a, b)) return false;
        if (ret && !SameType(a.Base!, b.Base!)) return false;
        for (int k = 0; k < a.Params.Length; k++) if (!SameType(a.Params[k].Unq, b.Params[k].Unq)) return false;
        return true;
    }

    public static int TypeHash(CType t)
    {
        int h = (int)t.Kind * 31 + (int)t.Q;
        return t.Kind switch
        {
            TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef => h * 31 + TypeHash(t.Base!),
            TypeKind.Array => h * 31 + (int)t.Count + TypeHash(t.Base!),
            TypeKind.Struct => h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Struct!),
            TypeKind.Func => h * 31 + t.Params.Length + TypeHash(t.Base!),
            TypeKind.TParam => h * 31 + t.X!.Index,
            _ => t.Enum != null ? h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Enum) : h,
        };
    }

    /// <summary>As GCC writes it in diagnostics and __PRETTY_FUNCTION__.</summary>
    public static string TypeText(CType t) => Around(t, "");

    private static string QText(Quals q) => ((q & Quals.Const) != 0 ? "const " : "") + ((q & Quals.Volatile) != 0 ? "volatile " : "");

    private static string Around(CType t, string inner)
    {
        string sp = inner.Length > 0 && (char.IsLetterOrDigit(inner[0]) || inner[0] == '_') ? " " : "";
        switch (t.Kind)
        {
            case TypeKind.Ptr or TypeKind.Ref or TypeKind.RRef:
            {
                string mark = t.Kind == TypeKind.Ptr ? "*" : t.Kind == TypeKind.Ref ? "&" : "&&";
                if ((t.Q & Quals.Const) != 0) mark += " const";
                if ((t.Q & Quals.Volatile) != 0) mark += " volatile";
                string x = mark + (inner.Length > 0 && mark.Length > 2 ? " " : "") + inner;
                return t.Base!.Kind is TypeKind.Func or TypeKind.Array ? Around(t.Base, (t.Base.Kind == TypeKind.Array ? " (" : " (") + x + ")") : Around(t.Base, x);
            }
            case TypeKind.MemPtr:
                return Around(t.Base!, (t.Base!.Kind == TypeKind.Func ? " (" : " ") + TypeText(t.X!.Class!) + "::*" + inner + (t.Base.Kind == TypeKind.Func ? ")" : ""));
            case TypeKind.Array: return Around(t.Base!, (inner.Length == 0 ? " " : inner) + "[" + (t.Count < 0 ? "" : t.Count) + "]");
            case TypeKind.Func:
            {
                var s = new StringBuilder(inner).Append('(').AppendJoin(", ", t.Params.Select(TypeText));
                if (t.Variadic) s.Append(t.Params.Length > 0 ? ", ..." : "...");
                s.Append(')');
                if (t.X is { } x) s.Append((x.FnQ & Quals.Const) != 0 ? " const" : "").Append((x.FnQ & Quals.Volatile) != 0 ? " volatile" : "").Append(x.FnRef == 1 ? " &" : x.FnRef == 2 ? " &&" : "").Append(x.NoThrow ? " noexcept" : x.Class != null ? $" noexcept({TypeText(x.Class)})" : "");
                return Around(t.Base!, s.ToString()[..].Insert(0, inner.StartsWith(' ') ? "" : " "));
            }
        }
        string n = t.Kind switch
        {
            _ when t.Enum != null => EnumText(t.Enum),
            TypeKind.Struct => ClassText(t),
            TypeKind.WChar => "wchar_t", TypeKind.Char8 => "char8_t", TypeKind.Char16 => "char16_t", TypeKind.Char32 => "char32_t",
            TypeKind.NullPtr => "std::nullptr_t", TypeKind.Auto => t.X!.Decltype ? "decltype(auto)" : "auto",
            TypeKind.TParam => $"T{t.X!.Depth}_{t.X.Index}", TypeKind.Dep => "<dependent " + t.X!.Key + ">", TypeKind.Expand => TypeText(t.Base!) + "...",
            TypeKind.TInst => TemplateText(t.X!.Tmpl!) + ArgsText(t.X.Args),
            TypeKind.UChar => "unsigned char", TypeKind.SChar => "signed char", TypeKind.UShort => "short unsigned int", TypeKind.Short => "short int",
            TypeKind.UInt => "unsigned int", TypeKind.ULong => "long unsigned int", TypeKind.Long => "long int", TypeKind.LLong => "long long int",
            TypeKind.ULLong => "long long unsigned int", TypeKind.LDouble => "long double", TypeKind.Int128 => "__int128", TypeKind.UInt128 => "__int128 unsigned",
            TypeKind.Overload => "<overloaded function>", TypeKind.Void1 => "<braced list>",
            TypeKind.Complex => TypeText(t.Base!) + " _Complex",
            _ => t.Kind.ToString().ToLowerInvariant(),
        };
        return QText(t.Q) + n + sp + inner;
    }

    private static string ScopeText(Scope? s)
    {
        for (; s != null; s = s.Parent)
        {
            if (s.Kind == ScopeKind.Namespace) return s.Root ? "" : s.Inline ? ScopeText(s.Parent) : ScopeText(s.Parent) + (s.Name.Length == 0 ? "{anonymous}" + LinkKeys.On?.Of(s) : s.Name) + "::";
            if (s.Kind == ScopeKind.Class) return ClassText(s.Cls!) + "::";
        }
        return "";
    }

    private static string EnumText(EnumDef e) => ScopeText(e.Outer) + e.Name + (LinkKeys.On is { } k && (e.Name.StartsWith('<') || e.Outer is { Kind: ScopeKind.Block or ScopeKind.Params }) ? k.Of(e) : "");
    private static string TemplateText(Template t) => ScopeText(t.Scope) + Shared!.Name(t.Name);

    private static string ClassText(CType t)
    {
        if (t.Struct!.X is not { Scope: not null } x) return t.Struct.Name;
        LinkKeys? keys = LinkKeys.On;
        if ((keys != null ? keys.Text(x) : x.Text) is { } known) return known;
        string s = ScopeText(x.Scope.Parent?.Kind == ScopeKind.Template ? x.Scope.Parent.Parent : x.Scope.Parent) + t.Struct.Name + keys?.Of(t, x);
        if (x.Tmpl != null) s += ArgsText(x.Args);
        if (keys != null) keys.Keep(x, s);
        else if (x.Laid && x.Tmpl != null) x.Text = s;
        return s;
    }

    private static string ArgsText(TArg[] a)
    {
        var l = new List<string>();
        void Add(TArg x)
        {
            if (x.Pack != null) { foreach (TArg y in x.Pack) Add(y); return; }
            l.Add(x.Ty != null ? TypeText(x.Ty) : x.T != null ? TemplateText(x.T) : x.Pat != null ? TypeText(x.Pat) : ValueText(x));
        }
        foreach (TArg x in a) Add(x);
        string s = string.Join(", ", l);
        return "<" + s + (s.EndsWith('>') ? " >" : ">");
    }

    /// <summary>The bytes of a constant object, and what it points to: two objects with the same text are the same value.</summary>
    private static string Contents(Var v) => "{" + (v.Data == null ? "" : Convert.ToHexString(v.Data))
        + string.Concat(v.Relocs.Select(r => $",{r.Offset}:{(r.Target != null ? r.Target.Name + (r.Target.IsString ? Contents(r.Target) : "") : r.Fn != null ? PrettyName(r.Fn) : "")}+{r.Addend}")) + "}";

    private static string ValueText(TArg a)
    {
        CType t = a.VTy!;
        if (LinkKeys.On is { } keys) return keys.Of(a);
        if (a.C.Fn != null) return "(& " + PrettyName(a.C.Fn) + ")";
        if (a.C.Base is { } o) return t.Kind == TypeKind.Struct ? TypeText(t) + Contents(o) : "(& " + o.Name + (a.C.I != 0 ? "+" + a.C.I : "") + ")";
        if (t.Enum is { Members.Map: { } m } en)
            foreach (Sym s in m.Values) if (s.Val is { } v && v.I == a.C.I) return EnumText(en) + "::" + Shared!.Name(s.Name);
        return t.Kind switch
        {
            TypeKind.Bool => a.C.I != 0 ? "true" : "false",
            TypeKind.Char => a.C.I is >= 32 and < 127 ? $"'{(char)a.C.I}'" : $"'\\{Convert.ToString((byte)a.C.I, 8)}'",
            TypeKind.UInt => (uint)a.C.I + "", TypeKind.ULong or TypeKind.ULLong => (ulong)a.C.I + "", _ => t.IsFloat ? a.C.F.ToString(System.Globalization.CultureInfo.InvariantCulture) : a.C.I.ToString(),
        };
    }

    [ThreadStatic] private static Support.Interner? _shared;
    /// <summary>The names of the compilation that runs on this thread, for texts of types.</summary>
    private static Support.Interner? Shared => _shared;
}
