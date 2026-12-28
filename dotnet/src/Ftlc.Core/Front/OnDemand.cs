using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Ftlc.Front;

// The runtime and the library are large, and a program uses little of either: with a prepared image (Prepared.cs), tokens are
// decoded where they are read, and a function or variable of the runtime is declared when its name is first looked up.

/// <summary>Tokens of an image, decoded in pieces. Shared by the compilations of a process: two threads that decode the same
/// piece write the same.</summary>
public sealed unsafe class TokenStore
{
    internal const int Piece = 256;

    public Token[] All { get; }
    private readonly byte* _data;
    private readonly int[] _at = [], _pos = [];     // by piece: where its bytes begin, and the position before it
    private readonly bool[] _done = [];

    public TokenStore(Token[] all) => All = all;

    internal TokenStore(int count, byte* data, int[] at, int[] pos)
    {
        All = GC.AllocateUninitializedArray<Token>(count);
        _data = data;
        (_at, _pos, _done) = (at, pos, new bool[at.Length]);
    }

    /// <summary>Whoever reads the tokens [from, to) calls this first; a few before and after them are there too.</summary>
    public void Need(int from, int to)
    {
        for (int k = Math.Max(from - 8, 0) / Piece, last = Math.Min(to + 8, All.Length - 1) / Piece; k <= last && k < _done.Length; k++)
        {
            if (Volatile.Read(ref _done[k])) continue;
            byte* b = _data + _at[k];
            int pos = _pos[k];
            foreach (ref Token x in All.AsSpan(k * Piece, Math.Min(Piece, All.Length - k * Piece)))
            {
                x.Kind = (Tok)b[0];
                x.Flags = (TokFlags)b[1];
                b += 2;
                x.Sym = Number(ref b);
                x.Pos = pos += Number(ref b);
            }
            Volatile.Write(ref _done[k], true);
        }
    }

    private static int Number(ref byte* b)
    {
        uint v = *b++;
        if (v >= 0x80)
        {
            v &= 0x7F;
            for (int s = 7; ; s += 7)
            {
                uint x = *b++;
                v |= (x & 0x7F) << s;
                if (x < 0x80) break;
            }
        }
        return (int)(v >> 1) ^ -(int)(v & 1);
    }
}

/// <summary>The runtime's functions by name.</summary>
public sealed class RuntimeFunctions : IEnumerable<KeyValuePair<string, Func>>
{
    private readonly Dictionary<string, Func> _all = [];
    /// <summary>Declares the functions of this name that are not declared yet; null: all of them.</summary>
    internal Func<string?, bool>? Load;

    public bool TryGetValue(string name, [NotNullWhen(true)] out Func? f) => _all.TryGetValue(name, out f) || (Load != null && Load(name) && _all.TryGetValue(name, out f));

    public Func this[string name]
    {
        get => TryGetValue(name, out Func? f) ? f : throw new KeyNotFoundException(name);
        set => _all[name] = value;
    }

    public bool ContainsKey(string name) => TryGetValue(name, out _);

    /// <summary>Only what is declared already.</summary>
    internal bool Has(string name) => _all.ContainsKey(name);

    public IEnumerable<string> Keys { get { Load?.Invoke(null); return _all.Keys; } }
    public IEnumerable<Func> Values { get { Load?.Invoke(null); return _all.Values; } }

    public IEnumerator<KeyValuePair<string, Func>> GetEnumerator() { Load?.Invoke(null); return _all.GetEnumerator(); }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Which tokens of the runtime declare functions or variables and nothing else, by name, and where the others are.</summary>
internal sealed record RuntimeIndex(LibSpace Functions, int[] Others);

public sealed partial class Parser
{
    private RuntimeSource? _onDemand;           // functions of it are declared when they are looked up
    private bool[] _lateDone = [];          // by LibDecl.Section, which is the declaration's number here
    private bool _inLate;                   // one is being declared: what the user declared does not count
    private bool _lateOldC;

    /// <summary>The runtime's declarations.</summary>
    public void ParseRuntime(RuntimeSource rt)
    {
        if (rt.Index is not { } index) { ParseRuntime(rt.Tokens.All); return; }
        _runtime = true;
        BuiltinTypes();
        (_onDemand, _lateDone, _lateOldC) = (rt, new bool[index.Functions.Count], OldC);
        _prog.Runtime.Load = LoadLate;
        _t = rt.Tokens.All;
        _pack = 0;
        for (int k = 0; k < index.Others.Length; k += 2) Declare(index.Others[k], index.Others[k + 1]);
        foreach (var (name, by) in _wide) if (_prog.Runtime.Has(name)) Stand(name, by);
        _runtime = false;
    }

    /// <summary>The runtime's variables of this name are in the program's list then.</summary>
    public void DeclareRuntime(string name) { if (_onDemand != null) LoadLate(name); }

    private void Declare(int from, int to)
    {
        _onDemand!.Tokens.Need(from, to);
        _i = from;
        while (_i < to) if (!Accept(Tok.Semi)) ExternalDecl();
    }

    private bool LoadLate(string? name)
    {
        if (name != null) return LoadLate(_names.Intern(name));
        foreach (int s in _onDemand!.Index!.Functions.Names) LoadLate(s);
        return true;
    }

    private bool LoadLate(int name)
    {
        ReadOnlySpan<LibDecl> decls = _onDemand!.Index!.Functions.Of(name).Span;
        bool any = false;
        foreach (LibDecl d in decls) any |= !_lateDone[d.Section];
        if (!any) return false;
        var was = (_t, _i, _runtime, _inLate, _marks, _undo, _fn, _pendingVla, _constant, _unevaluated, _pack, _paramDepth, _warnOn);
        var then = (OldC, StdC, _unit, _lib, _noGt);
        (_runtime, _inLate, _marks, _undo, _fn, _pendingVla, _constant, _unevaluated, _pack, _warnOn) = (true, true, new(), new(), null, null, false, 0, 0, false);
        (OldC, StdC, _unit, _lib, _noGt) = (_lateOldC, 202311, 0, false, false);
        try
        {
            _t = _onDemand.Tokens.All;
            foreach (LibDecl d in decls)
            {
                if (_lateDone[d.Section]) continue;
                _lateDone[d.Section] = true;
                Declare(d.Start, d.End);
            }
        }
        finally
        {
            (_t, _i, _runtime, _inLate, _marks, _undo, _fn, _pendingVla, _constant, _unevaluated, _pack, _paramDepth, _warnOn) = was;
            (OldC, StdC, _unit, _lib, _noGt) = then;
        }
        string n = _names.Name(name);
        if (_wide.TryGetValue(n, out string? by)) Stand(n, by);
        return true;
    }

    /// <summary>Under what the user declared.</summary>
    private void BindLate(int s, Symbol x)
    {
        Symbol? at = _syms[s];
        if (at == null) { _syms[s] = x; return; }
        while (at.Outer != null) at = at.Outer;
        at.Outer = x;
    }

    /// <summary>Reads the runtime to make the index.</summary>
    internal RuntimeIndex IndexRuntime(Token[] tokens)
    {
        _runtime = true;
        BuiltinTypes();
        (_t, _i) = (tokens, 0);
        var names = new Dictionary<int, List<LibDecl>>();
        var others = new List<int>();
        int count = 0;
        while (K != Tok.Eof)
        {
            int from = _i, tags = _undo.Count;
            if (K == Tok.PragmaPack) throw new InvalidOperationException("#pragma pack in the runtime");
            (_declared ??= []).Clear();
            if (!Accept(Tok.Semi)) ExternalDecl();
            bool only = _declared.Count > 0 && _undo.Take(_undo.Count - tags).All(u => !u.Tag && _syms[u.Sym]!.Kind is SymKind.Func or SymKind.Var);
            if (only)
            {
                foreach (int n in _declared.Distinct()) (names.TryGetValue(n, out var l) ? l : names[n] = []).Add(new LibDecl(from, _i, count));
                count++;
            }
            else if (others.Count > 0 && others[^1] == from) others[^1] = _i;
            else others.AddRange([from, _i]);
        }
        var space = new LibSpace { Count = count };
        space.Index(names);
        return new RuntimeIndex(space, [.. others]);
    }

    private List<int>? _declared;       // names of functions and variables, for the index
}
