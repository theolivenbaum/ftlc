using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text;
using Ftlc.Plugins;
using Ftlc.Support;

namespace Ftlc.Front;

public sealed class Macro
{
    public required int Name;
    public int Pos;             // of the name in its #define
    public Token[] Body = [];
    public int[]? Params;       // null: object-like
    public bool Variadic;       // the last parameter takes the rest
    public bool Active;         // being expanded: its own name is not expanded again
    public Special Special;
    public bool Soft;           // a constant of a header: see Constants
}

public enum Special : byte { None, Line, File, Counter, Level, HasInclude, HasIncludeNext, HasEmbed, HasBuiltin, HasPlugin, HasFeature, HasAttribute, HasStdAttribute, BaseFile, Date, Time, Pragma, Poisoned }

/// <summary>Reads files for <c>#include</c>. The driver's answers come from disk; tests may use memory.</summary>
public interface IFileProvider { byte[]? Read(string path); }

public sealed class DiskFiles : IFileProvider
{
    public byte[]? Read(string path) => Support.Glob.Read(path) ?? (File.Exists(path) ? File.ReadAllBytes(path) : null);
}

public sealed partial class Preprocessor
{
    private struct Source
    {
        public Token[] Tokens;
        public int At, End;
        public Macro? Macro;    // the macro whose expansion this is
        public bool Barrier;    // reading stops here: an argument being expanded alone
        public bool IsFile;
    }

    private struct Cond { public bool Active, Taken; }

    private readonly Interner _names;
    private readonly SourceMap _map;
    private readonly IFileProvider _files;
    private readonly IReadOnlyList<string> _includeDirs;
    private Dictionary<int, Macro> _macros = [];
    private readonly Dictionary<int, Stack<Macro?>> _pushed = [];

    public void Undefine(string name) => _macros.Remove(_names.Intern(name));
    private Source[] _stack = new Source[64];
    private int _depth;
    private List<Token> _out = [];
    private readonly HashSet<string> _once = [];
    private int _counter, _includeDepth;
    private bool _headerMacros;
    private readonly int _define, _undef, _include, _ifdef, _ifndef, _elif, _endif, _elifdef, _elifndef, _error,
        _warning, _pragma, _line, _defined, _vaArgs, _vaOpt, _onceName, _pack, _push, _pop, _includeNext, _embed;
    private static readonly byte[] Space = " "u8.ToArray();

    public Preprocessor(Interner names, SourceMap map, IFileProvider files, IReadOnlyList<string> includeDirs)
    {
        (_names, _map, _files, _includeDirs) = (names, map, files, includeDirs);
        _define = names.Intern("define"); _undef = names.Intern("undef"); _include = names.Intern("include");
        _embed = names.Intern("embed");
        _includeNext = names.Intern("include_next");
        _ifdef = names.Intern("ifdef"); _ifndef = names.Intern("ifndef"); _elif = names.Intern("elif");
        _endif = names.Intern("endif"); _elifdef = names.Intern("elifdef"); _elifndef = names.Intern("elifndef");
        _error = names.Intern("error"); _warning = names.Intern("warning"); _pragma = names.Intern("pragma");
        _line = names.Intern("line"); _defined = names.Intern("defined"); _vaArgs = names.Intern("__VA_ARGS__");
        _vaOpt = names.Intern("__VA_OPT__"); _onceName = names.Intern("once"); _pack = names.Intern("pack");
        _push = names.Intern("push"); _pop = names.Intern("pop");
        DefineAll(TargetMacros.Predefined);
        foreach (var (n, s) in new[] { ("__LINE__", Special.Line), ("__FILE__", Special.File), ("__COUNTER__", Special.Counter), ("__INCLUDE_LEVEL__", Special.Level),
                     ("__has_include", Special.HasInclude), ("__has_builtin", Special.HasBuiltin), ("__has_ftlc_plugin", Special.HasPlugin), ("__has_include_next", Special.HasIncludeNext), ("__has_embed", Special.HasEmbed),
                     ("__has_feature", Special.HasFeature), ("__has_extension", Special.HasFeature), ("__BASE_FILE__", Special.BaseFile),
                     ("__has_attribute", Special.HasAttribute), ("__has_c_attribute", Special.HasStdAttribute), ("__has_cpp_attribute", Special.HasStdAttribute),
                     ("__DATE__", Special.Date), ("__TIME__", Special.Time), ("_Pragma", Special.Pragma) })
        {
            int id = names.Intern(n);
            _macros[id] = new Macro { Name = id, Special = s };
        }
    }

    /// <summary>The standard headers' macros. The type-generic ones are left out for the runtime, which defines the
    /// functions of those names.</summary>
    public void DefineHeaderMacros(bool generic = true)
    {
        if (_headerMacros) return;
        _headerMacros = true;
        if (!Target.Current.CharSigned) DefineAll(["CHAR_MIN 0", "CHAR_MAX 255"], keep: true);
        DefineAll(TargetMacros.Headers, keep: true, constants: true);
        DefineAll(Resource.Lines(Target.Current.Arch == Arch.A64 ? "hdr/arch-a64" : "hdr/arch-x64"), keep: true);
        if (Cxx) { NotInCxx(); return; }
        if (generic) DefineAll(Resource.Lines("hdr/generic"), keep: true);
    }

    private void DefineAll(string[] lines, bool keep = false, bool constants = false)
    {
        // Each file of a program defines the same ones.
        var key = (lines, Cxx, constants && Constants);
        if (!_map.Macros.TryGetValue(key, out Macro[]? all))
        {
            SourceFile f = _map.Add("<built-in>", Encoding.UTF8.GetBytes(string.Join('\n', lines)));
            Token[] t = Lexer.Lex(f, _names, _map, Cxx);
            var l = new List<Macro>();
            for (int i = 0; t[i].Kind != Tok.Eof;) l.Add(Defined(t, ref i, int.MaxValue, constants && Constants));
            _map.Macros[key] = all = [.. l];
        }
        foreach (Macro m in all)
            if (keep) _macros.TryAdd(m.Name, m);
            else _macros[m.Name] = m;
    }

    /// <summary>A command-line <c>-D</c>: <c>NAME</c> or <c>NAME=text</c>.</summary>
    public void Define(string d)
    {
        int eq = d.IndexOf('=');
        DefineAll([eq < 0 ? d + " 1" : d[..eq] + " " + d[(eq + 1)..]]);
    }

    public Token[] Run(params ReadOnlySpan<SourceFile> files)
    {
        (_out, _map.Scratch) = (_map.Scratch ?? [], null);
        _out.Clear();
        _base = files[^1].Base;
        if (Cxx) CxxMacros();
        foreach (SourceFile f in files) ProcessFile(f);
        if (!Verbatim && !Cxx) Demote(_out);
        if (Cxx && _names.Find("__load"u8) >= 0 | _names.Find("__load_lax"u8) >= 0) foreach (string h in (ReadOnlySpan<string>)["string_view", "array", "optional", "span"]) SupportHeader(h);
        if (Cxx) { Imports(); if (Plugin.AnyCollects) Collects(); else NoCollects(); }
        if (_plugins != null) AddSupport();
        _out.Add(new Token { Kind = Tok.Eof, Flags = TokFlags.LineStart, Pos = files[^1].Base + files[^1].Text.Length });
        Token[] all = [.. _out];
        _map.Scratch = _out;
        _out = [];
        return all;
    }

    // ---- files and directives ----

    private void ProcessFile(SourceFile f)
    {
        if (++_includeDepth > 200) throw _map.Error(f.IncludedAt, "#include nested too deeply");
        int bottom = _depth;
        Token[] tokens = TokensOf(f, out int count, out bool rented);
        Push(new Source { Tokens = tokens, End = count - 1, IsFile = true, Barrier = true });
        Stack<Cond> outer = _conds, conds = _conds = new();
        int opened = _opened.Count;
        while (true)
        {
            // Expansions that are used up go first: a '#' that follows one on the next line is a directive.
            while (_stack[_depth - 1] is { Barrier: false } x && x.At >= x.End)
            {
                if (x.Macro is { } m) m.Active = false;
                _depth--;
            }
            ref Source s = ref _stack[_depth - 1];
            if (s.IsFile && s.At < s.End && s.Tokens[s.At].Kind == Tok.Hash && s.Tokens[s.At].LineStart)
            {
                _hard = true;
                Directive(f, conds);
                continue;
            }
            Token t = Next();
            if (t.Kind == Tok.Eof) break;
            _hard = false;
            if (t.Kind == Tok.Ident)
            {
                _soft = false;
                if (Expand(t)) continue;
                if (_soft) t.Flags |= TokFlags.Constant;
            }
            if (t.Kind == Tok.Literal) { ExpandLiteral(t); continue; }
            _out.Add(t);
        }
        _depth = bottom;
        _conds = outer;
        if (conds.Count > 0) throw _map.Error(_opened[^1], "unterminated #if");
        _opened.RemoveRange(opened, _opened.Count - opened);
        _includeDepth--;
        if (rented) System.Buffers.ArrayPool<Token>.Shared.Return(tokens);
    }

    /// <summary>A file's tokens: of a text that was lexed before those, at the file's place, in a rented array.</summary>
    private Token[] TokensOf(SourceFile f, out int count, out bool rented)
    {
        SourceFile first = f.Same ?? f;
        rented = false;
        if (first.Tokens is not { } known)
        {
            Token[] t = Lexer.Lex(f, _names, _map, Cxx);
            count = t.Length;
            if (first == f) (f.Tokens, f.Guard) = (t, GuardOf(t));
            return t;
        }
        count = known.Length;
        Token[] copy = System.Buffers.ArrayPool<Token>.Shared.Rent(count);
        int by = f.Base - first.Base;
        for (int k = 0; k < known.Length; k++) { copy[k] = known[k]; copy[k].Pos += by; }
        rented = true;
        return copy;
    }

    /// <summary>The name when all of a file is between #ifndef NAME and its #endif; else -1.</summary>
    private int GuardOf(Token[] t)
    {
        if (t.Length < 5 || t[0].Kind != Tok.Hash || t[1].LineStart || t[1].Kind != Tok.Ident || t[1].Sym != _ifndef || t[2].Kind != Tok.Ident || t[2].LineStart || !t[3].LineStart) return -1;
        int depth = 1;
        for (int k = 3; k < t.Length - 1; k++)
        {
            if (t[k].Kind != Tok.Hash || !t[k].LineStart || t[k + 1].LineStart || t[k + 1].Kind != Tok.Ident) continue;
            int n = t[k + 1].Sym;
            if (n == (int)Kw.If || n == _ifdef || n == _ifndef) depth++;
            else if (n == _endif)
            {
                if (--depth > 0) continue;
                for (k += 2; k < t.Length && t[k].Kind != Tok.Eof; k++) if (t[k].LineStart) return -1;
                return t[2].Sym;
            }
            else if (depth == 1 && (n == _elif || n == (int)Kw.Else || n == _elifdef || n == _elifndef)) return -1;
        }
        return -1;
    }

    private void Push(in Source s)
    {
        if (_depth == _stack.Length) Array.Resize(ref _stack, _depth * 2);
        _stack[_depth++] = s;
        if (s.Macro is { } m) m.Active = true;
    }

    /// <summary>The next token, not expanded. Ends (Eof) at the innermost barrier without popping it.</summary>
    private Token Next()
    {
        while (true)
        {
            ref Source s = ref _stack[_depth - 1];
            if (s.At < s.End)
            {
                Token t = s.Tokens[s.At];
                // A directive inside a macro's arguments: only conditionals and definitions make sense there.
                if (s.IsFile && t.Kind == Tok.Hash && t.LineStart && _collecting) { Directive(null, _conds); continue; }
                s.At++;
                if (t.Kind == Tok.Placemarker) { _space |= t.Space; continue; }
                if (_space) { t.Flags |= TokFlags.Space; _space = false; }
                return t;
            }
            if (s.Barrier) return new Token { Kind = Tok.Eof };
            if (s.Macro is { } m) m.Active = false;
            _depth--;
        }
    }

    private int _base;                      // of the main file
    private bool _collecting;
    private bool _space;                    // of an expansion to nothing, for the token after it
    private Stack<Cond> _conds = new();     // of the current file
    private readonly List<int> _opened = [];    // the #ifs that are open

    private void Directive(SourceFile? file, Stack<Cond> conds)
    {
        ref Source s = ref _stack[_depth - 1];
        Token[] t = s.Tokens;
        int i = s.At + 1, end = i;
        while (end < s.End && !t[end].LineStart) end++;
        s.At = end;
        if (i == end) return;
        Token d = t[i++];
        int n = d.Kind == Tok.Ident ? d.Sym : -1;
        if (n == (int)Kw.If || n == _ifdef || n == _ifndef)
        {
            bool v = n == (int)Kw.If ? Condition(t.AsSpan(i, end - i), d.Pos) : (_macros.ContainsKey(NameAt(t, i, end, d)) == (n == _ifdef));
            conds.Push(new Cond { Active = v, Taken = v });
            _opened.Add(d.Pos);
            if (!v) Skip(conds);
        }
        else if (n == _elif || n == (int)Kw.Else || n == _elifdef || n == _elifndef)
        {
            if (conds.Count == 0) throw _map.Error(d.Pos, "#else or #elif without #if");
            Skip(conds);        // the group before was taken
        }
        else if (n == _endif)
        {
            if (conds.Count == 0) throw _map.Error(d.Pos, "#endif without #if");
            conds.Pop();
            _opened.RemoveAt(_opened.Count - 1);
        }
        else if (n == _define) { int at = i; Define(t, ref at, false, end); }
        else if (n == _undef) _macros.Remove(NameAt(t, i, end, d));
        else if (n == _include || n == _includeNext) Include(t.AsSpan(i, end - i), d.Pos, n == _includeNext);
        else if (n == _embed) Embed(t.AsSpan(i, end - i), d.Pos);
        else if (n == _error)
        {
            CompileError e = _map.Error(d.Pos, "#error " + Spell(t.AsSpan(i, end - i)));
            if (Engine == null) throw e;
            Engine.Error(e.Diagnostic);
        }
        else if (n == _pragma)
        {
            if (Verbatim) _out.Add(new Token { Kind = Tok.Other, Flags = TokFlags.LineStart, Pos = d.Pos, Sym = _names.Intern("#pragma " + Spell(t.AsSpan(i, end - i))) });
            if (i < end && t[i].Sym == _onceName && t[i].Kind == Tok.Ident)
            {
                if (_map.Find(d.Pos) is { } f) _once.Add(Path.GetFullPath(f.Path));
            }
            else if (i < end && t[i].Sym == _pack && t[i].Kind == Tok.Ident) PragmaPack(t.AsSpan(i + 1, end - i - 1), d.Pos);
            else if (i + 2 < end && t[i].Kind == Tok.Ident && t[i + 1].Kind == Tok.LParen && t[i + 2].Kind == Tok.Str && _names.Name(t[i].Sym) is "push_macro" or "pop_macro")
            {
                int name = _names.Intern(Spell(t.AsSpan(i + 2, 1)).Trim('"'));
                if (!_pushed.TryGetValue(name, out Stack<Macro?>? stack)) _pushed[name] = stack = new();
                if (_names.Name(t[i].Sym)[1] == 'u') stack.Push(_macros.GetValueOrDefault(name));
                else if (stack.TryPop(out Macro? old)) { if (old != null) _macros[name] = old; else _macros.Remove(name); }
            }
            else if (i < end && t[i].Kind == Tok.Ident && _names.Name(t[i].Sym) is "scalar_storage_order" or "ms_struct") throw _map.Error(d.Pos, "FTLC does not support this #pragma (C# port)");
            else NamedPragma(t.AsSpan(i, end - i), d.Pos);
        }
        else if (n == _line || d.Kind == Tok.Num) LineDirective(t.AsSpan(d.Kind == Tok.Num ? i - 1 : i, end - (d.Kind == Tok.Num ? i - 1 : i)), d);
        else if (n == _warning) Engine?.Warning(Warn.Cpp, new Diagnostic(d.Pos, "#warning " + Spell(t.AsSpan(i, end - i))));
        else throw _map.Error(d.Pos, $"invalid preprocessing directive '#{Spell(t.AsSpan(i - 1, 1))}'");
    }

    /// <summary>Skips groups until one is taken or the #if ends. Entered after a taken group or a false condition.</summary>
    private void Skip(Stack<Cond> conds)
    {
        Cond c = conds.Pop();
        bool first = !c.Taken;
        ref Source s = ref _stack[_depth - 1];
        Token[] t = s.Tokens;
        int depth = 0;
        // After a taken group the current directive (#elif/#else) is already consumed: just skip to the next one.
        while (s.At < s.End)
        {
            if (t[s.At].Kind != Tok.Hash || !t[s.At].LineStart) { s.At++; continue; }
            int i = s.At + 1, end = i;
            while (end < s.End && !t[end].LineStart) end++;
            s.At = end;
            if (i == end || t[i].Kind != Tok.Ident) continue;
            int n = t[i].Sym;
            if (n == (int)Kw.If || n == _ifdef || n == _ifndef) depth++;
            else if (n == _endif) { if (depth-- == 0) { _opened.RemoveAt(_opened.Count - 1); return; } }
            else if (depth > 0 || !first) continue;
            else if (n == (int)Kw.Else
                     || (n == _elif && Condition(t.AsSpan(i + 1, end - i - 1), t[i].Pos))
                     || (n == _elifdef && _macros.ContainsKey(NameAt(t, i + 1, end, t[i])))
                     || (n == _elifndef && !_macros.ContainsKey(NameAt(t, i + 1, end, t[i]))))
            {
                conds.Push(new Cond { Active = true, Taken = true });
                return;
            }
        }
        throw _map.Error(_opened[^1], "unterminated #if");
    }

    private int NameAt(Token[] t, int i, int end, in Token d) =>
        i < end && t[i].Kind == Tok.Ident ? t[i].Sym : throw _map.Error(d.Pos, "macro name missing");

    private void Define(Token[] t, ref int i, bool keep, int end = int.MaxValue, bool constants = false)
    {
        Macro m = Defined(t, ref i, end, constants);
        if (keep) _macros.TryAdd(m.Name, m);
        else _macros[m.Name] = m;
    }

    private Macro Defined(Token[] t, ref int i, int end, bool constants)
    {
        int name = NameAt(t, i, Math.Min(end, t.Length), t[Math.Max(0, i - 1)]);
        i++;
        var m = new Macro { Name = name, Pos = t[i - 1].Pos };
        bool More(int k) => k < end && t[k].Kind != Tok.Eof && !t[k].LineStart;
        if (More(i) && t[i].Kind == Tok.LParen && !t[i].Space)
        {
            var ps = new List<int>();
            for (i++; More(i) && t[i].Kind != Tok.RParen; i++)
            {
                if (t[i].Kind == Tok.Comma) continue;
                if (t[i].Kind == Tok.Ellipsis)
                {
                    m.Variadic = true;
                    if (i == 0 || t[i - 1].Kind != Tok.Ident) ps.Add(_vaArgs);
                    continue;
                }
                if (t[i].Kind != Tok.Ident) throw _map.Error(t[i].Pos, "bad macro parameter list");
                ps.Add(t[i].Sym);
            }
            i++;
            m.Params = [.. ps];
        }
        int from = i;
        while (More(i)) i++;
        m.Body = t.AsSpan(from, i - from).ToArray();
        if (m.Params != null && Cxx && Array.Exists(m.Body, b => b.Kind == Tok.Literal)) m.Body = HolesInBody(m);
        m.Soft = constants && m.Params == null && IsConstant(m.Body);
        return m;
    }

    private void PragmaPack(ReadOnlySpan<Token> t, int pos)
    {
        // (), (n), (push), (push, n), (pop)
        int kind = 0, n = 0;
        foreach (ref readonly Token x in t)
        {
            if (x.Kind == Tok.Num) int.TryParse(_names.Name(x.Sym), out n);
            else if (x.Kind == Tok.Ident && x.Sym == _push) kind = 1;
            else if (x.Kind == Tok.Ident && x.Sym == _pop) kind = 2;
        }
        if (!Verbatim) _out.Add(new Token { Kind = Tok.PragmaPack, Sym = kind << 8 | n, Pos = pos });
    }

    private void Include(ReadOnlySpan<Token> rest, int pos, bool next)
    {
        if (rest.Length > 0 && rest[0].Kind is not (Tok.Str or Tok.Lt)) rest = ExpandList(rest);
        if (rest.Length == 0) throw _map.Error(pos, "#include expects a file name");
        string name;
        bool angled = rest[0].Kind == Tok.Lt;
        if (angled)
        {
            // The name's own characters, between < and >.
            int close = 1;
            while (close < rest.Length && rest[close].Kind != Tok.Gt) close++;
            name = Spell(rest[1..close]).Replace(" ", "");
        }
        else name = _names.Name(rest[0].Sym).Trim('"');
        if (Resolve(name, angled, pos, next, out int dir) is { } path)
        {
            Followed?.Add((pos, path));
            if (_once.Contains(Path.GetFullPath(path))) return;
            byte[] text = _files.Read(path)!;
            bool system = dir >= SystemFrom || _map.Find(pos) is { System: true };
            NoteHeader(path, system);
            if (!Verbatim && _map.Known(text, Cxx) is { Guard: > 0 } known && _macros.ContainsKey(known.Guard)) return;
            SourceFile f = _map.Add(path, text, cxx: Cxx);
            (f.IncludedAt, f.Dir, f.System) = (pos, dir, system);
            ProcessFile(f);
            return;
        }
        if (IsIntrinsics(name) && Target.Current.Arch == Arch.X64)
        {
            DefineHeaderMacros();
            if (_intrinsics) return;
            _intrinsics = true;
            SourceFile f = _map.Add("<immintrin.h>", Encoding.UTF8.GetBytes(string.Join('\n', Resource.Lines("hdr/x86intrin").Where(l => !l.Contains("__bf16 "))
                // Used there before they are declared. (Inline here too: else C has each file define them for all.)
                // In C++ too, where the text has classes: as in GCC, all operators of vectors work on them.
                .Select(l => GnuVector().Replace(l, "typedef $3 $1 __attribute__((vector_size($2), may_alias));"))
                .Select(l => l.StartsWith("typedef __m512i __m512i_u;", StringComparison.Ordinal) ? l + " inline __m512 _mm512_set1_ps(float); inline __m512d _mm512_set1_pd(double);" : l))
                // The program may not have the headers of these.
                .Replace(" memcpy(", " __builtin_memcpy(").Replace(" free(p)", " __builtin_free(p)").Replace(" aligned_alloc(", " __builtin_aligned_alloc(")));
            f.System = true;
            ProcessFile(f);
            // Some of these name functions of the text: they take the constant that has to be an immediate.
            DefineAll(Resource.Lines("hdr/x86macros"), keep: true);
            return;
        }
        if (name == "cpuid.h" && Target.Current.Arch == Arch.X64)
        {
            DefineHeaderMacros();
            DefineAll(Resource.Lines("hdr/cpuid"));
            return;
        }
        if (Cxx && CxxHeader(name)) return;
        if (IsBuiltinHeader(name))
        {
            if (Verbatim) _out.Add(new Token { Kind = Tok.Other, Flags = TokFlags.LineStart, Pos = pos, Sym = _names.Intern($"#include <{name}>") });
            _builtinRead.Add(name);
            if (!SmallHeader(name)) DefineHeaderMacros();
            OwnMacros(name);
            // Words that a header defines as macros in this standard; here they are keywords.
            foreach (var (w, since, header) in LaterWords)
                if (header == name && StdC < since) DefineAll([$"{w} {w}"], keep: true);
            if (name == "assert.h") RedefineAssert();
            return;
        }
        if (angled && SystemDirs.Exists(d => name.StartsWith(d, StringComparison.Ordinal)))
        {
            DefineHeaderMacros();
            OwnMacros(name);
            return;
        }
        throw NotFound(name, pos);
    }

    private void RedefineAssert()
    {
        int ndebug = _names.Intern("NDEBUG");
        DefineAll([_macros.ContainsKey(ndebug)
            ? "assert(...) ((void)0)"
            : Cxx ? "assert(...) ((__VA_ARGS__) ? (void)0 : (void)__ftl_assert_fail(#__VA_ARGS__, __builtin_ftl_assert_site(__FILE__), __LINE__))"
            : TargetMacros.Headers.First(l => l.StartsWith("assert(", StringComparison.Ordinal))]);
    }

    private static readonly Lazy<HashSet<string>> KnownHeaders = new(() => Target.Current.Os != Os.MacOS ? [.. Resource.Lines("hdr/names")]
        : [.. Resource.Lines("hdr/names").Except(LinuxHeaders.Split(' ')), .. AppleHeaders.Split(' ')]);
    private const string LinuxHeaders = "sys/epoll.h sys/eventfd.h sys/inotify.h sys/prctl.h sys/signalfd.h sys/timerfd.h sys/sysinfo.h sys/vfs.h sys/syscall.h syscall.h mqueue.h sys/auxv.h sys/ipc.h sys/shm.h sys/sem.h sys/msg.h",
        AppleHeaders = "TargetConditionals.h Availability.h AvailabilityMacros.h AvailabilityVersions.h mach-o/dyld.h xlocale.h mach/mach_time.h mach/mach.h mach/mach_init.h mach/task.h mach/vm_map.h mach/vm_statistics.h  "
            + "mach/semaphore.h mach/mach_error.h malloc/malloc.h os/lock.h machine/endian.h sys/event.h sys/sysctl.h libkern/OSByteOrder.h libkern/OSCacheControl.h crt_externs.h libproc.h CommonCrypto/CommonRandom.h CommonCrypto/CommonCryptoError.h";

    private bool _intrinsics;

    /// <summary>The header's vectors are structs, with operators for C++; in C they are GNU vectors, as with GCC: programs add, index and cast them.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^typedef struct (__m\d+[di]?) \{ _Alignas\((\d+)\) ([a-z ]+) __ftl_v[yz]?\[\d+\]; \} \1;")]
    private static partial System.Text.RegularExpressions.Regex GnuVector();

    /// <summary>The headers of the x86 intrinsics: all of them are one text.</summary>
    private static bool IsIntrinsics(string n) => n.EndsWith("intrin.h", StringComparison.Ordinal) && KnownHeaders.Value.Contains(n);

    /// <summary>A header of the system in one of these that is not known has the macros of all and no more.</summary>
    private static readonly List<string> SystemDirs =
        ["sys/", "linux/", "asm/", "net/", "netinet/", "netpacket/", "arpa/", "bits/", "gnu/", "ext/", "experimental/", "tr1/", "rpc/", "scsi/"];

    private static bool IsBuiltinHeader(string n) => KnownHeaders.Value.Contains(n) && (Target.Current.Arch == Arch.X64 || !IsIntrinsics(n) && n != "cpuid.h")
        || n.StartsWith("bits/", StringComparison.Ordinal) || n.StartsWith("linux/", StringComparison.Ordinal) && Target.Current.Os != Os.MacOS;


    // ---- expansion ----

    /// <summary>Starts the expansion of <paramref name="t"/> when it names a macro that applies here.</summary>
    private bool Expand(in Token t)
    {
        if ((t.Flags & TokFlags.NoExpand) != 0 || !_macros.TryGetValue(t.Sym, out Macro? m)) return false;
        if (Engine != null) _uses.TryAdd(t.Pos, m);
        if (m.Active)
        {
            _blocked = true;
            return false;
        }
        if (m.Special == Special.Poisoned) { Report(t.Pos, $"attempt to use poisoned \"{_names.Name(t.Sym)}\""); return false; }
        if (m.Special != Special.None) return ExpandSpecial(m, t);
        if (m.Soft && !_hard) { _soft = true; return false; }
        if (m.Params == null)
        {
            Token[] body = m.Body.Length == 0 ? [] : Array.Exists(m.Body, b => b.Kind == Tok.HashHash)
                ? Substitute(m, null, t.Pos) : At(m.Body, t);
            if (body.Length == 0) _space |= t.Space;
            Push(new Source { Tokens = body, End = body.Length, Macro = m });
            return true;
        }
        if (!PeekParen(t)) return false;
        List<Token>[] args = ReadArgs(m, t);
        Token[] sub = Substitute(m, args, t.Pos);
        if (sub.Length == 0) _space |= t.Space;
        else sub[0].Flags = (sub[0].Kind == Tok.Placemarker ? sub[0].Flags : sub[0].Flags & ~TokFlags.Space) | t.Flags & (TokFlags.Space | TokFlags.LineStart);
        Push(new Source { Tokens = sub, End = sub.Length, Macro = m });
        return true;
    }

    private bool _blocked;

    /// <summary>The body with the position and spacing of the name it replaces.</summary>
    private static Token[] At(Token[] body, in Token t)
    {
        var r = new Token[body.Length];
        for (int k = 0; k < r.Length; k++) { r[k] = body[k]; r[k].Pos = t.Pos; }
        r[0].Flags = r[0].Flags & ~TokFlags.Space | t.Flags & (TokFlags.Space | TokFlags.LineStart);
        return r;
    }

    /// <summary>Whether '(' comes next, looking past the ends of finished expansions; consumes it if so.</summary>
    private bool PeekParen(in Token name)
    {
        for (int d = _depth - 1; d >= 0; d--)
        {
            ref Source s = ref _stack[d];
            while (s.At < s.End && s.Tokens[s.At].Kind == Tok.Placemarker) s.At++;
            if (s.At < s.End)
            {
                if (s.Tokens[s.At].Kind != Tok.LParen) return false;
                while (_depth - 1 > d)
                {
                    if (_stack[_depth - 1].Macro is { } m) m.Active = false;
                    _depth--;
                }
                _stack[_depth - 1].At++;
                return true;
            }
            if (s.Barrier) return false;
        }
        return false;
    }

    private List<Token>[] ReadArgs(Macro m, in Token name)
    {
        int want = m.Params!.Length;
        var args = new List<List<Token>> { new() };
        bool outer = _collecting;
        _collecting = true;
        for (int depth = 0; ;)
        {
            Token t = Next();
            if (t.Kind == Tok.Eof)
                throw _map.Error(name.Pos, $"unterminated call of macro '{_names.Name(name.Sym)}'");
            if (t.LineStart) t.Flags = t.Flags & ~TokFlags.LineStart | TokFlags.Space;
            if (t.Kind == Tok.LParen) depth++;
            else if (t.Kind == Tok.RParen && depth-- == 0) break;
            else if (t.Kind == Tok.Comma && depth == 0 && !(m.Variadic && args.Count >= want)) { args.Add([]); continue; }
            if (t.Kind == Tok.Ident && _macros.TryGetValue(t.Sym, out Macro? x) && x.Active) t.Flags |= TokFlags.NoExpand;
            args[^1].Add(t);
        }
        _collecting = outer;
        if (want == 0 && args.Count == 1 && args[0].Count == 0) args.Clear();
        if (m.Variadic && args.Count == want - 1) args.Add([]);
        if (args.Count != want)
            throw _map.Error(name.Pos, $"macro '{_names.Name(name.Sym)}' takes {want} arguments, {args.Count} given");
        return [.. args];
    }

    private Token[] ExpandList(ReadOnlySpan<Token> list)
    {
        if (!HasMacro(list)) return list.ToArray();
        int bottom = _depth;
        bool outer = _collecting;
        _collecting = _space = false;
        Push(new Source { Tokens = list.ToArray(), End = list.Length, Barrier = true });
        var o = new List<Token>(list.Length * 2);
        while (true)
        {
            Token t = Next();
            if (t.Kind == Tok.Eof) break;
            _blocked = _soft = false;
            if (t.Kind == Tok.Ident)
            {
                if (Expand(t)) continue;
                if (_blocked) t.Flags |= TokFlags.NoExpand;
                if (_soft) t.Flags |= TokFlags.Constant;
            }
            else if (t.Kind == Tok.Literal) { ExpandLiteral(t); continue; }
            o.Add(t);
        }
        _depth = bottom;
        _collecting = outer;
        if (_space) o.Add(new Token { Kind = Tok.Placemarker, Flags = TokFlags.Space });
        _space = false;
        return [.. o];
    }

    private bool HasMacro(ReadOnlySpan<Token> list)
    {
        foreach (ref readonly Token t in list)
            if (t.Kind == Tok.Ident && _macros.ContainsKey(t.Sym) || t.Kind == Tok.Literal) return true;
        return false;
    }

    private ReadOnlySpan<byte> Text(in Token t) =>
        t.Kind == Tok.Ident && (t.Flags & TokFlags.Universal) is > 0 and var u ? _names.Bytes(_names.Spelled(t.Sym, (int)u >> 5)) : t.Kind is Tok.Ident or Tok.Num or Tok.Str or Tok.Char or Tok.Other or Tok.Literal ? _names.Bytes(t.Sym) : t.Kind == Tok.EmbedData ? EmbedText(_names.Bytes(t.Sym)) : (t.Flags & TokFlags.Digraph) != 0 ? Lexer.DigraphSpelling(t.Kind) : Lexer.Spelling(t.Kind);

    private Token Paste(in Token a, in Token b, int pos)
    {
        ReadOnlySpan<byte> x = Text(Hard(a)), y = Text(Hard(b));
        var text = new byte[x.Length + y.Length];
        x.CopyTo(text);
        y.CopyTo(text.AsSpan(x.Length));
        Token[] r = Lexer.Lex(new SourceFile("<paste>", text, pos), _names, _map, Cxx);
        if (r.Length != 2)
            throw _map.Error(pos, $"pasting \"{Encoding.UTF8.GetString(x)}\" and \"{Encoding.UTF8.GetString(y)}\" does not give a valid token");
        r[0].Pos = pos;
        r[0].Flags = a.Flags & TokFlags.Space | r[0].Flags & (TokFlags.Digraph | TokFlags.Universal);
        return r[0];
    }

    private Token Stringize(List<Token> arg, in Token at)
    {
        var o = new List<byte> { (byte)'"' };
        for (int k = 0; k < arg.Count; k++)
        {
            Token t = arg[k];
            if (k > 0 && t.Space) o.AddRange(Space);
            if (Body(t) is { } number) { foreach (Token n in number) o.AddRange(Text(n)); continue; }
            bool lit = t.Kind is Tok.Str or Tok.Char;
            foreach (byte b in Text(t))
            {
                if (lit && b is (byte)'"' or (byte)'\\' && lit) o.Add((byte)'\\');
                o.Add(b);
            }
        }
        o.Add((byte)'"');
        return new Token { Kind = Tok.Str, Flags = at.Flags & TokFlags.Space, Pos = at.Pos, Sym = _names.Intern(o.ToArray()) };
    }

    private string Spell(ReadOnlySpan<Token> ts)
    {
        var sb = new StringBuilder();
        for (int k = 0; k < ts.Length; k++)
        {
            if (k > 0 && ts[k].Space) sb.Append(' ');
            sb.Append(Encoding.UTF8.GetString(Text(ts[k])));
        }
        return sb.ToString();
    }

    private bool ExpandSpecial(Macro m, in Token t)
    {
        string text;
        Tok kind = Tok.Num;
        switch (m.Special)
        {
            case Special.Level: text = (_includeDepth - 1).ToString(); break;
            case Special.Line: text = _map.At(t.Pos).Line.ToString(); break;
            case Special.Counter: text = (_counter++).ToString(); break;
            case Special.File: kind = Tok.Str; text = "\"" + Mapped(_map.At(t.Pos).File).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; break;
            case Special.BaseFile: kind = Tok.Str; text = "\"" + Mapped(_map.At(_base).File).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; break;
            // Fixed, so that a build depends on its input alone.
            case Special.Date: kind = Tok.Str; text = "\"Jan  1 1970\""; break;
            case Special.Time: kind = Tok.Str; text = "\"00:00:00\""; break;
            default:
            {
                if (!PeekParen(t)) return false;
                var arg = new List<Token>();
                for (int depth = 0; ;)
                {
                    Token x = Next();
                    if (x.Kind == Tok.Eof) throw _map.Error(t.Pos, "missing ')'");
                    if (x.Kind == Tok.LParen) depth++;
                    if (x.Kind == Tok.RParen && depth-- == 0) break;
                    arg.Add(x);
                }
                if (m.Special == Special.Pragma) { PragmaOperator(arg, t.Pos); return true; }
                // A macro may give the name of an attribute.
                Token[] a = [.. arg];
                if (m.Special is Special.HasAttribute or Special.HasStdAttribute) a = [.. ExpandList(a)];
                text = m.Special == Special.HasPlugin ? a.Length > 0 && Plugins.Plugin.All.Any(p => p.Name == _names.Name(a[0].Sym)) ? "1" : "0" : Query(m.Special, a, t.Pos).ToString();
                break;
            }
        }
        var r = new Token { Kind = kind, Flags = t.Flags & (TokFlags.Space | TokFlags.LineStart), Pos = t.Pos, Sym = _names.Intern(text) };
        Push(new Source { Tokens = [r], End = 1 });
        return true;
    }

    /// <summary>The year and month of a standard attribute, as __has_cpp_attribute and __has_c_attribute give it.</summary>
    private static string StandardAttribute(string n, bool cxx) => (n, cxx) switch
    {
        ("nodiscard", true) => "201907L",
        ("maybe_unused" or "fallthrough", true) => "201603L",
        ("deprecated", true) => "201309L",
        ("noreturn" or "carries_dependency", true) => "200809L",
        ("likely" or "unlikely" or "no_unique_address", true) => "201803L",
        ("assume", true) => "202207L",
        ("nodiscard" or "maybe_unused" or "deprecated" or "fallthrough" or "noreturn" or "Noreturn" or "unsequenced" or "reproducible", false) => "202311L",
        _ => "0",
    };
    // ---- #if ----

    private bool Condition(ReadOnlySpan<Token> line, int pos) => Evaluate(line, pos) != 0;

    private long Evaluate(ReadOnlySpan<Token> line, int pos)
    {
        // "defined X" first, then macros, then every name left is 0.
        var t = new List<Token>(line.Length + 1);
        for (int k = 0; k < line.Length; k++)
        {
            if (line[k].Kind == Tok.Ident && line[k].Sym == _defined)
            {
                bool paren = k + 1 < line.Length && line[k + 1].Kind == Tok.LParen;
                int at = k + (paren ? 2 : 1);
                if (at >= line.Length || line[at].Kind != Tok.Ident) throw _map.Error(pos, "'defined' without a macro name");
                t.Add(new Token { Kind = Tok.Num, Pos = pos, Sym = _names.Intern(_macros.ContainsKey(line[at].Sym) ? "1" : "0") });
                k = at + (paren ? 1 : 0);
            }
            else t.Add(line[k]);
        }
        Token[] e = [.. ExpandList(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(t)), new Token { Kind = Tok.Eof, Pos = pos }];
        var p = new CondParser(this, e, pos);
        return p.Evaluate();
    }

    private ref struct CondParser(Preprocessor pp, ReadOnlySpan<Token> t, int pos)
    {
        private readonly ReadOnlySpan<Token> _t = t;
        private int _i;

        private readonly record struct Val(long V, bool U)
        {
            public bool True => V != 0;
        }

        public long Evaluate()
        {
            Val v = Ternary(true);
            if (_t[_i].Kind != Tok.Eof) throw pp._map.Error(pos, "bad #if expression");
            return v.V;
        }

        private Val Ternary(bool live)
        {
            Val c = Binary(0, live);
            if (_t[_i].Kind != Tok.Question) return c;
            _i++;
            Val a = Ternary(live && c.True);
            if (_t[_i++].Kind != Tok.Colon) throw pp._map.Error(pos, "expected ':' in #if");
            Val b = Ternary(live && !c.True);
            return new Val(c.True ? a.V : b.V, a.U || b.U);
        }

        private static int Prec(Tok k) => k switch
        {
            Tok.OrOr => 1, Tok.AndAnd => 2, Tok.Pipe => 3, Tok.Caret => 4, Tok.Amp => 5, Tok.EqEq or Tok.Ne => 6,
            Tok.Lt or Tok.Le or Tok.Gt or Tok.Ge => 7, Tok.Shl or Tok.Shr => 8, Tok.Plus or Tok.Minus => 9,
            Tok.Star or Tok.Slash or Tok.Percent => 10, _ => 0,
        };

        private Val Binary(int min, bool live)
        {
            Val a = Unary(live);
            while (true)
            {
                Tok k = _t[_i].Kind;
                int p = Prec(k);
                if (p == 0 || p <= min) return a;
                _i++;
                bool right = live && !(k == Tok.AndAnd && !a.True) && !(k == Tok.OrOr && a.True);
                Val b = Binary(p, right);
                bool u = a.U || b.U;
                if (k is Tok.Slash or Tok.Percent && b.V == 0)
                {
                    if (right) throw pp._map.Error(pos, "division by zero in #if");
                    a = new Val(0, u);
                    continue;
                }
                a = k switch
                {
                    Tok.OrOr => new(a.True || b.True ? 1 : 0, false), Tok.AndAnd => new(a.True && b.True ? 1 : 0, false),
                    Tok.Pipe => new(a.V | b.V, u), Tok.Caret => new(a.V ^ b.V, u), Tok.Amp => new(a.V & b.V, u),
                    Tok.EqEq => new(a.V == b.V ? 1 : 0, false), Tok.Ne => new(a.V != b.V ? 1 : 0, false),
                    Tok.Lt => new((u ? (ulong)a.V < (ulong)b.V : a.V < b.V) ? 1 : 0, false),
                    Tok.Le => new((u ? (ulong)a.V <= (ulong)b.V : a.V <= b.V) ? 1 : 0, false),
                    Tok.Gt => new((u ? (ulong)a.V > (ulong)b.V : a.V > b.V) ? 1 : 0, false),
                    Tok.Ge => new((u ? (ulong)a.V >= (ulong)b.V : a.V >= b.V) ? 1 : 0, false),
                    Tok.Shl => new(a.V << (int)b.V, a.U), Tok.Shr => new(a.U ? (long)((ulong)a.V >> (int)b.V) : a.V >> (int)b.V, a.U),
                    Tok.Plus => new(a.V + b.V, u), Tok.Minus => new(a.V - b.V, u), Tok.Star => new(a.V * b.V, u),
                    Tok.Slash => new(u ? (long)((ulong)a.V / (ulong)b.V) : b.V == -1 ? -a.V : a.V / b.V, u),
                    _ => new(u ? (long)((ulong)a.V % (ulong)b.V) : b.V == -1 ? 0 : a.V % b.V, u),
                };
            }
        }

        private Val Unary(bool live)
        {
            Token t = _t[_i++];
            switch (t.Kind)
            {
                case Tok.Bang: return new(Unary(live).True ? 0 : 1, false);
                case Tok.Tilde: { Val v = Unary(live); return v with { V = ~v.V }; }
                case Tok.Minus: { Val v = Unary(live); return v with { V = -v.V }; }
                case Tok.Plus: return Unary(live);
                case Tok.LParen:
                {
                    Val v = Ternary(live);
                    if (_t[_i++].Kind != Tok.RParen) throw pp._map.Error(pos, "expected ')' in #if");
                    return v;
                }
                case Tok.Num:
                {
                    var n = Literals.ParseNumber(pp._names.Bytes(t.Sym));
                    if (n is not { Real: null, Imaginary: false }) throw pp._map.Error(pos, "bad number in #if");
                    return new((long)n.Value.Int, n.Value.Unsigned || n.Value.Int > long.MaxValue);
                }
                case Tok.Char:
                {
                    int v = Literals.CharValue(pp._names.Bytes(t.Sym), out char prefix);
                    return new(prefix == '8' ? (byte)v : prefix is 'U' or 'u' ? (uint)v : v, prefix is '8' or 'u' or 'U');
                }
                case Tok.Ident: return new(t.Sym == (int)Kw.True ? 1 : 0, false);
                default: throw pp._map.Error(pos, "bad #if expression");
            }
        }
    }
}
