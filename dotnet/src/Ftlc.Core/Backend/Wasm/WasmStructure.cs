using Ftlc.IR;

namespace Ftlc.Backend.Wasm;

/// <summary>What the control flow is written to. A depth counts the enclosing blocks, loops and ifs from the inside.</summary>
public interface IStructureSink
{
    void Open(byte kind);
    /// <summary>An if on the condition of the block's end.</summary>
    void If(Block b, bool negate);
    void End(bool loop);
    /// <summary>The instructions before the end.</summary>
    void Code(Block b);
    /// <summary>The moves into the phis of the only successor.</summary>
    void Copies(Block b);
    void Br(int depth);
    void BrIf(Block b, bool negate, int depth);
    void BrTable(Block b, int[] depths);
    void Return(Block b);
    void Unreachable();
}

/// <summary>Blocks, loops and ifs from a control-flow graph whose cycles have one entry each, without critical edges into
/// phis ("Beyond Relooper", N. Ramsey, 2022). A block with several entering edges becomes the code behind a wasm block
/// that its dominator opens; a loop header opens a loop.</summary>
public sealed class WasmStructure(Function f, IStructureSink to)
{
    private enum Kind : byte { Tree, Within, Close, Branch, If, BrIf }
    private readonly record struct Task(Kind Kind, Block? B, int K = 0, bool Negate = false);

    private readonly Stack<Task> _tasks = new();
    private readonly List<bool> _labels = [];                       // open constructs: is it a loop?
    private readonly int[] _block = new int[f.Blocks.Count], _loop = new int[f.Blocks.Count];   // where a block's label is
    private readonly int[] _entering = new int[f.Blocks.Count];     // edges forward
    private readonly bool[] _header = new bool[f.Blocks.Count];
    private readonly List<Block>[] _merges = new List<Block>[f.Blocks.Count];

    public void Run()
    {
        foreach (Block b in f.Blocks)
            foreach (Block s in b.Succs)
                if (Back(b, s)) _header[s.Order] = true; else _entering[s.Order]++;
        for (int k = f.Blocks.Count - 1; k > 0; k--)
            if (_entering[k] > 1) (_merges[f.Blocks[k].Idom!.Order] ??= []).Add(f.Blocks[k]);
        _tasks.Push(new(Kind.Tree, f.Entry));
        while (_tasks.TryPop(out Task t)) Step(t);
    }

    private static bool Back(Block from, Block t) => t.Order <= from.Order;
    /// <summary>A jump to it names a label; any other block has one place to stand.</summary>
    private bool Labelled(Block from, Block t) => Back(from, t) || _entering[t.Order] > 1;
    private int Depth(Block from, Block t) => _labels.Count - 1 - (Back(from, t) ? _loop : _block)[t.Order];

    private void Open(byte kind)
    {
        to.Open(kind);
        _labels.Add(kind == Wop.Loop);
    }

    private void Step(in Task t)
    {
        Block b = t.B!;
        switch (t.Kind)
        {
            case Kind.Tree:
                if (_header[b.Order])
                {
                    _loop[b.Order] = _labels.Count;
                    Open(Wop.Loop);
                    _tasks.Push(new(Kind.Close, null));
                }
                _tasks.Push(new(Kind.Within, b));
                break;
            case Kind.Within:
                // The merges it dominates, the last one outermost; then its own code.
                if (_merges[b.Order] is { } m && t.K < m.Count)
                {
                    Block y = m[t.K];
                    _block[y.Order] = _labels.Count;
                    Open(Wop.Block);
                    _tasks.Push(new(Kind.Tree, y));
                    _tasks.Push(new(Kind.Close, null));
                    _tasks.Push(new(Kind.Within, b, t.K + 1));
                    break;
                }
                to.Code(b);
                Leave(b);
                break;
            case Kind.Close:
                to.End(_labels[^1]);
                _labels.RemoveAt(_labels.Count - 1);
                break;
            case Kind.If:
                to.If(b, t.Negate);
                _labels.Add(false);
                break;
            case Kind.BrIf: to.BrIf(b, t.Negate, Depth(b, b.Succs[t.K])); break;
            case Kind.Branch:
            {
                Block s = b.Succs[t.K];
                if (b.Term.Op == Op.Br) to.Copies(b);
                if (Labelled(b, s)) to.Br(Depth(b, s)); else _tasks.Push(new(Kind.Tree, s));
                break;
            }
        }
    }

    private void Leave(Block b)
    {
        ReadOnlySpan<Block> s = b.Succs;
        switch (b.Term.Op)
        {
            case Op.Br: _tasks.Push(new(Kind.Branch, b)); break;
            case Op.CondBr:
            {
                int k = Labelled(b, s[0]) ? 0 : Labelled(b, s[1]) ? 1 : -1;
                if (k >= 0)
                {
                    _tasks.Push(new(Kind.Branch, b, 1 - k));
                    _tasks.Push(new(Kind.BrIf, b, k, k == 1));
                    break;
                }
                _tasks.Push(new(Kind.Branch, b, 1));
                _tasks.Push(new(Kind.Close, null));
                _tasks.Push(new(Kind.Branch, b, 0));
                _tasks.Push(new(Kind.If, b));
                break;
            }
            case Op.JumpTable:
            {
                // A block around the table for every target that stands here alone.
                var here = new List<int>();
                for (int k = 0; k < s.Length; k++) if (!Labelled(b, s[k])) here.Add(k);
                foreach (int _ in here) Open(Wop.Block);
                var depths = new int[s.Length];
                for (int k = 0, n = 0; k < s.Length; k++) depths[k] = Labelled(b, s[k]) ? Depth(b, s[k]) : n++;
                to.BrTable(b, depths);
                for (int k = here.Count - 1; k >= 0; k--)
                {
                    _tasks.Push(new(Kind.Branch, b, here[k]));
                    _tasks.Push(new(Kind.Close, null));
                }
                break;
            }
            case Op.Ret: to.Return(b); break;
            default: to.Unreachable(); break;
        }
    }
}
