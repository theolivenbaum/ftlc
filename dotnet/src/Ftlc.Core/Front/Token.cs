namespace Ftlc.Front;

public enum Tok : byte
{
    Eof, Ident, Num, Char, Str,
    LParen, RParen, LBrace, RBrace, LBracket, RBracket, Semi, Comma, Dot, Arrow, Question, Colon, ColonColon,
    Plus, Minus, Star, Slash, Percent, Amp, Pipe, Caret, Tilde, Bang, Assign, Lt, Gt, Le, Ge, EqEq, Ne, AndAnd, OrOr,
    Shl, Shr, PlusPlus, MinusMinus,
    PlusEq, MinusEq, StarEq, SlashEq, PercentEq, AmpEq, PipeEq, CaretEq, ShlEq, ShrEq,
    Ellipsis, Hash, HashHash, Other, PragmaPack, Placemarker, EmbedData, Spaceship,
    Literal,        // in backticks, its tag included; until the preprocessor expands it
}

[Flags]
public enum TokFlags : byte { None = 0, Space = 1, LineStart = 2, NoExpand = 4, Digraph = 8, Constant = 8, Glued = 16, Universal = 32 | 64 | 128 }

/// <summary>A token: 12 bytes. TokFlags.Constant, of a name: a header gives it a value, which holds if the program does not declare the name. TokFlags.Universal: which of its spellings with \u a name has, for the # operator. The text of a name or literal is in the interner; punctuators are their kind.</summary>
public struct Token
{
    public Tok Kind;
    public TokFlags Flags;
    public int Sym;
    public int Pos;

    public readonly bool LineStart => (Flags & TokFlags.LineStart) != 0;
    public readonly bool Space => (Flags & TokFlags.Space) != 0;
}

/// <summary>Keywords, in interner order: <c>(int)Kw.X</c> is the id of its spelling.</summary>
public enum Kw
{
    Auto, Break, Case, Char, Const, Continue, Default, Do, Double, Else, Enum, Extern, Float, For, Goto, If, Inline,
    Int, Long, Register, Restrict, Return, Short, Signed, Sizeof, Static, Struct, Switch, Typedef, Union, Unsigned,
    Void, Volatile, While, Bool, Bool2, Complex, Alignas, Alignas2, Alignof, Alignof2, Alignof3, Atomic, Generic,
    Noreturn, StaticAssert, StaticAssert2, ThreadLocal, ThreadLocal2, Thread, Typeof, Typeof2, Typeof3, TypeofUnqual,
    True, False, Nullptr, Constexpr, Attribute, Attribute2, Asm, Asm2, Asm3, Int128, Int128T, Extension, Inline2,
    Inline3, Const2, Const3, Volatile2, Volatile3, Signed2, Signed3, Restrict2, Restrict3, AutoType, Label, BitInt,
    Float128, Real, Real2, Imag, Imag2, Complex2, Complex3, Alignof4, TypeofUnqual2, TypeofUnqual3, Count,
    // C++ only: names in C.
    Class = Count, Namespace, Template, Typename, Operator, New, Delete, This, Try, Catch, Throw, Using, Virtual, Explicit,
    Friend, Mutable, Public, Private, Protected, Concept, Requires, Noexcept, Decltype, StaticCast, DynamicCast,
    ReinterpretCast, ConstCast, Typeid, CoAwait, CoYield, CoReturn, Constinit, Consteval, WcharT, Char8T, Char16T, Char32T,
    CxxCount,
}

public static class Keywords
{
    private static readonly string[] Spelling =
    [
        "auto", "break", "case", "char", "const", "continue", "default", "do", "double", "else", "enum", "extern",
        "float", "for", "goto", "if", "inline", "int", "long", "register", "restrict", "return", "short", "signed",
        "sizeof", "static", "struct", "switch", "typedef", "union", "unsigned", "void", "volatile", "while", "_Bool",
        "bool", "_Complex", "_Alignas", "alignas", "_Alignof", "alignof", "__alignof__", "_Atomic", "_Generic",
        "_Noreturn", "_Static_assert", "static_assert", "_Thread_local", "thread_local", "__thread", "typeof",
        "__typeof__", "__typeof", "typeof_unqual", "true", "false", "nullptr", "constexpr", "__attribute__",
        "__attribute", "asm", "__asm__", "__asm", "__int128", "__int128_t", "__extension__", "__inline", "__inline__",
        "__const", "__const__", "__volatile__", "__volatile", "__signed__", "__signed", "__restrict", "__restrict__",
        "__auto_type", "__label__", "_BitInt", "__float128", "__real__", "__real", "__imag__", "__imag", "__complex__", "__complex",
        "__alignof", "__typeof_unqual__", "__typeof_unqual",
        "class", "namespace", "template", "typename", "operator", "new", "delete", "this", "try", "catch", "throw", "using",
        "virtual", "explicit", "friend", "mutable", "public", "private", "protected", "concept", "requires", "noexcept",
        "decltype", "static_cast", "dynamic_cast", "reinterpret_cast", "const_cast", "typeid", "co_await", "co_yield",
        "co_return", "constinit", "consteval", "wchar_t", "char8_t", "char16_t", "char32_t",
    ];

    public static void Register(Support.Interner names)
    {
        if (Spelling.Length != (int)Kw.CxxCount) throw new InvalidOperationException("keyword table");
        for (int k = 0; k < Spelling.Length; k++)
            if (names.Intern(Spelling[k]) != k) throw new InvalidOperationException("keyword listed twice");
    }

    /// <summary>One spelling for GNU's variants of a keyword.</summary>
    public static Kw Canonical(int sym) => (Kw)sym switch
    {
        Kw.Bool2 => Kw.Bool, Kw.Alignas2 => Kw.Alignas, Kw.Alignof2 or Kw.Alignof3 or Kw.Alignof4 => Kw.Alignof,
        Kw.Real2 => Kw.Real, Kw.Imag2 => Kw.Imag, Kw.Complex2 or Kw.Complex3 => Kw.Complex, Kw.TypeofUnqual2 or Kw.TypeofUnqual3 => Kw.TypeofUnqual,
        Kw.StaticAssert2 => Kw.StaticAssert, Kw.ThreadLocal2 or Kw.Thread => Kw.ThreadLocal,
        Kw.Typeof2 or Kw.Typeof3 => Kw.Typeof, Kw.Attribute2 => Kw.Attribute, Kw.Asm2 or Kw.Asm3 => Kw.Asm,
        Kw.Int128T => Kw.Int128, Kw.Inline2 or Kw.Inline3 => Kw.Inline, Kw.Const2 or Kw.Const3 => Kw.Const,
        Kw.Volatile2 or Kw.Volatile3 => Kw.Volatile, Kw.Signed2 or Kw.Signed3 => Kw.Signed,
        Kw.Restrict2 or Kw.Restrict3 => Kw.Restrict, var k => k,
    };
}
