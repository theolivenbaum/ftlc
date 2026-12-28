using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

/// <summary>Where a unit's <c>__load</c> finds its files, and who wants to know of them.</summary>
public sealed record LoadContext(IFileProvider Files, IReadOnlyList<string> Dirs, Action<string> Loaded);

/// <summary><c>T x = __load("file");</c>: the file's values in the program, checked against the type (src/plugin/load.cpp).</summary>
public sealed partial class Parser
{
    public LoadContext? Loads { get; set; }

    private const string LoadPlace = "'__load' can only initialize a variable (as the whole initializer)";

    private bool IsLoad(int name) => _names.Bytes(name) is var b && b.StartsWith("__load"u8) && (b.Length == 6 || b[6..].SequenceEqual("_lax"u8));

    private bool AtLoad => K == Tok.Ident && !_runtime && Peek() == Tok.LParen && _t[_i].Sym >= (int)Kw.Count
        && IsLoad(_t[_i].Sym) && Lookup(_t[_i].Sym) == null;

    /// <summary>A variable of the program with static storage.</summary>
    private void Load(Var v, bool auto) => new Loader(this, _t[_i].Pos, v.Name).Run(v, auto);

    /// <summary>For an automatic variable: a copy of a static one.</summary>
    private Expr LoadCopy(string name, ref CType t, bool auto, int pos)
    {
        Var g = NewStatic(name, t, pos);
        Load(g, auto);
        t = g.Ty;
        if (t.Kind != TypeKind.Array) return Rvalue(VarRef(g, pos));
        // Arrays are not values: one in a struct is.
        var s = new StructDef { Complete = true, Size = t.Size, Align = t.Align, Fields = [new Field { Ty = t }] };
        g.Ty = new CType(TypeKind.Struct) { Struct = s };
        return new Expr(ExprKind.Init, t, pos) { Items = [new InitItem(0, g.Ty, null, Rvalue(VarRef(g, pos)))] };
    }

    private sealed partial class Loader(Parser p, int at, string root)
    {
        private readonly record struct Seg(string? Name, long Index, string? Label = null);
        private readonly record struct Slot(string Name, CType Ty, long Offset, Field? Bits, int Union, bool HasInit);
        private enum Class : byte { Int, Bool, Float, Text, Chars, Array, Struct, Enum, View, StdArray, Span, Optional }     // from Enum on: of C++

        private readonly List<Seg> _path = [];
        private bool _lax;
        private PluginFile _file = null!;
        private SourceFile? _source;
        private byte[] _data = [];
        private readonly List<Reloc> _relocs = [];
        private Var? _texts;
        private readonly List<byte> _text = [];
        private readonly Dictionary<string, int> _known = [];
        private readonly Dictionary<CType, List<Slot>> _slots = [];
        private readonly HashSet<CType> _valid = [];
        private List<(string Name, long Value)>? _constants;

        // ---- errors ----

        private string PathText()
        {
            var b = new StringBuilder(root);
            foreach (Seg s in _path) if (s.Name != null) b.Append('.').Append(s.Name); else b.Append(CultureInfo.InvariantCulture, $"[{s.Index}]");
            return b.ToString();
        }

        /// <summary>An error at a byte of the file.</summary>
        private CompileError Fail(int off, string text, int len = 0)
        {
            string label = _path.FindLast(s => s.Label != null).Label is { Length: > 0 } l ? $" ({l})" : "";
            _source ??= p._map.Add(_file.Path, _file.Bytes, true);
            int pos = _source.Base + Math.Min(off, _file.Bytes.Length);
            CompileError e = p._map.Error(pos, $"in {PathText()}{label}: {text}");
            if (len > 0) e.Span(pos, len);
            return e.Note("loaded here", at);
        }

        private CompileError TypeError(string text) => p.Err(at, _path.Count == 0 ? text : $"in {PathText()}: {text}");

        private CompileError Of(PluginError e)
        {
            if (e.At == PluginError.AtCall) return TypeError(e.Message);
            if (e.Index >= 0) _path.Add(new Seg(null, e.Index));
            if (e.Field != null) _path.Add(new Seg(e.Field, 0, e.Label));
            return Fail(e.At, e.Message, e.Length);
        }

        private static string Str(ReadOnlyMemory<byte> b) => Encoding.UTF8.GetString(b.Span);

        // ---- the file ----

        public void Run(Var v, bool auto)
        {
            string call = p._names.Name(p._t[p._i].Sym);
            _lax = call == "__load_lax";
            p.Advance();
            p.Expect(Tok.LParen);
            if (p.K != Tok.Str) throw p.Err($"{call} expects a string literal (the path)");
            int lit = p.P;
            Expr s = p.StringLiteral();
            string rel = Encoding.UTF8.GetString(s.V!.Data.AsSpan(..^1));
            if (p.K != Tok.RParen) throw p.Err($"{call} takes one argument: a string literal");
            p.Advance();
            if (p.K is not (Tok.Semi or Tok.Comma)) throw p.Err($"'{call}' can only initialize a variable (as the whole initializer)");
            LoadContext c = p.Loads ?? throw p.Unsupported(at, "__load here");

            var bases = new List<string>();
            if (rel.StartsWith('/')) bases.Add("");
            else
            {
                string dir = p._map.At(at).File;
                bases.Add(dir[..(dir.LastIndexOf('/') + 1)]);
                bases.AddRange(c.Dirs.Select(d => d + "/"));
            }
            if (rel.AsSpan().IndexOfAny('*', '?') >= 0) { Pattern(v, auto, rel, lit, bases, c); return; }
            string? found = null;
            byte[]? bytes = null;
            foreach (string b in bases) if ((bytes = c.Files.Read(found = b + rel)) != null) break;
            if (bytes == null) throw p.Err(lit, $"'{rel}' file not found");
            c.Loaded(found!);
            Plugin? plugin = Open(found!, bytes, out Node? doc);
            CType t = auto ? Auto(plugin, doc) : v.Ty;
            if (_o != null) t = t.Unq;
            Validate(t);
            if (plugin != null) doc = Shaped(plugin, doc!, t);
            if (t.Kind == TypeKind.Array && t.Count < 0)
            {
                long n = plugin == null ? bytes.Length : doc!.Kind == NodeKind.Arr ? doc.Items.Count
                    : doc.Kind is NodeKind.Str or NodeKind.Raw && Classify(t) == Class.Chars ? doc.Text.Length + 1 : throw Fail(0, "expected an array");
                t = CType.ArrayOf(t.Base!, n);
            }
            if (_o == null) Allocate(t, lit);
            Put(plugin, doc, 0, t);
            Finish(v, t);
        }

        private Plugin? Open(string path, byte[] bytes, out Node? doc)
        {
            (_file, _source, doc) = (new PluginFile(path, bytes, _lax), null, null);
            Plugin? plugin = Plugin.Loader(path);
            if (plugin == null) return null;
            try { doc = plugin.Load(_file); }
            catch (PluginError e) { throw Of(e); }
            return plugin;
        }

        private Node Shaped(Plugin plugin, Node doc, CType t)
        {
            try { doc = plugin.Shape(_file, doc, Describe(t), Element(t) is { } e ? Describe(e) : null); }
            catch (PluginError e) { throw Of(e); }
            return doc.Before is { } b ? throw Of(b) : doc;
        }

        private TypeShape Describe(CType t) => Classify(t) switch
        {
            Class.View => new TypeShape(ShapeKind.String, Shown(t.Unq), -1, []),
            Class.StdArray or Class.Span => new TypeShape(ShapeKind.Array, Shown(t.Unq), Count(t), []),
            Class.Text => new TypeShape(ShapeKind.String, Shown(t.Unq), -1, []),
            Class.Chars => new TypeShape(ShapeKind.CharArray, Shown(t), t.Count, []),
            Class.Array => new TypeShape(ShapeKind.Array, Shown(t), t.Count, []),
            Class.Struct => new TypeShape(ShapeKind.Record, Shown(t.Unq), -1, [.. Slots(t).Select(s => s.Name)]),
            _ => new TypeShape(ShapeKind.Other, Shown(t.Unq), -1, []),
        };

        private void Allocate(CType t, int lit)
        {
            if (t.Size > int.MaxValue / 2) throw p.Err(lit, "the object is too large");
            _data = new byte[t.Size];
        }

        private void Put(Plugin? plugin, Node? doc, long off, CType t)
        {
            if (plugin != null) Build(off, t, doc!, null);
            else Blob(off, t);
        }

        private void Finish(Var v, CType t)
        {
            if (_texts != null)
            {
                _texts.Data = [.. _text];
                _texts.Ty = CType.ArrayOf(CType.Char, _text.Count);
            }
            v.Ty = t;
            v.Data = _data;
            v.Relocs.Clear();
            v.NewRelocs.AddRange(_relocs);
        }

        /// <summary>One element for each file.</summary>
        private void Pattern(Var v, bool auto, string rel, int lit, List<string> bases, LoadContext c)
        {
            if (auto) throw TypeError("a path pattern loads one element per file: declare the type (T[], std::array<T, N> or std::span<const T>)");
            string[] files = [];
            foreach (string b in bases)
            {
                string list = Encoding.UTF8.GetString(c.Files.Read(Glob.Prefix + b + rel) ?? []);
                if (list.Length > 0) { files = list.Split('\n'); break; }
            }
            if (files.Length == 0) throw p.Err(lit, $"'{rel}' matches no file");
            CType t = _o != null ? v.Ty.Unq : v.Ty;
            if (Classify(t) is not (Class.Array or Class.StdArray or Class.Span))
                throw TypeError($"a path pattern loads one element per file: '{Shown(t)}' is not an array (T[], std::array<T, N> or std::span<const T>)");
            Validate(t);
            if (_o != null) { PatternCxx(t, rel, files, lit, c); return; }
            if (t.Count < 0) t = CType.ArrayOf(t.Base!, files.Length);
            else if (t.Count != files.Length) throw p.Err(lit, $"'{rel}' matches {files.Length} files, '{Shown(t)}' holds {t.Count}");
            Allocate(t, lit);
            for (int k = 0; k < files.Length; k++)
            {
                _path.Add(new Seg(null, k));
                byte[] bytes = c.Files.Read(files[k]) ?? throw p.Err(lit, $"cannot load '{files[k]}': no such file");
                c.Loaded(files[k]);
                Plugin? plugin = Open(files[k], bytes, out Node? doc);
                if (plugin != null) doc = Shaped(plugin, doc!, t.Base!);
                Put(plugin, doc, k * t.Base!.Size, t.Base!);
                _path.RemoveAt(_path.Count - 1);
            }
            Finish(v, t);
        }

        // ---- types ----

        private Class Classify(CType t)
        {
            if (_o != null) return ClassifyCxx(t);
            if (t.Bits != 0) throw TypeError("loading a _BitInt is not supported by FTLC yet");
            switch (t.Kind)
            {
                case TypeKind.Bool: return Class.Bool;
                case >= TypeKind.Char and <= TypeKind.ULLong: return Class.Int;     // an enum of C too
                case TypeKind.Float or TypeKind.Double or TypeKind.LDouble: return Class.Float;
                case TypeKind.Ptr when t.Base!.Kind == TypeKind.Char: return Class.Text;
                case TypeKind.Ptr: throw TypeError($"a pointer other than 'const char*' cannot be loaded ('{Shown(t.Unq)}')");
                case TypeKind.Array when t.IsVla: throw TypeError("a variable-length array cannot be loaded");
                case TypeKind.Array: return t.Base!.Kind == TypeKind.Char ? Class.Chars : Class.Array;
                case TypeKind.Struct when t.Struct!.IsUnion: throw TypeError($"a union cannot be loaded ('{Shown(t.Unq)}')");
                case TypeKind.Struct when !t.Struct!.Complete: throw TypeError($"incomplete type '{Shown(t.Unq)}'");
                case TypeKind.Struct: return Class.Struct;
                default: throw TypeError($"type '{Shown(t.Unq)}' cannot be loaded");
            }
        }

        private void Validate(CType t, int depth = 0)
        {
            if (depth > 64) return;
            Class c = Classify(t);
            if (c is Class.Array or Class.StdArray or Class.Span)
            {
                _path.Add(default);
                Validate(Element(t)!, depth + 1);
                _path.RemoveAt(_path.Count - 1);
            }
            else if (c == Class.Optional) Validate(Info(t).Args[0].Ty!, depth + 1);
            else if (c == Class.Struct && _valid.Add(t.Unq))
                foreach (Slot s in Slots(t))
                {
                    _path.Add(new Seg(s.Name, 0));
                    Validate(s.Ty, depth + 1);
                    _path.RemoveAt(_path.Count - 1);
                }
            if (t.Kind == TypeKind.Array && t.Count < 0 && depth > 0) throw TypeError("an array of unknown size inside a type cannot be loaded");
        }

        /// <summary>The members with a name, those of anonymous structs and unions among them.</summary>
        private List<Slot> Slots(CType t)
        {
            if (_slots.TryGetValue(t.Unq, out List<Slot>? l)) return l;
            l = [];
            int unions = 0;
            void Add(StructDef s, long off, int union)
            {
                foreach (Field f in s.Fields)
                    if (f.Name != 0) l.Add(new Slot(p._names.Name(f.Name), f.Ty, off + f.Offset, f.BitWidth > 0 ? f : null, union, f.X?.Init.Has ?? false));
                    else if (f.Ty.Kind == TypeKind.Struct) Add(f.Ty.Struct!, off + f.Offset, union != 0 ? union : f.Ty.Struct!.IsUnion ? ++unions : 0);
            }
            Add(t.Struct!, 0, 0);
            return _slots[t.Unq] = l;
        }

        private string Expected(CType t) => Classify(t) switch
        {
            Class.Int => "an integer", Class.Bool => "true or false", Class.Float => "a number",
            Class.Text or Class.Chars or Class.View => "a string", Class.Array or Class.StdArray or Class.Span => "an array", Class.Enum => "an enumerator name",
            Class.Optional => "a value", _ => "an object",
        };

        // ---- numbers ----

        private Span<byte> To(long off) => _data.AsSpan((int)off);

        private void PutBits(long off, CType t, Field? bits, ulong v)
        {
            if (_o != null) { WriteInt(t, v); return; }
            if (bits != null) WriteBits(To(off), bits, v);
            else WriteScalar(To(off), t.Unq, new Const { I = (long)v });
        }

        private static int Width(CType t, Field? bits) => bits?.BitWidth ?? (int)t.Size * 8;

        private static bool Fits(CType t, Field? bits, bool neg, ulong mag)
        {
            int n = Width(t, bits);
            if (t.IsUnsigned) return !(neg && mag != 0) && (n >= 64 || mag >> n == 0);
            ulong lim = 1UL << (n - 1);
            return neg ? mag <= lim : mag < lim;
        }

        private static string Range(CType t, Field? bits)
        {
            int n = Width(t, bits);
            if (t.IsUnsigned) return $"0 .. {(n >= 64 ? ulong.MaxValue : (1UL << n) - 1)}";
            long hi = n >= 64 ? long.MaxValue : (long)((1UL << (n - 1)) - 1);
            return $"{-hi - 1} .. {hi}";
        }

        private void PutFloat(long off, CType t, double d)
        {
            if (_o != null) WriteFloat(t, d);
            else WriteScalar(To(off), t.Unq, new Const { F = d, L = Ld80.FromDouble(d) });
        }

        /// <summary>A long double has more bits than a double: it is read as a literal with the suffix L. False: out of its range.</summary>
        private bool PutLongDouble(long off, CType t, ReadOnlySpan<byte> num)
        {
            string s = System.Text.Encoding.ASCII.GetString(num).Replace("_", "").TrimStart('+');
            bool neg = s[0] == '-';
            if (neg) s = s[1..];
            if (s.Contains('n')) { PutFloat(off, t, s == "nan" ? double.NaN : neg ? double.NegativeInfinity : double.PositiveInfinity); return true; }
            s += s.AsSpan().IndexOfAny('.', 'e', 'E') < 0 ? ".0L" : "L";
            Const c = Literals.ParseNumber(System.Text.Encoding.ASCII.GetBytes(s))!.Value.Value;
            if ((c.L.Se & 0x7FFF) == 0x7FFF || (c.L.M == 0 && s.Split('e', 'E')[0].AsSpan().IndexOfAnyInRange('1', '9') >= 0)) return false;
            if (_o != null) WriteFloat(t, (neg ? "-" : "") + s);
            else WriteScalar(To(off), t.Unq, neg ? new Const { F = -c.F, L = c.L.Negate() } : c);
            return true;
        }

        private void Integer(long off, CType t, Field? bits, bool neg, ulong mag, int pos, ReadOnlyMemory<byte> num)
        {
            Class c = Classify(t);
            ulong v = neg ? 0 - mag : mag;
            switch (c)
            {
                case Class.Float when t.Unq.IsX87: PutLongDouble(off, t, System.Text.Encoding.ASCII.GetBytes((neg ? "-" : "") + mag)); return;
                case Class.Float: PutFloat(off, t, (neg ? -1 : 1) * (t.Kind == TypeKind.Float ? (float)mag : (double)mag)); return;
                case Class.Bool: throw Fail(pos, "expected true or false, got a number", num.Length);
                case Class.Enum:
                    if (!t.Enum!.Values.Exists(e => e.Value == (long)v)) throw Fail(pos, $"{(neg ? "-" : "")}{mag} is not the value of any enumerator of '{Shown(t.Unq)}'", num.Length);
                    break;
                case not Class.Int: throw Fail(pos, $"expected {Expected(t)}, got a number", num.Length);
                default:
                    if (Fits(t, bits, neg, mag)) break;
                    string shown = bits != null ? $"a {bits.BitWidth}-bit '{Shown(t.Unq)}' bit-field" : $"'{Shown(t.Unq)}'";
                    throw Fail(pos, $"{Str(num)} is out of the range of {shown} ({Range(t, bits)})", num.Length);
            }
            PutBits(off, t, bits, v);
        }

        private void Floating(long off, CType t, Field? bits, ReadOnlyMemory<byte> num, int pos, int len)
        {
            Class c = Classify(t);
            if (c == Class.Float)
            {
                if (t.Unq.IsX87)
                {
                    if (!PutLongDouble(off, t, num.Span)) throw Fail(pos, $"{Str(num)} is out of the range of '{Shown(t.Unq)}'", len);
                    return;
                }
                bool ok;
                double d;
                if (t.Kind != TypeKind.Float) ok = NumberText.Value(num.Span, out d);
                else (ok, d) = (NumberText.Value(num.Span, out float f), f);
                if (!ok) throw Fail(pos, $"{Str(num)} is out of the range of '{Shown(t.Unq)}'", len);
                PutFloat(off, t, d);
                return;
            }
            if (c != Class.Int) throw Fail(pos, $"expected {Expected(t)}, got a number", len);
            if (num.Span.Contains((byte)'n')) throw Fail(pos, $"'{Str(num)}' needs a floating-point target, not '{Shown(t.Unq)}'", len);
            bool exact = NumberText.Value(num.Span, out double v);
            if (v is < -9223372036854775808.0 or >= 18446744073709551616.0) throw Fail(pos, $"{Str(num)} is out of the range of '{Shown(t.Unq)}' ({Range(t, bits)})", len);
            if (!exact || v != Math.Floor(v)) throw Fail(pos, $"{Str(num)} is not an integer (target '{Shown(t.Unq)}')", len);
            Integer(off, t, bits, v < 0, (ulong)Math.Abs(v), pos, num);
        }

        // ---- text ----

        private void Pointer(long off, ReadOnlySpan<byte> s)
        {
            if (_o != null) { Quote(s); return; }
            _texts ??= p.NewStatic("load.text", CType.Char, at);
            string key = Encoding.Latin1.GetString(s);
            ref int known = ref CollectionsMarshal.GetValueRefOrAddDefault(_known, key, out bool there);
            if (!there)
            {
                known = _text.Count;
                _text.AddRange(s);
                _text.Add(0);
            }
            _relocs.Add(new Reloc(off, _texts, null, known));
        }

        private void PutText(long off, CType t, Field? bits, ReadOnlyMemory<byte> s, int pos, int len)
        {
            switch (Classify(t))
            {
                case Class.Text:
                    if (s.Span.Contains((byte)0)) throw Fail(pos, "the string contains U+0000 (a 'const char*' cannot hold it)", len);
                    Pointer(off, s.Span);
                    break;
                case Class.View: WriteView(t, s.Span); break;
                case Class.Enum:
                    if (t.Enum!.Values.Count == 0) throw Fail(pos, $"enum '{Shown(t.Unq)}' has no named enumerators to match a string", len);
                    Enumerator(off, t, bits, Str(s), pos, len, t.Enum.Values);
                    break;
                case Class.Chars when _o != null && s.Length + 1 <= t.Count: Quote(s.Span); break;
                case Class.Chars:
                    if (s.Length + 1 > t.Count) throw Fail(pos, $"a string of {s.Length} bytes does not fit '{Shown(t)}' (with its terminating NUL)", len);
                    s.Span.CopyTo(To(off));
                    break;
                case Class.Int when _o == null: Enumerator(off, t, bits, Str(s), pos, len, _constants ??= p.VisibleConstants()); break;
                default: throw Fail(pos, $"expected {Expected(t)}, got a string", len);
            }
        }

        private void Enumerator(long off, CType t, Field? bits, string s, int pos, int len, List<(string Name, long Value)> list)
        {
            int hit = list.FindLastIndex(e => e.Name == s);
            if (hit < 0)
            {
                string q = Names.Project(s);
                hit = list.FindLastIndex(e => Names.Project(e.Name) == q);
                if (hit >= 0 && list.FindIndex(e => Names.Project(e.Name) == q) != hit) hit = -1;
            }
            if (hit < 0) throw Fail(pos, $"'{s}' is not an enumerator{(_o != null ? $" of '{Shown(t.Unq)}'" : "")}{Nearest(s, list.Select(e => e.Name), true)}", len);
            long v = list[hit].Value;
            if (_o == null && !Fits(t, bits, v < 0, v < 0 ? 0 - (ulong)v : (ulong)v)) throw Fail(pos, $"the value of '{s}' is out of the range of '{Shown(t.Unq)}'", len);
            PutBits(off, t, bits, (ulong)v);
        }

        private static string Nearest(string s, IEnumerable<string> names, bool project)
        {
            string best = "", q = Names.Project(s);
            int d = int.MaxValue;
            foreach (string n in names)
                if (n.Length > 0 && Distance(q, project ? Names.Project(n) : n) is var k && k < d) (d, best) = (k, n);
            return best.Length > 0 && d <= Math.Max(2, s.Length / 3) && d < Math.Min(s.Length, best.Length) ? $"; did you mean '{best}'?" : "";
        }

        private static int Distance(string a, string b)
        {
            int[] row = [.. Enumerable.Range(0, b.Length + 1)];
            for (int i = 1; i <= a.Length; i++)
            {
                int prev = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    (prev, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, prev + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1)));
            }
            return row[^1];
        }

        // ---- the tree ----

        private void Build(long off, CType t, Node v, Field? bits)
        {
            if (_o != null && Classify(t) == Class.Optional)
            {
                if (v.Kind == NodeKind.Null || (v.Kind == NodeKind.Raw && v.Text.Length == 0)) { _o.Append("{}"); return; }
                Build(off, Info(t).Args[0].Ty!, v, null);
                return;
            }
            switch (v.Kind)
            {
                case NodeKind.Raw: Raw(off, t, v, bits); return;
                case NodeKind.Null:
                    if (Classify(t) != Class.Text) throw Fail(v.Pos, $"expected {Expected(t)}, got null", v.Len);
                    _o?.Append("nullptr");
                    return;
                case NodeKind.Bool:
                    if (Classify(t) != Class.Bool) throw Fail(v.Pos, $"expected {Expected(t)}, got {(v.Bits != 0 ? "true" : "false")}", v.Len);
                    PutBits(off, t, bits, v.Bits);
                    return;
                case NodeKind.Int or NodeKind.UInt:
                    bool neg = v.Kind == NodeKind.Int && (long)v.Bits < 0;
                    Integer(off, t, bits, neg, neg ? 0 - v.Bits : v.Bits, v.Pos, _file.Bytes.AsMemory(v.Pos, v.Len));
                    return;
                case NodeKind.Float: Floating(off, t, bits, v.Text, v.Pos, v.Len); return;
                case NodeKind.Str:
                    CheckUtf8(v);
                    PutText(off, t, bits, v.Text, v.Pos, v.Len);
                    return;
                case NodeKind.Arr: Elements(off, t, v); return;
                case NodeKind.Obj: Members(off, t, v); return;
            }
        }

        private void Elements(long off, CType t, Node v)
        {
            if (v.Before is { } e) throw Of(e);
            if (Classify(t) is not (Class.Array or Class.StdArray or Class.Span)) throw Fail(v.Pos, $"expected {Expected(t)}, got an array");
            if (_o != null) { WriteElements(t, v); return; }
            if (t.Count != v.Items.Count) throw Fail(v.Pos, $"expected an array of {t.Count} elements, got {v.Items.Count}");
            for (int k = 0; k < v.Items.Count; k++)
            {
                _path.Add(new Seg(null, k));
                Build(off + k * t.Base!.Size, t.Base!, v.Items[k], null);
                _path.RemoveAt(_path.Count - 1);
            }
        }

        private void Members(long off, CType t, Node v)
        {
            if (v.Before is { } before) throw Of(before);
            if (Classify(t) != Class.Struct) throw Fail(v.Pos, $"expected {Expected(t)}, got an object");
            if (_lax) CheckKeys(v);
            List<Slot> slots = Slots(t);
            string[] names = [.. slots.Select(s => s.Name)];
            var bound = new Node?[slots.Count];
            foreach (Node m in v.Items)
            {
                string key = Str(m.Key);
                int k = Names.Bind(names, key);
                if (k == -2) throw Fail(m.KeyPos, $"key '{key}' projects to an empty name");
                if (k < 0)
                {
                    if (!_lax) throw Fail(m.KeyPos, $"no field '{key}' in '{Shown(t.Unq)}'{Nearest(key, names, false)}");
                    _path.Add(new Seg(key, 0));
                    CheckUtf8(m, true);
                    _path.RemoveAt(_path.Count - 1);
                    continue;
                }
                if (bound[k] is { } prev) throw Fail(m.KeyPos, $"duplicate key '{key}' (field '{names[k]}' is already set by '{Str(prev.Key)}')");
                bound[k] = m;
            }
            // Members of one anonymous union: only one of them.
            int Rival(int k)
            {
                Slot a = slots[k];
                for (int j = 0; a.Union != 0 && j < slots.Count; j++)
                    if (j != k && bound[j] != null && slots[j] is var b && b.Union == a.Union && b.Offset < a.Offset + a.Ty.Size && a.Offset < b.Offset + b.Ty.Size) return j;
                return slots.Count;
            }
            _o?.Append(TypeName(t)).Append('{');
            foreach (bool present in v.After != null ? (bool[])[true, false] : [true])
            {
                if (!present) throw Of(v.After!);
                for (int k = 0; k < slots.Count; k++)
                {
                    Slot s = slots[k];
                    int r = Rival(k);
                    if (bound[k] is { } m)
                    {
                        if (r < k) throw Fail(m.KeyPos, $"keys '{Str(bound[r]!.Key)}' and '{Str(m.Key)}' name two members of one anonymous union (each would be loaded over the other)");
                        _path.Add(new Seg(s.Name, 0, m.Label));
                        _o?.Append('.').Append(s.Name).Append(" = ");
                        Build(off + s.Offset, s.Ty, m, s.Bits);
                        _o?.Append(", ");
                        _path.RemoveAt(_path.Count - 1);
                    }
                    else if (v.After != null || (r < slots.Count && (_lax || s.HasInit))) continue;
                    else if (s.HasInit) continue;
                    else if (_lax) { _o?.Append('.').Append(s.Name).Append(" = "); Fill(off + s.Offset, s.Ty); _o?.Append(", "); }
                    else if (_o != null && Classify(s.Ty) == Class.Optional) continue;
                    else
                    {
                        _path.Add(new Seg(s.Name, 0));
                        throw Fail(v.Pos, v.Missing?.Replace("{field}", s.Name) ?? $"missing key '{s.Name}'");
                    }
                }
            }
            _o?.Append('}');
        }

        private void CheckKeys(Node v)
        {
            var seen = new HashSet<string>();
            foreach (Node m in v.Items)
            {
                string key = Str(m.Key);
                if (Names.Project(key).Length == 0) throw Fail(m.KeyPos, $"key '{key}' projects to an empty name");
                if (!seen.Add(key)) throw Fail(m.KeyPos, $"duplicate key '{key}'");
            }
        }

        private void CheckUtf8(Node v, bool nested = false)
        {
            if (v.Kind == NodeKind.Str && v.Bad >= 0) throw Fail(v.Bad, "invalid UTF-8 in a string");
            for (int k = 0; nested && k < v.Items.Count; k++)
            {
                _path.Add(v.Kind == NodeKind.Obj ? new Seg(Str(v.Items[k].Key), 0) : new Seg(null, k));
                CheckUtf8(v.Items[k], true);
                _path.RemoveAt(_path.Count - 1);
            }
        }

        /// <summary>What __load_lax puts where the file has nothing: zeros, and empty strings.</summary>
        private void Fill(long off, CType t)
        {
            if (_o != null) { FillCxx(t); return; }
            switch (Classify(t))
            {
                case Class.Text: Pointer(off, []); break;
                case Class.Array: for (long k = 0; k < t.Count; k++) Fill(off + k * t.Base!.Size, t.Base!); break;
                case Class.Struct: foreach (Slot s in Slots(t)) if (s.Bits == null) Fill(off + s.Offset, s.Ty); break;
            }
        }

        private void Raw(long off, CType t, Node v, Field? bits)
        {
            Class c = Classify(t);
            if (c is Class.Text or Class.Chars or Class.View) { PutText(off, t, bits, v.Text, v.Pos, v.Len); return; }
            if (v.Text.Length == 0)
            {
                if (_lax) { Fill(off, t); return; }
                throw Fail(v.Pos, $"empty cell (expected {Expected(t)})");
            }
            ReadOnlyMemory<byte> s = v.Text.Trim(" \t"u8);
            if (c == Class.Bool)
            {
                string w = Str(s).ToLowerInvariant();
                if (w is not ("true" or "false")) throw Fail(v.Pos, $"expected true or false, got '{Str(v.Text)}'", v.Len);
                PutBits(off, t, bits, w == "true" ? 1UL : 0);
                return;
            }
            if (c is not (Class.Int or Class.Float or Class.Enum)) throw Fail(v.Pos, $"{v.Noun} cannot fill '{Shown(t)}'", v.Len);
            NumberText n = NumberText.Scan(s.Span, NumberText.Rules.Plus | NumberText.Rules.LeadingZeros);
            if (n.Error != NumberError.None || n.Length != s.Length)
            {
                if (_o != null && c != Class.Enum) throw Fail(v.Pos, $"expected {Expected(t)}, got '{Str(v.Text)}'", v.Len);
                PutText(off, t, bits, s, v.Pos, v.Len);
            }
            else if (n.IsFloat) Floating(off, t, bits, s, v.Pos, s.Length);
            else if (n.Over || (n.Negative && n.Magnitude > 1UL << 63)) throw Fail(v.Pos, "integer out of the 64-bit range", v.Len);
            else Integer(off, t, bits, n.Negative, n.Magnitude, v.Pos, s);
        }

        /// <summary>A file that no plugin reads: its bytes.</summary>
        private void Blob(long off, CType t)
        {
            if (_o != null) { BlobCxx(t); return; }
            string ext = Path.GetExtension(_file.Path);
            bool bytes = t.Kind == TypeKind.Array && t.Base!.Kind is TypeKind.Char or TypeKind.SChar or TypeKind.UChar && t.Base.Enum == null;
            if (!bytes && ext.Length > 1)
                throw TypeError($"no plugin of this ftlc reads '{ext}' files: without one a file loads only as bytes, not as '{Shown(t)}' (FTLC built with plugins reads .json, .csv and .toml)");
            if (!bytes) throw TypeError($"a binary file loads into a byte array, std::array / std::span of bytes or std::string_view, not '{Shown(t)}'");
            if (t.Count != _file.Bytes.Length) throw TypeError($"the file has {_file.Bytes.Length} bytes, '{Shown(t)}' holds {t.Count}");
            _file.Bytes.CopyTo(To(off));
        }

        // ---- a type for auto ----

        private sealed record Inferred(NodeKind Kind, int Pos)
        {
            public bool Optional { get; init; }
            public bool Negative { get; init; }
            public int Count { get; init; }
            public Inferred? Elem { get; init; }
            public List<(string Name, Inferred Ty)> Fields { get; init; } = [];
        }

        private CType Auto(Plugin? plugin, Node? doc)
        {
            if (_o != null) return AutoCxx(plugin, doc);
            if (plugin == null) throw p.Err(at, "auto: a C __load of a binary file needs a declared type (unsigned char[])");
            if (doc!.Kind == NodeKind.Arr) throw p.Err(at, $"auto: a C __load of a {plugin.Name.ToUpperInvariant()}{(plugin.Name == "csv" ? " file (an array)" : " array")} needs a declared type");
            return Made(Infer(doc));
        }

        private CompileError CannotInfer(int pos, string why) => Fail(pos, $"cannot infer a type; declare one ({why})");

        private Inferred Infer(Node v)
        {
            switch (v.Kind)
            {
                case NodeKind.Arr:
                    if (v.Items.Count == 0 && v.Item != null) return new Inferred(NodeKind.Arr, v.Pos) { Elem = Infer(v.Item) };
                    if (v.Items.Count == 0) throw CannotInfer(v.Pos, "an empty array");
                    Inferred? e = null;
                    for (int k = 0; k < v.Items.Count; k++)
                    {
                        _path.Add(new Seg(null, k));
                        Inferred i = Infer(v.Items[k]);
                        e = e == null ? i : Unify(e, i, v.Items[k].Pos);
                        _path.RemoveAt(_path.Count - 1);
                    }
                    return new Inferred(NodeKind.Arr, v.Pos) { Count = v.Items.Count, Elem = e };
                case NodeKind.Obj:
                    var fields = new List<(string, Inferred)>();
                    var seen = new HashSet<string>();
                    foreach (Node m in v.Items)
                    {
                        string key = Str(m.Key), name = Names.Field(key);
                        if (name.Length == 0) throw Fail(m.KeyPos, $"key '{key}' projects to an empty name");
                        if (!seen.Add(name)) throw Fail(m.KeyPos, $"duplicate key '{key}' (field '{name}')");
                        _path.Add(new Seg(name, 0));
                        fields.Add((name, Infer(m)));
                        _path.RemoveAt(_path.Count - 1);
                    }
                    return new Inferred(NodeKind.Obj, v.Pos) { Fields = fields };
                default:
                    CheckUtf8(v);
                    return new Inferred(v.Kind == NodeKind.Raw ? NodeKind.Str : v.Kind, v.Pos) { Negative = v.Kind == NodeKind.Int && (long)v.Bits < 0 };
            }
        }

        private Inferred Unify(Inferred a, Inferred b, int pos)
        {
            if (a.Kind == NodeKind.Null) return b with { Optional = true };
            if (b.Kind == NodeKind.Null) return a with { Optional = true };
            static bool Numeric(NodeKind k) => k is NodeKind.Int or NodeKind.UInt or NodeKind.Float;
            bool optional = a.Optional || b.Optional;
            if (a.Kind == NodeKind.Arr && b.Kind == NodeKind.Arr)
                return a.Count != b.Count ? throw CannotInfer(pos, "arrays of different lengths") : a with { Elem = Unify(a.Elem!, b.Elem!, pos), Optional = optional };
            if (a.Kind == NodeKind.Obj && b.Kind == NodeKind.Obj)
            {
                var fields = new List<(string, Inferred)>();
                foreach (var (n, t) in a.Fields) fields.Add((n, b.Fields.Find(f => f.Name == n).Ty is { } o ? Unify(t, o, pos) : t with { Optional = true }));
                foreach (var (n, t) in b.Fields) if (!a.Fields.Exists(f => f.Name == n)) fields.Add((n, t with { Optional = true }));
                return a with { Fields = fields, Optional = optional };
            }
            if (a.Kind == b.Kind) return a with { Negative = a.Negative || b.Negative, Optional = optional };
            if (!Numeric(a.Kind) || !Numeric(b.Kind)) throw CannotInfer(pos, $"{Noun(a.Kind)} and {Noun(b.Kind)} in one array");
            if (a.Kind == NodeKind.Float || b.Kind == NodeKind.Float) return new Inferred(NodeKind.Float, a.Pos) { Optional = optional };
            return a.Negative || b.Negative ? throw CannotInfer(pos, "integers beyond both the i64 and the u64 range") : new Inferred(NodeKind.UInt, a.Pos) { Optional = optional };
        }

        private static string Noun(NodeKind k) => k switch
        {
            NodeKind.Null => "null", NodeKind.Bool => "a boolean", NodeKind.Int or NodeKind.UInt => "an integer", NodeKind.Float => "a number",
            NodeKind.Arr => "an array", NodeKind.Obj => "an object", _ => "a string",
        };

        private CType Made(Inferred i)
        {
            if (_o != null) return MadeCxx(i);
            if (i.Kind == NodeKind.Null) throw CannotInfer(i.Pos, "a value that is null everywhere");
            CType t = i.Kind switch
            {
                NodeKind.Bool => CType.Bool, NodeKind.Int => CType.Long, NodeKind.UInt => CType.ULong, NodeKind.Float => CType.Double,
                NodeKind.Arr => CType.ArrayOf(Made(i.Elem!), i.Count), NodeKind.Obj => Struct(i.Fields), _ => CType.Char.With(Quals.Const).Ptr,
            };
            return i.Optional ? throw Fail(i.Pos, "a value that is missing or null somewhere needs an optional: declare the type") : t;
        }

        private CType Struct(List<(string Name, Inferred Ty)> fields)
        {
            var s = new StructDef { Name = "__load_struct_" + p._anon++, Complete = true };
            foreach (var (name, i) in fields)
            {
                CType t = Made(i);
                long off = (s.Size + t.Align - 1) / t.Align * t.Align;
                s.Fields.Add(new Field { Name = p._names.Intern(name), Ty = t, Offset = off });
                (s.Size, s.Align) = (off + t.Size, Math.Max(s.Align, t.Align));
            }
            s.Size = (s.Size + s.Align - 1) / s.Align * s.Align;
            return new CType(TypeKind.Struct) { Struct = s };
        }
    }

    /// <summary>The enumeration constants in scope, for a name in a file that fills an int.</summary>
    private List<(string Name, long Value)> VisibleConstants()
    {
        var l = new List<(string, long)>();
        for (int k = 0; k < _syms.Length; k++) if (_syms[k] is { Kind: SymKind.EnumConst, Runtime: false } s) l.Add((_names.Name(k), s.Value));
        return l;
    }
}
