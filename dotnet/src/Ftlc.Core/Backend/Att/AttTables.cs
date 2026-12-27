using System.Globalization;
using Ftlc.Support;

namespace Ftlc.Backend;

internal readonly record struct ExtOp(byte[] Opcode, int Prefix, int Ext, int Flags);
internal readonly record struct RegOp(byte[] Opcode, int Prefix);
internal readonly record struct X87Op(int Opcode, int Ext, char Form);
internal readonly record struct VecOp(int Pp, int Map, int Opcode, int Store, int Flags)
{
    public const int Imm = 1, W = 2, Stores = 4, Gpr = 8, VexW = 16;
}
internal readonly record struct EvexOp(char Form, int Map, int Pp, int Opcode, int Ext, bool W, int Tuple, int Bc, bool K, int Vex);
internal readonly record struct BmiOp(int Pp, int Map, int Opcode, int Form);

/// <summary>The instructions with a regular encoding, from the table built into the assembly.</summary>
internal static class AttTables
{
    public static readonly Dictionary<string, byte[]> Fixed = [];
    public static readonly Dictionary<string, ExtOp> Ext = [];
    public static readonly Dictionary<string, RegOp> Reg = [];
    public static readonly Dictionary<string, X87Op> X87 = [];
    public static readonly Dictionary<string, VecOp> Vec = [], Vex = [];
    public static readonly Dictionary<string, EvexOp[]> Evex = [];
    public static readonly Dictionary<string, (int Opcode, int Ext)> Shift = [], Arith = [];
    public static readonly Dictionary<string, BmiOp> Bmi = [];
    public static readonly Dictionary<string, (int Prefix, int Opcode)> Store = [], Load = [];

    static AttTables()
    {
        foreach (string line in Resource.Lines("att-x64"))
        {
            string[] f = line.Split(' ');
            string n = f[1];
            int I(int k) => int.Parse(f[k], CultureInfo.InvariantCulture);
            switch (f[0])
            {
                case "fixed": Fixed.Add(n, Convert.FromHexString(f[2])); break;
                case "ext": Ext.Add(n, new(Convert.FromHexString(f[2]), I(3), I(4), I(5))); break;
                case "reg": Reg.Add(n, new(Convert.FromHexString(f[2]), I(3))); break;
                case "x87": X87.Add(n, new(I(2), I(3), f[4][0])); break;
                case "vec": Vec.Add(n, new(I(2), I(3), I(4), I(5), I(6))); break;
                case "vex": Vex.Add(n, new(I(2), I(3), I(4), I(5), I(6))); break;
                case "evex":
                    Evex[n] = [.. Evex.GetValueOrDefault(n, []), new(f[2][0], I(3), I(4), I(5), I(6), I(7) != 0, I(8), I(9), I(10) != 0, I(11))];
                    break;
                case "shift": Shift.Add(n, (I(2), I(3))); break;
                case "arith": Arith.Add(n, (I(2), I(3))); break;
                case "bmi": Bmi.Add(n, new(I(2), I(3), I(4), I(5))); break;
                case "store": Store.Add(n, (I(2), I(3))); break;
                case "load": Load.Add(n, (I(2), I(3))); break;
            }
        }
    }

    public static int Condition(ReadOnlySpan<char> s) => s switch
    {
        "o" => 0, "no" => 1, "b" or "c" or "nae" => 2, "nb" or "nc" or "ae" => 3, "e" or "z" => 4, "ne" or "nz" => 5, "be" or "na" => 6,
        "nbe" or "a" => 7, "s" => 8, "ns" => 9, "p" or "pe" => 10, "np" or "po" => 11, "l" or "nge" => 12, "nl" or "ge" => 13,
        "le" or "ng" => 14, "nle" or "g" => 15, _ => -1,
    };
}
