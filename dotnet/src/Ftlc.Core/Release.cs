using Ftlc.Front;

namespace Ftlc;

public sealed partial class Compiler
{
    /// <summary>Something asks for the trees later.</summary>
    private bool Keeps => _o.Debug || _o.Facts != null || _o.Listing || _parser.FollowUsers;

    /// <summary>After lowering: lets go of the trees, types' members and scopes, the largest part of memory with large sources. The
    /// collector would look at all of it again and again while the optimizer runs.</summary>
    private void LetGo()
    {
        if (Keeps) return;
        _parser = null!;
        _prog.Runtime.Load = null;
        foreach (Func f in _prog.Funcs)
        {
            if (f.X != null)
            {
                if (f.X.Scope != null) f.Ty = Parser.CallTyOf(f);      // WebAssembly still asks for the type that calls use
                f.X = Nothing;
            }
            if (f.HasBody) (f.Body, f.LazyStart) = (null, 0);       // (It still has one.)
            (f.Locals, f.VaPtr, f.LazyTokens) = (NoVars, null, null);
            foreach (Var v in f.Params) (v.X, v.Slot) = (null, null);       // (The slot leads to the function as it is now.)
        }
        _prog.Funcs.RemoveAll(f => f.Runtime || f.Static || !(f.HasBody || f.Referenced));      // (Names asks for the rest.)
        foreach (Var v in _prog.Globals) if (v.X is { } x) v.X = x.DynInit ? Dynamic : Fixed;
        foreach (StructDef d in _prog.Classes)
        {
            d.X = Class;
            foreach (Field f in d.Fields) if (f.X is { } x) f.X = x.Mutable ? Mutable : Plain;
        }
        foreach (EnumDef e in _prog.Enums) e.Members = e.Outer = null;
        _prog.Classes.Clear();
        _prog.Enums.Clear();
    }

    private static readonly List<Var> NoVars = [];
    private static readonly FuncInfo Nothing = new();
    private static readonly VarInfo Dynamic = new() { DynInit = true }, Fixed = new();
    private static readonly ClassInfo Class = new() { Ty = CType.Void, Empty = false };
    private static readonly FieldInfo Mutable = new() { Mutable = true }, Plain = new();
}
