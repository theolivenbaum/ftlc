using System.Runtime.InteropServices;
using System.Text;

namespace Ftlc.Data;

public sealed partial class Re
{
    /// <summary>What an automaton finds: whether all of a text matches; the end of the first match; from there back its start.</summary>
    private enum DfaKind : byte { Full, First, Back }

    /// <summary>The states of the pattern as sets of places in the NFA, and the code that runs them.</summary>
    private sealed class Dfa(Nfa nfa, DfaKind kind)
    {
        private sealed class State(List<int> leaves, bool bol)
        {
            public List<int> Leaves => leaves;
            public bool Bol => bol;
            public bool Accept, AcceptEnd;
            public readonly int[] Next = new int[256];
            public bool Terminal => Accept && Leaves.Count == 1;
        }

        public int Limit = MaxStates;
        public bool TooBig, Memo;
        public string Prefix = "";
        private readonly List<State> _states = [];
        private readonly Dictionary<string, int> _index = [];
        private int _startBol = -1, _startMid = -1;
        private readonly byte[] _rep = new byte[256];       // the first byte that does the same
        private bool _onePass;
        private List<int>?[] _old = [];
        private bool[][] _begins = [];

        public int Count => _states.Count;

        private static string Key(List<int> l) => new(MemoryMarshal.Cast<int, char>(CollectionsMarshal.AsSpan(l)));

        public List<int> Closure(List<int> pcs, bool bol, bool atEnd)
        {
            var leaves = new List<int>();
            var seen = new bool[nfa.Insts.Count];
            HashSet<(int, ulong)>? seenFresh = null;
            void Leaf(int pc) { if (seenFresh == null || !leaves.Contains(pc)) leaves.Add(pc); }
            var stack = new Stack<(int Pc, ulong Fresh)>();
            for (int k = pcs.Count; k-- > 0;) stack.Push((pcs[k], 0));
            while (stack.TryPop(out var item))
            {
                var (pc, fresh) = item;
                if (fresh != 0) { if (!(seenFresh ??= []).Add(item)) continue; }
                else if (seen[pc]) continue;
                else seen[pc] = true;
                Inst x = nfa.Insts[pc];
                switch (x.Op)
                {
                    case Op.Split: stack.Push((x.B, fresh)); stack.Push((x.A, fresh)); break;
                    case Op.Jump: stack.Push((x.A, fresh)); break;
                    case Op.Save: stack.Push((x.B, fresh)); break;
                    case Op.Mark: stack.Push((x.B, fresh | 1UL << x.A)); break;
                    case Op.Check: if ((fresh >> x.A & 1) == 0) stack.Push((x.B, fresh)); break;
                    case Op.Bol: if (bol) stack.Push((x.A, fresh)); break;
                    case Op.Eol: if (atEnd) stack.Push((x.A, fresh)); else Leaf(pc); break;
                    default:
                        Leaf(pc);
                        if (x.Op == Op.Match && kind == DfaKind.First) return leaves;
                        break;
                }
            }
            return leaves;
        }

        private bool EndsAt(int eol, bool bol) => Closure([nfa.Insts[eol].A], bol, true).Exists(l => nfa.Insts[l].Op == Op.Match);

        private int StateOf(List<int> leaves, bool bol)
        {
            if (leaves.Count == 0) return -1;
            // The start of a text only matters in what ends there too, as $^ does. (The original forgets it: any_bol in re.cpp.)
            bol = bol && leaves.Exists(pc => nfa.Insts[pc].Op == Op.Eol && EndsAt(pc, true) && !EndsAt(pc, false));
            if (kind != DfaKind.First) leaves = [.. leaves.Distinct().Order()];
            string key = Key(leaves) + (bol ? "b" : "");
            if (_index.TryGetValue(key, out int id)) return id;
            if (_states.Count >= Limit) { TooBig = true; return -1; }
            _index.Add(key, id = _states.Count);
            var st = new State(leaves, bol);
            foreach (int pc in leaves)
            {
                if (nfa.Insts[pc].Op == Op.Match) st.Accept = st.AcceptEnd = true;
                if (nfa.Insts[pc].Op == Op.Eol && EndsAt(pc, bol)) st.AcceptEnd = true;
            }
            _states.Add(st);
            return id;
        }

        public void Build(int start)
        {
            for (int c = 1; c < 256; c++) _rep[c] = nfa.Classes.TrueForAll(b => b.Has(c) == b.Has(c - 1)) ? _rep[c - 1] : (byte)c;
            _startBol = StateOf(Closure([start], true, false), true);
            _startMid = StateOf(Closure([start], false, false), false);
            var targets = new Dictionary<string, int>();
            for (int k = 0; k < _states.Count && !TooBig; k++)
                for (int c = 0; c < 256; c++)
                {
                    State st = _states[k];
                    if (_rep[c] != c) { st.Next[c] = st.Next[_rep[c]]; continue; }
                    var pcs = new List<int>();
                    foreach (int pc in st.Leaves)
                    {
                        Inst x = nfa.Insts[pc];
                        if (x.Op == Op.Match && kind == DfaKind.First) break;
                        if (x.Op == Op.Class && nfa.Classes[x.A].Has(c)) pcs.Add(x.B);
                    }
                    string key = Key(pcs);
                    if (!targets.TryGetValue(key, out int to)) targets.Add(key, to = StateOf(Closure(pcs, false, false), false));
                    st.Next[c] = to;
                }
        }

        /// <summary>Whether the start of the match is known while its end is looked for: then one pass does.</summary>
        public bool FindBegins(int loopClass)
        {
            _old = new List<int>[Count];
            _begins = [.. _states.Select(_ => new bool[256])];
            var work = new Stack<int>();
            foreach (int k in (int[])[_startBol, _startMid]) if (k >= 0 && _old[k] == null) { _old[k] = []; work.Push(k); }
            while (work.TryPop(out int k))
                for (int c = 0; c < 256; c++)
                {
                    if (_rep[c] != c) { _begins[k][c] = _begins[k][_rep[c]]; continue; }
                    int to = _states[k].Next[c];
                    if (to < 0) continue;
                    List<int> fromOld = [], fromNew = [];
                    foreach (int pc in _states[k].Leaves)
                    {
                        Inst x = nfa.Insts[pc];
                        if (x.Op == Op.Match) break;
                        if (x.Op != Op.Class || pc == loopClass || !nfa.Classes[x.A].Has(c)) continue;
                        (_old[k]!.Contains(pc) ? fromOld : fromNew).Add(x.B);
                    }
                    List<int> now = Closure(fromOld, false, false);
                    if (now.Count == 0)
                    {
                        now = Closure(fromNew, false, false);
                        _begins[k][c] = now.Count > 0;
                    }
                    else if (nfa.Insts[now[^1]].Op != Op.Match && Closure(fromNew, false, false).Exists(pc => !now.Contains(pc))) return false;
                    now.Sort();
                    if (_old[to] is not { } was) { _old[to] = now; work.Push(to); }
                    else if (!was.SequenceEqual(now)) return false;
                }
            return _onePass = true;
        }

        private string BeginOf(int k)
        {
            foreach (int pc in _states[k].Leaves)
            {
                Op op = nfa.Insts[pc].Op;
                if (op == Op.Eol ? EndsAt(pc, _states[k].Bol) : op == Op.Match) return _old[k]?.Contains(pc) == true ? "b" : "p";
            }
            return "p";
        }

        /// <summary>The states that lie on a way round.</summary>
        private bool[] Endless()
        {
            var on = new bool[Count];
            if (!Memo) return on;
            Array.Fill(on, true);
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int k = Count; k-- > 0;)
                    if (on[k] && !Array.Exists(_states[k].Next, to => to >= 0 && on[to])) { on[k] = false; changed = true; }
                var entered = new bool[Count];
                for (int k = 0; k < Count; k++) if (on[k]) foreach (int to in _states[k].Next) if (to >= 0) entered[to] = true;
                for (int k = 0; k < Count; k++) if (on[k] && !entered[k]) { on[k] = false; changed = true; }
            }
            return on;
        }

        private sealed class Target(int to) { public int To => to; public readonly List<(int Lo, int Hi)> Ranges = []; public Bits Bytes; }

        /// <summary>Goes on by the byte c: the target with most ranges comes last, without a test.</summary>
        private static string Tests(int[] next, List<Bits> sets, Func<int, string> go)
        {
            var targets = new List<Target>();
            for (int lo = 0; lo < 256;)
            {
                int hi = lo;
                while (hi + 1 < 256 && next[hi + 1] == next[lo]) hi++;
                Target? t = targets.Find(x => x.To == next[lo]);
                if (t == null) targets.Add(t = new Target(next[lo]));
                t.Ranges.Add((lo, hi));
                t.Bytes.Range(lo, hi);
                lo = hi + 1;
            }
            Target rest = targets[0];
            foreach (Target t in targets) if (t.Ranges.Count > rest.Ranges.Count) rest = t;
            var c = new StringBuilder();
            foreach (Target t in targets)
            {
                if (t == rest) continue;
                string test;
                if (t.Ranges.Count < 3) test = string.Join(" || ", t.Ranges.Select(r => Test(r.Lo, r.Hi)));
                else
                {
                    int k = sets.IndexOf(t.Bytes);
                    if (k < 0) { k = sets.Count; sets.Add(t.Bytes); }
                    test = $"in{k / 8}[c] & {1u << (k % 8)}u";
                }
                c.Append($"if ({test}) {{ {go(t.To)}}} ");
            }
            return c.Append(go(rest.To)).ToString();
        }

        private string Signature() => "[](const unsigned char* p, " + kind switch
        {
            DfaKind.Full => "const unsigned char* e",
            DfaKind.First => Memo ? "const unsigned char* e, bool bol, re::Dead& dead" : "const unsigned char* e, bool bol",
            _ => "const unsigned char* lo, bool bol, bool z",
        } + ") noexcept -> " + (_onePass ? "re::Hit { " : "const unsigned char* { ");

        /// <summary>Many states: as tables.</summary>
        private string Table()
        {
            var reps = new List<int>();
            var cls = new int[256];
            for (int c = 0; c < 256; c++)
            {
                if (_rep[c] == c) reps.Add(c);
                cls[c] = reps.Count - 1;
            }
            var skips = new uint[Count];
            bool[] loops = Endless();
            for (int k = 0; k < Count && kind == DfaKind.First; k++)
            {
                if (_states[k].Accept) continue;
                int n = 0;
                uint w = 0;
                for (int b = 0; b < 256 && n <= 3; b++) if (_states[k].Next[b] != k && ++n <= 3) w |= (uint)b << (8 * n);
                if (n is < 1 or > 3) continue;
                if (n == 2) w |= (w >> 16 & 255) << 24;
                skips[k] = w | (uint)n;
            }
            bool anySkip = Array.Exists(skips, x => x != 0);
            static string List<T>(IEnumerable<T> l) => string.Concat(l.Select(x => $"{x},"));
            var c1 = new StringBuilder(Signature());
            c1.Append("static const unsigned char cls[] = {").Append(List(cls)).Append("}; static const short next[] = {").Append(List(_states.SelectMany(st => reps.Select(r => st.Next[r]))));
            c1.Append("}; static const unsigned char flags[] = {").Append(List(_states.Select((st, k) => kind == DfaKind.Full ? st.AcceptEnd ? 2 : 0
                : (st.Accept ? 1 : 0) | (st.AcceptEnd ? 2 : 0) | (st.Terminal ? 4 : 0) | (loops[k] ? 16 : 0) | (skips[k] != 0 ? 8 : 0))));
            if (anySkip) c1.Append("}; static const unsigned skips[] = {").Append(List(skips));
            c1.Append($"}}; return re::table_dfa<{(kind == DfaKind.Back ? "true" : "false")}>(cls, next, flags, {reps.Count}u, {_startBol}, {_startMid}, p, ");
            c1.Append(kind switch
            {
                DfaKind.Full => "e, true, true); }",
                DfaKind.First => "e, bol, true" + (anySkip ? ", skips" : Memo ? ", nullptr" : "") + (Memo ? ", &dead" : "") + "); }",
                _ => "lo, bol, z); }",
            });
            return c1.ToString();
        }

        public string Code()
        {
            bool isBack = kind == DfaKind.Back, full = kind == DfaKind.Full;
            if (Count > MaxCodedStates) return Table();
            bool usesM = !full && _states.Exists(st => st.Accept && !st.Terminal);
            string none = _onePass ? usesM ? "re::Hit{b, m}" : "re::Hit{}" : usesM ? "m" : "nullptr";
            bool[] loops = Endless(), scanned = [.. loops];
            for (bool changed = Memo; changed;)
            {
                changed = false;
                for (int k = 0; k < Count; k++) if (scanned[k]) foreach (int to in _states[k].Next) if (to >= 0 && !scanned[to]) scanned[to] = changed = true;
            }
            bool reports = false;
            string head = Signature();
            if (usesM) head += "const unsigned char* m = nullptr; ";
            if (_onePass) head += "const unsigned char* b = p; (void)b; ";
            // One that never accepts, whatever comes.
            bool Hopeless(int k) => !_states[k].Accept && !_states[k].AcceptEnd && Array.TrueForAll(_states[k].Next, to => to == k);
            if (Memo) head += "const unsigned char* from = p; (void)from; ";
            string Go(int to) => to < 0 ? reports ? "goto fail; " : $"return {none}; " : $"{((to & 1) != 0 ? "b = p - 1; " : "")}goto s{to >> 1}; ";
            string Start(int k) => Go(k < 0 || Hopeless(k) ? -1 : 2 * k);
            if (!full && _startMid != _startBol) head += "if (!bol) " + Start(_startMid);
            head += Start(_startBol);
            var sets = new List<Bits>();
            var c = new StringBuilder();
            for (int k = 0; k < Count; k++)
            {
                State st = _states[k];
                c.Append($"s{k}: ");
                reports = scanned[k];
                string begin = _onePass ? BeginOf(k) : "";
                string At(string end) => _onePass ? $"re::Hit{{{begin}, {end}}}" : end;
                if (!full && st.Terminal) { c.Append($"return {At("p")}; "); continue; }
                int leaves = 0, last = 0;
                var exits = new List<int>();
                for (int b = 0; b < 256; b++)
                {
                    if (st.Next[b] == k && !(_onePass && _begins[k][b])) continue;
                    leaves++;
                    last = b;
                    if (leaves <= 3) exits.Add(b);
                }
                bool scan = kind == DfaKind.First && !Memo;
                if (!full && st.Accept)
                {
                    if (_onePass && begin == "p") c.Append("b = p; ");
                    if (scan && leaves == 1) c.Append($"p = re::run_to(p, e, {last}); ");
                    c.Append("m = p; ");
                }
                string atEnd = st.Accept ? At("p") : !st.AcceptEnd ? none : isBack ? "z ? p : " + none : At("p");
                string ends = atEnd == none ? Go(-1) : $"return {atEnd}; ";
                c.Append($"if (p == {(isBack ? "lo" : "e")}) {{ {ends}}} ");
                if (loops[k] && !st.Accept) c.Append($"if (dead.bits && {(usesM ? "!m && " : "")}dead.seen({k}u, p)) return nullptr; ");
                if (scan && k == _startMid && !st.AcceptEnd && Prefix.Length > 1)
                {
                    int to = _startMid;
                    foreach (char ch in Prefix) to = _states[to].Next[ch];
                    c.Append($"{{ static const char lit[] = {{{string.Join(",", Prefix.Select(ch => $"char({(int)ch})"))}}}; if (!(p = re::skip_lit(p, e, lit, sizeof lit))) return {none}; }} ");
                    c.Append($"{(_onePass ? "b = p; " : "")}p += {Prefix.Length}; goto s{to}; ");
                    continue;
                }
                if (kind == DfaKind.First && !st.Accept && leaves is >= 1 and <= 3)
                {
                    if (leaves == 2) exits.Add(last);
                    c.Append(Memo ? "if (!dead.bits) { " : "").Append(leaves == 1 ? "if (!(p = re::skip_to(p, e, " : "if (!(p = re::skip_to_any(p, e, ")
                        .AppendJoin(", ", exits).Append($"))) {{ p = e; {ends}}} ").Append(Memo ? "} " : "");
                }
                var edges = new int[256];
                for (int b = 0; b < 256; b++) edges[b] = st.Next[b] is var to && (to < 0 || Hopeless(to)) ? -1 : 2 * to + (_onePass && _begins[k][b] ? 1 : 0);
                bool reads = Array.Exists(edges, to => to != edges[0]);
                c.Append(reads ? "{ unsigned c = *" : "{ ").Append(isBack ? "--p; " : "p++; ").Append(Tests(edges, sets, Go)).Append("} ");
            }
            for (int t = 0; t < sets.Count; t += 8)
            {
                var l = new StringBuilder($"static const unsigned char in{t / 8}[] = {{");
                for (int b = 0; b < 256; b++)
                {
                    int v = 0;
                    for (int j = t; j < sets.Count && j < t + 8; j++) if (sets[j].Has(b)) v |= 1 << (j - t);
                    l.Append(v).Append(',');
                }
                head = head.Insert(head.IndexOf("{ ", StringComparison.Ordinal) + 2, l.Append("}; ").ToString());
            }
            if (Array.IndexOf(scanned, true) >= 0) c.Append($"fail: dead.failed(from, p); return {none}; ");
            return head + c + "}";
        }
    }
}
