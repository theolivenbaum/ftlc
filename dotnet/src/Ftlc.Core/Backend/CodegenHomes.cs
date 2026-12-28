using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Where the values are that have a register for a part of their lives only (<see cref="Home"/>): at each instruction
/// their intervals say what holds there.</summary>
public sealed partial class Codegen
{
    private readonly List<Home> _here = [];
    private int _nextHome, _lastHome;

    private void EnterHomes(int block)
    {
        foreach (Home h in _here) h.Of.Reg = -1;
        _here.Clear();
        if (_ra.Homes.Count > 0) (_nextHome, _lastHome) = (_ra.HomesAt[block], _ra.HomesAt[block + 1]);
    }

    private void MoveHomes(int at)
    {
        for (int k = _here.Count - 1; k >= 0; k--)
            if (_here[k].To < at) { _here[k].Of.Reg = -1; _here.RemoveAt(k); }
        for (; _nextHome < _lastHome && _ra.Homes[_nextHome] is var h && h.From <= at; _nextHome++)
        {
            if (h.To < at) throw new InvalidOperationException($"{_f.Name}: a home that is over");
            if (h.Load) Load(h);
            h.Of.Reg = h.Reg;
            _here.Add(h);
        }
    }

    private void Load(in Home h)
    {
        bool flags = _flagAt == _a.Pos && _flagReg != h.Reg, done = _doneAt == _a.Pos && _doneReg != h.Reg;
        if (h.Of.Float) LoadF(h.Reg, SlotMem(h.Of.Slot), Ty.F64);
        else if (Held(h.Of.Slot) is >= 0 and var r) _a.MovRR(h.Reg, r);
        else _a.RM(0x8B, h.Reg, SlotMem(h.Of.Slot), true);
        if (flags) _flagAt = _a.Pos;
        if (done) _doneAt = _a.Pos;
    }

    private int Held(int slot) => _doneAt == _a.Pos && _doneSlot == slot ? _doneReg : -1;

    /// <summary>Whether a value is in its register when the block ends.</summary>
    private bool Stays(Block? b, in Home h)
    {
        if (b != null)
            for (int k = _ra.HomesAt[b.Order + 1] - 1; k >= _ra.HomesAt[b.Order]; k--)
                if (_ra.Homes[k] is { Bottom: true } x && x.Of == h.Of && x.Reg == h.Reg) return true;
        return false;
    }

    /// <summary>Whether the way from one block to another has to load something.</summary>
    private bool Loads(Block b, Block to)
    {
        if (_ra.Homes.Count == 0) return false;
        for (int k = _ra.HomesAt[b.Order]; k < _ra.HomesAt[b.Order + 1]; k++) if (_ra.Homes[k].Load) return true;
        for (int k = _ra.HomesAt[to.Order]; k < _ra.HomesAt[to.Order + 1]; k++) if (_ra.Homes[k] is { Top: true } h && !Stays(b, h)) return true;
        return false;
    }

    /// <summary>On the way to a block: what is in registers there and was not here. <paramref name="b"/> null: the arguments.</summary>
    private void LoadHomes(Block? b, Block to)
    {
        if (_ra.Homes.Count == 0) return;
        for (int k = _ra.HomesAt[to.Order]; k < _ra.HomesAt[to.Order + 1]; k++) if (_ra.Homes[k] is { Top: true } h && !Stays(b, h) && !_told.Remove(h.Of)) Load(h);
        _told.Clear();
    }

    private readonly List<Interval> _told = [];         // by the moves for phis

    /// <summary>What tells a phi its value: in the slot, if it has one, and in the register where the block begins.</summary>
    private void Tell(List<Move> moves, Block b, Block to, Inst p, Inst v)
    {
        Interval w = _ra.Of[_fold.Value(p).Num]!;
        if (w.Slot < 0) { moves.Add(Bring(LocOf(p), v)); return; }
        if (!_fold.IsFolded(_fold.Value(v)) && _ra.Of[_fold.Value(v).Num] is { } x && (x == w || x.Slot == w.Slot)) return;      // (Its slot has it.)
        moves.Add(Bring(100 + w.Slot, v));
        if (_ra.Homes.Count == 0) return;
        for (int k = _ra.HomesAt[to.Order]; k < _ra.HomesAt[to.Order + 1]; k++)
            if (_ra.Homes[k] is { Top: true } h && h.Of == w && !Stays(b, h)) { moves.Add(Bring(w.Float ? 16 + h.Reg : h.Reg, v)); _told.Add(w); }
    }

    private void CopyTo(Inst i)
    {
        Interval v = _ra.Of[i.Num]!, s = _ra.Of[_fold.Value(i.A!).Num]!;
        if (v == s || v.Reg < 0 && LocOf(i) == LocOf(i.A!)) return;
        if (v.Slot < 0 || v.Reg < 0) { Parallel([new Move(LocOf(i), LocOf(i.A!), null, i.Ty)]); return; }
        if (v.Float) { int r = UseF(i.A!, v.Reg); DoneF(i, r); }
        else Done(i, Use(i.A!, v.Reg));
    }
}
