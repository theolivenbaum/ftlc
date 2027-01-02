using System.Buffers.Binary;
using Ftlc.Support;

namespace Ftlc.Front;

public sealed partial class Parser
{
    private struct Spec
    {
        public CType Ty;
        public bool Typedef, Extern, Static, Inline, Tls, Constexpr, AutoType, Register;
        public Attrs A;
    }

    private struct Declared
    {
        public bool OldStyle;
        public int Name, Pos;
        public string? Label;           // asm("label")
        public List<Var>? Params;       // of the function whose name this is
        public Attrs A;
    }

    private void SkipBalanced()
    {
        // At an opening bracket: past its partner.
        int depth = 0;
        do
        {
            if (K is Tok.LParen or Tok.LBrace or Tok.LBracket) depth++;
            else if (K is Tok.RParen or Tok.RBrace or Tok.RBracket) depth--;
            else if (K == Tok.Eof) throw Err("unbalanced brackets");
            _i++;
        } while (depth > 0);
        _i--;
        Advance();
    }

    private bool StartsType(int at = 0)
    {
        if (_cxx) return XStartsType(at);
        Token t = _t[_i + at];
        if (t.Kind == Tok.LBracket && _t[_i + at + 1].Kind == Tok.LBracket) return true;
        if (t.Kind != Tok.Ident) return false;
        if (t.Sym >= (int)Kw.Count) return Lookup(t.Sym) is { Kind: SymKind.Typedef };
        return Keywords.Canonical(t.Sym) switch
        {
            Kw.Auto or Kw.Char or Kw.Const or Kw.Double or Kw.Enum or Kw.Extern or Kw.Float or Kw.Inline or Kw.Int or Kw.Long
                or Kw.Register or Kw.Short or Kw.Signed or Kw.Static or Kw.Struct or Kw.Typedef or Kw.Union or Kw.Unsigned
                or Kw.Void or Kw.Volatile or Kw.Bool or Kw.Complex or Kw.Alignas or Kw.Atomic or Kw.Noreturn or Kw.ThreadLocal
                or Kw.Typeof or Kw.TypeofUnqual or Kw.Constexpr or Kw.Attribute or Kw.Int128 or Kw.Restrict or Kw.AutoType
                or Kw.BitInt or Kw.Float128 => true,
            Kw.Extension => StartsType(at + 1),
            _ => false,
        };
    }

    private Spec Specifiers()
    {
        var s = new Spec();
        Quals q = Quals.None;
        CType? ty = null;
        int longs = 0, pos = P;
        long bitInt = 0;
        bool uns = false, sgn = false, shrt = false, isInt = false, chr = false, dbl = false, flt = false, cplx = false, i128 = false, autoStorage = false;
        while (true)
        {
            Attributes(ref s.A);
            if (K != Tok.Ident) break;
            Kw k = CurKw;
            if (k == Kw.Count)
            {
                if (ty != null || longs > 0 || uns || sgn || shrt || isInt || chr || dbl || flt || i128 || s.AutoType) break;
                if (Lookup(_t[_i].Sym) is not { Kind: SymKind.Typedef } d || (cplx && !d.Ty!.IsArith)) break;
                ty = d.Ty;
                Advance();
                continue;
            }
            if (!_runtime && (k == Kw.Int && isInt || k == Kw.Char && chr || k == Kw.Short && shrt || k == Kw.Float && flt || k == Kw.Double && dbl || k is Kw.Void or Kw.Bool && ty != null))
                throw Err(P, "invalid combination of type specifiers");
            switch (k)
            {
                case Kw.Typedef: s.Typedef = true; break;
                case Kw.Extern: s.Extern = true; break;
                case Kw.Static: s.Static = true; break;
                case Kw.Inline: s.Inline = true; break;
                case Kw.ThreadLocal: s.Tls = true; break;
                case Kw.Constexpr: s.Constexpr = true; q |= Quals.Const; break;
                case Kw.Noreturn: s.A.NoReturn = true; break;
                case Kw.Register: s.Register = true; break;
                case Kw.Auto: autoStorage = true; break;
                case Kw.AutoType: s.AutoType = true; break;
                case Kw.Const: q |= Quals.Const; break;
                case Kw.Volatile: q |= Quals.Volatile; break;
                case Kw.Restrict: q |= Quals.Restrict; break;
                case Kw.Void: ty = CType.Void; break;
                case Kw.Bool: ty = CType.Bool; break;
                case Kw.Char: chr = true; break;
                case Kw.Short: shrt = true; break;
                case Kw.Int: isInt = true; break;
                case Kw.Long: longs++; break;
                case Kw.Signed: sgn = true; break;
                case Kw.Unsigned: uns = true; break;
                case Kw.Float: flt = true; break;
                case Kw.Double: dbl = true; break;
                case Kw.Complex: cplx = true; break;
                case Kw.Int128: i128 = true; break;
                case Kw.BitInt:
                {
                    Advance();
                    if (K != Tok.LParen) Expect(Tok.LParen);
                    Advance();
                    bitInt = ConstInt();
                    if (bitInt > 128) throw Unsupported(P, $"_BitInt({bitInt}): the widest _BitInt is 128 bits (BITINT_MAXWIDTH)");
                    if (bitInt < 1) throw Err(pos, "the width of a _BitInt must be at least 1");
                    if (K != Tok.RParen) Expect(Tok.RParen);
                    break;
                }
                case Kw.Float128: ty = CType.Float128; break;
                case Kw.Atomic:
                    if (Peek() == Tok.LParen)
                    {
                        Advance(); Advance();
                        ty = TypeName().With(Quals.Atomic);
                        if (K != Tok.RParen) Expect(Tok.RParen);
                        break;
                    }
                    q |= Quals.Atomic;
                    break;
                case Kw.Alignas:
                {
                    Advance();
                    if (K != Tok.LParen) Expect(Tok.LParen);
                    Advance();
                    int a = StartsType() ? TypeName().Align : (int)ConstInt();
                    s.A.Align = Math.Max(s.A.Align, a);
                    if (K != Tok.RParen) Expect(Tok.RParen);
                    break;
                }
                case Kw.Typeof or Kw.TypeofUnqual:
                {
                    Advance();
                    if (K != Tok.LParen) Expect(Tok.LParen);
                    Advance();
                    if (StartsType()) ty = TypeName();
                    else
                    {
                        int at = _i;
                        _unevaluated++;
                        ty = Expression().Ty;
                        _unevaluated--;
                        // An operand of variably modified type is evaluated.
                        if (ty.IsVariable && _unevaluated == 0)
                        {
                            _i = at;
                            Expr e = Expression();
                            ty = e.Ty;
                            if (e.Kind != ExprKind.Var) (_pendingVla ??= []).Add(new Stmt(StmtKind.Expr, e.Pos) { E = Cast(Rvalue(e), CType.Void) });
                        }
                    }
                    if (k == Kw.TypeofUnqual) ty = ty.Unq;
                    if (K != Tok.RParen) Expect(Tok.RParen);
                    break;
                }
                case Kw.Struct or Kw.Union or Kw.Enum when ty != null && !_runtime:
                    throw Err(ty is { Struct: { } sd } ? $"expected ';' after the definition of '{(sd.IsUnion ? "union" : "struct")} {sd.Name}'" : "invalid combination of type specifiers");
                case Kw.Struct or Kw.Union: ty = StructSpecifier(k == Kw.Union); continue;
                case Kw.Enum: ty = EnumSpecifier(); continue;
                default: goto done;
            }
            Advance();
        }
    done:
        if (!_runtime && BadWords(longs, uns, sgn, shrt, isInt, chr, dbl, flt, ty != null, pos) is { } bad) throw bad;
        if (ty == null)
        {
            if (bitInt > 0)
            {
                if (bitInt == 1 && !uns) throw Err(pos, "a signed _BitInt has at least 2 bits");
                ty = CType.BitInt((int)bitInt, uns);
            }
            else if (cplx && !(flt || dbl || chr || shrt || isInt || uns || sgn || (longs > 0 && !dbl) || i128)) ty = CType.Double;
            else if (flt) ty = CType.Float;
            else if (dbl) ty = longs > 0 ? CType.LDouble : CType.Double;
            else if (i128) ty = uns ? CType.UInt128 : CType.Int128;
            else if (chr) ty = uns ? CType.UChar : sgn ? CType.SChar : CType.Char;
            else if (shrt) ty = uns ? CType.UShort : CType.Short;
            else if (longs >= 2) ty = uns ? CType.ULLong : CType.LLong;
            else if (longs == 1) ty = uns ? CType.ULong : CType.Long;
            else if (isInt || uns || sgn) ty = uns ? CType.UInt : CType.Int;
            else if (autoStorage || s.AutoType || s.Constexpr) { s.AutoType = true; ty = CType.Int; }
            else if (OldC && !_runtime) ty = CType.Int;
            else throw UnknownType();
        }
        _prog.LongDoubles |= !_runtime && !_lib && ty.Kind == TypeKind.LDouble;
        if (cplx)
        {
            if (!ty.IsArith || ty.Kind == TypeKind.Bool) throw Err(pos, $"_Complex with '{ty}'");
            ty = _runtime && ty.Kind == TypeKind.LDouble ? CType.ComplexRt : ty.Complex;
        }
        s.Ty = TypeAttributes(ty.With(q), ref s.A, pos);
        return s;
    }

    private readonly HashSet<StructDef> _defining = [];

    private CType StructSpecifier(bool isUnion)
    {
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        int name = 0, pos = P;
        if (K == Tok.Ident) name = Ident();
        Attributes(ref a);
        CType t;
        if (K != Tok.LBrace)
        {
            if (name == 0) throw Err("expected a struct name or '{'");
            Tag? g = LookupTag(name);
            // "struct s;" alone declares a new type in this scope.
            if (g != null && !(K == Tok.Semi && g.Depth != Depth && !(!_runtime && Depth == 1 && g.Ty.IsComplete)) && !(g.Depth == 0 && !_runtime && Own().Tags.Contains(name))) return g.Ty;
            t = new CType(TypeKind.Struct) { Struct = new StructDef { Unit = _unit, Name = _names.Name(name), IsUnion = isUnion } };
            BindTag(name, t);
            return t;
        }
        if (name != 0 && LookupTag(name) is { } old && old.Depth == Depth && old.Ty.Struct is { Complete: false }) t = old.Ty;
        else
        {
            if (name != 0 && LookupTag(name) is { } dup && dup.Depth == Depth && !_runtime) throw Err(pos, $"redefinition of '{_names.Name(name)}'");
            t = new CType(TypeKind.Struct) { Struct = new StructDef { Unit = _unit, IsUnion = isUnion } };
            if (name != 0) { t.Struct.Name = _names.Name(name); BindTag(name, t); }
        }
        StructDef d = t.Struct!;
        if (!_defining.Add(d)) throw Err(pos, $"redefinition of '{d.Name}'");
        d.IsUnion = isUnion;
        int pack = _pack;
        Advance();
        var aligns = new List<(int Align, bool Packed)>();
        var places = new List<int>();
        while (!Accept(Tok.RBrace))
        {
            if (Accept(Tok.Semi)) continue;
            if (IsKw(Kw.StaticAssert)) { StaticAssert(); continue; }
            int start = _i;
            Spec s = Specifiers();
            bool untagged = s.Ty.Struct is { Name: "<anonymous>" } && Array.FindIndex(_t, start, _i - start, x => x.Kind == Tok.LBrace) >= 0;
            a.Packed |= s.A.PackStruct;
            if (Accept(Tok.Semi))
            {
                // A tag, or a typedef name, alone declares no member.
                if (untagged && s.Ty.Kind == TypeKind.Struct) { d.Fields.Add(new Field { Ty = s.Ty }); aligns.Add((s.A.Align, s.A.Packed)); places.Add(P); }
                continue;
            }
            do
            {
                var n = new Declared { A = s.A };
                CType ft = K == Tok.Colon ? s.Ty : Declarator(s.Ty, ref n);
                int from = P;
                var f = new Field { Name = n.Name, Ty = ft };
                if (Accept(Tok.Colon))
                {
                    long w = BitWidth(Rvalue(Conditional()));
                    if (!ft.IsInteger) throw Err("a bit-field must have an integer type");
                    if (w < 0 || w > (ft.Kind == TypeKind.Bool ? 1 : Width(ft))) throw Err("bit-field width out of range");
                    if (w == 0 && n.Name != 0) throw Err("zero width for a named bit-field");
                    f.BitWidth = w == 0 ? -1 : (int)w;
                }
                else if (ft.Kind == TypeKind.Func) throw Err("a field cannot be a function");
                if (ft.IsVla) throw Unsupported(P, "a variable-length array in a struct");
                Attributes(ref n.A);
                f.Ty = TypeAttributes(ft, ref n.A, from);
                d.Fields.Add(f);
                places.Add(n.Pos == 0 ? from : n.Pos);
                aligns.Add((n.A.Align, n.A.Packed));
            } while (Accept(Tok.Comma));
            Expect(Tok.Semi);
        }
        Attributes(ref a);
        CheckFields(d, places);
        Layout(d, aligns, a, pack);
        _defining.Remove(d);
        if (a.Transparent) Transparent(t, pos);
        return t;
    }

    /// <summary>Offsets, by the System V rules as GCC applies them; on ARM64 (AAPCS64) bit-fields without a name align the
    /// struct too.</summary>
    private static void Layout(StructDef d, List<(int Align, bool Packed)> aligns, Attrs a, int pack)
    {
        long bits = 0, size = 0;
        int align = 1;
        long run = 0, left = 0;     // ms_struct: the size of the current unit of bit-fields, and its free bits
        bool aapcs = Target.Current is { Arch: Arch.A64, Os: Os.Linux };       // Apple keeps to System V
        for (int k = 0; k < d.Fields.Count; k++)
        {
            Field f = d.Fields[k];
            bool packed = a.Packed || aligns[k].Packed;
            int al = packed ? 1 : f.Ty.Align;
            if (pack > 0) al = Math.Min(al, pack);
            al = Math.Max(al, aligns[k].Align);
            if (d.IsUnion) bits = run = 0;
            if (f.BitWidth == 0) run = 0;
            if (f.BitWidth != 0)
            {
                // A field stays within its type's size from one of the places that the type's alignment allows.
                long unit = f.Ty.Size * 8, step = f.Ty.Bits > 64 ? Math.Min(unit, f.Ty.Unq.Align * 8) : unit;
                if (a.MsStruct)
                {
                    // Fields share a unit only when their types have the same size, and a unit takes all of its room.
                    if (f.BitWidth < 0 && run == 0) continue;
                    if (f.BitWidth < 0 || run != unit || f.BitWidth > left)
                    {
                        run = Math.Max(0, f.BitWidth) == 0 ? 0 : unit;
                        bits = (bits + al * 8 - 1) / (al * 8) * (al * 8) + run;
                        left = run;
                        align = Math.Max(align, al);
                    }
                    if (f.BitWidth < 0) continue;
                    f.Offset = bits - left;
                    left -= f.BitWidth;
                    size = Math.Max(size, bits / 8);
                    continue;
                }
                if (f.BitWidth < 0)
                {
                    bits = (bits + step - 1) / step * step;
                    size = Math.Max(size, bits / 8);
                    if (aapcs) align = Math.Max(align, f.Ty.Align);
                    continue;
                }
                if (!packed && pack == 0)
                {
                    if (bits % step + f.BitWidth > unit) bits = (bits + step - 1) / step * step;
                }
                else if (aligns[k].Align > 0) bits = (bits + al * 8 - 1) / (al * 8) * (al * 8);
                f.Offset = bits;    // in bits, until the size is known
                bits += f.BitWidth;
                if (f.Name != 0 || aapcs) align = Math.Max(align, al);
            }
            else
            {
                bits = (bits + al * 8 - 1) / (al * 8) * (al * 8);
                f.Offset = bits / 8;
                bits += f.Ty.Size * 8;
                align = Math.Max(align, al);
            }
            size = Math.Max(size, (bits + 7) / 8);
        }
        align = Math.Max(align, a.Align);
        d.Size = (size + align - 1) / align * align;
        d.Align = align;
        d.Complete = true;
        d.Fields.RemoveAll(f => f.BitWidth < 0);
        foreach (Field f in d.Fields)
        {
            if (f.BitWidth == 0) continue;
            // The access unit: the declared type's when it holds the field, else the least that does (packed).
            long at = f.Offset, unit = f.Ty.Size;
            long off = at / 8 / unit * unit;
            if (at + f.BitWidth > (off + unit) * 8 || off + unit > d.Size)
            {
                off = at / 8;
                for (unit = 1; at + f.BitWidth > (off + unit) * 8; unit *= 2) { }
                if (off + unit > d.Size && unit <= Math.Min(d.Size, 8)) off = d.Size - unit;
                // No access of a power of two lies within the struct: the bytes that hold the field, in pieces.
                else if (off + unit > d.Size || unit > 8) unit = (at + f.BitWidth + 7) / 8 - off;
            }
            f.Offset = off;
            f.BitOffset = (int)(at - off * 8);
            f.UnitSize = (int)unit;
        }
        d.Fields.RemoveAll(f => f.Name == 0 && f.BitWidth > 0);
    }

    private CType EnumSpecifier()
    {
        Advance();
        var a = new Attrs();
        Attributes(ref a);
        int name = K == Tok.Ident ? Ident() : 0;
        Attributes(ref a);
        CType? fixedTy = null;
        if (K == Tok.Colon && StartsType(1))
        {
            Advance();
            fixedTy = Specifiers().Ty.Unq;
        }
        if (K != Tok.LBrace)
        {
            if (LookupTag(name) is { } g) return g.Ty;
            CType u = fixedTy ?? CType.UInt;
            var fwd = new CType(u.Kind, (int)u.Size, u.Align) { Enum = new EnumDef { Name = _names.Name(name) } };
            BindTag(name, fwd);
            return fwd;
        }
        if (name != 0 && !_runtime && LookupTag(name) is { } dup && dup.Depth == Depth && (dup.Ty.Enum is not { Complete: false } || fixedTy != null && !CType.Same(dup.Ty, fixedTy)))
            throw Err(PosOf(_i - 1), $"redefinition of '{_names.Name(name)}'");
        Advance();
        long v = -1, min = 0;
        ulong max = 0;
        var made = new List<Symbol>();
        var values = new List<(string Name, long Value)>();
        bool wide = false;
        CType last = CType.Int;
        while (K != Tok.RBrace)
        {
            int n = Ident();
            CheckNew(n, PosOf(_i - 1));
            Attributes(ref a);
            v = unchecked(v + 1);
            CType vt = last;
            if (Accept(Tok.Assign))
            {
                Expr e = Rvalue(Conditional());
                v = ConstIntOf(e);
                vt = e.Ty.Unq;
            }
            bool negative = v < 0 && !vt.IsUnsigned;
            if (negative) min = Math.Min(min, v); else max = Math.Max(max, (ulong)v);
            CType et = negative ? (v >= int.MinValue ? CType.Int : CType.Long)
                : (ulong)v <= int.MaxValue ? CType.Int : (ulong)v <= uint.MaxValue ? CType.UInt : (ulong)v <= long.MaxValue ? CType.Long : CType.ULong;
            if (et.Size > 4) wide = true;
            last = et;
            var s = new Symbol { Kind = SymKind.EnumConst, Value = v, Ty = fixedTy ?? et };
            made.Add(s);
            values.Add((_names.Name(n), v));
            Bind(n, s);
            if (!Accept(Tok.Comma)) break;
        }
        Expect(Tok.RBrace);
        Attributes(ref a);
        CType? small = fixedTy != null || !a.Packed ? null
            : min < 0 ? min >= sbyte.MinValue && max <= (ulong)sbyte.MaxValue ? CType.SChar : min >= short.MinValue && max <= (ulong)short.MaxValue ? CType.Short : null
            : max <= byte.MaxValue ? CType.UChar : max <= ushort.MaxValue ? CType.UShort : null;
        CType under = fixedTy ?? small ?? (min < 0 ? (wide || max > int.MaxValue ? CType.Long : CType.Int) : wide ? (max > long.MaxValue ? CType.ULong : CType.ULong) : CType.UInt);
        // Every constant of an enumeration that fits int is an int; else all have the enumeration's type.
        bool allInt = min >= int.MinValue && max <= int.MaxValue;
        if (fixedTy == null) foreach (Symbol s in made) s.Ty = allInt ? CType.Int : under;
        var t = new CType(under.Kind, (int)under.Size, under.Align) { Enum = new EnumDef { Name = name == 0 ? "<anonymous>" : _names.Name(name), Under = under, Complete = true, Values = values } };
        if (a.Mode is { } mode) t = ModeOf(t, mode, PosOf(_i - 1));
        if (name != 0) BindTag(name, t);
        return t;
    }

    // ---- declarators ----

    private CType Declarator(CType t, ref Declared d)
    {
        while (true)
        {
            Attributes(ref d.A);
            if (!Accept(Tok.Star)) break;
            Quals q = Quals.None;
            while (true)
            {
                if (AcceptKw(Kw.Const)) q |= Quals.Const;
                else if (AcceptKw(Kw.Volatile)) q |= Quals.Volatile;
                else if (AcceptKw(Kw.Restrict)) q |= Quals.Restrict;
                else if (AcceptKw(Kw.Atomic)) q |= Quals.Atomic;
                else if (IsKw(Kw.Attribute) || (K == Tok.LBracket && Peek() == Tok.LBracket)) Attributes(ref d.A);
                else break;
            }
            t = t.Ptr.With(q);
        }
        if (K == Tok.LParen && (Peek() is Tok.Star or Tok.LParen or Tok.Caret or Tok.LBracket
                || (Peek() == Tok.Ident && !StartsType(1)) || (Peek() == Tok.Ident && _t[_i + 1].Sym is (int)Kw.Attribute or (int)Kw.Attribute2)))
        {
            // The part in parentheses applies to what follows them: read that first.
            int inside = _i + 1;
            SkipBalanced();
            // (name)(parameters) declares the same as name(parameters).
            int k = inside;
            while (_t[k].Kind == Tok.LParen) k++;
            if (_t[k].Kind == Tok.Ident && _t[k].Sym is (int)Kw.Attribute or (int)Kw.Attribute2)
                for (int open = 0; _t[++k].Kind != Tok.Eof;)
                    if (_t[k].Kind == Tok.LParen) open++;
                    else if (_t[k].Kind == Tok.RParen && --open == 0) { k++; break; }
            bool plain = _t[k].Kind == Tok.Ident && _t[k + 1].Kind == Tok.RParen;
            var none = new Declared();
            if (plain) t = Suffix(t, ref d, true); else t = Suffix(t, ref none, false);
            int after = _i;
            _i = inside;
            t = Declarator(t, ref d);
            if (K != Tok.RParen) Expect(Tok.RParen);
            _i = after;
            return t;
        }
        bool named = K == Tok.Ident && _t[_i].Sym >= (int)Kw.Count;
        if (named)
        {
            d.Pos = P;
            d.Name = Ident();
            Attributes(ref d.A);
        }
        return Suffix(t, ref d, named);
    }

    private CType Suffix(CType t, ref Declared d, bool named)
    {
        if (K == Tok.LBracket && Peek() == Tok.LBracket) Attributes(ref d.A);
        if (K == Tok.LBracket && Peek() != Tok.LBracket)
        {
            Advance();
            Quals q = Quals.None;
            while (true)
            {
                if (AcceptKw(Kw.Static) || AcceptKw(Kw.Restrict)) continue;
                if (AcceptKw(Kw.Const)) { q |= Quals.Const; continue; }
                if (AcceptKw(Kw.Volatile)) { q |= Quals.Volatile; continue; }
                break;
            }
            long n = -1;
            Var? vla = null;
            int pos = P;
            if (K == Tok.Star && Peek() == Tok.RBracket) Advance();
            else if (K != Tok.RBracket)
            {
                Expr e = Rvalue(Assignment());
                if (!e.Ty.IsInteger) throw Err(pos, "size of array is not an integer");
                if (TryConstInt(e, out long c))
                {
                    n = c;
                    if (n < 0 && !e.Ty.IsUnsigned) throw Err(pos, "array size is negative");
                }
                else
                {
                    if (Depth == 0 || (_runtime ? Depth < 1 : Depth < 2)) throw Err(pos, "an array size at file scope must be a constant");
                    vla = new Var { Name = "vla.n", Ty = CType.Long, Pos = d.Name != 0 ? d.Pos : pos };
                    _fn?.Locals.Add(vla);
                    (_pendingVla ??= []).Add(new Stmt(StmtKind.Expr, pos) { E = MakeAssign(VarRef(vla, pos), e, pos) });
                }
            }
            Expect(Tok.RBracket);
            CType elem = Suffix(t, ref d, false);
            if (elem.Kind == TypeKind.Func) throw Err(pos, "an array of functions");
            if (!elem.IsComplete && elem.Kind != TypeKind.Array && !elem.IsVla) throw Err(pos, $"an array of incomplete type '{elem}'");
            if (n < -1 || (n > 0 && elem.Size > 0 && n > (1L << 46) / elem.Size)) throw Err(pos, "the array is too large");
            return new CType(TypeKind.Array) { Base = elem, Q = q, Count = n, VlaCount = vla };
        }
        if (K == Tok.LParen)
        {
            Advance();
            var ps = new List<Var>();
            bool variadic = false, noProto = false;
            Enter();
            if (K == Tok.RParen) noProto = !_runtime;
            else if (IsKw(Kw.Void) && Peek() == Tok.RParen) Advance();
            else
                do
                {
                    if (Accept(Tok.Ellipsis)) { variadic = true; break; }
                    if (!_runtime && K == Tok.Ident && Peek() is Tok.Comma or Tok.RParen && !StartsType())
                    {
                        // A name alone: its type is an int, unless a declaration before the body says otherwise.
                        var o = new Var { Name = _names.Name(_t[_i].Sym), Ty = CType.Int, Pos = P };
                        ps.Add(o);
                        Bind(_t[_i].Sym, new Symbol { Kind = SymKind.Var, V = o });
                        d.OldStyle = true;
                        Advance();
                        continue;
                    }
                    if (!StartsType()) throw Err($"expected a type but found {Shown()}");
                    Spec s = Specifiers();
                    var n = new Declared { A = s.A };
                    CType pt = Declarator(s.Ty, ref n);
                    Attributes(ref n.A);
                    pt = TypeAttributes(pt, ref n.A, P);
                    if (pt.Kind == TypeKind.Array) pt = pt.Base!.Ptr.With(pt.Q);
                    else if (pt.Kind == TypeKind.Func) pt = pt.Ptr;
                    var v = new Var { Name = n.Name == 0 ? "" : _names.Name(n.Name), Ty = pt, Pos = n.Pos == 0 ? P : n.Pos, Runtime = _runtime, MaybeUnused = n.A.Unused };
                    ps.Add(v);
                    if (n.Name != 0 && !_runtime && TwoNamed(ps, v.Name)) throw Err(v.Pos, $"redefinition of parameter '{v.Name}'");
                    if (n.Name != 0) Bind(n.Name, new Symbol { Kind = SymKind.Var, V = v });
                } while (Accept(Tok.Comma));
            Leave();
            Expect(Tok.RParen);
            CType ret = Suffix(t, ref d, false);
            if (ret.Kind is TypeKind.Array or TypeKind.Func) throw Err("a function cannot return an array or a function");
            if (named) d.Params = ps;
            var types = new CType[ps.Count];
            for (int k = 0; k < types.Length; k++) types[k] = ps[k].Ty.Unq;
            return CType.Function(ret, types, variadic, noProto);
        }
        return t;
    }

    private static bool TwoNamed(List<Var> l, string name)
    {
        int n = 0;
        foreach (Var v in l) if (v.Name == name) n++;
        return n > 1;
    }

    /// <summary>A type name within an expression. What computes its array sizes has to run before the expression.</summary>
    private CType TypeName(out List<Stmt>? sizes)
    {
        if (_cxx) { sizes = null; return TypeId(); }
        var outer = _pendingVla;
        _pendingVla = null;
        CType t = TypeName();
        sizes = _pendingVla;
        _pendingVla = outer;
        return t;
    }

    private static Expr After(List<Stmt>? sizes, Expr e)
    {
        if (sizes != null) for (int k = sizes.Count - 1; k >= 0; k--) e = Then(sizes[k].E!, e);
        return e;
    }

    private Spec _typeSpec;         // of the last type name: a compound literal may be static

    private CType TypeName()
    {
        Spec s = Specifiers();
        var d = new Declared();
        CType t = TypeAttributes(Declarator(s.Ty, ref d), ref d.A, P);
        if (d.Name != 0) throw Err("unexpected name in a type");
        if (d.A.Align != 0 || s.A.Align != 0) t = t.WithAlign(Math.Max(d.A.Align, s.A.Align));
        _typeSpec = s;
        return t;
    }

    private void StaticAssert()
    {
        int pos = P;
        Advance();
        Expect(Tok.LParen);
        int at = P;
        long v = ConstInt();
        string m = "";
        if (Accept(Tok.Comma)) while (K == Tok.Str) { m += _names.Name(_t[_i].Sym).Trim('"'); Advance(); }
        Expect(Tok.RParen);
        Expect(Tok.Semi);
        if (v == 0) throw Err(at, m.Length > 0 ? "static assertion failed: " + m : "static assertion failed").Label("false");
    }

    // ---- file scope ----

    private void ExternalDecl()
    {
        if (IsKw(Kw.StaticAssert)) { StaticAssert(); return; }
        if (IsKw(Kw.Asm)) { FileScopeAsm(); return; }
        if (K == Tok.LBracket)
        {
            var none = new Attrs();
            int at = _i;
            Attributes(ref none);
            if (Accept(Tok.Semi)) return;
            _i = at;
        }
        Spec s = Specifiers();
        if (Accept(Tok.Semi)) return;
        while (true)
        {
            var d = new Declared { A = s.A };
            _pendingVla = null;
            CType t = Declarator(s.Ty, ref d);
            if (d.Name == 0) throw Err("expected a name in the declaration");
            if (d.OldStyle && t.Kind == TypeKind.Func && K is not (Tok.Semi or Tok.Comma)) t = OldParameters(t, d.Params!);
            else if (d.OldStyle && !OldC && K != Tok.LBrace) throw Err(d.Params![0].Pos, $"'{d.Params[0].Name}' does not name a type");
            AsmLabel(ref d);
            Attributes(ref d.A);
            t = TypeAttributes(t, ref d.A, d.Pos);
            if (s.Typedef) DeclareTypedef(ref d, t);
            else if (t.Kind == TypeKind.Func)
            {
                Func f = DeclareFunction(d, s, t);
                if (K == Tok.LBrace)
                {
                    if (d.A.Naked) { NakedBody(f); return; }
                    if (f.HasBody && f.Unit != _unit && (s.Inline || f.Inline)) f = InlineAgain(d, s, t, f);
                    // In the runtime, macOS's and Windows's definitions replace Linux's.
                    if (f.HasBody && !f.Weak && !_runtime) throw Err(d.Pos, $"redefinition of '{f.Name}'");
                    if (f.HasBody && d.A.Weak)
                    {
                        // Of two weak definitions the first one counts.
                        SkipBalanced();
                        return;
                    }
                    if (!_runtime && f.Fallback != null && ReferenceEquals(f.Ty, f.Fallback.Ty) && !ReferenceEquals(f.Ty, t) && t.Params.Any(p => p.IsComplex) && !CType.Same(f.Ty, t))
                    {
                        // Calls before this one are of the runtime's function, which takes two doubles.
                        if (f.Referenced) throw Unsupported(d.Pos, $"a definition of '{f.Name}' of one's own after a call of it (C# port)");
                        f.Ty = t;
                    }
                    if (t.NoProto && StdC >= 202311 && !OldC) t = CType.Function(t.Base!, [], false, false);
                    // The definition's own parameters, whatever declarations came before.
                    if (!t.OldStyle || f.Ty.NoProto) f.Ty = t;
                    f.Unit = _unit;
                    f.Params = d.Params ?? [];
                    f.Pos = d.Pos;
                    if (_runtime)
                    {
                        (f.LazyTokens, f.LazyStart) = (_t, _i);
                        SkipBalanced();
                    }
                    else
                    {
                        var vla = _pendingVla;
                        _pendingVla = null;
                        FunctionBody(f, vla);
                    }
                    return;
                }
            }
            else DeclareGlobal(d, s, t);
            if (Accept(Tok.Comma)) continue;
            Expect(Tok.Semi);
            return;
        }
    }

    /// <summary>int f(a, p) char* p; { ... }</summary>
    private CType OldParameters(CType t, List<Var> ps)
    {
        Enter();
        foreach (Var p in ps) if (p.Name.Length > 0) Bind(_names.Intern(p.Name), new Symbol { Kind = SymKind.Var, V = p });
        while (K != Tok.LBrace)
        {
            Spec s = Specifiers();
            do
            {
                var d = new Declared { A = s.A };
                CType pt = Declarator(s.Ty, ref d);
                if (pt.Kind == TypeKind.Array) pt = pt.Base!.Ptr;
                else if (pt.Kind == TypeKind.Func) pt = pt.Ptr;
                string name = d.Name == 0 ? "" : _names.Name(d.Name);
                if (ps.Find(p => p.Name == name) is not { } v) throw Err(d.Pos, $"'{name}' is not a parameter");
                v.Ty = pt;
                Bind(d.Name, new Symbol { Kind = SymKind.Var, V = v });
            } while (Accept(Tok.Comma));
            Expect(Tok.Semi);
        }
        Leave();
        return new CType(TypeKind.Func)
        {
            Base = t.Base, OldStyle = true,
            Params = [.. ps.Select(p => p.Ty is { Kind: TypeKind.Float, Variant: 0 } ? CType.Double : p.Ty.IsInteger ? Promoted(new Expr(ExprKind.Var, p.Ty.Unq, p.Pos)) : p.Ty.Unq)],
        };
    }

    private Func DeclareFunction(in Declared d, in Spec s, CType t)
    {
        string name = _names.Name(d.Name);
        _declared?.Add(d.Name);
        Symbol? old = Lookup(d.Name);
        Func? f = null;
        int file = _runtime ? 0 : 1;
        if (old is { Kind: SymKind.Func } && (old.Depth >= file || (_runtime && old.Depth == 0))) f = old.F;
        else if (old != null && old.Depth == Depth && old.Kind != SymKind.Func) throw Err(d.Pos, $"'{name}' redeclared as a different kind of symbol");
        string link = d.Label ?? name;
        if (f == null && !s.Static && !_runtime) _externFuncs.TryGetValue(link, out f);
        Func? elsewhere = null;
        if (f != null && f.Unit != _unit && !_runtime && !f.Runtime && !CType.Same(f.Ty, t)) (elsewhere, f) = (f, null);
        if (f != null && !_runtime && !CType.Same(f.Ty, t) && f.Fallback?.Ty != f.Ty) throw Err(d.Pos, $"conflicting types for '{name}' ('{t}', declared before as '{f.Ty}')").Second(f.Pos, 0, "declared before here");
        if (f == null)
        {
            f = new Func { Name = name, Ty = t, Pos = d.Pos, Runtime = _runtime, Static = s.Static, Label = d.Label, Unit = _unit };
            _prog.Funcs.Add(f);
            if (_runtime) _prog.Runtime[name] = f;
            else
            {
                if (elsewhere is { HasBody: true }) f.Fallback = elsewhere;
                else
                {
                    if (!s.Static) _externFuncs[link] = f;
                    if (elsewhere != null) elsewhere.Fallback = f;
                    if (RuntimeNamed(link) is { } r) UseFallback(f, r, d.Name);
                }
            }
        }
        else if (f.Ty.NoProto) f.Ty = t;
        f.Inline |= s.Inline;
        // GNU's older rule is the other way round: extern inline is the body for inlining alone.
        bool gnuOnly = !_runtime && s.Inline && s.Extern && (Gnu89Inline || d.A.GnuInline);
        f.Exported |= !_runtime && (Gnu89Inline || d.A.GnuInline) ? !gnuOnly : !s.Inline || s.Extern;
        if (K == Tok.LBrace && f.GnuOnly && !gnuOnly) (f.Body, f.GnuOnly) = (null, false);
        else if (K == Tok.LBrace && !f.HasBody) (f.GnuOnly, f.Pos) = (gnuOnly, d.Pos);
        FunctionAttributes(f, d);
        if (f.Fallback is { NoReturn: true }) f.NoReturn = true;
        if (_warn) NoteFunction(f, d.A);
        if (old?.F != f) Bind(d.Name, new Symbol { Kind = SymKind.Func, F = f });
        return f;
    }

    /// <summary>An inline function that another file defined too: this file's own.</summary>
    private Func InlineAgain(in Declared d, in Spec s, CType t, Func other)
    {
        var f = new Func { Name = other.Name, Ty = t, Pos = d.Pos, Static = true, Inline = s.Inline, Label = d.Label, Unit = _unit };
        _prog.Funcs.Add(f);
        FunctionAttributes(f, d);
        Bind(d.Name, new Symbol { Kind = SymKind.Func, F = f });
        return f;
    }

    private void UseFallback(Func f, Func r, int name)
    {
        f.Fallback = r;
        // The runtime's long double _Complex is another type than the user's.
        if ((ReferenceEquals(r.Ty.Base, CType.ComplexRt) || r.Ty.Params.Any(p => ReferenceEquals(p, CType.ComplexRt))) && !Own().Funcs.Contains(name)) f.Ty = r.Ty;
    }

    private static bool IsStackPointer(in Spec s, in Declared d) => s.Register && d.Label?.TrimStart('%') is { } n
        && (Target.Current.Arch == Arch.X64 ? n is "rsp" or "esp" : Target.Current.Arch == Arch.A64 && n is "sp" or "wsp");

    private void DeclareGlobal(in Declared d, in Spec s, CType t)
    {
        string name = _names.Name(d.Name);
        bool auto = s.AutoType;
        _declared?.Add(d.Name);
        Symbol? old = Lookup(d.Name);
        Var? v = old is { Kind: SymKind.Var, V.Global: true } && old.Depth == Depth ? old.V : null;
        if (v == null && old != null && old.Depth == Depth) throw Err(d.Pos, $"'{name}' redeclared as a different kind of symbol");
        string link = d.Label ?? name;
        if (v == null && !s.Static && !_runtime) _externVars.TryGetValue(link, out v);
        if (v == null)
        {
            v = AddGlobal(new Var { Name = name, Ty = t, Pos = d.Pos, Global = true, Static = s.Static, Tls = s.Tls, Runtime = _runtime, Label = d.Label, Unit = _unit, StackPointer = IsStackPointer(s, d) });
            if (!s.Static && !_runtime) _externVars[link] = v;
            if (!_runtime && s.Extern && old is { Kind: SymKind.Var, V.Runtime: true }) v.Fallback = old.V;
        }
        else
        {
            if (s.Static && !v.Static && !_runtime && !v.Runtime) throw Err(d.Pos, $"static declaration of '{name}' follows non-static declaration").Second(v.Pos, 0, "declared before here");
            if (!CType.Same(v.Ty, t))
            {
                // Each file has its own idea of a struct.
                if (v.Unit == _unit || v.Runtime || (v.Ty.IsComplete && t.IsComplete && v.Ty.Size != t.Size)) throw Err(d.Pos, $"conflicting types for '{name}' ('{t}', declared before as '{v.Ty}')").Second(v.Pos, 0, "declared before here");
                if (t.IsComplete) v.Ty = t;
                v.Unit = _unit;
            }
            if (v.Ty.Kind == TypeKind.Array && v.Ty.Count < 0) v.Ty = t;
        }
        if (old?.V != v) Bind(d.Name, new Symbol { Kind = SymKind.Var, V = v });
        v.Tls |= s.Tls;
        bool wasWeak = v.Weak;
        v.Weak |= d.A.Weak;
        v.Section ??= d.A.Section;
        v.WeakRef |= d.A.WeakRef;
        if (d.A.Alias != null) { v.AliasName = d.A.Alias; return; }
        v.Align = Math.Max(v.Align, d.A.Align);
        if (Accept(Tok.Assign))
        {
            if (v.Data != null && !wasWeak) throw Err(d.Pos, $"redefinition of '{name}'");
            v.Pos = d.Pos;
            v.Defined = true;
            if (AtLoad) Load(v, auto);
            else if (auto) { Expr e = Rvalue(Assignment()); v.Ty = e.Ty.With(s.Ty.Q); StaticInit(v, [new InitItem(0, e.Ty, null, e)]); }
            else StaticInitializer(v, s.Constexpr);
        }
        else if (!s.Extern)
        {
            if (!v.Defined) v.Pos = d.Pos;
            v.Defined = true;
            v.Common = CommonVars && !v.Tls;
            if (!v.Ty.IsComplete && !(v.Ty.Kind == TypeKind.Array && v.Ty.Base!.IsComplete) && v.Ty.Kind != TypeKind.Struct)
                throw Err(d.Pos, $"variable has incomplete type '{v.Ty}'");
        }
    }

    // ---- initializers ----

    private void StaticInitializer(Var v, bool constant = false)
    {
        var items = new List<InitItem>();
        bool outer = _constant;
        _constant = true;
        long n = Initializer(v.Ty, items);
        _constant = outer;
        if (v.Ty.Kind == TypeKind.Array && v.Ty.Count < 0) v.Ty = CType.ArrayOf(v.Ty.Base!, n);
        StaticInit(v, items);
        v.IsConstexpr = constant;
        if (constant) RememberConstant(v, items);
    }

    /// <summary>One initializer for a <paramref name="ty"/>; for an array, the number of elements it has.</summary>
    private long Initializer(CType ty, List<InitItem> items)
    {
        _pendingInit = null;
        if (K == Tok.LBrace && ty.IsAggregate)
        {
            Advance();
            if (ty.Kind == TypeKind.Array && K is Tok.Str or Tok.LBrace && IsStringFor(ty, 0) && _t[SkipStrings(_i)].Kind is Tok.RBrace or Tok.Comma)
            {
                long c = StringInit(ty, 0, items);
                Accept(Tok.Comma);
                Expect(Tok.RBrace);
                return c;
            }
            long n = Aggregate(ty, 0, items, true, false);
            Expect(Tok.RBrace);
            return n;
        }
        if (ty.Kind == TypeKind.Array)
        {
            if (IsStringFor(ty, 0)) return StringInit(ty, 0, items);
            if (K == Tok.LParen && Peek() is Tok.Str or Tok.LParen)
            {
                Advance();
                long inner = Initializer(ty, items);
                Expect(Tok.RParen);
                return inner;
            }
            throw Err("an array's initializer must be in braces");
        }
        if (!_runtime && K != Tok.LBrace && ty.Kind is TypeKind.Struct or TypeKind.Vector)
        {
            Expr e = Assignment();
            if (ty.IsVector && e.Ty.IsVector) e = ConvertAssign(e, ty, e.Pos);
            if (!CType.Same(e.Ty, ty)) throw Err(e.Pos, $"cannot initialize a '{ty}' with a '{e.Ty}'");
            items.Add(new InitItem(0, ty, null, e));
            return 0;
        }
        Element(ty, 0, items, null);
        return 0;
    }

    private Expr? _pendingInit;     // an expression read before it was known what it initializes

    private Expr TakeInit()
    {
        Expr e = _pendingInit ?? Assignment();
        _pendingInit = null;
        return e;
    }

    private int SkipStrings(int i) { while (_t[i].Kind == Tok.Str) i++; return i; }

    private bool IsStringFor(CType t, int at)
    {
        if (t.Kind != TypeKind.Array || _t[_i + at].Kind != Tok.Str) return false;
        CType e = t.Base!;
        return e.IsInteger && e.Size <= 4 && _pendingInit == null && _t[SkipStrings(_i + at)].Kind is Tok.Comma or Tok.RBrace or Tok.Semi or Tok.RParen;
    }

    private long StringInit(CType ty, long off, List<InitItem> items)
    {
        Expr s = StringLiteral();
        long n = s.Ty.Count;
        if (s.Ty.Base!.Size != ty.Base!.Size) throw Err(s.Pos, "a string literal of another character type");
        if (ty.Count >= 0 && n > ty.Count)
        {
            if (n - 1 > ty.Count) { /* GCC truncates, with a warning */ }
            s.V!.Data = s.V.Data!.AsSpan(0, (int)(ty.Count * ty.Base.Size)).ToArray();
            s.V.Ty = s.Ty = CType.ArrayOf(ty.Base.Unq, ty.Count);
        }
        items.Add(new InitItem(off, s.Ty, null, s));
        return n;
    }

    private void Element(CType ty, long off, List<InitItem> items, Field? bits)
    {
        if (_pendingInit == null && K == Tok.LBrace)
        {
            if (ty.IsAggregate)
            {
                Advance();
                if (ty.Kind == TypeKind.Array && IsStringFor(ty, 0)) { StringInit(ty, off, items); Accept(Tok.Comma); }
                else Aggregate(ty, off, items, true, false);
                Expect(Tok.RBrace);
                return;
            }
            Advance();
            if (Accept(Tok.RBrace)) { items.Add(new InitItem(off, ty, bits, Cast(IntLit(0, P), ty))); return; }
            if (ty.IsComplex)
            {
                // GNU's { real, imaginary }.
                Expr re = Rvalue(Assignment());
                Expr v = Accept(Tok.Comma) && K != Tok.RBrace ? MakeOf(ty.Unq, re.Pos, re, Rvalue(Assignment())) : ConvertAssign(re, ty, re.Pos);
                items.Add(new InitItem(off, ty, null, v));
            }
            else Element(ty, off, items, bits);
            Accept(Tok.Comma);
            Expect(Tok.RBrace);
            return;
        }
        if (ty.Kind == TypeKind.Array)
        {
            if (IsStringFor(ty, 0)) { StringInit(ty, off, items); return; }
            Aggregate(ty, off, items, false, false);
            return;
        }
        if (ty.Kind is TypeKind.Struct or TypeKind.Vector)
        {
            if (_pendingInit == null && K == Tok.Str && _t[SkipStrings(_i)].Kind is Tok.Comma or Tok.RBrace) { Aggregate(ty, off, items, false, false); return; }
            Expr e = TakeInit();
            if (ty.IsVector && e.Ty.IsVector) e = ConvertAssign(e, ty, e.Pos);
            if (CType.Same(e.Ty, ty)) { items.Add(new InitItem(off, ty, null, e)); return; }
            _pendingInit = e;
            Aggregate(ty, off, items, false, false);
            return;
        }
        Expr x = Rvalue(TakeInit());
        items.Add(new InitItem(off, ty, bits, ConvertAssign(x, ty, x.Pos)));
    }

    /// <summary>The elements of an array or struct: up to the '}' when <paramref name="braced"/>, else as many as it
    /// has. With <paramref name="designated"/>, starts at a designator that continues an outer one.</summary>
    /// <param name="also">Where else the designated element goes, relative to it: [0 ... 5].a[1 ... 2] = x sets twelve, and
    /// what follows continues after the last.</param>
    private long Aggregate(CType ty, long off, List<InitItem> items, bool braced, bool designated, List<long>? also = null)
    {
        long idx = 0, max = 0, top = off;
        int member = -1;
        List<Field>? fields = ty.Struct?.Fields;
        if (ty.Kind == TypeKind.Struct && !ty.Struct!.Complete) throw Err($"'{ty}' is incomplete");
        while (true)
        {
            if (_pendingInit == null)
            {
                if (braced && K == Tok.RBrace) return max;
                // GNU's old way: { name: value }.
                bool old = braced && fields != null && K == Tok.Ident && Peek() == Tok.Colon && PlainName(_i), desig = old || K is Tok.Dot or Tok.LBracket;
                if (desig && (braced || designated))
                {
                    designated = false;
                    long repeat = 1;
                    if (fields != null)
                    {
                        if (!old && K != Tok.Dot) throw Err("expected '.name'");
                        int name = _t[old ? _i : _i + 1].Sym;
                        int f = fields.FindIndex(x => x.Name == name || (x.Name == 0 && x.Ty.Kind == TypeKind.Struct && FindField(x.Ty, name) != null));
                        if (f < 0) throw NoMember(ty, name, PosOf(_i - 1));
                        idx = f;
                        if (fields[f].Name != 0) { Advance(); if (!old || Accept(Tok.Colon)) { if (!old) Advance(); } }
                    }
                    else
                    {
                        Expect(Tok.LBracket);
                        idx = ConstInt();
                        if (Accept(Tok.Ellipsis)) repeat = ConstInt() - idx + 1;
                        Expect(Tok.RBracket);
                        if (idx < 0 || repeat < 1 || (ty.Count >= 0 && idx + repeat > ty.Count)) throw Err("array index in initializer exceeds array bounds");
                    }
                    idx += repeat - 1;
                    Field? fd = fields?[(int)idx];
                    CType et = fd?.Ty ?? ty.Base!;
                    long eo = off + (fd != null ? fd.Offset : idx * et.Size);
                    List<long>? places = also;
                    if (repeat > 1)
                    {
                        places = [];
                        foreach (long a in (IEnumerable<long>)[0, .. also ?? []])
                            for (long n = 0; n < repeat; n++) if (a != 0 || n != 0) places.Add(a - n * et.Size);
                    }
                    also = null;
                    long low = eo + Math.Min(0, places?.Min() ?? 0);
                    // Another member of a union replaces the one before.
                    if (ty.Struct is { IsUnion: true } && member >= 0 && member != idx) Forget(items, off, ty.Size, null);
                    member = (int)idx;
                    if (K is Tok.Dot or Tok.LBracket && et.IsAggregate) Aggregate(et, eo, items, false, true, places);
                    else
                    {
                        if (!Accept(Tok.Assign) && fields != null && !old) throw Err($"expected '=' but found {Shown()}");
                        // Braces give all of the element a new value, also what an earlier initializer said about it.
                        if (K == Tok.LBrace && (low < top || !braced)) Forget(items, eo, et.Size, places);
                        int from = items.Count;
                        Element(et, eo, items, fd is { BitWidth: > 0 } ? fd : null);
                        if (places != null) Repeat(items, from, places);
                    }
                    top = Math.Max(top, eo + et.Size);
                    goto next;
                }
                if (desig && !braced) return max;
            }
            {
                long limit = fields != null ? (ty.Struct!.IsUnion ? Math.Min(1, fields.Count) : fields.Count) : ty.Count < 0 ? long.MaxValue : ty.Count;
                if (idx >= limit)
                {
                    if (!braced) return max;
                    // Excess elements: evaluated by neither GCC nor Clang; both only warn.
                    if (_pendingInit == null) Assignment();
                    _pendingInit = null;
                    goto next;
                }
                Field? fd = fields?[(int)idx];
                CType et = fd?.Ty ?? ty.Base!;
                long eo = off + (fd != null ? fd.Offset : idx * et.Size);
                if (K == Tok.EmbedData && _pendingInit == null)
                {
                    long many = EmbedInto(et, eo, limit - idx, items);
                    if (many > 0)
                    {
                        idx += many - 1;
                        top = Math.Max(top, eo + many);
                        goto next;
                    }
                }
                if (K == Tok.LBrace && _pendingInit == null && eo < top) Forget(items, eo, et.Size, null);
                Element(et, eo, items, fd is { BitWidth: > 0 } ? fd : null);
                top = Math.Max(top, eo + et.Size);
                member = (int)Math.Min(idx, int.MaxValue);
            }
        next:
            idx++;
            max = Math.Max(max, idx);
            if (braced)
            {
                if (!Accept(Tok.Comma)) return max;
                continue;
            }
            bool full = fields != null ? ty.Struct!.IsUnion || idx >= fields.Count : ty.Count >= 0 && idx >= ty.Count;
            if (full || K != Tok.Comma || Peek() is Tok.RBrace or Tok.Dot or Tok.LBracket) return max;
            Advance();
        }
    }

    private static void Forget(List<InitItem> items, long at, long size, List<long>? places)
    {
        items.RemoveAll(i => i.Offset >= at && i.Offset < at + size);
        if (places != null) foreach (long p in places) items.RemoveAll(i => i.Offset >= at + p && i.Offset < at + p + size);
    }

    /// <summary>Copies the items from <paramref name="from"/> on to other places. What is not constant is evaluated once.</summary>
    private void Repeat(List<InitItem> items, int from, List<long> places)
    {
        int n = items.Count - from;
        for (int k = from; k < from + n; k++)
        {
            InitItem i = items[k];
            if (_fn == null || i.Value.Kind == ExprKind.Str || Eval(i.Value, out _)) continue;
            Var t = NewTemp(i.Value.Ty, i.Value.Pos);
            items[k] = i with { Value = Then(MakeAssign(VarRef(t, i.Value.Pos), i.Value, i.Value.Pos), VarRef(t, i.Value.Pos)) };
            foreach (long p in places) items.Add(i with { Offset = i.Offset + p, Value = VarRef(t, i.Value.Pos) });
        }
        for (int k = from; k < from + n; k++)
            if (items[k].Value.Kind != ExprKind.Comma || Eval(items[k].Value, out _))
                foreach (long p in places) items.Add(items[k] with { Offset = items[k].Offset + p });
    }

    /// <summary>Evaluates constant initializers into the variable's bytes and relocations.</summary>
    private void StaticInit(Var v, List<InitItem> items)
    {
        bool outer = _static;
        _static = true;
        StaticValues(v, items);
        _static = outer;
    }

    private void StaticValues(Var v, List<InitItem> items)
    {
        if (!v.Ty.IsComplete) throw Err(v.Pos, $"variable has incomplete type '{v.Ty}'");
        long size = v.Ty.Size;
        foreach (InitItem it in items) size = Math.Max(size, it.Offset + it.Ty.Size);   // a flexible array member
        if (size > int.MaxValue / 2) throw Err(v.Pos, "the object is too large");
        var data = new byte[size];
        foreach (InitItem it in items)
        {
            Span<byte> to = data.AsSpan((int)it.Offset);
            long at = it.Offset, end = at + it.Ty.Size;
            if (it.Bits == null) v.Relocs.RemoveAll(r => r.Offset >= at && r.Offset < end);
            if (it.Value.Kind == ExprKind.Str && it.Ty.Kind == TypeKind.Array)
            {
                it.Value.V!.Data.AsSpan().CopyTo(to);
                continue;
            }
            if (it.Value.Kind == ExprKind.Make)
            {
                StaticParts(v, it.Value, at, data);
                continue;
            }
            if (it.Value is { Kind: ExprKind.CompoundLit, V.Data: { } lit } && it.Ty.IsMemory)
            {
                lit.AsSpan().CopyTo(to);
                foreach (Reloc r in it.Value.V!.Relocs) v.NewRelocs.Add(r with { Offset = r.Offset + at });
                continue;
            }
            if (!Eval(it.Value, out Const c)) throw Err(it.Value.Pos, "global initializer is not a compile-time constant");
            if (it.Bits is { } bf)
            {
                WriteBits(to, bf, new UInt128((ulong)c.Hi, (ulong)c.I));
                continue;
            }
            if (c.IsAddress)
            {
                if (it.Ty.Size != 8 && !it.Ty.IsPtr && !(c.Minus != null && it.Ty.Size == 4)) throw Err(it.Value.Pos, "global initializer is not a compile-time constant");
                v.NewRelocs.Add(new Reloc(at, c.Base, c.Fn, c.I, c.Label, c.Minus, (int)it.Ty.Size));
                continue;
            }
            WriteScalar(to, it.Ty, c);
        }
        v.Data = data;
    }

    private void StaticParts(Var v, Expr make, long at, byte[] data)
    {
        foreach (InitItem i in make.Items!)
            if (i.Value.Kind == ExprKind.Make) StaticParts(v, i.Value, at + i.Offset, data);
            else if (!Eval(i.Value, out Const c) || c.IsAddress) throw Err(i.Value.Pos, "global initializer is not a compile-time constant");
            else WriteScalar(data.AsSpan((int)(at + i.Offset)), i.Ty, c);
    }

    private static void WriteBits(Span<byte> to, Field f, UInt128 v)
    {
        for (int k = 0; k < f.BitWidth; k++)
        {
            int at = f.BitOffset + k;
            byte bit = (byte)(1 << (at & 7));
            if ((v >> k & 1) != 0) to[at >> 3] |= bit; else to[at >> 3] &= (byte)~bit;
        }
    }

    private static void WriteScalar(Span<byte> to, CType t, in Const c)
    {
        switch (t.Kind)
        {
            case TypeKind.Float when double.IsNaN(c.F): BinaryPrimitives.WriteInt32LittleEndian(to, (int)FloatFormat.Bits64(c.F, t)); break;
            case TypeKind.Float16 or TypeKind.BFloat16: BinaryPrimitives.WriteInt16LittleEndian(to, (short)FloatFormat.Bits64(c.F, t)); break;
            case TypeKind.LDouble when !t.IsX87: BinaryPrimitives.WriteDoubleLittleEndian(to, c.F); break;
            case TypeKind.Float: BinaryPrimitives.WriteSingleLittleEndian(to, (float)c.F); break;
            case TypeKind.Double: BinaryPrimitives.WriteDoubleLittleEndian(to, c.F); break;
            case TypeKind.LDouble: c.L.Write(to); break;
            case TypeKind.Int128 or TypeKind.UInt128 or TypeKind.Float128:
                BinaryPrimitives.WriteInt64LittleEndian(to, c.I);
                BinaryPrimitives.WriteInt64LittleEndian(to[8..], c.Hi);
                break;
            default:
                Span<byte> b = stackalloc byte[8];
                BinaryPrimitives.WriteInt64LittleEndian(b, c.I);
                b[..(int)t.Size].CopyTo(to);
                break;
        }
    }

    /// <summary>The field called <paramref name="name"/>, also inside anonymous members; offsets are from the outside.</summary>
    private static Field? FindField(CType t, int name)
    {
        foreach (Field f in t.Struct!.Fields)
        {
            if (f.Name == name) return f;
            if (f.Name != 0 || f.Ty.Kind != TypeKind.Struct) continue;
            if (FindField(f.Ty, name) is not { } g) continue;
            return new Field { Name = name, Ty = g.Ty.With(f.Ty.Q), Offset = f.Offset + g.Offset, BitWidth = g.BitWidth, BitOffset = g.BitOffset, UnitSize = g.UnitSize };
        }
        return null;
    }
}
