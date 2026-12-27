namespace Ftlc.Front;

/// <summary>Which slots of the tables of virtual functions the program calls through. A slot is known by the function that
/// introduced it; what stands in one that is never called is not compiled, and a slot in which all tables have the same function
/// is a direct call (see Virtuals).</summary>
public sealed partial class Parser
{
    /// <summary>The function that a slot was made for, in the class or the base that shares its table.</summary>
    private Func SlotKey(CType cls, int slot)
    {
        ClassInfo x = Info(cls);
        while (x.Primary != null && Info(x.Primary.Ty) is var p && slot < p.VTable.Count) x = p;
        Func f = x.VTable[slot];
        if (!MoreUnits) return f;
        // Each file has its own object for the same function.
        ref Func? one = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_slotKeys, (_slotLinks ??= new LinkKeys(this)).Of(f), out _);
        return one ??= f;
    }

    private readonly Dictionary<string, Func> _slotKeys = [];
    private LinkKeys? _slotLinks;

    /// <summary>The address of the function to call, from a table.</summary>
    private Expr SlotOf(Expr table, Func f, CType ct, int pos)
    {
        Func key = SlotKey(f.X!.Cls!, f.X.VSlot);
        if (_unevaluated == 0) _prog.Slots.Add(key);
        return new Expr(ExprKind.Deref, ct.Ptr, pos) { A = PtrAdd(table, f.X.VSlot * 8, ct.Ptr.Ptr, pos), Fn = key };
    }
}
