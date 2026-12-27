using System.Text;
using Ftlc.Support;

namespace Ftlc.Front;

// Warnings about how classes are written (src/front/warnings.cpp, lint.cpp): padding, destructors and move constructors
// that cost, private fields that nobody reads. Classes are noted when they are complete and looked at after the file.
public sealed partial class Parser
{
    /// <summary>The program is linked from what is compiled here: nothing else can use what it defines.</summary>
    public bool WholeProgram { get; set; }

    /// <summary>A class of the user's that no template makes; its members are the tokens From to End, the '}'.</summary>
    private readonly record struct Written(CType Ty, int From, int End);

    private readonly List<Written> _written = [];
    private readonly HashSet<StructDef> _asBytes = [], _allRead = [];     // used as raw storage; unpacked as a whole

    private void NoteClass(CType cls, ClassInfo x, int from)
    {
        if (x.Lambda || InTemplate(x.Scope.Parent)) return;
        _written.Add(new Written(cls, from, _i - 1));
        if (x.Dtor != null && !x.Local && !x.Union && Warns(Warn.TrivialDtor)) EmptyDtor(cls, x, from, _i - 1);
        if (Warns(Warn.ResourceCopy)) NoteResource(cls, x);
    }

    private void WrittenClasses()
    {
        if (Engine!.On(Warn.UnusedPrivateField) || (WholeProgram && Engine.On(Warn.UnusedField))) UnusedFields();
        if (Engine.On(Warn.Padding)) PaddedClasses();
        if (Engine.On(Warn.NoexceptMove)) foreach (Written w in _written) if (Info(w.Ty) is { Local: false, Union: false } x) ThrowingMove(w, x);
        _written.Clear();
        _asBytes.Clear();
        _allRead.Clear();
    }

    private int TokenAt(int pos, int from, int end)
    {
        while (from < end && _t[from].Pos != pos) from++;
        return from < end ? from : -1;
    }

    private Edit Replace(int from, int last, string text) => new(EditKind.At, text, PosOf(from), SpanOf(from, last));

    // ---- padding ----

    private static long NaturalSize(IEnumerable<Field> fields, out int align)
    {
        long off = 0;
        align = 1;
        foreach (Field f in fields)
        {
            off = (off + f.Ty.Align - 1) / f.Ty.Align * f.Ty.Align + f.Ty.Size;
            align = Math.Max(align, f.Ty.Align);
        }
        return (off + align - 1) / align * align;
    }

    private void PaddedClasses()
    {
        var hits = new List<(Written W, List<Field> Order, long Saved)>();
        foreach (Written w in _written)
        {
            StructDef s = w.Ty.Struct!;
            if (Info(w.Ty) is not { Local: false, Union: false, Polymorphic: false, Bases.Count: 0 } || s.Fields.Count < 2) continue;
            if (s.Fields.Exists(f => f.Name == 0 || f.BitWidth != 0 || f.X is { Align: > 0 } or { NoUnique: true } or { Packed: true } || f.Ty.Size == 0 || IsRef(f.Ty) && f.Ty.Size == 0)) continue;
            long off = 0;
            if (NaturalSize(s.Fields, out int al) != s.Size || al != s.Align
                || !s.Fields.TrueForAll(f => { off = (off + f.Ty.Align - 1) / f.Ty.Align * f.Ty.Align; bool ok = f.Offset == off; off += f.Ty.Size; return ok; })) continue;
            List<Field> order = [.. s.Fields.OrderByDescending(f => f.Ty.Align)];
            long saved = s.Size - NaturalSize(order, out _);
            if (saved > 0 && saved * 100 >= s.Size) hits.Add((w, order, saved));
        }
        foreach (var (w, order, saved) in hits)
        {
            StructDef s = w.Ty.Struct!;
            int at = w.From - 1, k = at, name = Info(w.Ty).Name;
            while (--k > 0 && k + 64 > at && _t[k].Kind is not (Tok.Semi or Tok.RBrace or Tok.LBrace)) if (_t[k].Kind == Tok.Ident && _t[k].Sym == name) { at = k; break; }
            long pad = s.Size - s.Fields.Sum(f => f.Ty.Size);
            string shown = name != 0 ? _names.Name(name) : PlainNameX(w.End + 1) && KwAt(k + 1) == Kw.Typedef ? NameAt(w.End + 1) : "(anonymous)", names = string.Join(", ", order.Select(f => _names.Name(f.Name)));
            var d = new Diagnostic(PosOf(at), $"'{shown}' has {pad} bytes of padding; reordering its members saves {saved} bytes ({s.Size} -> {s.Size - saved})").Labelled($"{s.Size} bytes, {pad} of them padding");
            if (Reordered(w, order, d) is { } why) d.Helped($"order the members {names} (no fix-it: {why})");
            else
            {
                d.Helped($"order the members {names}");
                d.NoPreview = d.SuggestOnly = true;
            }
            Report(Warn.Padding, d);
        }
    }

    /// <summary>The edits that change the order of the members' lines, or why there are none.</summary>
    private string? Reordered(Written w, List<Field> order, Diagnostic d)
    {
        List<Field> fields = w.Ty.Struct!.Fields;
        ClassInfo x = Info(w.Ty);
        var lines = new List<(SourceFile F, int Line)>();
        int b = w.From;
        const string NotLines = "its members are not one declaration per line";
        for (int k = w.From; k < w.End; k = TopNext(k))
        {
            if (_t[k].Kind != Tok.Semi) continue;
            if (lines.Count == 0 && KwAt(b) is Kw.Public or Kw.Private or Kw.Protected) b += 2;
            if (lines.Count >= fields.Count || _map.Find(PosOf(b)) is not { } f) return NotLines;
            int first = f.LineOf(PosOf(b)).Line, last = f.LineOf(PosOf(k)).Line, j = b;
            if (first != last || (_map.Find(PosOf(k + 1)) == f && f.LineOf(PosOf(k + 1)).Line == last) || (lines.Count > 0 && lines[^1].Line >= first)) return NotLines;
            while (j < k && !(_t[j].Kind == Tok.Ident && _t[j].Sym == fields[lines.Count].Name))
            {
                if (_t[j].Kind is Tok.LParen or Tok.LBrace or Tok.Comma or Tok.Colon || KwAt(j) is Kw.Static or Kw.Typedef or Kw.Using or Kw.Enum or Kw.Class || (KwAt(j) == Kw.Struct && j != b)) return NotLines;
                j++;
            }
            if (j == k || Kind(j + 1) is not (Tok.Semi or Tok.Assign or Tok.LBrace or Tok.LBracket)) return NotLines;
            lines.Add((f, first));
            b = k + 1;
        }
        if (lines.Count != fields.Count) return NotLines;
        for (int l = 1; l < lines.Count; l++) if (lines[l].Line != lines[l - 1].Line + 1) return "its member declarations are not on consecutive lines";
        foreach (Field f in fields)
            if (f.X!.Init is { Has: true, I: var i })
                for (; _t[i].Kind != Tok.Semi && i < w.End; i++)
                    if (KwAt(i) == Kw.This || (PlainNameX(i) && x.Scope.Find(_t[i].Sym) is { Kind: SK.Field or SK.Func })) return $"the default initializer of '{_names.Name(f.Name)}' refers to other members";
        foreach (Func c in x.Ctors)
        {
            if (c.X is not { Defaulted: false, Deleted: false, Synth: Synth.None } cx) continue;
            Src at = cx.Body.Has ? cx.Body : _readBodies.GetValueOrDefault(c);
            if (at.Has && at.T![at.I].Kind == Tok.Colon) return "a constructor's mem-initializer list names its members";
            if (!cx.InClass || !at.Has) return "it has a constructor defined elsewhere";
        }
        if (!x.UserCtor && Positional(w) is >= 0 and var p) return $"it is initialized positionally at {_map.Describe(PosOf(p))}";
        for (int k = 1; k + 1 < _t.Length; k++)
        {
            if (_t[k].Kind != Tok.LBracket || !(KwAt(k - 1) == Kw.Auto || Kind(k - 1) is Tok.Amp or Tok.AndAnd)) continue;
            int names = 0, j = k + 1;
            while (Kind(j) == Tok.Ident) { names++; if (Kind(j + 1) != Tok.Comma) break; j += 2; }
            if (Kind(j + 1) == Tok.RBracket && names == fields.Count) return $"a structured binding at {_map.Describe(PosOf(k))} may unpack it by position";
        }
        string[] texts = [.. lines.Select(l => Encoding.UTF8.GetString(l.F.LineText(l.Line)))];
        for (int k = 0; k < lines.Count; k++)
        {
            int src = fields.IndexOf(order[k]);
            if (src == k) continue;
            int first = k == 0 && KwAt(w.From) is Kw.Public or Kw.Private or Kw.Protected ? w.From + 2 : w.From;
            while (_map.Find(PosOf(first)) is not { } f || f.LineOf(PosOf(first)).Line != lines[k].Line) first++;
            d.Fixed(new Edit(EditKind.At, texts[src], PosOf(first) - lines[k].F.LineOf(PosOf(first)).Column + 1, lines[k].F.LineText(lines[k].Line).Length));
        }
        return null;
    }

    /// <summary>Where a list gives the members of a class by position.</summary>
    private int Positional(Written w)
    {
        int name = Info(w.Ty).Name;
        if (name == 0) name = PlainNameX(w.End + 1) ? _t[w.End + 1].Sym : -1;
        for (int i = 1; i + 1 < _t.Length; i++)
        {
            if (_t[i].Kind != Tok.Ident || _t[i].Sym != name) continue;
            int k = i + 1;
            if (Kind(k) == Tok.Assign) k++;
            else if (Kind(k) == Tok.RParen && Kind(k + 1) == Tok.LBrace) k++;
            else if (Kind(k) == Tok.Ident)
            {
                k++;
                if (Kind(k) == Tok.LBracket) k = Closer(k) + 1;
                if (Kind(k) == Tok.Assign) k++;
            }
            if (k != w.From - 1 && Kind(k) is Tok.LBrace or Tok.LParen && Kind(k + 1) is not (Tok.RBrace or Tok.RParen or Tok.Dot)) return k;
        }
        return -1;
    }

    // ---- ~C() {} ----

    private void EmptyDtor(CType cls, ClassInfo x, int from, int end)
    {
        if (x.Polymorphic || x.VBases.Count > 0 || x.Dtor!.X is not { Defaulted: false, Virtual: false, Constexpr: false, Synth: Synth.None, Body: { Has: true, I: var b } }) return;
        if (x.Bases.Exists(q => !Info(q.Ty).TrivialDtor) || cls.Struct!.Fields.Exists(f => IsRef(f.Ty) || (IsClass(ElementOf(f.Ty)) && !Info(ElementOf(f.Ty)).TrivialDtor))) return;
        int k = b;
        while (k > from && _t[k].Kind != Tok.Tilde) k--;
        if (k <= from || b >= end || Kind(b) != Tok.LBrace || Kind(b + 1) != Tok.RBrace || Kind(k + 3) != Tok.RParen || (b != k + 4 && !(b == k + 5 && KwAt(k + 4) == Kw.Noexcept)) || TextOf(k, b + 1) is not { Length: > 0 }) return;
        string n = _names.Name(x.Name);
        Report(Warn.TrivialDtor, Marked(k, b + 1, $"the empty destructor makes '{n}' non-trivially destructible")
            .Helped($"remove it or write '~{n}() = default;' so arrays and vectors of '{n}' need no destructor loop").Fixed(Replace(b, b + 1, "= default;")));
    }

    // ---- a move constructor that could be noexcept ----

    private static bool NothrowMove(CType t) => t.IsScalar || (IsClass(t) && (Info(t) is { TrivialCopy: true, TrivialDtor: true } || (!Info(t).User && BareName(Info(t)) is "basic_string" or "vector" or "unique_ptr" or "shared_ptr")));

    private void ThrowingMove(Written w, ClassInfo x)
    {
        if (x.Bases.Count > 0 || !x.UserMove || !x.UserCopy) return;
        List<Field> fields = w.Ty.Struct!.Fields;
        if (_std.Find(N("vector"))?.T is not { } vec || !vec.Insts.Keys.Any(a => a is [{ Ty: { Struct: { } s } }, ..] && s == w.Ty.Struct)) return;
        if (!fields.TrueForAll(f => NothrowMove(f.Ty) && !(f.X!.Init is { Has: true, I: var i } && Any(i)))) return;
        bool Any(int i) { for (; _t[i].Kind != Tok.Semi && i < w.End; i++) if (_t[i].Kind == Tok.LParen || KwAt(i) == Kw.New) return true; return false; }
        Func? mv = x.Ctors.Find(c => c.X is { Defaulted: false, Synth: Synth.None } && c.Ty.Params is [{ Kind: TypeKind.RRef, Base: { Const: false } b }] && b.Struct == w.Ty.Struct);
        if (mv == null || !x.Ctors.Exists(c => c.X is { Deleted: false } && c.Ty.Params is [{ Kind: TypeKind.Ref, Base: { Const: true } b }] && b.Struct == w.Ty.Struct)) return;
        int at = TokenAt(mv.Pos, w.From, w.End);
        if (at < 0 || Kind(at + 1) != Tok.LParen) return;
        int close = Closer(at + 1), k = close + 1;
        if (Kind(k) == Tok.Colon)
        {
            do
            {
                if (Kind(++k) != Tok.Ident || fields.Find(q => q.Name == _t[k].Sym) is not { } f || Kind(k + 1) is not (Tok.LParen or Tok.LBrace)) return;
                int e = Closer(k + 1), a = k + 2;
                bool move = Named(a, "std") && Kind(a + 1) == Tok.ColonColon && Named(a + 2, "move") && Kind(a + 3) == Tok.LParen && Closer(a + 3) == e - 1;
                if (move ? !Simple(a + 4, e - 1) : !(f.Ty.IsScalar || Info(f.Ty) is { TrivialCopy: true, TrivialDtor: true }) || !Simple(a, e)) return;
                k = e + 1;
            } while (Kind(k) == Tok.Comma);
        }
        if (Kind(k) != Tok.LBrace) return;
        int end = Closer(k), src = PlainNameX(close - 1) ? _t[close - 1].Sym : -1;
        bool sure = true;
        for (int i = k + 1, j; i < end; i = j + 1)
        {
            for (j = i; j < end && _t[j].Kind != Tok.Semi;) j++;
            int eq = i;
            while (eq < j && _t[eq].Kind != Tok.Assign) eq++;
            if (j == end || !(eq < j ? Simple(i, eq) && Simple(eq + 1, j) : Steps(_t[i].Kind) ? Simple(i + 1, j) : j > i && Steps(_t[j - 1].Kind) && Simple(i, j - 1))) return;
            sure &= _t[i].Kind == Tok.Ident && _t[i].Sym == src && Kind(i + 1) == Tok.Dot;
        }
        string n = _names.Name(x.Name);
        if (TextOf(at, close).Length > 0)
            Report(Warn.NoexceptMove, Marked(at, close, $"'{n}({n}&&)' is not noexcept, so std::vector<{n}> copies instead of moving when it grows").Labelled("throws nothing").Helped("mark it 'noexcept'")
                .Fixed(new Edit(EditKind.AfterToken, " noexcept", PosOf(close)), sure));

        bool Simple(int a, int b)
        {
            for (int i = a; i < b; i++)
            {
                Tok q = _t[i].Kind;
                if (Opens(q) || Closes(q) || Assigns(q) || Steps(q) || q is Tok.Semi or Tok.Comma or Tok.Shl) return false;
                if (q == Tok.Ident && KwAt(i) is not (Kw.CxxCount or Kw.Nullptr or Kw.True or Kw.False or Kw.This)) return false;
            }
            return a < b;
        }
    }

    // ---- fields ----

    /// <summary>A pointer to a class becomes one to something else, or the other way: its bytes may be read or written.</summary>
    private void AsBytes(Expr from, CType? to)
    {
        static StructDef? Of(CType? t) => t is { IsPtr: true } && ElementOf(t.Base!) is { } e && IsClass(e) ? e.Struct : null;
        StructDef? a = Of(from.Ty), b = Of(to);
        if ((a == null && b == null) || (a == b && to != null)) return;
        if (a != null && b != null && (DerivedFrom(a.X!.Ty, b.X!.Ty) || DerivedFrom(b.X.Ty, a.X.Ty))) return;
        if (a == null)
        {
            Expr c = from;
            while (c is { Kind: ExprKind.Cast, A: { } i }) c = i;
            if (Callee(c)?.Name is { } n && (n is "malloc" or "calloc" or "realloc" or "aligned_alloc" || n.StartsWith("operator new", StringComparison.Ordinal))) return;
        }
        else if (b == null && to != null)
        {
            int k = Kind(_i - 1) == Tok.RParen ? Opener(_i - 1) : Around(_i);
            if (k > 0 && Kind(k - 1) == Tok.Ident && NameAt(k - 1) is "free" or "realloc") return;
        }
        if (a != null) _asBytes.Add(a);
        if (b != null) _asBytes.Add(b);
    }

    private sealed class FieldUse { public int At; public StructDef S = null!; public bool Read, Private; public List<int> Writes = []; }

    private void UnusedFields()
    {
        var classes = new Dictionary<int, List<StructDef>>();
        var uses = new Dictionary<int, List<FieldUse>>();
        var all = new List<FieldUse>();
        var declared = new HashSet<int>();
        foreach (Written w in _written)
        {
            StructDef s = w.Ty.Struct!;
            ClassInfo x = Info(w.Ty);
            if (s.Fields.Count == 0) continue;
            if (!classes.TryGetValue(x.Name, out var same)) classes[x.Name] = same = [];
            same.Add(s);
            if (x.Union || s.Fields.Exists(f => f.Ty.Volatile) || s.Align < s.Fields.Max(f => f.Ty.Align) || s.Fields[^1].Ty is { Kind: TypeKind.Array, Size: 0 }) { _asBytes.Add(s); continue; }
            if (x.Name == 0 || !(_names.Name(x.Name) is [var c0, ..] && (char.IsLetter(c0) || c0 == '_')) || _allRead.Contains(s) || s.Fields.Exists(f => f.BitWidth != 0 || (f.Name == 0 && f.X is not { IsBase: true } and not { IsVptr: true }))) continue;
            if (x.Scope.Map!.Values.Any(m => m.Fns?.Exists(f => f.X!.Synth is Synth.Compare or Synth.Eq || (f.X.Defaulted && _names.Name(f.X.Name) is "operator==" or "operator<=>")) == true)) continue;
            int named = s.Fields.Count(f => f.Name != 0);
            foreach (Field f in s.Fields)
            {
                bool priv = f.X!.Access == 2;
                if (f.Name == 0 || (named < 2 && !priv) || !(ElementOf(f.Ty) is { } e && (e.IsArith || e.IsPtr)) || f.X.NoUnique) continue;
                string n = _names.Name(f.Name), low = n.ToLowerInvariant();
                if (n[0] == '_' || low.StartsWith("pad", StringComparison.Ordinal) || low.StartsWith("reserved", StringComparison.Ordinal) || low.StartsWith("unused", StringComparison.Ordinal)
                    || low.StartsWith("dummy", StringComparison.Ordinal) || low.StartsWith("spare", StringComparison.Ordinal) || low.StartsWith("fill", StringComparison.Ordinal)) continue;
                int at = TokenAt(f.X.Pos, w.From, w.End);
                if (at < 0 || InMacro(PosOf(at)) || LineOf(at).Contains("unused", StringComparison.Ordinal) || Kind(at + 1) is not (Tok.Semi or Tok.Comma or Tok.Assign or Tok.LBrace or Tok.LBracket)) continue;
                if (Kind(at + 1) is Tok.Assign or Tok.LBrace && InitCalls(at + 1, w.End)) continue;
                var u = new FieldUse { At = at, S = s, Private = priv };
                all.Add(u);
                declared.Add(at);
                if (!uses.TryGetValue(f.Name, out var l)) uses[f.Name] = l = [];
                l.Add(u);
            }
        }
        if (all.Count == 0) return;
        for (int k = 1; k + 1 < _t.Length; k++)
        {
            if (_t[k].Kind != Tok.Ident) continue;
            if (uses.TryGetValue(_t[k].Sym, out var l) && !declared.Contains(k))
            {
                Tok p = Kind(k - 1);
                bool write = InMemInit(k) || (Kind(k + 1) == Tok.Assign && (p is Tok.Semi or Tok.LBrace or Tok.RBrace || (IsMember(p) && OwnStatement(k))));
                foreach (FieldUse u in l) if (write) u.Writes.Add(k); else u.Read = true;
            }
            if (Kind(k + 1) is Tok.LParen or Tok.Lt) NoteLayout(k, classes);
        }
        // What holds or is held by raw storage is raw storage.
        var work = new Stack<StructDef>(_asBytes);
        while (work.TryPop(out StructDef? s))
            foreach (Field f in s.Fields) if (ElementOf(f.Ty) is { Struct: { } i } e && IsClass(e) && _asBytes.Add(i)) work.Push(i);
        Dictionary<int, int>? text = null;
        foreach (FieldUse u in all) if (!u.Read && !_asBytes.Contains(u.S)) (text ??= [])[_t[u.At].Sym] = 0;
        if (text == null) return;
        CountNames(text);
        // Also named in what the preprocessor left out: read under other conditions.
        foreach (var (name, l) in uses) if (text.TryGetValue(name, out int n) && n > l.Count + l[0].Writes.Count) foreach (FieldUse u in l) u.Read = true;
        var touched = all.Where(u => u.Read || u.Writes.Count > 0).Select(u => u.S).ToHashSet();
        foreach (FieldUse u in all)
        {
            if (u.Read || _asBytes.Contains(u.S) || (!u.Private && !touched.Contains(u.S))) continue;
            string file = _map.At(PosOf(u.At)).File;
            bool header = InHeader(file), priv = u.Private && Engine!.On(Warn.UnusedPrivateField);
            if ((u.Writes.Count == 0 && header) || (!WholeProgram && (!u.Private || header)) || !(priv || Engine!.On(Warn.UnusedField))) continue;
            string n = NameAt(u.At), c = _names.Name(u.S.X!.Name);
            var d = new Diagnostic(PosOf(u.At), priv ? $"private field '{n}' is never {(u.Writes.Count == 0 ? "used" : "read")}" : $"field '{n}' of '{c}' is {(u.Writes.Count == 0 ? "never used" : "written but never read")} in the program")
                .Spanned(PosOf(u.At), n.Length).Helped("remove it, or use it");
            if (u.Writes.Count > 0)
                d.Labelled($"written in {u.Writes.Count} place{(u.Writes.Count == 1 ? "" : "s")} ({string.Join(", ", u.Writes.Take(3).Select(w => _map.Describe(PosOf(w)) is var t && t.LastIndexOf('/') is >= 0 and var sl ? t[(sl + 1)..] : _map.Describe(PosOf(w))))}{(u.Writes.Count > 3 ? ", ..." : "")})");
            Report(priv ? Warn.UnusedPrivateField : Warn.UnusedField, d);
        }
    }

    /// <summary>How often names are in the text of the user's files, whatever conditions they are under.</summary>
    private void CountNames(Dictionary<int, int> names)
    {
        var bytes = names.Keys.ToDictionary(n => Encoding.UTF8.GetBytes(_names.Name(n)), n => n);
        foreach (SourceFile f in _written.Select(w => _map.Find(PosOf(w.From))).Where(f => f != null).Distinct()!)
            foreach (var (b, n) in bytes)
            {
                ReadOnlySpan<byte> s = f!.Text;
                for (int from = 0, at; (at = s[from..].IndexOf(b)) >= 0; from += b.Length)
                {
                    from += at;
                    int line = s[..from].LastIndexOf((byte)'\n') + 1;
                    if ((from == 0 || !IsNameByte(s[from - 1])) && (from + b.Length == s.Length || !IsNameByte(s[from + b.Length])) && s[line..from].IndexOf("//"u8) < 0) names[n]++;
                }
            }
    }

    private static bool IsNameByte(byte c) => char.IsAsciiLetterOrDigit((char)c) || c is (byte)'_' or >= 0x80;

    private static bool InHeader(string file) => System.IO.Path.GetExtension(file) is ".h" or ".hpp" or ".hh" or ".hxx" or ".inl" or ".ipp" or ".tcc";

    private string LineOf(int i) => _map.Find(PosOf(i)) is { } f ? Encoding.UTF8.GetString(f.LineText(f.LineOf(PosOf(i)).Line)) : "";

    private bool InitCalls(int k, int end)
    {
        for (int d = 0; k < end; k++)
        {
            if (Opens(_t[k].Kind)) d++; else if (Closes(_t[k].Kind)) d--;
            if (d < 0 || (d == 0 && _t[k].Kind is Tok.Semi or Tok.Comma)) return false;
            if (_t[k].Kind == Tok.LParen && Kind(k - 1) == Tok.Ident) return true;
        }
        return false;
    }

    /// <summary>a.b[i]-&gt;name = ...; as a statement: its value is not used.</summary>
    private bool OwnStatement(int k)
    {
        int j = k - 1;
        while (j >= 2 && IsMember(_t[j].Kind))
        {
            j--;
            if (_t[j].Kind == Tok.RBracket) { j = Opener(j); if (j < 0) return true; j--; }
            if (_t[j].Kind != Tok.Ident) return true;
            j--;
        }
        return _t[j].Kind is Tok.Semi or Tok.LBrace or Tok.RBrace or Tok.RParen or Tok.Colon or Tok.Comma || KwAt(j) is Kw.Else or Kw.Do;
    }

    private bool InMemInit(int k)
    {
        if (Kind(k + 1) is not (Tok.LParen or Tok.LBrace) || Kind(Closer(k + 1) + 1) is not (Tok.Comma or Tok.LBrace)) return false;
        for (int n = 0, j = k - 1; n < 64 && j > 0; n++)
        {
            if (_t[j].Kind == Tok.Colon) return Kind(j - 1) == Tok.RParen || KwAt(j - 1) == Kw.Noexcept;
            if (_t[j].Kind != Tok.Comma || Kind(j - 1) is not (Tok.RParen or Tok.RBrace)) return false;
            int o = Opener(j - 1);
            if (o < 2 || Kind(o - 1) != Tok.Ident) return false;
            j = o - 2;
        }
        return false;
    }

    /// <summary>sizeof(C), offsetof(C, ...), a trait or template of C: how it is laid out matters.</summary>
    private void NoteLayout(int k, Dictionary<int, List<StructDef>> classes)
    {
        Kw w = Keywords.Canonical(_t[k].Sym);
        bool size = w == Kw.Sizeof && Kind(k + 1) == Tok.LParen;
        if (!size && !(w == Kw.Template && Kind(k + 1) == Tok.Lt) && w is not (Kw.Alignof or Kw.Decltype))
        {
            string n = NameAt(k);
            if (!(n.EndsWith("offsetof", StringComparison.Ordinal) || n.StartsWith("__is_", StringComparison.Ordinal) || n.StartsWith("__has_", StringComparison.Ordinal) || n.StartsWith("__builtin_", StringComparison.Ordinal)
                || n.StartsWith("is_", StringComparison.Ordinal) || n.StartsWith("has_", StringComparison.Ordinal) || n is "alignment_of" or "bit_cast" or "tuple_size" or "aligned_storage_t" or "aligned_union_t")) return;
        }
        if (size)
        {
            int o = Around(k);
            if (o > 0 && o + 16 > k && Kind(o) == Tok.LParen && Kind(o - 1) == Tok.Ident && NameAt(o - 1) is var c
                && (c.EndsWith("malloc", StringComparison.Ordinal) || c.EndsWith("calloc", StringComparison.Ordinal) || c.EndsWith("realloc", StringComparison.Ordinal) || c == "aligned_alloc")) return;
        }
        for (int j = k + 1, d = 0; j < _t.Length && j < k + 64; j++)
        {
            Tok q = _t[j].Kind;
            if (q is Tok.LParen or Tok.Lt or Tok.LBracket) d++;
            else if ((q is Tok.RParen or Tok.Gt or Tok.RBracket && --d == 0) || (q == Tok.Shr && (d -= 2) <= 0) || q is Tok.Semi or Tok.LBrace) break;
            if (!PlainNameX(j)) continue;
            if (classes.TryGetValue(_t[j].Sym, out var l)) _asBytes.UnionWith(l);
            else if (Find(_t[j].Sym) is { Kind: SK.Type or SK.Tag, Ty: { Struct: { } s } t } && IsClass(t)) _asBytes.Add(s);
        }
    }
}
