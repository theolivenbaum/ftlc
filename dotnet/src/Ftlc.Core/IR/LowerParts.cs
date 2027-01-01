using Ftlc.Front;

namespace Ftlc.IR;

// How small objects are passed. An aggregate goes to a function as the address of a copy, and comes back in memory of the
// caller; one of at most two scalars, which can be copied by its bytes, goes as these, and one of a single scalar also
// comes back as it. That is by the type alone, so that both sides of a call through a pointer agree.
public sealed partial class Lower
{
    private const int MaxParts = 2;

    public readonly record struct Part(CType Ty, long At);

    /// <summary>Whether an object of a class may be somewhere else than where it was constructed.</summary>
    public Func<CType, bool>? Movable { get; init; }

    private readonly Dictionary<StructDef, Part[]?> _parts = [];

    /// <summary>The scalars of a parameter's or result's type; null: it is passed as a whole.</summary>
    private Part[]? PartsOf(CType t)
    {
        if (t.Kind != TypeKind.Struct || t.Struct is not { IsUnion: false, Complete: true, Transparent: false } s) return null;
        return _parts.TryGetValue(s, out Part[]? known) ? known : _parts[s] = PartsOf(t, Movable!);
    }

    /// <summary>The same, for what stands between FTLC's convention and another.</summary>
    public static Part[]? PartsOf(CType t, Func<CType, bool> movable)
    {
        if (t.Kind != TypeKind.Struct || t.Struct is not { IsUnion: false, Complete: true, Transparent: false } s) return null;
        var l = new List<Part>();
        // (The runtime's own that stand for a scalar type which goes by address, as long double does.)
        bool ok = !Parser.StandsForScalar(s.Name) && s.X is not { VBases.Count: > 0 } && (s.X == null || movable(t)) && Gather(t, 0, l)
            && (s.Size <= 16 || l.Count == 0);      // one without members is of any size in C++ and of none in C
        return ok ? [.. l] : null;
    }

    private static bool Gather(CType t, long at, List<Part> l)
    {
        if (t.Volatile || (t.Q & Quals.Atomic) != 0) return false;
        if (t.Kind == TypeKind.Array)
        {
            if (t.IsVla || t.Count < 0 || t.Count > MaxParts) return false;
            for (long k = 0; k < t.Count; k++) if (!Gather(t.Base!, at + k * t.Base!.Size, l)) return false;
            return true;
        }
        if (t.Kind != TypeKind.Struct)
        {
            if (!t.IsScalar && t.Kind is not (TypeKind.Ref or TypeKind.RRef) || t.IsMemory || t.IsHalf || t.IsVector) return false;
            l.Add(new Part(t, at));
            return l.Count <= MaxParts;
        }
        StructDef s = t.Struct!;
        if (s.IsUnion || s.X is { HasVptr: true } or { Polymorphic: true }) return false;
        foreach (BaseInfo b in s.X?.Bases ?? []) if (b.Virtual || !Gather(b.Ty, at + b.Offset, l)) return false;
        foreach (Field f in s.Fields) if (f.BitWidth != 0 || !Gather(f.Ty, at + f.Offset, l)) return false;
        return true;
    }

    private Inst LoadPart(Inst from, Part p) => Load(from, Held(p.Ty), p.At);
    private void StorePart(Inst to, Part p, Inst v) => Store(to, v, Held(p.Ty), p.At);
    private static CType Held(CType t) => t.Kind is TypeKind.Ref or TypeKind.RRef ? t.Base!.Ptr : t.Unq;

    // ---- results ----

    private Part? _result;          // of the function: what it returns of the object in _sret

    /// <summary>A result that comes back as a scalar.</summary>
    private Part? ResultPart(CType ret) => PartsOf(ret) is [var p] ? p : null;

    private bool InMemory(CType ret) => ret.IsMemory && ResultPart(ret) == null;

    private void Return(Inst? v)
    {
        if (_result is { } p) v = LoadPart(_sret!, p);
        else if (_f.Ret == Ty.None) v = null;
        else v ??= _f.Ret is Ty.F32 or Ty.F64 ? Float(_f.Ret, 0) : Int(_f.Ret, 0);
        Emit(Op.Ret, Ty.None, v);
    }
}
