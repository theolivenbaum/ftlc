using System.Buffers;
using System.Text;
using Ftlc.Plugins;

namespace Ftlc.Data;

/// <summary>.csv files: rows for an array of structs, by the names in the header, or of arrays (plugins/data/csv.cpp).</summary>
public sealed class Csv : Plugin
{
    public override string Name => "csv";
    public override IReadOnlyList<string> Loaders => [".csv"];

    private static readonly SearchValues<byte> Ends = SearchValues.Create(",\n\r\""u8);

    /// <summary>An error in a row; the rows before it are checked first.</summary>
    private sealed class Torn(int at, string text, int row, int cell) : PluginError(at, text)
    {
        public int Row => row;
        public int Cell => cell;
    }

    public override Node Load(PluginFile f)
    {
        byte[] b = f.Bytes;
        int i = b.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var doc = new Node(NodeKind.Arr, 0);
        var cells = new List<Node>();
        bool NewLine(int k) => k < b.Length && (b[k] == '\n' || (b[k] == '\r' && k + 1 < b.Length && b[k + 1] == '\n'));
        try
        {
            while (i < b.Length)
            {
                if (NewLine(i)) { i += b[i] == '\r' ? 2 : 1; continue; }
                cells = [];
                while (true)
                {
                    int at = i;
                    PluginError Error(int where, string text) => new Torn(where, text, doc.Items.Count, cells.Count);
                    ReadOnlyMemory<byte> text;
                    if (i < b.Length && b[i] == '"') text = Quoted(b, ref i, Error);
                    else
                    {
                        int n = b.AsSpan(i).IndexOfAny(Ends);
                        i = n < 0 ? b.Length : i + n;
                        if (i < b.Length && b[i] == '\r' && !NewLine(i)) throw Error(i, "a carriage return without a line feed (end lines with LF or CRLF)");
                        if (i < b.Length && b[i] == '"') throw Error(i, "a quote inside an unquoted cell");
                        text = b.AsMemory(at, i - at);
                        if (Utf8Text.Invalid(text.Span) is var bad and >= 0) throw Error(at + bad, "invalid UTF-8");
                    }
                    if (i < b.Length && b[i] != ',' && !NewLine(i)) throw Error(i, "text after a closing quote");
                    cells.Add(new Node(NodeKind.Raw, at, i - at) { Text = text, Noun = "a CSV cell" });
                    if (i < b.Length && b[i] == ',') { i++; continue; }
                    if (i < b.Length) i += b[i] == '\r' ? 2 : 1;
                    break;
                }
                doc.Items.Add(new Node(NodeKind.Arr, cells[0].Pos) { Items = cells });
            }
        }
        catch (Torn e) when (e.Row > 0) { doc.Before = e; }
        return doc;
    }

    private static ReadOnlyMemory<byte> Quoted(byte[] b, ref int i, Func<int, string, PluginError> error)
    {
        int start = i++;
        var s = new ArrayBufferWriter<byte>();
        while (true)
        {
            int n = b.AsSpan(i).IndexOf((byte)'"');
            if (n < 0) throw error(start, "unterminated quoted cell");
            ReadOnlySpan<byte> part = b.AsSpan(i, n);
            if (Utf8Text.Invalid(part) is var bad and >= 0) throw error(i + bad, "invalid UTF-8");
            s.Write(part);
            i += n + 1;
            if (i >= b.Length || b[i] != '"') return s.WrittenMemory;
            s.Write("\""u8);
            i++;
        }
    }

    private static string RowLength(int n, long want) => $"row has {n} cells, expected {want}";
    private static string Text(Node n) => Encoding.UTF8.GetString(n.Text.Span);

    public override Node Shape(PluginFile f, Node doc, TypeShape type, TypeShape? element)
    {
        if (type.Kind is not (ShapeKind.Array or ShapeKind.CharArray) || element == null)
            throw new PluginError(PluginError.AtCall, $"a CSV file loads into an array of rows (Row[], std::array<Row, N> or std::span<const Row>), not '{type.Shown}'");
        bool record = element.Kind == ShapeKind.Record;
        if (!record && element.Kind != ShapeKind.Array) throw new PluginError(PluginError.AtCall, $"a CSV row loads into a struct or an array, not '{element.Shown}'");
        List<Node> rows = doc.Items, first = rows.Count > 0 ? rows[0].Items : [];
        int cols = first.Count;
        // The field of each column; -1: none.
        int[] field = [.. Enumerable.Range(0, cols)];
        bool header = record && cols > 0 && Header(f, first, element, out field);
        if (record && !header) for (int k = 0; k < cols; k++) field[k] = k < element.Fields.Count ? k : -1;
        int skip = header ? 1 : 0;
        if (doc.Before is Torn t)
        {
            int k = header && t.Cell < cols ? field[t.Cell] : -1;
            doc.Before = t.Row < skip ? new PluginError(t.At, t.Message)
                : new PluginError(t.At, t.Message) { Index = t.Row - skip, Field = k >= 0 ? element.Fields[k] : null, Label = k >= 0 ? $"column '{Text(first[t.Cell])}'" : null };
            return doc;
        }
        int ignored = Array.IndexOf(field, -1);
        var o = new Node(NodeKind.Arr, 0);
        foreach (Node row in rows.Skip(skip))
        {
            int n = row.Items.Count;
            var r = new Node(record ? NodeKind.Obj : NodeKind.Arr, row.Pos) { Missing = header ? "no column for field '{field}'" : RowLength(n, element.Fields.Count) };
            o.Items.Add(r);
            if (n != cols && !f.Lax) r.Before = new PluginError(n < cols ? row.Pos : row.Items[cols].Pos, RowLength(n, cols));
            else if (!record && cols != element.Count && !f.Lax) r.Before = new PluginError(row.Pos, RowLength(n, element.Count));
            else if (!record)
                for (int k = 0; k < element.Count; k++) r.Items.Add(k < n ? row.Items[k] : new Node(NodeKind.Raw, row.Pos));
            else
            {
                for (int k = 0; k < Math.Min(n, cols); k++)
                {
                    if (field[k] < 0) continue;
                    Node c = row.Items[k];
                    (c.Key, c.KeyPos) = (Encoding.UTF8.GetBytes(element.Fields[field[k]]), c.Pos);
                    c.Label = header ? $"column '{Text(first[k])}'" : "";
                    r.Items.Add(c);
                }
                if (!f.Lax && ignored >= 0 && ignored < n) r.After = new PluginError(row.Items[ignored].Pos, RowLength(n, element.Fields.Count));
            }
        }
        if (type.Count >= 0 && type.Count != o.Items.Count) o.Before = new PluginError(0, $"expected {type.Count} rows, got {o.Items.Count}");
        return o;
    }

    /// <summary>Whether the first row names the fields.</summary>
    private static bool Header(PluginFile f, List<Node> cells, TypeShape row, out int[] field)
    {
        int[] to = field = [.. cells.Select(c => Math.Max(row.Field(c.Text.Span), -1))];
        int named = to.Count(k => k >= 0);
        if (!f.Lax && named > 0 && named < cells.Count)
        {
            Node c = cells[Array.IndexOf(to, -1)];
            throw new PluginError(c.Pos, $"header cell '{Text(c)}' names no field of '{row.Shown}' (its fields: {string.Join(", ", row.Fields)})", Math.Max(1, c.Len));
        }
        if (f.Lax ? named == 0 : named != cells.Count) return false;
        for (int k = 0; k < to.Length; k++)
            if (to[k] >= 0 && Array.IndexOf(to, to[k]) < k)
                throw new PluginError(cells[k].Pos, $"duplicate column '{Text(cells[k])}' (field '{row.Fields[to[k]]}' is already bound)", Math.Max(1, cells[k].Len));
        return true;
    }
}
