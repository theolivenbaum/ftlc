using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Ftlc.Front;

/// <summary>The x87 80-bit format: a 64-bit significand with its explicit top bit, and sign and exponent.</summary>
public readonly record struct Ld80(ulong M, ushort Se)
{
    public static Ld80 FromDouble(double d)
    {
        long b = BitConverter.DoubleToInt64Bits(d);
        int e = (int)(b >> 52 & 0x7FF), sign = b < 0 ? 0x8000 : 0;
        ulong f = (ulong)b & 0xFFFFFFFFFFFFF;
        if (e == 0x7FF) return new Ld80(1UL << 63 | f << 11, (ushort)(sign | 0x7FFF));
        if (e == 0)
        {
            if (f == 0) return new Ld80(0, (ushort)sign);
            int z = BitOperations.LeadingZeroCount(f);
            return new Ld80(f << z, (ushort)(sign | (16383 - 1022 - (z - 11))));
        }
        return new Ld80(1UL << 63 | f << 11, (ushort)(sign | (e - 1023 + 16383)));
    }

    public Ld80 Negate() => new(M, (ushort)(Se ^ 0x8000));

    public void Write(Span<byte> to)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(to, M);
        BinaryPrimitives.WriteUInt64LittleEndian(to[8..], Se);
    }
}

/// <param name="Real">Of a floating constant: its type; <paramref name="Value"/> is its value.</param>
/// <param name="Bits">With the suffix wb: the least width of the _BitInt, as unsigned.</param>
public readonly record struct Number(UInt128 Int, CType? Real, Const Value, bool Imaginary, bool Unsigned, int Longs, bool Decimal, bool BitInt = false);

public static class Literals
{
    /// <summary>A pp-number's value, or null when it is not a valid constant.</summary>
    public static Number? ParseNumber(ReadOnlySpan<byte> s)
    {
        Span<byte> buf = s.Length <= 128 ? stackalloc byte[s.Length] : new byte[s.Length];
        int n = 0;
        foreach (byte b in s) if (b != '\'') buf[n++] = b;
        ReadOnlySpan<byte> t = buf[..n];
        bool hex = t.Length > 2 && t[0] == '0' && (t[1] | 0x20) == 'x', bin = t.Length > 2 && t[0] == '0' && (t[1] | 0x20) == 'b';
        bool isFloat = hex ? t.IndexOfAny((byte)'p', (byte)'P', (byte)'.') >= 0
            : !bin && t.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0;
        return isFloat ? ParseFloat(t, hex) : ParseInt(t, hex, bin);
    }

    private static Number? ParseInt(ReadOnlySpan<byte> t, bool hex, bool bin)
    {
        uint radix = hex ? 16u : bin ? 2u : t[0] == '0' ? 8u : 10u;
        int i = hex || bin ? 2 : 0, start = i;
        UInt128 v = 0;
        for (; i < t.Length; i++)
        {
            int d = Digit(t[i]);
            if (d < 0 || d >= radix) break;
            if (v > (UInt128.MaxValue - (uint)d) / radix) return null;
            v = v * radix + (uint)d;
        }
        if (i == start) return null;
        bool u = false, imag = false, wb = false;
        int longs = 0;
        ReadOnlySpan<byte> suf = t[i..];
        while (suf.Length > 0)
        {
            if ((suf[0] | 0x20) == 'u' && !u) { u = true; suf = suf[1..]; }
            else if (longs == 0 && (suf.StartsWith("ll"u8) || suf.StartsWith("LL"u8))) { longs = 2; suf = suf[2..]; }
            else if (longs == 0 && (suf[0] | 0x20) == 'l') { longs = 1; suf = suf[1..]; }
            else if (!wb && longs == 0 && (suf.StartsWith("wb"u8) || suf.StartsWith("WB"u8))) { wb = true; suf = suf[2..]; }
            else if (!imag && (suf[0] | 0x20) is 'i' or 'j') { imag = true; suf = suf[1..]; }
            else return null;
        }
        return new Number(v, null, default, imag, u, longs, radix == 10, wb);
    }

    private static int Digit(byte b) => b switch
    {
        >= (byte)'0' and <= (byte)'9' => b - '0',
        >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
        _ => -1,
    };

    private static Number? ParseFloat(ReadOnlySpan<byte> t, bool hex)
    {
        int i = hex ? 2 : 0, first = i, last;
        int scale = 0, digits = 0;
        bool dot = false;
        for (; i < t.Length; i++)
        {
            if (t[i] == '.' && !dot) { dot = true; continue; }
            int d = Digit(t[i]);
            if (d < 0 || (!hex && d > 9)) break;
            digits++;
            if (dot) scale--;
        }
        if (digits == 0) return null;
        last = i;
        int exp = 0;
        if (i < t.Length && (t[i] | 0x20) == (hex ? 'p' : 'e'))
        {
            int j = ++i;
            if (j < t.Length && t[j] is (byte)'+' or (byte)'-') j++;
            int from = j;
            while (j < t.Length && t[j] is >= (byte)'0' and <= (byte)'9') j++;
            if (j == from) return null;
            if (!int.TryParse(t[i..j], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exp))
                exp = t[i] == '-' ? -100000 : 100000;
            i = j;
        }
        else if (hex) return null;
        int end = i;
        ReadOnlySpan<byte> suf = t[i..], mantissa = t[first..last];
        bool imag = false;
        if (suf.Length > 0 && (suf[0] | 0x20) is 'i' or 'j') { imag = true; suf = suf[1..]; }
        else if (suf.Length > 0 && (suf[^1] | 0x20) is 'i' or 'j') { imag = true; suf = suf[..^1]; }
        if (Suffix(suf) is not { } ty) return null;
        exp = Math.Clamp(exp, -100000, 100000);
        if (!hex && ty.Size <= 8 && !ty.IsHalf || ty is { Kind: TypeKind.LDouble, IsX87: false })
        {
            if (hex) return Exact(CType.Double, mantissa);
            ReadOnlySpan<byte> text = t[..end];
            double f = ty.Kind == TypeKind.Float ? float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
                : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            return new Number(0, ty, new Const { F = f }, imag, false, 0, true);
        }
        return Exact(ty, mantissa);

        Number Exact(CType to, ReadOnlySpan<byte> mantissa)
        {
            BigInteger m = 0, den = 1;
            foreach (byte b in mantissa) if (b != '.') m = m * (hex ? 16 : 10) + Digit(b);
            BigInteger num = m;
            if (hex)
            {
                int e2 = Exponent(exp + 4L * scale, m.GetBitLength(), 17000);
                if (e2 >= 0) num <<= e2; else den <<= -e2;
            }
            else
            {
                int e10 = Exponent((long)exp + scale, (long)(m.GetBitLength() * 0.30103), 5200);
                if (e10 >= 0) num *= BigInteger.Pow(10, e10); else den = BigInteger.Pow(10, -e10);
            }
            return new Number(0, ty, FloatFormat.Encode(to, false, num, den), imag, false, 0, !hex);
        }
    }

    private static CType? Suffix(ReadOnlySpan<byte> s)
    {
        if (s.Length == 0) return CType.Double;
        if (s.Length == 1) return (s[0] | 0x20) switch { 'f' => CType.Float, 'l' => CType.LDouble, 'q' => CType.Float128, 'd' => CType.Double, 'w' => CType.LDouble, _ => null };
        if (s.SequenceEqual("bf16"u8) || s.SequenceEqual("BF16"u8)) return CType.BFloat16;
        if ((s[0] | 0x20) != 'f') return null;
        return Encoding.ASCII.GetString(s[1..]) switch
        {
            "16" => CType.Float16, "32" => CType.Float32, "64" => CType.Float64, "128" => CType.Float128, "32x" => CType.Float32x, "64x" => CType.Float64x, _ => null,
        };
    }

    /// <summary>The exponent, limited only where the value is far outside every format: one with 20,000 digits can be
    /// near 1 with an exponent of -20,000.</summary>
    private static int Exponent(long e, long size, int far) => (int)Math.Clamp(e, -size - far, Math.Max(far - size, 0));

    /// <summary>num/den to <paramref name="bits"/> bits, ties to even: m * 2^(e - bits + 1), where e is at least the
    /// format's least exponent (a denormal has fewer bits).</summary>
    public static (BigInteger M, int E) RoundTo(BigInteger num, BigInteger den, int bits, int minBit)
    {
        if (num.IsZero) return (0, 0);
        int e = (int)(num.GetBitLength() - den.GetBitLength());
        // 2^e <= num/den < 2^(e+1)
        if (e >= 0 ? num < den << e : num << -e < den) e--;
        int lsb = Math.Max(e - bits + 1, minBit);
        if (lsb >= 0) den <<= lsb; else num <<= -lsb;
        BigInteger q = BigInteger.DivRem(num, den, out BigInteger rem);
        int cmp = (rem * 2).CompareTo(den);
        if (cmp > 0 || (cmp == 0 && !q.IsEven)) q++;
        if (q.GetBitLength() > bits) { q >>= 1; lsb++; }
        return (q, lsb + bits - 1);
    }

    /// <summary>The value of a character constant, prefix and quotes included. Several characters make GCC's value.</summary>
    public static int CharValue(ReadOnlySpan<byte> s, out char prefix)
    {
        prefix = s[0] == '\'' ? '\0' : s[0] == 'u' && s[1] == '8' ? '8' : (char)s[0];
        ReadOnlySpan<byte> t = s[(s.IndexOf((byte)'\'') + 1)..];
        if (t.Length > 0 && t[^1] == '\'') t = t[..^1];
        int v = 0, count = 0;
        while (t.Length > 0)
        {
            uint c;
            if (t[0] == '\\') c = Escape(ref t, out _);
            else if (prefix is 'L' or 'u' or 'U') c = Utf8(ref t);
            else { c = t[0]; t = t[1..]; }
            v = prefix is 'L' or 'u' or 'U' ? (int)c : v << 8 | (byte)c;
            count++;
        }
        // One character has the sign of char.
        return count == 1 && prefix == '\0' && Target.Current.CharSigned ? (sbyte)v : v;
    }

    private static uint Utf8(ref ReadOnlySpan<byte> t)
    {
        Rune.DecodeFromUtf8(t, out Rune r, out int n);
        t = t[n..];
        return (uint)r.Value;
    }

    internal static uint Escape(ref ReadOnlySpan<byte> t, out bool codePoint)
    {
        codePoint = false;
        byte c = t.Length > 1 ? t[1] : (byte)'\\';
        t = t[Math.Min(2, t.Length)..];
        switch (c)
        {
            case (byte)'n': return 10;
            case (byte)'t': return 9;
            case (byte)'r': return 13;
            case (byte)'a': return 7;
            case (byte)'b': return 8;
            case (byte)'f': return 12;
            case (byte)'v': return 11;
            case (byte)'e' or (byte)'E': return 27;
            case (byte)'x':
            {
                uint v = 0;
                if (Delimited(ref t, 16, ref v)) return v;
                while (t.Length > 0 && Digit(t[0]) >= 0) { v = v << 4 | (uint)Digit(t[0]); t = t[1..]; }
                return v;
            }
            case (byte)'u' or (byte)'U':
            {
                uint v = 0;
                codePoint = true;
                if (c == 'u' && Delimited(ref t, 16, ref v)) return v;
                for (int k = c == 'u' ? 4 : 8; k > 0 && t.Length > 0 && Digit(t[0]) >= 0; k--) { v = v << 4 | (uint)Digit(t[0]); t = t[1..]; }
                return v;
            }
            case (byte)'o':
            {
                uint v = 0;
                return Delimited(ref t, 8, ref v) ? v : c;
            }
            case >= (byte)'0' and <= (byte)'7':
            {
                uint v = (uint)(c - '0');
                for (int k = 0; k < 2 && t.Length > 0 && t[0] is >= (byte)'0' and <= (byte)'7'; k++) { v = v << 3 | (uint)(t[0] - '0'); t = t[1..]; }
                return v;
            }
            default: return c;
        }
    }

    /// <summary>{digits}: the value and the rest of the text.</summary>
    private static bool Delimited(ref ReadOnlySpan<byte> t, uint radix, ref uint v)
    {
        if (t.Length < 3 || t[0] != '{') return false;
        int e = 1;
        for (; e < t.Length && Digit(t[e]) is >= 0 and var d && d < radix; e++) v = v * radix + (uint)d;
        if (e == 1 || e >= t.Length || t[e] != '}') { v = 0; return false; }
        t = t[(e + 1)..];
        return true;
    }

    public static char StringPrefix(ReadOnlySpan<byte> s) => s[0] == '"' ? '\0' : s[0] == 'u' && s[1] == '8' ? '8' : s[0] == 'R' ? '\0' : (char)s[0];

    /// <summary>Appends one string literal's units, each of <paramref name="width"/> bytes, without a terminator.</summary>
    public static void DecodeString(ReadOnlySpan<byte> s, int width, List<byte> o)
    {
        ReadOnlySpan<byte> t = s[(s.IndexOf((byte)'"') + 1)..];
        if (t.Length > 0 && t[^1] == '"') t = t[..^1];
        bool raw = Lexer.RawText(s, out ReadOnlySpan<byte> inside);
        if (raw) t = inside;
        Span<byte> u8 = stackalloc byte[4];
        while (t.Length > 0)
        {
            bool code = false;
            uint c;
            if (t[0] == '\\' && !raw) c = Escape(ref t, out code);
            else if (width > 1) { c = Utf8(ref t); code = true; }
            else { o.Add(t[0]); t = t[1..]; continue; }
            if (width == 1)
            {
                if (!code || !Rune.IsValid(c)) { o.Add((byte)c); continue; }
                int n = new Rune(c).EncodeToUtf8(u8);
                foreach (byte b in u8[..n]) o.Add(b);
            }
            else if (width == 2)
            {
                if (c > 0xFFFF) { uint x = c - 0x10000; Unit(0xD800 | x >> 10); Unit(0xDC00 | x & 0x3FF); }
                else Unit(c);
            }
            else { Unit(c); Unit(c >> 16); }
        }
        void Unit(uint v) { o.Add((byte)v); o.Add((byte)(v >> 8)); }
    }
}
