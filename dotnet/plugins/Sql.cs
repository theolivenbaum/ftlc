using System.Buffers;
using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Data;

/// <summary><c>__import("schema.sql")</c>: a struct for each CREATE TABLE, its columns typed by SQLite's rules (plugins/sql/sql.cpp).</summary>
public sealed class Sql : Plugin
{
    public override string Name => "sql";
    public override IReadOnlyList<string> Providers => [".sql"];
    public override IReadOnlyList<string> SupportHeaders => ["optional", "string", "vector"];

    private enum Kind : byte { End, Word, Quoted, Number, Text, Op }

    private readonly record struct Token(Kind Kind, int At, int Length, string Text)
    {
        public bool Is(string w) => Text.Equals(w, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly SearchValues<byte> Ops = SearchValues.Create("(),;.+-*/%<>=!|&~"u8);

    private static bool Start(byte c) => char.IsAsciiLetter((char)c) || c == '_';
    private static bool Digit(byte c) => char.IsAsciiDigit((char)c);
    private static bool Word(byte c) => Start(c) || Digit(c) || c is (byte)'$' or >= 0x80;

    private static List<Token> Lex(byte[] s)
    {
        var t = new List<Token>();
        string Text(int b, int n) => Encoding.UTF8.GetString(s, b, n);
        int e = s.Length;
        for (int i = s.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0; i < e;)
        {
            byte c = s[i], next = i + 1 < e ? s[i + 1] : (byte)0;
            int b = i;
            if (c is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'\f') i++;
            else if (c == '-' && next == '-') while (i < e && s[i] != '\n') i++;
            else if (c == '/' && next == '*')
            {
                int end = s.AsSpan(i + 2).IndexOf("*/"u8);
                if (end < 0) throw new PluginError(b, "unterminated comment", 2);
                i += end + 4;
            }
            else if (Start(c) || c >= 0x80)
            {
                while (i < e && Word(s[i])) i++;
                t.Add(new Token(Kind.Word, b, i - b, Text(b, i - b)));
            }
            else if (Digit(c) || c == '.' && Digit(next))
            {
                while (i < e && (Word(s[i]) && s[i] < 0x80 || s[i] == '.' || s[i] is (byte)'+' or (byte)'-' && (s[i - 1] | 0x20) == 'e')) i++;
                t.Add(new Token(Kind.Number, b, i - b, Text(b, i - b)));
            }
            else if (c is (byte)'\'' or (byte)'"' or (byte)'`' or (byte)'[')
            {
                byte close = c == '[' ? (byte)']' : c;
                for (i++; ; i++)
                {
                    if (i >= e) throw new PluginError(b, c == '\'' ? "unterminated string" : "unterminated quoted name", 1);
                    if (s[i] != close) continue;
                    if (close == ']' || i + 1 >= e || s[i + 1] != close) break;
                    i++;
                }
                i++;
                t.Add(new Token(c == '\'' ? Kind.Text : Kind.Quoted, b, i - b, Text(b + 1, i - b - 2)));
            }
            else if (Ops.Contains(c)) { t.Add(new Token(Kind.Op, b, 1, ((char)c).ToString())); i++; }
            else throw new PluginError(b, "unexpected character in SQL", 1);
        }
        t.Add(new Token(Kind.End, e, 0, ""));
        return t;
    }

    private sealed class Column { public Token Name; public string Type = ""; public int TypeAt; public bool NotNull, Key; }
    private sealed class Table { public Token Name; public readonly List<Column> Columns = []; public int Begin, End; }

    private sealed class Reader(byte[] text, List<Token> t)
    {
        private int _i;

        private Token Cur => t[_i];
        private bool Is(string w) => Cur.Kind == Kind.Word && Cur.Is(w);
        private bool IsOp(char c, int back = 0) => t[_i - back] is { Kind: Kind.Op } x && x.Text[0] == c;
        private bool Accept(string w) { if (!Is(w)) return false; _i++; return true; }
        private bool AcceptOp(char c) { if (!IsOp(c)) return false; _i++; return true; }
        private PluginError Fail(string message, int back = 0) => new(t[_i - back].At, message, t[_i - back].Length);
        private string Found => Cur.Kind == Kind.End ? ", found the end of the file" : $", found '{Cur.Text}'";
        private void Expect(string w) { if (!Accept(w)) throw Fail($"expected {w}{Found}"); }
        private void Expect(char c) { if (!AcceptOp(c)) throw Fail($"expected '{c}'{Found}"); }
        /// <summary>One of two words.</summary>
        private void Either(string a, string b) { if (!Accept(a)) Expect(b); }

        private Token Name(string what) => Cur.Kind is Kind.Word or Kind.Quoted ? t[_i++] : throw Fail($"expected {what}{Found}");

        /// <summary>To the statement's ';'. The body of a trigger has statements of its own: it ends at the ';' of "; END;".</summary>
        private void SkipStatement(bool trigger = false)
        {
            for (; Cur.Kind != Kind.End; _i++) if (IsOp(';') && (!trigger || t[_i - 1].Is("END") && IsOp(';', 2))) return;
            if (trigger && !t[_i - 1].Is("END")) throw Fail("expected END" + Found);
        }

        private bool IsAny(params ReadOnlySpan<string> words) { foreach (string w in words) if (Is(w)) return true; return false; }

        private void ReadColumn(Table table)
        {
            var c = new Column { Name = Name("a column name") };
            if (table.Columns.Exists(o => o.Name.Is(c.Name.Text))) throw Fail($"column '{c.Name.Text}' is defined twice", 1);
            int b = Cur.At, e = b;
            if (Cur.Kind == Kind.Quoted) { e = Cur.At + Cur.Length; _i++; }     // [nvarchar](50)
            while (Cur.Kind == Kind.Word && !IsAny("CONSTRAINT", "PRIMARY", "NOT", "NULL", "UNIQUE", "CHECK", "DEFAULT", "COLLATE", "REFERENCES", "GENERATED", "AS", "FOREIGN"))
            {
                e = Cur.At + Cur.Length;
                _i++;
            }
            if (e > b && IsOp('('))
            {
                while (!IsOp(')') && Cur.Kind != Kind.End) _i++;
                Expect(')');
                e = t[_i - 1].At + 1;
            }
            (c.Type, c.TypeAt) = (Encoding.UTF8.GetString(text, b, e - b), b);
            Constraints(c);
            table.Columns.Add(c);
        }

        /// <summary>A parenthesized group.</summary>
        private void Group()
        {
            Expect('(');
            for (int depth = 1; depth > 0; _i++)
            {
                if (Cur.Kind == Kind.End) throw Fail("expected ')'" + Found);
                depth += IsOp('(') ? 1 : IsOp(')') ? -1 : 0;
            }
        }

        private void OnConflict()
        {
            if (!Is("ON") || !t[_i + 1].Is("CONFLICT")) return;
            _i += 2;
            Name("ROLLBACK, ABORT, FAIL, IGNORE or REPLACE");
        }

        private void References()
        {
            Expect("REFERENCES");
            Name("a table name");
            if (IsOp('(')) Group();
            while (true)
            {
                if (Accept("ON"))
                {
                    Either("DELETE", "UPDATE");
                    if (Accept("SET")) Either("NULL", "DEFAULT");
                    else if (Accept("NO")) Expect("ACTION");
                    else if (!Accept("CASCADE") && !Accept("RESTRICT")) throw Fail("expected SET NULL, SET DEFAULT, CASCADE, RESTRICT or NO ACTION" + Found);
                }
                else if (Accept("MATCH")) Name("a match type");
                else if (Is("DEFERRABLE") || Is("NOT") && t[_i + 1].Is("DEFERRABLE"))
                {
                    _i += Is("NOT") ? 2 : 1;
                    if (Accept("INITIALLY")) Either("DEFERRED", "IMMEDIATE");
                }
                else return;
            }
        }

        // A word that starts no constraint is an error: a missing comma would otherwise drop the next column.
        private void Constraints(Column c)
        {
            while (!IsOp(',') && !IsOp(')') && !IsOp(';') && Cur.Kind != Kind.End)
            {
                if (Accept("CONSTRAINT")) Name("a constraint name");
                else if (Accept("PRIMARY"))
                {
                    Expect("KEY");
                    c.Key = true;
                    _ = Accept("ASC") || Accept("DESC");
                    OnConflict();
                    Accept("AUTOINCREMENT");
                }
                else if (Accept("NOT")) { Expect("NULL"); OnConflict(); c.NotNull = true; }
                else if (Accept("NULL") || Accept("UNIQUE")) OnConflict();
                else if (Accept("CHECK")) Group();
                else if (Accept("DEFAULT"))
                {
                    if (IsOp('(')) { Group(); continue; }
                    if (IsOp('+') || IsOp('-') || Is("X") && t[_i + 1].Kind == Kind.Text) _i++;     // -1, x'00'
                    if (Cur.Kind is Kind.End or Kind.Op) throw Fail("expected a default value" + Found);
                    _i++;
                }
                else if (Accept("COLLATE")) Name("a collation name");
                else if (Is("REFERENCES")) References();
                else if (Is("GENERATED") || Is("AS"))
                {
                    if (Accept("GENERATED")) Expect("ALWAYS");
                    Expect("AS");
                    Group();
                    _ = Accept("STORED") || Accept("VIRTUAL");
                }
                else throw Fail("expected ',' or a column constraint (PRIMARY KEY, NOT NULL, DEFAULT, ...)" + Found);
            }
        }

        private bool AtTableConstraint => IsAny("CONSTRAINT", "PRIMARY", "UNIQUE", "CHECK", "FOREIGN");

        private void TableConstraint(Table table)
        {
            if (Accept("CONSTRAINT")) Name("a constraint name");
            if (Accept("PRIMARY"))
            {
                Expect("KEY");
                Expect('(');
                do
                {
                    Token n = Name("a column name");
                    Column c = table.Columns.FindLast(o => o.Name.Is(n.Text)) ?? throw Fail($"no column '{n.Text}' in this table", 1);
                    c.Key = true;
                    if (Accept("COLLATE")) Name("a collation name");
                    _ = Accept("ASC") || Accept("DESC");
                    Accept("AUTOINCREMENT");
                } while (AcceptOp(','));
                Expect(')');
                OnConflict();
                return;
            }
            if (Accept("FOREIGN")) { Expect("KEY"); Group(); References(); return; }
            Either("CHECK", "UNIQUE");
            Group();
            OnConflict();
        }

        public List<Table> Tables()
        {
            var all = new List<Table>();
            while (Cur.Kind != Kind.End)
            {
                if (AcceptOp(';')) continue;
                int begin = Cur.At;
                if (IsAny("PRAGMA", "BEGIN", "COMMIT", "ROLLBACK", "END", "INSERT", "DELETE", "ANALYZE")) { SkipStatement(); continue; }
                Expect("CREATE");
                _ = Accept("TEMP") || Accept("TEMPORARY");
                if (Accept("UNIQUE") || Is("INDEX")) { Expect("INDEX"); SkipStatement(); continue; }
                if (Is("VIEW") || Is("TRIGGER")) { SkipStatement(Is("TRIGGER")); continue; }
                if (!Accept("TABLE")) throw Fail("expected TABLE, INDEX, VIEW or TRIGGER" + Found);
                if (Accept("IF")) { Expect("NOT"); Expect("EXISTS"); }
                var table = new Table { Begin = begin, Name = Name("a table name") };
                if (AcceptOp('.')) table.Name = Name("a table name");
                if (all.Exists(o => o.Name.Is(table.Name.Text))) throw Fail($"table '{table.Name.Text}' is created twice", 1);
                if (Is("AS")) throw Fail("CREATE TABLE ... AS SELECT is not supported");
                Expect('(');
                do { if (AtTableConstraint) TableConstraint(table); else ReadColumn(table); }
                while (AcceptOp(',') || AtTableConstraint);     // (SQLite needs no comma between those.)
                Expect(')');
                do { if (!Accept("STRICT") && Accept("WITHOUT")) Expect("ROWID"); } while (AcceptOp(','));
                table.End = t[_i - 1].At + t[_i - 1].Length;
                if (Cur.Kind != Kind.End) Expect(';');
                // SQLite's own tables, which `.schema` prints, declare no types.
                if (!table.Name.Text.StartsWith("sqlite_", StringComparison.Ordinal)) all.Add(table);
            }
            return all;
        }
    }

    private static string TypeOf(string declared)
    {
        string u = declared.ToUpperInvariant();
        bool Has(params ReadOnlySpan<string> words) { foreach (string w in words) if (u.Contains(w, StringComparison.Ordinal)) return true; return false; }
        return Has("BOOL") ? "bool" : Has("INT") ? "long long"
            : Has("CHAR", "CLOB", "TEXT", "DATE", "TIME") || u is "JSON" or "UUID" ? "std::string"      // (By name only: JSONB is binary.)
            : Has("BLOB") ? "std::vector<unsigned char>" : Has("REAL", "FLOA", "DOUB", "NUMERIC", "DECIMAL") ? "double" : "";
    }

    private static string BadName(string n, string table) =>
        n.Length == 0 || char.IsAsciiDigit(n[0]) || !n.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? "is not a C++ identifier (letters, digits and '_', not starting with a digit)"
        : Names.IsKeyword(n) ? "is a C++ keyword"
        : n is "sql_table" or "sql_create" ? "is the name of a member the plugin declares"
        : n == table ? "is the name of its table (a C++ member cannot have its class's name)" : "";

    public override void Provide(PluginFile f, Code o)
    {
        foreach (Table t in new Reader(f.Bytes, Lex(f.Bytes)).Tables())
        {
            string table = t.Name.Text;
            if (BadName(table, "") is { Length: > 0 } why) throw new PluginError(t.Name.At, $"table name '{table}' {why}", t.Name.Length);
            foreach (Column c in t.Columns)
                if (BadName(c.Name.Text, table) is { Length: > 0 } bad) throw new PluginError(c.Name.At, $"column name '{c.Name.Text}' {bad}", c.Name.Length);
            foreach (Column c in t.Columns)
                if (TypeOf(c.Type).Length == 0)
                    throw c.Type.Length == 0 ? new PluginError(c.Name.At, $"column '{c.Name.Text}' has no type (INTEGER, REAL, TEXT, BLOB, BOOLEAN, ...)", c.Name.Length)
                        : new PluginError(c.TypeAt, $"unknown column type '{c.Type}'", Encoding.UTF8.GetByteCount(c.Type));
            o.Add("struct", t.Begin);
            o.Add(table, t.Name.At);
            o.Add("{", t.Name.At);
            foreach (Column c in t.Columns)
            {
                o.Add(c.NotNull || c.Key ? TypeOf(c.Type) : $"std::optional<{TypeOf(c.Type)}>", c.TypeAt);
                o.Add(c.Name.Text + ";", c.Name.At);
            }
            o.Add("static constexpr const char* sql_table =", t.Name.At);
            o.String(table, t.Name.At);
            o.Add("; static constexpr const char* sql_create =", t.Begin);
            o.String(f.Bytes.AsSpan(t.Begin..t.End), t.Begin);
            o.Add("; };", t.End);
        }
    }
}
