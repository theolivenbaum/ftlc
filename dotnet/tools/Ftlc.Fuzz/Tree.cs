using System.Text;

namespace Ftlc.Fuzz;

public enum NodeKind { Fixed, Statement, Int, Float }

/// <summary>A piece of a C program that can be written out, and made smaller: a statement can go, an expression can become
/// a constant or one of its own operands.</summary>
public sealed class Node(NodeKind kind, params object[] parts)
{
    public readonly NodeKind Kind = kind;
    public object[] Parts = parts;          // strings and nodes
    /// <summary>The values an integer expression can have; a replacement must stay within them.</summary>
    public Int128 Lo, Hi;
    public CTy Ty;

    public static implicit operator Node(string s) => new(NodeKind.Fixed, s);

    public void Write(StringBuilder o)
    {
        foreach (object p in Parts) if (p is Node n) n.Write(o); else o.Append((string)p);
    }

    public override string ToString() { var o = new StringBuilder(); Write(o); return o.ToString(); }

    public IEnumerable<Node> All()
    {
        yield return this;
        foreach (object p in Parts) if (p is Node n) foreach (Node k in n.All()) yield return k;
    }

    /// <summary>Smaller things that could stand here.</summary>
    public IEnumerable<object[]> Smaller()
    {
        if (Parts.Length == 0) yield break;
        switch (Kind)
        {
            case NodeKind.Statement:
                yield return [];
                // A loop or an if: only its body.
                foreach (object p in Parts) if (p is Node { Kind: NodeKind.Statement, Parts.Length: > 0 } n) yield return [n];
                break;
            case NodeKind.Int:
            {
                if (Parts.Length == 1 && Parts[0] is string) yield break;
                Int128 v = Lo <= 0 && Hi >= 0 ? 0 : Lo > 0 ? Lo : Hi;
                yield return [CTypes.Literal(Ty, v)];
                if (Lo <= 1 && Hi >= 1) yield return [CTypes.Literal(Ty, 1)];
                foreach (object p in Parts)
                    if (p is Node { Kind: NodeKind.Int } n && n.Lo >= Lo && n.Hi <= Hi) yield return n.Ty == Ty ? [n] : [$"({CTypes.Name(Ty)})(", n, ")"];
                break;
            }
            case NodeKind.Float:
                if (Parts.Length == 1 && Parts[0] is string) yield break;
                yield return ["1.0"];
                foreach (object p in Parts) if (p is Node { Kind: NodeKind.Float } n) yield return n.Ty == Ty ? [n] : [$"({CTypes.Name(Ty)})(", n, ")"];
                break;
        }
    }
}

public enum CTy : byte { I8, U8, I16, U16, I32, U32, I64, U64, Bool, I128, U128, F32, F64, LD }

public static class CTypes
{
    public static readonly CTy[] Ints = [CTy.I8, CTy.U8, CTy.I16, CTy.U16, CTy.I32, CTy.U32, CTy.I64, CTy.U64];

    public static string Name(CTy t) => t switch
    {
        CTy.I8 => "i8", CTy.U8 => "u8", CTy.I16 => "i16", CTy.U16 => "u16", CTy.I32 => "i32", CTy.U32 => "u32", CTy.I64 => "i64", CTy.U64 => "u64",
        CTy.Bool => "_Bool", CTy.I128 => "i128", CTy.U128 => "u128", CTy.F32 => "float", CTy.F64 => "double", _ => "long double",
    };

    public static int Bits(CTy t) => t switch
    {
        CTy.Bool => 1, CTy.I8 or CTy.U8 => 8, CTy.I16 or CTy.U16 => 16, CTy.I32 or CTy.U32 or CTy.F32 => 32, CTy.I64 or CTy.U64 or CTy.F64 => 64, _ => 128,
    };

    public static bool Signed(CTy t) => t is CTy.I8 or CTy.I16 or CTy.I32 or CTy.I64 or CTy.I128;
    public static bool IsFloat(CTy t) => t >= CTy.F32;
    public static CTy Unsigned(CTy t) => t switch { CTy.I8 => CTy.U8, CTy.I16 => CTy.U16, CTy.I32 => CTy.U32, CTy.I64 => CTy.U64, CTy.I128 => CTy.U128, _ => t };

    // For 128-bit types the range is only what Int128 can say; their arithmetic always goes through unsigned.
    public static Int128 Min(CTy t) => !Signed(t) ? 0 : t == CTy.I128 ? Int128.MinValue : -(Int128.One << (Bits(t) - 1));
    public static Int128 Max(CTy t) => t is CTy.I128 or CTy.U128 ? Int128.MaxValue : (Int128.One << (Signed(t) ? Bits(t) - 1 : Bits(t))) - 1;

    /// <summary>The type an operand is computed in.</summary>
    public static CTy Promoted(CTy t) => Bits(t) < 32 ? CTy.I32 : t;

    public static CTy Common(CTy a, CTy b)
    {
        (a, b) = (Promoted(a), Promoted(b));
        if (Bits(a) != Bits(b)) return Bits(a) > Bits(b) ? a : b;
        return Signed(a) ? b : a;
    }

    public static string Literal(CTy t, Int128 v)
    {
        string s = v == long.MinValue ? "(-9223372036854775807ll - 1)" : v == int.MinValue ? "(-2147483647 - 1)"
            : v > ulong.MaxValue || v < long.MinValue ? $"((u128)({(ulong)((UInt128)v >> 64)}ull) << 64 | {(ulong)(UInt128)v}ull)"
            : v > long.MaxValue ? $"{v}ull" : v > int.MaxValue || v < int.MinValue ? $"{v}ll" : v.ToString();
        if (v < 0 && s[0] == '-') s = $"({s})";
        return t switch
        {
            CTy.I32 when v >= int.MinValue && v <= int.MaxValue => s,
            CTy.U32 when v >= 0 => $"{v}u", CTy.I64 when v > int.MinValue && v <= int.MaxValue => v < 0 ? $"({v}l)" : $"{v}l",
            CTy.U64 when v >= 0 && v <= ulong.MaxValue => $"{v}ul", CTy.I64 or CTy.U64 when s[0] != '(' || v < 0 && v > long.MinValue => s,
            _ => $"({Name(t)}){s}",
        };
    }
}
