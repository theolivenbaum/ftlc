using System.Buffers.Binary;

namespace Ftlc.Cli;

// ARM64: the targets of branches, and the addresses that adrp and the instructions after it make together.
public sealed partial class AsmListing
{
    /// <summary>b, bl, cbz, tbnz ...: the last operand is ADDRESS &lt;NAME+OFFSET&gt;.</summary>
    private static bool ArmTarget(string text, out long to, out int from)
    {
        (to, from) = (0, 0);
        int tab = text.IndexOf('\t'), lt = text.IndexOf(" <", StringComparison.Ordinal);
        if (tab < 0 || lt < 0 || !(text.AsSpan(0, tab) is "b" or "bl" or "cbz" or "cbnz" or "tbz" or "tbnz" || text.StartsWith("b.", StringComparison.Ordinal))) return false;
        from = text.LastIndexOfAny(['\t', ' '], lt - 1) + 1;
        return Hex(text.AsSpan(from, lt - from), out to);
    }

    /// <summary>For adrp: the register and the page.</summary>
    private static bool Page(string text, out string register, out long page)
    {
        (register, page) = ("", 0);
        int comma = text.IndexOf(',', StringComparison.Ordinal), lt = text.IndexOf(" <", StringComparison.Ordinal);
        if (!text.StartsWith("adrp\t", StringComparison.Ordinal) || comma < 0) return false;
        register = text[5..comma];
        return Hex(text.AsSpan(comma + 1, (lt < 0 ? text.Length : lt) - comma - 1).Trim(), out page);
    }

    /// <summary>Puts names in place of the two halves of an address: adrp x9, NAME and add x9, x9, :lo12:NAME.</summary>
    private void NamePages(List<Insn> code)
    {
        for (int k = 0; k < code.Count; k++)
        {
            if (!Page(code[k].Text, out string r, out long page)) continue;
            string? first = null, note = null;
            for (int j = k + 1; j < code.Count && j < k + 12; j++)
            {
                string t = code[j].Text;
                if (ArmTarget(t, out _, out _) || t.StartsWith("ret", StringComparison.Ordinal) || Page(t, out string again, out _) && again == r) break;
                int tab = t.IndexOf('\t');
                if (tab < 0) continue;
                // add Xd, Xn, #OFFSET or an access to [Xn, #OFFSET] or [Xn].
                string plain = $", {r}, #", access = $"[{r}, #", bare = $"[{r}]";
                bool add = t.StartsWith("add\t", StringComparison.Ordinal);
                int at = add ? t.IndexOf(plain, StringComparison.Ordinal) : t.IndexOf(access, StringComparison.Ordinal);
                int end = at < 0 ? -1 : at + (add ? plain : access).Length;
                int stop = end;
                long low = 0;
                if (at >= 0)
                {
                    while (stop < t.Length && char.IsAsciiHexDigit(t[stop]) || stop < t.Length && t[stop] == 'x') stop++;
                    ReadOnlySpan<char> n = t.AsSpan(end, stop - end);
                    if (!(n.StartsWith("0x") ? Hex(n, out low) : long.TryParse(n, out low))) at = -1;
                }
                else if (!add && t.IndexOf(bare, StringComparison.Ordinal) is > 0 and var b) (at, end, stop) = (b, b + bare.Length - 1, b + bare.Length - 1);
                if (at < 0)
                {
                    if (t.AsSpan(tab + 1).StartsWith(r + ",")) break;       // another value in the register
                    continue;
                }
                long whole = page + low;
                string? name = ObjectAt(whole) ?? (FunctionAt(whole, out long off) is { Length: > 0 } f && off == 0 ? Quoted(f) : null);
                string? text = name == null ? StringAt(whole) : null;
                name ??= $"0x{whole:x}";
                first ??= name;
                note ??= text;
                string rest = t[stop..];
                if (rest.IndexOf("\t//", StringComparison.Ordinal) is var c and >= 0) rest = rest[..c].TrimEnd();
                code[j] = code[j] with { Text = $"{t[..end].TrimEnd('#')}{(add || low != 0 || t[end - 1] == '#' ? "" : ", ")}:lo12:{name}{rest}" };
                if (add && t.AsSpan(tab + 1).StartsWith(r + ",")) break;
            }
            if (first != null) code[k] = code[k] with { Text = $"adrp\t{r}, {first}{(note != null ? "\t// " + note : "")}" };
        }
    }

    /// <summary>What was decoded as instructions and is none: jump tables after their br, and the constants behind the code.</summary>
    private void FindData(List<Insn> code)
    {
        for (int k = 0; k < code.Count; k++)
        {
            string t = code[k].Text;
            int lt = t.IndexOf(" <", StringComparison.Ordinal), from = lt < 0 ? -1 : t.LastIndexOfAny(['\t', ' '], lt - 1) + 1;
            if (lt < 0 || !(t.StartsWith("ldr\t", StringComparison.Ordinal) || t.StartsWith("adr\t", StringComparison.Ordinal)) || !Hex(t.AsSpan(from, lt - from), out long at)) continue;
            int first = code.FindIndex(i => i.At == at);
            if (first < 0) continue;
            _labels[at] = 0;
            code[k] = code[k] with { Text = $"{t[..from]}@{at:x}" };
            if (t[0] == 'l')
            {
                int size = t[4] is 'q' ? 16 : t[4] is 'x' or 'd' ? 8 : 4;
                if (code[first].Text.StartsWith(".quad", StringComparison.Ordinal) || code[first].Text.StartsWith(".word", StringComparison.Ordinal)) continue;
                var data = new List<Insn>();
                for (int n = 0; n < size; n += 8)
                    data.Add(new Insn(at + n, size == 4 ? $".word\t0x{BinaryPrimitives.ReadUInt32LittleEndian(BytesAt(at)):x}" : $".quad\t0x{BinaryPrimitives.ReadUInt64LittleEndian(BytesAt(at + n)):x}"));
                code.RemoveAll(i => i.At >= at && i.At < at + size);
                code.InsertRange(first, data);
                continue;
            }
            long low = long.MaxValue;
            for (int n = first; n < code.Count && code[n].At < low; n++)
            {
                long to = at + BinaryPrimitives.ReadInt32LittleEndian(BytesAt(code[n].At));
                low = Math.Min(low, to);
                _labels[to] = 0;
                code[n] = code[n] with { Text = $".word\t@{to:x} - @{at:x}" };
            }
        }
    }

    private string Labels(string text)
    {
        for (int k; (k = text.IndexOf('@')) >= 0;)
        {
            int e = k + 1;
            while (e < text.Length && char.IsAsciiHexDigit(text[e])) e++;
            Hex(text.AsSpan(k + 1, e - k - 1), out long at);
            text = $"{text[..k]}.L{_labels[at]}{text[e..]}";
        }
        return text;
    }

    private string RewriteArm(string text)
    {
        if (text.Contains('@')) return Labels(text);
        if (!ArmTarget(text, out long to, out int from)) return text;
        if (_labels.TryGetValue(to, out int l)) return $"{text[..from]}.L{l}";
        string f = FunctionAt(to, out long off);
        return f.Length == 0 ? text : text[..from] + Symbol(f, off);
    }
}
