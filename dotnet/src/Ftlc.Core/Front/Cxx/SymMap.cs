using System.Collections;

namespace Ftlc.Front;

/// <summary>The names of a scope, in the order in which they were declared. Most scopes have a few: those are an array, without a table.</summary>
public sealed class SymMap : IEnumerable<KeyValuePair<int, Sym>>
{
    private const int Few = 8;
    private (int Name, Sym? S)[] _all = new (int, Sym?)[1];
    private int _n, _gone;
    private int[]? _table;                  // the place in _all plus 1, by hash; at most half full

    public int Count => _n - _gone;

    private int At(int name)
    {
        if (_table is { } t)
        {
            for (int h = Hash(name) & (t.Length - 1); t[h] != 0; h = (h + 1) & (t.Length - 1)) if (_all[t[h] - 1].Name == name) return t[h] - 1;
            return -1;
        }
        for (int k = 0; k < _n; k++) if (_all[k].Name == name) return k;
        return -1;
    }

    private static int Hash(int name) => (int)((uint)name * 0x9E3779B1 >> 8);

    public bool TryGetValue(int name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Sym? s)
    {
        int k = At(name);
        s = k < 0 ? null : _all[k].S;
        return s != null;
    }

    public bool ContainsKey(int name) => TryGetValue(name, out _);

    public Sym this[int name]
    {
        set
        {
            Sym.Changes++;
            int k = At(name);
            if (k >= 0)
            {
                if (_all[k].S == null) _gone--;
                _all[k].S = value;
                return;
            }
            if (_n == _all.Length) Array.Resize(ref _all, 2 * _n);
            _all[_n++] = (name, value);
            if (_table == null ? _n <= Few : 2 * _n <= _table.Length) { if (_table != null) Enter(_n - 1); return; }
            _table = new int[4 * _all.Length];
            for (int n = 0; n < _n; n++) Enter(n);
        }
    }

    private void Enter(int k)
    {
        int h = Hash(_all[k].Name) & (_table!.Length - 1);
        while (_table[h] != 0) h = (h + 1) & (_table.Length - 1);
        _table[h] = k + 1;
    }

    /// <summary>(Its place stays, for a name that is declared again.)</summary>
    public void Remove(int name)
    {
        int k = At(name);
        if (k < 0 || _all[k].S == null) return;
        _all[k].S = null;
        Sym.Changes++;
        _gone++;
    }

    public IEnumerable<Sym> Values { get { for (int k = 0; k < _n; k++) if (_all[k].S is { } s) yield return s; } }

    public IEnumerator<KeyValuePair<int, Sym>> GetEnumerator() { for (int k = 0; k < _n; k++) if (_all[k].S is { } s) yield return new(_all[k].Name, s); }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
