using System.Buffers;
using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Data;

/// <summary>.toml files (plugins/data/toml.cpp).</summary>
public sealed class Toml : Plugin
{
    public override string Name => "toml";
    public override IReadOnlyList<string> Loaders => [".toml"];
    public override Node Load(PluginFile f) => Utf8Text.Invalid(f.Bytes) is var bad and >= 0 ? throw new PluginError(bad, "invalid UTF-8") : new Reader(f.Bytes).Document();

    private sealed class Value(NodeKind kind, int pos, int len = 0) : Node(kind, pos, len)
    {
        public bool Header, Dotted, Frozen, Tables;     // Tables: an array of [[...]]
        public int Depth;
        public Dictionary<string, Value>? Children;

        public void Add(Value v)
        {
            Items.Add(v);
            if (Kind == NodeKind.Obj) (Children ??= [])[Encoding.UTF8.GetString(v.Key.Span)] = v;
        }
    }

    private readonly record struct Key(ReadOnlyMemory<byte> Text, int Pos)
    {
        public string Name => Encoding.UTF8.GetString(Text.Span);
        public string Shown => Name.Length > 80 ? Name[..80] : Name;
    }

    private sealed class Reader(byte[] b)
    {
        private static readonly SearchValues<byte> Bare = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-"u8);
        private static readonly SearchValues<byte> EndOfScalar = SearchValues.Create([.. " \t,]}#"u8, 0x7f, .. Enumerable.Range(0, 32).Select(c => (byte)c)]);
        private int _p = b.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;

        private int C => _p < b.Length ? b[_p] : -1;
        private ReadOnlySpan<byte> Rest => b.AsSpan(_p);
        private bool NewLineAt(int q) => q < b.Length && (b[q] == '\n' || (b[q] == '\r' && q + 1 < b.Length && b[q + 1] == '\n'));
        private bool AtNewLine => NewLineAt(_p);
        private void Space() { while (C is ' ' or '\t') _p++; }
        private void NewLine() { if (C == '\r') _p++; if (C == '\n') _p++; }
        private static PluginError Error(int at, string text) => new(at, text);
        private static char Printable(int c) => c is >= 0x20 and < 0x7f ? (char)c : '?';

        private void SpaceComment()
        {
            Space();
            if (C != '#') return;
            for (; _p < b.Length && !AtNewLine; _p++) if (C is < 0x20 and not '\t' or 0x7f) throw Error(_p, "control character in a comment");
        }

        private void Blank()
        {
            for (SpaceComment(); AtNewLine; SpaceComment()) NewLine();
        }

        private void EndOfLine(string what)
        {
            SpaceComment();
            if (C < 0) return;
            if (!AtNewLine) throw Error(_p, C is < 0x20 or 0x7f ? $"unexpected byte 0x{C:X2} after {what} (expected a newline)" : $"unexpected text after {what} (expected a newline)");
            NewLine();
        }

        public Node Document()
        {
            var root = new Value(NodeKind.Obj, 0);
            Value current = root;
            while (true)
            {
                Blank();
                if (C < 0) return root;
                if (C == '[') { current = Header(root); continue; }
                KeyValue(current);
                EndOfLine("a value");
            }
        }

        // ---- keys and tables ----

        private List<Key> Keys()
        {
            var l = new List<Key>();
            while (true)
            {
                int at = _p;
                if (C is '"' or '\'') l.Add(new Key(String(false), at));
                else
                {
                    int n = Rest.IndexOfAnyExcept(Bare);
                    if (n < 0) n = Rest.Length;
                    if (n == 0) throw Error(_p, C < 0 || AtNewLine ? "a key expected" : $"unexpected character '{Printable(C)}' in a key");
                    _p += n;
                    l.Add(new Key(b.AsMemory(at, n), at));
                }
                Space();
                if (C != '.') return l;
                _p++;
                Space();
            }
        }

        private static Value NewChild(Value table, Key k, NodeKind kind, int pos)
        {
            var v = new Value(kind, pos) { Key = k.Text, KeyPos = k.Pos, Depth = table.Depth + 1 };
            table.Add(v);
            return v;
        }

        private static Value? Child(Value t, Key k) => t.Children?.GetValueOrDefault(k.Name);

        private static Value Descend(Value t, List<Key> keys, bool dotted)
        {
            foreach (Key k in keys[..^1])
            {
                Value? c = Child(t, k);
                if (c == null) c = NewChild(t, k, NodeKind.Obj, k.Pos);
                else if (c.Tables && !dotted) c = (Value)c.Items[^1];
                else if (c.Kind != NodeKind.Obj) throw Error(k.Pos, $"'{k.Shown}' is already a value, not a table");
                else if (c.Frozen) throw Error(k.Pos, $"'{k.Shown}' is an inline table (it cannot be extended)");
                else if (dotted && c.Header) throw Error(k.Pos, $"table '{k.Shown}' is defined by a header (dotted keys cannot extend it)");
                c.Dotted |= dotted;
                t = c;
            }
            return t;
        }

        private void KeyValue(Value table)
        {
            List<Key> keys = Keys();
            table = Descend(table, keys, true);
            Key last = keys[^1];
            if (Child(table, last) != null) throw Error(last.Pos, $"duplicate key '{last.Shown}'");
            if (C != '=') throw Error(_p, "expected '=' after the key");
            _p++;
            Space();
            Value v = Read(table.Depth);
            (v.Key, v.KeyPos) = (last.Text, last.Pos);
            table.Add(v);
        }

        private Value Header(Value root)
        {
            int start = _p;
            bool tables = Rest.StartsWith("[["u8);
            string end = tables ? "]]" : "]";
            _p += end.Length;
            Space();
            List<Key> keys = Keys();
            if (!Rest.StartsWith(tables ? "]]"u8 : "]"u8)) throw Error(_p, $"expected '{end}'");
            _p += end.Length;
            Value t = Descend(root, keys, false);
            Key last = keys[^1];
            string shown = string.Join('.', keys.Select(k => k.Shown));
            Value? c = Child(t, last);
            if (tables)
            {
                if (c == null) (c = NewChild(t, last, NodeKind.Arr, start)).Tables = true;
                else if (!c.Tables) throw Error(last.Pos, $"'{shown}' is already defined (not an array of tables)");
                var e = new Value(NodeKind.Obj, start) { Depth = c.Depth + 1 };
                c.Add(e);
                c = e;
            }
            else if (c == null) c = NewChild(t, last, NodeKind.Obj, start);
            else if (c.Kind != NodeKind.Obj) throw Error(last.Pos, $"'{shown}' is already defined (not a table)");
            else if (c.Header || c.Dotted || c.Frozen) throw Error(last.Pos, $"table '{shown}' is defined twice");
            else c.Pos = start;
            c.Header = true;
            if (c.Depth > 256) throw Error(start, "nesting deeper than 256");
            EndOfLine("a table header");
            return c;
        }

        // ---- values ----

        private Value Read(int depth)
        {
            if (depth > 256) throw Error(_p, "nesting deeper than 256");
            int at = _p;
            switch (C)
            {
                case '"' or '\'':
                    ReadOnlyMemory<byte> s = String(true);
                    return new Value(NodeKind.Str, at, _p - at) { Text = s };
                case '[':
                    var a = new Value(NodeKind.Arr, _p++) { Frozen = true };
                    for (Blank(); C != ']'; Blank())
                    {
                        a.Add(Read(depth + 1));
                        Blank();
                        if (C == ']') break;
                        if (C != ',') throw Error(_p, "expected ',' or ']'");
                        _p++;
                    }
                    a.Len = ++_p - at;
                    return a;
                case '{':
                    var t = new Value(NodeKind.Obj, _p++) { Depth = depth + 1 };
                    Space();
                    while (C != '}' || t.Items.Count > 0)
                    {
                        Space();
                        KeyValue(t);
                        Space();
                        if (C == '}') break;
                        if (C != ',') throw Error(_p, "expected ',' or '}' (an inline table is on one line, without a trailing comma)");
                        int comma = _p++;
                        Space();
                        if (C == '}') throw Error(comma, "a trailing comma is not allowed in an inline table");
                    }
                    Freeze(t);
                    t.Len = ++_p - at;
                    return t;
                default: return Scalar();
            }
        }

        private static void Freeze(Value v)
        {
            v.Frozen = true;
            foreach (Node c in v.Items) if (c is Value { Kind: NodeKind.Obj } o) Freeze(o);
        }

        private int ScalarEnd(int from) => b.AsSpan(from).IndexOfAny(EndOfScalar) is var n and >= 0 ? from + n : b.Length;

        private Value Scalar()
        {
            int s = _p;
            _p = ScalarEnd(s);
            // A date and a time with a space between them.
            if (_p - s == 10 && IsDate(b.AsSpan(s, 10)) && _p + 3 < b.Length && b[_p] == ' ' && Digit(b[_p + 1]) && Digit(b[_p + 2]) && b[_p + 3] == ':') _p = ScalarEnd(_p + 1);
            ReadOnlyMemory<byte> tok = b.AsMemory(s, _p - s);
            ReadOnlySpan<byte> t = tok.Span;
            if (t.IsEmpty) throw Error(s, C < 0 || AtNewLine ? "a value expected" : $"unexpected character '{Printable(C)}', expected a value");
            if (t.SequenceEqual("true"u8) || t.SequenceEqual("false"u8)) return new Value(NodeKind.Bool, s, t.Length) { Bits = t.Length == 4 ? 1UL : 0 };
            string shown = Encoding.UTF8.GetString(t);
            if (IsDate(t) || (t.Length >= 8 && Digit(t[0]) && Digit(t[1]) && t[2] == ':'))
                return IsDateTime(t) ? new Value(NodeKind.Str, s, t.Length) { Text = tok } : throw Error(s, $"invalid date-time '{shown}'");
            NumberText n = NumberText.Scan(t, NumberText.Rules.Plus | NumberText.Rules.Underscores | NumberText.Rules.Radix | NumberText.Rules.InfNan);
            if (n.Error == NumberError.SignedRadix) throw Error(s, "a sign is not allowed on a hexadecimal, octal or binary integer");
            if (n.Error != NumberError.None || n.Length != t.Length)
                throw Error(s, $"invalid {(t.Length > 2 && t[0] == '0' && t[1] is (byte)'x' or (byte)'o' or (byte)'b' ? "integer" : "number")} '{shown}'");
            if (n.IsFloat) return new Value(NodeKind.Float, s, t.Length) { Text = Encoding.ASCII.GetBytes(shown.Replace("_", "").Replace("+", "")) };
            if (n.Over || n.Magnitude > (n.Negative ? 1UL << 63 : long.MaxValue)) throw Error(s, "integer out of the 64-bit range");
            return new Value(NodeKind.Int, s, t.Length) { Bits = n.Negative ? 0 - n.Magnitude : n.Magnitude };
        }

        private static bool Digit(byte c) => c is >= (byte)'0' and <= (byte)'9';
        private static bool IsDate(ReadOnlySpan<byte> s) => s.Length >= 10 && Digit(s[0]) && Digit(s[1]) && Digit(s[2]) && Digit(s[3]) && s[4] == '-';

        private static int Two(ReadOnlySpan<byte> s, int i) => i + 2 <= s.Length && Digit(s[i]) && Digit(s[i + 1]) ? (s[i] - '0') * 10 + s[i + 1] - '0' : -1;

        private static bool IsDateTime(ReadOnlySpan<byte> s)
        {
            bool date = IsDate(s);
            if (date)
            {
                int year = Two(s, 0) * 100 + Two(s, 2), month = Two(s, 5), day = Two(s, 8);
                if (month is < 1 or > 12 || s[7] != '-' || day < 1) return false;
                if (day > (month == 2 ? year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28 : month is 4 or 6 or 9 or 11 ? 30 : 31)) return false;
                if (s.Length == 10) return true;
                if (s[10] is not ((byte)'T' or (byte)'t' or (byte)' ')) return false;
                s = s[11..];
            }
            if (s.Length < 8 || Two(s, 0) is < 0 or > 23 || s[2] != ':' || Two(s, 3) is < 0 or > 59 || s[5] != ':' || Two(s, 6) is < 0 or > 60) return false;
            s = s[8..];
            if (s.Length > 0 && s[0] == '.')
            {
                int n = 1;
                while (n < s.Length && Digit(s[n])) n++;
                if (n == 1) return false;
                s = s[n..];
            }
            if (s.IsEmpty) return true;
            if (!date) return false;
            if (s[0] is (byte)'Z' or (byte)'z') return s.Length == 1;
            return s[0] is (byte)'+' or (byte)'-' && s.Length == 6 && Two(s, 1) is >= 0 and <= 23 && s[3] == ':' && Two(s, 4) is >= 0 and <= 59;
        }

        private ReadOnlyMemory<byte> String(bool multi)
        {
            byte q = b[_p];
            int start = _p;
            bool lines = multi && Rest.StartsWith([q, q, q]);
            _p += lines ? 3 : 1;
            if (lines && AtNewLine) NewLine();
            int from = _p;
            ArrayBufferWriter<byte>? copy = null;       // when there are escapes
            ReadOnlyMemory<byte> Text(int end) => copy?.WrittenMemory ?? b.AsMemory(from, end - from);
            while (true)
            {
                if (C < 0) throw Error(start, "unterminated string");
                int c = C, at = _p;
                if (c == q)
                {
                    if (!lines) { _p++; return Text(at); }
                    int run = Rest.IndexOfAnyExcept(q);
                    if (run < 0) run = Rest.Length;
                    if (run > 5) throw Error(at, "too many quotes at the end of a multi-line string");
                    _p += run;
                    if (run >= 3) run -= 3;
                    else { copy?.Write(b.AsSpan(at, run)); continue; }
                    copy?.Write(b.AsSpan(at, run));
                    return Text(at + run);
                }
                if (AtNewLine)
                {
                    if (!lines) throw Error(at, "newline in a single-line string");
                    NewLine();
                    copy?.Write(b.AsSpan(at, _p - at));
                    continue;
                }
                if (c is < 0x20 and not '\t' or 0x7f) throw Error(at, "control character in a string (escape it)");
                _p++;
                if (c != '\\' || q != '"') { copy?.Write(b.AsSpan(at, 1)); continue; }
                if (copy == null) (copy = new()).Write(b.AsSpan(from, at - from));
                Escape(copy, at, start, lines);
            }
        }

        private void Escape(ArrayBufferWriter<byte> to, int esc, int start, bool lines)
        {
            if (C < 0) throw Error(start, "unterminated string");
            char e = (char)b[_p++];
            int c = e switch { 'b' => '\b', 't' => '\t', 'n' => '\n', 'f' => '\f', 'r' => '\r', '"' => '"', '\\' => '\\', _ => -1 };
            if (e is 'u' or 'U')
            {
                int digits = e == 'u' ? 4 : 8;
                uint v = 0;
                for (int k = 0; k < digits; k++, _p++)
                {
                    if (C < 0 || !char.IsAsciiHexDigit((char)C)) throw Error(esc, $"invalid \\{e} escape ({digits} hex digits expected)");
                    v = v * 16 + Convert.ToUInt32(((char)C).ToString(), 16);
                }
                if (!Rune.IsValid(v)) throw Error(esc, $"\\{e} escape is not a Unicode scalar value");
                c = (int)v;
            }
            if (c >= 0) { to.Advance(new Rune(c).EncodeToUtf8(to.GetSpan(4))); return; }
            // A backslash at the end of a line takes the white space after it away.
            _p = esc + 1;
            Space();
            if (!lines || !AtNewLine) throw Error(esc, "invalid escape sequence");
            while (C is ' ' or '\t' || AtNewLine) if (AtNewLine) NewLine(); else _p++;
        }
    }
}
