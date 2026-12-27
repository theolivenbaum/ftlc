using System.Globalization;
using System.Numerics;
using System.Text;

namespace Ftlc.Plugins;

public enum NumberError : byte { None, Syntax, LeadingZero, Fraction, Exponent, SignedRadix, RadixDigits }

/// <summary>Numbers as the data formats write them. <see cref="Over"/>: an integer of more than 64 bits.</summary>
public readonly record struct NumberText(int Length, bool Negative, ulong Magnitude, bool IsFloat, bool Over, NumberError Error)
{
    [Flags]
    public enum Rules : byte { None, Plus = 1, LeadingZeros = 2, Underscores = 4, Radix = 8, InfNan = 16 }

    /// <summary>Reads as much as is a number.</summary>
    public static NumberText Scan(ReadOnlySpan<byte> s, Rules rules)
    {
        int i = 0;
        bool negative = false, isFloat = false, over = false;
        ulong n = 0;
        var error = NumberError.None;
        if (s.Length > 0 && (s[0] == '-' || (s[0] == '+' && rules.HasFlag(Rules.Plus)))) negative = s[i++] == '-';
        ReadOnlySpan<byte> r = s[i..];
        if (rules.HasFlag(Rules.InfNan) && (r.StartsWith("inf"u8) || r.StartsWith("nan"u8))) (isFloat, i) = (true, i + 3);
        else if (rules.HasFlag(Rules.Radix) && r.Length > 2 && r[0] == '0' && r[1] is (byte)'x' or (byte)'o' or (byte)'b')
        {
            if (i > 0) error = NumberError.SignedRadix;
            else
            {
                i = 2;
                if (!Digits(s, ref i, r[1] == 'x' ? 16 : r[1] == 'o' ? 8 : 2, rules, ref n, ref over)) error = NumberError.RadixDigits;
            }
        }
        else
        {
            int start = i;
            ulong skip = 0;
            bool any = false;
            if (!Digits(s, ref i, 10, rules, ref n, ref over)) error = NumberError.Syntax;
            else if (!rules.HasFlag(Rules.LeadingZeros) && s[start] == '0' && i - start > 1) error = NumberError.LeadingZero;
            else
            {
                if (i < s.Length && s[i] == '.')
                {
                    i++;
                    isFloat = true;
                    if (!Digits(s, ref i, 10, rules, ref skip, ref any)) error = NumberError.Fraction;
                }
                if (error == NumberError.None && i < s.Length && (s[i] | 0x20) == 'e')
                {
                    i++;
                    if (i < s.Length && s[i] is (byte)'+' or (byte)'-') i++;
                    isFloat = true;
                    if (!Digits(s, ref i, 10, rules, ref skip, ref any)) error = NumberError.Exponent;
                }
            }
        }
        return new NumberText(i, negative, n, isFloat, over, error);
    }

    private static int Digit(byte c, int radix)
    {
        int v = char.IsAsciiHexDigit((char)c) ? Convert.ToInt32(((char)c).ToString(), 16) : 99;
        return v < radix ? v : -1;
    }

    private static bool Digits(ReadOnlySpan<byte> s, ref int i, int radix, Rules rules, ref ulong n, ref bool over)
    {
        int start = i;
        while (true)
        {
            for (int d; i < s.Length && (d = Digit(s[i], radix)) >= 0; i++)
            {
                if (n > (ulong.MaxValue - (ulong)d) / (ulong)radix) over = true;
                else n = n * (ulong)radix + (ulong)d;
            }
            if (i == s.Length || s[i] != '_' || !rules.HasFlag(Rules.Underscores)) return i > start;
            if (i == start || i + 1 == s.Length || Digit(s[i + 1], radix) < 0) return false;
            i++;
        }
    }

    /// <summary>The value of a floating number's text; false: too large, or too small to be anything but 0.</summary>
    internal static bool Value<T>(ReadOnlySpan<byte> text, out T v) where T : struct, IBinaryFloatingPointIeee754<T>
    {
        string t = Encoding.ASCII.GetString(text).Replace("_", "").TrimStart('+');
        v = t.TrimStart('-') switch
        {
            "inf" => t[0] == '-' ? T.NegativeInfinity : T.PositiveInfinity,
            "nan" => T.NaN,
            _ => T.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture),
        };
        if (t.Contains('n')) return true;
        if (T.IsInfinity(v)) return false;
        return !T.IsZero(v) || t.Split('e', 'E')[0].AsSpan().IndexOfAnyInRange('1', '9') < 0;
    }
}
