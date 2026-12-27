using System.Buffers;
using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Data;

/// <summary>.json files (plugins/data/json.cpp).</summary>
public sealed class Json : Plugin
{
    public override string Name => "json";
    public override IReadOnlyList<string> Loaders => [".json"];
    public override Node Load(PluginFile f) => new Reader(f.Bytes).Document();

    private sealed class Reader(byte[] b)
    {
        private static readonly SearchValues<byte> Ends = SearchValues.Create([(byte)'"', (byte)'\\', .. Enumerable.Range(0, 32).Select(c => (byte)c)]);
        private int _p = b.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;

        private int C => _p < b.Length ? b[_p] : -1;
        private void Space() { while (C is ' ' or '\n' or '\t' or '\r') _p++; }

        private PluginError Unexpected(string what) => new(_p, C switch
        {
            -1 => $"unexpected end of file, expected {what}",
            '\'' => "single-quoted strings are not JSON; use \"...\"",
            '/' => "comments are not JSON",
            < 0x20 or >= 0x7f => $"unexpected byte 0x{C:X2}, expected {what}",
            _ => $"unexpected character '{(char)C}', expected {what}",
        });

        public Node Document()
        {
            Node n = Value(0);
            Space();
            return _p < b.Length ? throw new PluginError(_p, "unexpected text after the JSON value") : n;
        }

        private Node Value(int depth)
        {
            Space();
            if (depth > 256) throw new PluginError(_p, "nesting deeper than 256");
            int at = _p;
            switch (C)
            {
                case '{' or '[': return Group(C == '{', depth);
                case '"':
                    ReadOnlyMemory<byte> s = String(out int bad);
                    return new Node(NodeKind.Str, at, _p - at) { Text = s, Bad = bad };
                case '-' or (>= '0' and <= '9'): return Digits();
            }
            if (Word("true")) return new Node(NodeKind.Bool, at, 4) { Bits = 1 };
            if (Word("false")) return new Node(NodeKind.Bool, at, 5);
            if (Word("null")) return new Node(NodeKind.Null, at, 4);
            throw Word("NaN") || Word("Infinity") || Word("nan") || Word("inf") ? new PluginError(at, "NaN and Infinity are not JSON") : Unexpected("a value");
        }

        private bool Word(string w)
        {
            if (!b.AsSpan(_p).StartsWith(Encoding.ASCII.GetBytes(w))) return false;
            int q = _p + w.Length;
            if (q < b.Length && (char.IsAsciiLetterOrDigit((char)b[q]) || b[q] == '_')) return false;
            _p = q;
            return true;
        }

        private Node Group(bool obj, int depth)
        {
            var n = new Node(obj ? NodeKind.Obj : NodeKind.Arr, _p++);
            char end = obj ? '}' : ']';
            while (true)
            {
                Space();
                if (n.Items.Count == 0 && C == end) break;
                int keyAt = _p;
                ReadOnlyMemory<byte> key = default;
                if (obj)
                {
                    if (C != '"') throw Unexpected(n.Items.Count == 0 ? "a key string or '}'" : "a key string");
                    key = String(out int bad);
                    if (bad >= 0) throw new PluginError(bad, "invalid UTF-8 in a key");
                    Space();
                    if (C != ':') throw Unexpected("':'");
                    _p++;
                }
                Node v = Value(depth + 1);
                (v.Key, v.KeyPos) = (key, keyAt);
                n.Items.Add(v);
                Space();
                if (C == end) break;
                if (C != ',') throw Unexpected(obj ? "',' or '}'" : "',' or ']'");
                int comma = _p++;
                Space();
                if (C == end) throw new PluginError(comma, "a trailing comma is not JSON");
            }
            n.Len = ++_p - n.Pos;
            return n;
        }

        private Node Digits()
        {
            int at = _p;
            NumberText n = NumberText.Scan(b.AsSpan(at), NumberText.Rules.None);
            _p += n.Length;
            string? error = n.Error switch
            {
                NumberError.None => char.IsAsciiLetter((char)Math.Max(C, 0)) || C == '.' ? "invalid number" : null,
                NumberError.LeadingZero => "leading zeros are not allowed in JSON numbers",
                NumberError.Fraction => "invalid number (digits expected after '.')",
                NumberError.Exponent => "invalid number (exponent digits expected)",
                _ => "invalid number",
            };
            if (error != null) throw new PluginError(at, error);
            if (n.IsFloat || (n.Negative && n.Magnitude == 0)) return new Node(NodeKind.Float, at, n.Length) { Text = b.AsMemory(at, n.Length) };
            if (n.Over || (n.Negative && n.Magnitude > 1UL << 63)) throw new PluginError(at, "integer out of the 64-bit range");
            return new Node(!n.Negative && n.Magnitude > long.MaxValue ? NodeKind.UInt : NodeKind.Int, at, n.Length) { Bits = n.Negative ? 0 - n.Magnitude : n.Magnitude };
        }

        private int Hex4(int at)
        {
            int v = 0;
            for (int k = 0; k < 4; k++)
            {
                if (at + k >= b.Length || !char.IsAsciiHexDigit((char)b[at + k])) throw new PluginError(at + k, "invalid \\u escape (4 hex digits expected)");
                v = v * 16 + Convert.ToInt32(((char)b[at + k]).ToString(), 16);
            }
            return v;
        }

        private ReadOnlyMemory<byte> String(out int bad)
        {
            int start = ++_p;
            ArrayBufferWriter<byte>? copy = null;
            bad = -1;
            while (true)
            {
                int n = b.AsSpan(_p).IndexOfAny(Ends);
                if (n < 0) throw new PluginError(b.Length, "unterminated string");
                ReadOnlySpan<byte> part = b.AsSpan(_p, n);
                if (bad < 0 && Utf8Text.Invalid(part) is var k and >= 0) bad = _p + k;
                copy?.Write(part);
                _p += n;
                if (b[_p] == '"') return copy == null ? b.AsMemory(start, _p++ - start) : Done();
                if (b[_p] < 0x20) throw new PluginError(_p, "control character in a string (escape it)");
                if (copy == null) (copy = new()).Write(b.AsSpan(start, _p - start));
                int esc = _p++;
                if (_p >= b.Length) throw new PluginError(esc, "unterminated string");
                int c = b[_p++] switch
                {
                    (byte)'"' => '"', (byte)'\\' => '\\', (byte)'/' => '/', (byte)'b' => '\b', (byte)'f' => '\f', (byte)'n' => '\n', (byte)'r' => '\r', (byte)'t' => '\t',
                    (byte)'u' => Unicode(esc), _ => throw new PluginError(esc, "invalid escape sequence"),
                };
                copy.Advance(new Rune(c).EncodeToUtf8(copy.GetSpan(4)));
            }
            ReadOnlyMemory<byte> Done() { _p++; return copy!.WrittenMemory; }
        }

        private int Unicode(int esc)
        {
            int c = Hex4(_p);
            _p += 4;
            if (c is < 0xD800 or > 0xDFFF) return c;
            var lone = new PluginError(esc, $"lone surrogate \\u{c:X4}");
            if (c >= 0xDC00 || _p + 1 >= b.Length || b[_p] != '\\' || b[_p + 1] != 'u') throw lone;
            int low = Hex4(_p + 2);
            if (low is < 0xDC00 or > 0xDFFF) throw lone;
            _p += 6;
            return 0x10000 + ((c - 0xD800) << 10) + (low - 0xDC00);
        }
    }
}

internal static class Utf8Text
{
    /// <summary>The first byte that is not UTF-8; -1: none.</summary>
    public static int Invalid(ReadOnlySpan<byte> s)
    {
        if (System.Text.Unicode.Utf8.IsValid(s)) return -1;
        int at = 0;
        while (Rune.DecodeFromUtf8(s[at..], out _, out int n) == OperationStatus.Done) at += n;
        return at;
    }
}
