using System.Globalization;
using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

// __load in C++: the file becomes an initializer in C++, which is read in the call's place. So all that a braced list can fill,
// constant expressions among it, works as for one that is written by hand. (src/plugin/load.cpp writes the object's bytes.)
public sealed partial class Parser
{
    private int _loadNames;

    /// <summary>At '= __load(...)': the initializer that it stands for.</summary>
    private Given LoadInit(CType t, string name)
    {
        Advance();
        var l = new Loader(this, P, name, true);
        Token[] init = l.Initializer(t);
        return At(new Src(init, 0), _scope, () => ReadInit(t));
    }

    private bool AtLoadInit => K == Tok.Assign && !_lib && _t[_i + 1].Kind == Tok.Ident && IsLoad(_t[_i + 1].Sym) && LoadFollows();

    private bool LoadFollows()
    {
        _i++;
        bool yes = AtLoad;
        _i--;
        return yes;
    }

    private Token[] LoadTokens(string text, int pos)
    {
        Token[] t = Lexer.Lex(new SourceFile("<load>", Encoding.UTF8.GetBytes(text), pos, data: true), _names, _map, true);
        for (int k = 0; k < t.Length; k++) t[k].Pos = pos;
        return ForCxx(t, _names);
    }

    private string LoadName(string what) => $"__load_{what}_{_loadNames++}";

    private sealed partial class Loader
    {
        private StringBuilder? _o;          // the initializer; null in C
        private bool _typed;                // the next list says its type
        private bool _bytes;
        private readonly Dictionary<CType, string> _typeNames = [];

        public Loader(Parser p, int at, string root, bool cxx) : this(p, at, root) => _o = cxx ? new StringBuilder() : null;

        public Token[] Initializer(CType t)
        {
            bool auto = AutoIn(t) != null;
            if (auto && t.Unq.Kind != TypeKind.Auto) throw TypeError($"'{TypeText(t)}' cannot be loaded: declare the type, or 'auto'");
            var v = new Var { Name = root, Ty = t };
            _typed = auto;
            Run(v, auto);
            return Embedded(p.LoadTokens($"= {_o} ;", at));
        }

        private string Shown(CType t) => _o != null ? TypeText(t) : t.ToString();

        // ---- types ----

        private bool IsStd(CType t, string name) => t.Kind == TypeKind.Struct && t.Struct!.X?.Tmpl is { Lib: true } m && p._names.Name(m.Name) == name;

        private Class ClassifyCxx(CType t)
        {
            if (t.Bits != 0) throw TypeError("loading a _BitInt is not supported by FTLC yet");
            if (t.Enum != null) return Class.Enum;
            switch (t.Kind)
            {
                case TypeKind.Bool: return Class.Bool;
                case >= TypeKind.Char and <= TypeKind.ULLong: return Class.Int;
                case TypeKind.Float or TypeKind.Double or TypeKind.LDouble: return Class.Float;
                case TypeKind.Ptr when t.Base!.Kind == TypeKind.Char && t.Base.Const: return Class.Text;
                case TypeKind.Ptr: throw TypeError($"a pointer other than 'const char*' cannot be loaded ('{Shown(t.Unq)}')");
                case TypeKind.Array: return t.Base!.Kind == TypeKind.Char ? Class.Chars : Class.Array;
                case TypeKind.Ref or TypeKind.RRef: throw TypeError($"a reference cannot be loaded ('{Shown(t)}')");
                case TypeKind.Struct when IsClass(t): break;
                default: throw TypeError($"type '{Shown(t.Unq)}' cannot be loaded");
            }
            if (IsStd(t, "basic_string_view") && Info(t).Args[0].Ty!.Kind == TypeKind.Char) return Class.View;
            if (IsStd(t, "array")) return Class.StdArray;
            if (IsStd(t, "span")) return Class.Span;
            if (IsStd(t, "optional")) return Class.Optional;
            string shown = Shown(t.Unq);
            ClassInfo x = Info(t);
            if (x.Tmpl is { Lib: true } lib)
            {
                string n = p._names.Name(lib.Name);
                if (n is "basic_string" or "vector" or "map" or "unordered_map" or "set" or "unordered_set" or "multimap" or "multiset" or "list" or "deque" or "unique_ptr" or "shared_ptr" or "forward_list" or "function")
                    throw TypeError($"'{shown}' allocates; use std::string_view / an array or std::span");
                if (n == "variant") throw TypeError("std::variant cannot be loaded");
            }
            if (x.Union) throw TypeError($"a union cannot be loaded ('{shown}')");
            p.Complete(t);
            if (x.Polymorphic) throw TypeError($"'{shown}' has virtual functions (not an aggregate)");
            if (x.Bases.Count > 0) throw TypeError($"'{shown}' has base classes (loading a class with bases is not supported by FTLC yet)");
            if (x.UserCtor) throw TypeError($"'{shown}' has user-declared constructors (not an aggregate)");
            if (!x.Aggregate) throw TypeError($"'{shown}' has private or protected members (not an aggregate)");
            return Class.Struct;
        }

        private CType? Element(CType t) => t.Kind == TypeKind.Array ? t.Base : _o != null && Classify(t) is Class.StdArray or Class.Span ? Info(t).Args[0].Ty : null;

        private long Count(CType t) => t.Kind == TypeKind.Array ? t.Count : Classify(t) == Class.StdArray ? Info(t).Args[1].C.I : -1;

        /// <summary>A name for a type, at any place.</summary>
        private string NameOf(CType t)
        {
            if (_typeNames.TryGetValue(t.Unq, out string? n)) return n;
            _typeNames.Add(t.Unq, n = p.LoadName("type"));
            p._global.Put(p.N(n), new Sym { Kind = SK.Type, Ty = t.Unq, User = true });
            return n;
        }

        /// <summary>In front of a list, where the type is not known from around it.</summary>
        private string TypeName(CType t)
        {
            if (!_typed) return "";
            _typed = false;
            return NameOf(t);
        }

        // ---- values ----

        private void WriteInt(CType t, ulong v)
        {
            _typed = false;
            if (t.Kind == TypeKind.Bool) _o!.Append(v != 0 ? "true" : "false");
            else if (t.Unq == CType.Int) _o!.Append(CultureInfo.InvariantCulture, $"(int){(uint)v}U");
            else _o!.Append('(').Append(NameOf(t)).Append(')').Append(v).Append("ULL");
        }

        private void WriteFloat(CType t, string literal)
        {
            _typed = false;
            _o!.Append('(').Append(NameOf(t)).Append(')').Append(literal);
        }

        private void WriteFloat(CType t, double d)
        {
            _typed = false;
            _o!.Append('(').Append(NameOf(t)).Append(')').Append(double.IsNegative(d) ? "-" : "");
            d = Math.Abs(d);
            if (double.IsNaN(d)) _o.Append("__builtin_nan(\"\")");
            else if (double.IsInfinity(d)) _o.Append("__builtin_inf()");
            else
            {
                string s = d.ToString("R", CultureInfo.InvariantCulture);
                _o.Append(s).Append(s.AsSpan().IndexOfAny('E', '.') < 0 ? ".0" : "");
            }
        }

        private void Quote(ReadOnlySpan<byte> s)
        {
            _typed = false;
            _o!.Append(Encoding.UTF8.GetString(Code.Quote(s)));
        }

        private void WriteView(CType t, ReadOnlySpan<byte> s)
        {
            _o!.Append(NameOf(t)).Append('{');
            Quote(s);
            _o.Append(CultureInfo.InvariantCulture, $", {s.Length}}}");
        }

        private void WriteElements(CType t, Node v)
        {
            Class c = Classify(t);
            CType e = Element(t)!;
            long n = Count(t);
            if (c != Class.Span && n >= 0 && n != v.Items.Count) throw Fail(v.Pos, $"expected an array of {n} elements, got {v.Items.Count}");
            List(t, v.Items.Count, k =>
            {
                _path.Add(new Seg(null, k));
                Build(0, e, v.Items[k], null);
                _path.RemoveAt(_path.Count - 1);
            });
        }

        /// <summary>The elements of an array, or of the one that a span is of.</summary>
        private void List(CType t, int n, Action<int> element)
        {
            Class c = Classify(t);
            StringBuilder outer = _o!;
            bool typed = _typed && c != Class.Array;
            _typed = false;
            if (typed || c == Class.Span) outer.Append(NameOf(t));
            if (n == 0 && c != Class.Array) { outer.Append("{}"); return; }
            if (c == Class.Span) _o = new StringBuilder();
            _o!.Append(c == Class.StdArray ? "{{" : "{");
            for (int k = 0; k < n; k++)
            {
                element(k);
                _o.Append(k % 16 == 15 ? ",\n" : ", ");
            }
            _o.Append(c == Class.StdArray ? "}}" : "}");
            if (c != Class.Span) return;
            string name = Hidden(CType.ArrayOf(Element(t)!, _bytes ? _file.Bytes.Length : n), Embedded(p.LoadTokens($"= {_o} ;", at)));
            _o = outer;
            _o.Append('{').Append(name).Append('}');
        }

        /// <summary>An array that nothing else names.</summary>
        private string Hidden(CType t, Token[] init)
        {
            string name = p.LoadName("data");
            bool isConst = t.Base!.Const;
            var v = new Var { Name = name, Ty = t, Pos = at, Global = true, Static = true, Defined = true, X = new VarInfo { Constexpr = isConst, LazyInit = true, Scope = p._global, Home = p._global, Init = new Src(init, 0) } };
            p._prog.Globals.Add(v);
            p._global.Put(p.N(name), new Sym { Kind = SK.Var, V = v, User = true });
            return name;
        }

        /// <summary>What __load_lax puts where the file has nothing: zeros, and empty strings.</summary>
        private void FillCxx(CType t)
        {
            switch (Classify(t))
            {
                case Class.Text or Class.Chars: Quote([]); break;
                case Class.Struct:
                    _o!.Append(TypeName(t)).Append('{');
                    foreach (Slot s in Slots(t))
                    {
                        if (s.Union != 0) continue;
                        _o.Append('.').Append(s.Name).Append(" = ");
                        FillCxx(s.Ty);
                        _o.Append(", ");
                    }
                    _o.Append('}');
                    break;
                case Class.Array or Class.StdArray when !Plain(Element(t)!): List(t, (int)Count(t), _ => FillCxx(Element(t)!)); break;
                case Class.Int or Class.Enum: WriteInt(t, 0); break;
                case Class.Bool: WriteInt(t, 0); break;
                case Class.Float: WriteFloat(t, 0); break;
                default: _o!.Append(TypeName(t)).Append("{}"); break;
            }
        }

        private bool Plain(CType t) => Classify(t) switch
        {
            Class.Text => false, Class.Struct => Slots(t).TrueForAll(s => !s.HasInit && Plain(s.Ty)), Class.Array or Class.StdArray => Plain(Element(t)!), _ => true,
        };

        // ---- files ----

        private void BlobCxx(CType t)
        {
            Class c = Classify(t);
            byte[] b = _file.Bytes;
            if (c == Class.View) { WriteView(t, b); return; }
            CType? e = Element(t);
            bool bytes = e?.Unq is { } u && (u.Enum == null && u.Kind is TypeKind.Char or TypeKind.SChar or TypeKind.UChar || u.Enum is { Under.Kind: TypeKind.UChar, Name: "byte" });
            string ext = Path.GetExtension(_file.Path);
            if (ext.Length > 1 && (e == null || c is Class.Array && !bytes))
                throw TypeError($"no plugin of this ftlc reads '{ext}' files: without one a file loads only as bytes, not as '{Shown(t)}' (FTLC built with plugins reads .json, .csv and .toml)");
            if (e == null || c is Class.Array && !bytes) throw TypeError($"a binary file loads into a byte array, std::array / std::span of bytes or std::string_view, not '{Shown(t)}'");
            if (!bytes) throw TypeError($"a binary file loads into bytes (unsigned char, char, std::byte), not '{Shown(t)}'");
            if (Count(t) is >= 0 and var n && n != b.Length) throw TypeError($"the file has {b.Length} bytes, '{Shown(t)}' holds {n}");
            if (e.Unq.Enum != null) List(t, b.Length, k => WriteInt(e, b[k]));
            else
            {
                _bytes = true;
                List(t, b.Length > 0 ? 1 : 0, _ => _o!.Append(Data));
                _bytes = false;
            }
        }

        /// <summary>Stands for the bytes of the file: see <see cref="Embedded"/>.</summary>
        private const string Data = "__load_bytes";

        private Token[] Embedded(Token[] t)
        {
            int data = p.N(Data);
            for (int k = 0; k < t.Length; k++) if (t[k].Kind == Tok.Ident && t[k].Sym == data) (t[k].Kind, t[k].Sym) = (Tok.EmbedData, p._names.Intern(_file.Bytes));
            return t;
        }

        /// <summary>One element for each file.</summary>
        private void PatternCxx(CType t, string rel, string[] files, int lit, LoadContext c)
        {
            CType e = Element(t)!;
            if (Classify(t) != Class.Span && Count(t) is >= 0 and var n && n != files.Length) throw p.Err(lit, $"'{rel}' matches {files.Length} files, '{Shown(t)}' holds {n}");
            List(t, files.Length, k =>
            {
                _path.Add(new Seg(null, k));
                byte[] bytes = c.Files.Read(files[k]) ?? throw p.Err(lit, $"cannot load '{files[k]}': no such file");
                c.Loaded(files[k]);
                Plugin? plugin = Open(files[k], bytes, out Node? doc);
                if (plugin != null) doc = Shaped(plugin, doc!, e);
                Put(plugin, doc, 0, e);
                _path.RemoveAt(_path.Count - 1);
            });
        }

        // ---- a type for auto ----

        private CType AutoCxx(Plugin? plugin, Node? doc)
        {
            string made;
            if (plugin == null) made = "::std::span<const unsigned char>";
            else
            {
                Node typed;
                try { typed = plugin.Typed(_file, doc!); }
                catch (PluginError e) { throw Of(e); }
                made = TextOf(Infer(typed));
            }
            return Declared($"typedef {made} {{0}};");
        }

        private CType MadeCxx(Inferred i) => Declared($"typedef {TextOf(i)} {{0}};");

        /// <summary>The type that a declaration at the file's outermost level gives a new name.</summary>
        private CType Declared(string text)
        {
            string name = p.LoadName("struct");
            Token[] t = p.LoadTokens(text.Replace("{0}", name), at);
            foreach (string h in (ReadOnlySpan<string>)["string_view", "array", "optional", "span"])
                if (text.Contains("::std::" + h, StringComparison.Ordinal) && p.InSpace(p._std, p.N(h)) == null) throw TypeError($"std::{h} is not available (include its header)");
            return p.At(new Src(t, 0), p._global, () =>
            {
                (p._fn, p._state, p._this, p._unevaluated, p._pat) = (null, null, null, 0, false);
                p.TopDecl();
                return p._global.Find(p.N(name))!.Ty!;
            });
        }

        private string TextOf(Inferred i)
        {
            string t;
            switch (i.Kind)
            {
                case NodeKind.Null: throw CannotInfer(i.Pos, "a value that is null everywhere");
                case NodeKind.Bool: t = "bool"; break;
                case NodeKind.Int: t = "long"; break;
                case NodeKind.UInt: t = "unsigned long"; break;
                case NodeKind.Float: t = "double"; break;
                case NodeKind.Arr: t = $"::std::array<{TextOf(i.Elem!)}, {i.Count}>"; break;
                case NodeKind.Obj:
                    var s = new StringBuilder("struct {0} { ");
                    foreach (var (name, f) in i.Fields) s.Append(TextOf(f)).Append(' ').Append(name).Append("; ");
                    t = NameOf(Declared(s.Append("};").ToString()));
                    break;
                default: t = "::std::string_view"; break;
            }
            return i.Optional ? $"::std::optional<{t}>" : t;
        }
    }
}
