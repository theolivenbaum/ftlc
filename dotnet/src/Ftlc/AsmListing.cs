using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Ftlc.Cli;

/// <summary>-S: the machine code of a program's functions, as GNU objdump decodes it, with labels and names in place of
/// addresses (src/driver/asm_listing.cpp).</summary>
public sealed partial class AsmListing
{
    private sealed record Insn(long At, string Text);
    private sealed record Listed(string Name, long End, List<Insn> Code);
    private readonly record struct Named(long At, long Size, string Name);

    private readonly List<Named> _objects = [], _functions = [];
    private readonly SortedDictionary<long, List<long>> _tables = [];
    private readonly SortedDictionary<long, int> _labels = [];
    private byte[] _image = [];
    private int _tableCount;

    private static readonly bool Arm = Ftlc.Target.Current.Arch == Arch.A64;
    private static readonly string Tool = Arm ? "aarch64-linux-gnu-objdump" : "objdump";

    private static async Task<string> ObjdumpAsync(string exe, IEnumerable<string> more, CancellationToken ct)
    {
        try
        {
            using Process p = Process.Start(new ProcessStartInfo(Tool, ["-d", "-w", "--no-show-raw-insn", .. Arm ? (string[])[] : ["-M", "att,suffix"], .. more, exe]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            Task<string> err = p.StandardError.ReadToEndAsync(ct);
            string o = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            await err;
            return p.ExitCode == 0 ? o : throw new Driver.Fatal($"-S: '{Tool}' (GNU binutils) could not be run (exit status {p.ExitCode}): it decodes the machine code");
        }
        catch (System.ComponentModel.Win32Exception) { throw new Driver.Fatal($"-S: '{Tool}' (GNU binutils) could not be run (not found): it decodes the machine code"); }
    }

    /// <param name="names">The functions to show.</param>
    public async Task<string> MakeAsync(byte[] image, IReadOnlyCollection<string> names, string header, CancellationToken ct)
    {
        _image = image;
        string exe = Path.Combine(Path.GetTempPath(), "ftlc-S-" + Guid.NewGuid().ToString("N"));
        var listed = new List<Listed>();
        try
        {
            await File.WriteAllBytesAsync(exe, image, ct);
            Parse(await ObjdumpAsync(exe, ["-t"], ct), [.. names], listed);
            if (!Arm) foreach (Listed f in listed) await FindTablesAsync(exe, f, ct);
        }
        finally { File.Delete(exe); }
        foreach (Listed f in listed)
            f.Code.RemoveAll(i => i.At >= f.End);     // what is between functions
        if (Arm) foreach (Listed f in listed) { FindData(f.Code); NamePages(f.Code); }
        return Print(listed, header);
    }

    private static bool Hex(ReadOnlySpan<char> s, out long v)
    {
        if (s.StartsWith("0x")) s = s[2..];
        return long.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v);
    }

    private void Parse(string dump, HashSet<string> names, List<Listed> listed)
    {
        List<Insn>? code = null;
        bool sorted = false;
        foreach (ReadOnlySpan<char> ln in dump.AsSpan().EnumerateLines())
        {
            int tab = ln.IndexOf('\t');
            bool function = ln.Contains(" F ", StringComparison.Ordinal);
            if (tab > 0 && (function || ln.Contains(" O ", StringComparison.Ordinal)) && ln[tab - 1] != ':')
            {
                // ADDRESS flags F SECTION\tSIZE NAME
                ReadOnlySpan<char> rest = ln[(tab + 1)..];
                int sp = rest.IndexOf(' ');
                if (sp > 0 && Hex(ln[..ln.IndexOf(' ')], out long at) && Hex(rest[..sp], out long size))
                    (function ? _functions : _objects).Add(new Named(at, size, rest[(sp + 1)..].Trim().ToString()));
            }
            else if (ln.EndsWith(">:") && ln.IndexOf(" <") is var lt and > 0 && Hex(ln[..lt], out long start))
            {
                if (!sorted) SortNames();
                sorted = true;
                string name = ln[(lt + 2)..^2].ToString();
                code = null;
                if (names.Contains(name)) listed.Add(new Listed(FunctionAt(start, out _), start + _functions[Before(_functions, start)].Size, code = []));
            }
            else if (code != null) Instruction(ln, code);
        }
    }

    private static void Instruction(ReadOnlySpan<char> ln, List<Insn> to)
    {
        int colon = ln.IndexOf(":\t");
        if (colon > 0 && Hex(ln[..colon].TrimStart(), out long at)) to.Add(new Insn(at, ln[(colon + 2)..].TrimEnd().ToString()));
    }

    /// <summary>In order of address; of functions with one name (static ones of several files) the later get numbers.</summary>
    private void SortNames()
    {
        _functions.Sort((x, y) => x.At.CompareTo(y.At));
        _objects.Sort((x, y) => x.At.CompareTo(y.At));
        var seen = new Dictionary<string, int>();
        for (int k = 0; k < _functions.Count; k++)
        {
            Named f = _functions[k];
            int n = seen[f.Name] = seen.GetValueOrDefault(f.Name) + 1;
            if (n > 1) _functions[k] = f with { Name = $"{f.Name}.{n}" };
        }
    }

    private static int Before(List<Named> l, long at)
    {
        int lo = 0, hi = l.Count;
        while (lo < hi) { int m = (lo + hi) / 2; if (l[m].At <= at) lo = m + 1; else hi = m; }
        return lo - 1;
    }

    private string FunctionAt(long at, out long off)
    {
        int k = Before(_functions, at);
        off = k < 0 ? 0 : at - _functions[k].At;
        return k < 0 ? "" : _functions[k].Name;
    }

    private string? ObjectAt(long at)
    {
        int k = Before(_objects, at);
        return k < 0 || at >= _objects[k].At + Math.Max(_objects[k].Size, 1) ? null : Symbol(_objects[k].Name, at - _objects[k].At);
    }

    private static string Quoted(string name)
    {
        foreach (char c in name)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '$')) return "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        return name;
    }

    private static string Symbol(string name, long off) => off == 0 ? Quoted(name) : $"{Quoted(name)}+0x{off:x}";

    // ---- the program's data ----

    private ReadOnlySpan<byte> BytesAt(long at)
    {
        ReadOnlySpan<byte> b = _image;
        int headers = (int)BinaryPrimitives.ReadInt64LittleEndian(b[32..]), count = BinaryPrimitives.ReadUInt16LittleEndian(b[56..]);
        for (int k = 0; k < count; k++)
        {
            ReadOnlySpan<byte> h = b[(headers + 56 * k)..];
            long off = BinaryPrimitives.ReadInt64LittleEndian(h[8..]), start = BinaryPrimitives.ReadInt64LittleEndian(h[16..]), size = BinaryPrimitives.ReadInt64LittleEndian(h[32..]);
            if (BinaryPrimitives.ReadInt32LittleEndian(h) == 1 && at >= start && at < start + size) return b.Slice((int)(off + at - start), (int)(size - (at - start)));
        }
        return default;
    }

    private string? StringAt(long at)
    {
        ReadOnlySpan<byte> b = BytesAt(at);
        int n = b.IndexOf((byte)0);
        if (n <= 0) return null;
        bool cut = n > 60;
        if (cut) n = 60;
        foreach (byte c in b[..n]) if (c < 0x20 && c is not ((byte)'\n' or (byte)'\t') || c == 0x7F) return null;
        string s = Encoding.UTF8.GetString(b[..n]).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t");
        return $"\"{s}\"{(cut ? "..." : "")}";
    }

    /// <summary>jmpq *TABLE(,%r,8): the addresses in the table that are in the function are its targets.</summary>
    private async Task FindTablesAsync(string exe, Listed f, CancellationToken ct)
    {
        for (int k = 0; k < f.Code.Count; k++)
        {
            if (TableOf(f.Code[k].Text) is not { } at) continue;
            long first = f.Code[0].At, last = f.Code[^1].At, end = at;
            var targets = new List<long>();
            for (; BytesAt(end) is { Length: >= 8 } b && BinaryPrimitives.ReadInt64LittleEndian(b) is var v && v >= first && v <= last && !(end > at && _tables.ContainsKey(end)); end += 8) targets.Add(v);
            if (targets.Count == 0) continue;
            _tables[at] = targets;
            if (at <= f.Code[k].At || at > last) continue;
            // It lies in the code, where it was decoded as instructions.
            var rest = new List<Insn>();
            foreach (ReadOnlySpan<char> ln in (await ObjdumpAsync(exe, [$"--start-address={end}", $"--stop-address={last + 16}"], ct)).AsSpan().EnumerateLines()) Instruction(ln, rest);
            rest.RemoveAll(i => i.At > last);
            f.Code.RemoveRange(k + 1, f.Code.Count - k - 1);
            f.Code.Add(new Insn(at, ""));
            f.Code.AddRange(rest);
        }
    }

    private static long? TableOf(string text)
    {
        int star = text.IndexOf("*0x", StringComparison.Ordinal);
        if (star < 0 || !text.StartsWith("jmp", StringComparison.Ordinal) || !text.Contains(",8)")) return null;
        int e = text.IndexOf('(', star);
        return e > 0 && Hex(text.AsSpan(star + 1, e - star - 1), out long at) ? at : null;
    }

    // ---- printing ----

    private string Print(List<Listed> listed, string header)
    {
        HashSet<string> shown = [.. listed.Select(f => f.Name)];
        foreach (Listed f in listed)
            foreach (Insn i in f.Code)
                if ((Arm ? ArmTarget(i.Text, out long to, out _) : Target(i.Text, out to)) && shown.Contains(FunctionAt(to, out long off)) && off != 0) _labels[to] = 0;
        foreach (var (at, targets) in _tables)
        {
            _labels[at] = 0;
            foreach (long t in targets) _labels[t] = 0;
        }
        foreach (long at in _labels.Keys.ToArray()) _labels[at] = ++_tableCount;
        var o = new StringBuilder(header).Append("\t.text\n");
        foreach (Listed f in listed)
        {
            string q = Quoted(f.Name);
            o.Append($"\n\t.globl\t{q}\n\t.type\t{q}, {(Arm ? '%' : '@')}function\n{q}:\n");
            for (int k = 0; k < f.Code.Count; k++)
            {
                Insn i = f.Code[k];
                if (i.Text.Length == 0) { Table(o, i.At); continue; }
                if (_labels.TryGetValue(i.At, out int l)) o.Append($".L{l}:\n");
                var (name, _) = Split(i.Text);
                if (Arm) o.Append('\t').Append(RewriteArm(i.Text)).Append('\n');
                else if (name.EndsWith("nop") || name.EndsWith("nopw") || name.EndsWith("nopl")) o.Append($"\t.nops\t{(k + 1 < f.Code.Count ? f.Code[k + 1].At - i.At : 1)}\n");
                else o.Append('\t').Append(Rewrite(i.Text)).Append('\n');
            }
            o.Append($"\t.size\t{q}, .-{q}\n");
            // Tables that are among the read-only data.
            foreach (Insn i in f.Code)
                if (TableOf(i.Text) is { } at && _tables.ContainsKey(at) && !f.Code.Exists(x => x.At == at)) Table(o, at);
        }
        return o.ToString();
    }

    private void Table(StringBuilder o, long at)
    {
        o.Append($"\t.p2align 3\n.L{_labels[at]}:\t# a jump table\n");
        foreach (long t in _tables[at]) o.Append($"\t.quad\t.L{_labels[t]}\n");
    }

    private static readonly HashSet<string> Prefixes = [.. "lock rep repz repnz repe repne notrack data16 addr32 bnd cs ds es fs gs ss xacquire xrelease".Split(' ')];

    /// <summary>The instruction's name, with its prefixes, and its operands.</summary>
    private static (string Name, string Operands) Split(string text)
    {
        int end = 0;
        while (true)
        {
            int sp = text.IndexOf(' ', end);
            if (sp < 0) { end = text.Length; break; }
            string word = text[end..sp];
            end = sp;
            if (!Prefixes.Contains(word) && !word.StartsWith("rex", StringComparison.Ordinal)) break;
            end = sp + 1;
        }
        return (text[..end].TrimEnd(), text[end..].TrimStart());
    }

    private static bool Target(string text, out long to)
    {
        to = 0;
        var (name, ops) = Split(text);
        int lt = ops.IndexOf(" <", StringComparison.Ordinal);
        return (name.StartsWith('j') || name.StartsWith("call", StringComparison.Ordinal) || name.StartsWith("loop", StringComparison.Ordinal) || name.StartsWith("xbegin", StringComparison.Ordinal))
            && lt > 0 && ops.EndsWith('>') && !text.Contains("  # ") && Hex(ops.AsSpan(0, lt), out to);
    }

    private string Rewrite(string text)
    {
        string? note = null;
        if (text.IndexOf("  # ", StringComparison.Ordinal) is var h and >= 0) (note, text) = (text[(h + 4)..], text[..h].TrimEnd());
        var (name, ops) = Split(text);
        if (Target(text, out long to))
        {
            if (name is "jmpq" or "callq") name = name[..^1];
            if (_labels.TryGetValue(to, out int l)) return $"{name}\t.L{l}";
            string f = FunctionAt(to, out long off);
            return name + "\t" + (f.Length == 0 ? ops[..ops.IndexOf(' ')] : Symbol(f, off));
        }
        var o = new StringBuilder();
        var strings = new List<string>();
        for (int k = 0; k < ops.Length;)
        {
            if (!(ops.AsSpan(k).StartsWith("0x") && (k == 0 || ops[k - 1] is '$' or ',' or '*' or ' ' or ':'))) { o.Append(ops[k++]); continue; }
            int e = k + 2;
            while (e < ops.Length && char.IsAsciiHexDigit(ops[e])) e++;
            string number = ops[k..e];
            string? symbol = null;
            if (Hex(number, out long v) && v >= 0x10000)
            {
                if (k > 0 && ops[k - 1] == '*' && _tables.ContainsKey(v)) symbol = $".L{_labels[v]}";
                else if (ObjectAt(v) is { } data) symbol = data;
                else if (k > 0 && ops[k - 1] == '$' && FunctionAt(v, out long off) is { Length: > 0 } f && off == 0) symbol = Quoted(f);
                else if (StringAt(v) is { } s) strings.Add(s);
            }
            o.Append(symbol ?? number);
            k = e;
        }
        if (note != null)
        {
            // ADDRESS <NAME+OFFSET>, of an operand relative to the instruction pointer.
            int sp = note.IndexOf(' ');
            string at = sp < 0 ? note : note[..sp];
            string all = o.ToString();
            int rip = all.IndexOf("(%rip)", StringComparison.Ordinal);
            if (rip >= 0 && Hex(at, out long v) && ObjectAt(v) is { } data)
            {
                int b = rip;
                while (b > 0 && all[b - 1] is not (',' or ' ' or '$')) b--;
                o.Clear().Append(all, 0, b).Append(data).Append(all, rip, all.Length - rip);
            }
            else strings.Insert(0, Hex(at, out v) && StringAt(v) is { } s ? s : "0x" + note);
        }
        string line = o.Length > 0 ? name + "\t" + o : name;
        return strings.Count > 0 ? $"{line}\t# {string.Join(' ', strings)}" : line;
    }
}
