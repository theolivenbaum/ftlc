namespace Ftlc.Support;

/// <summary>What -fsanitize=undefined checks.</summary>
[Flags]
public enum Checks : uint
{
    None = 0, SignedOverflow = 1, ShiftBase = 2, ShiftExponent = 4, DivZero = 8, Null = 16, Bounds = 32, VlaBound = 64, Return = 128,
    Unreachable = 256, Bool = 512, Builtin = 1024, FloatCast = 2048, PointerOverflow = 4096, Nonnull = 8192, ReturnsNonnull = 16384,
    Enum = 32768, Alignment = 65536,
    Undefined = SignedOverflow | ShiftBase | ShiftExponent | DivZero | Null | Bounds | VlaBound | Return | Unreachable | Bool | Builtin
        | PointerOverflow | Nonnull | ReturnsNonnull | Enum | Alignment,
}

/// <summary>The checks a program gets, those that end it, and whether they do so by a trap and without words.</summary>
public readonly record struct CheckOptions(Checks On, Checks Abort, bool Trap);
