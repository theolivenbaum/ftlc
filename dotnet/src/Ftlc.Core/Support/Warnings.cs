using System.Collections.Frozen;

namespace Ftlc.Support;

/// <summary>Every warning, in the order of the original's table (src/support/diag.h).</summary>
public enum Warn : byte
{
    UnusedVariable, UnusedParameter, ReturnType, Parentheses, UnusedResult, Deprecated, AsmFnPtr, Odr, ReturnLocalAddr,
    Dangling, IteratorInvalidation, UseAfterMove, UncheckedResult, ResourceCopy, DeleteNonVirtualDtor, SignCompare,
    UnreachableCode, UnusedFunction, UnusedPrivateField, Perf, Include, Padding, Attributes, EnumCompare, Format,
    Switch, SwitchEnum, UnusedRaii, TypeLimits, IntDivision, SizeofPointer, Reorder, InfiniteRecursion, Uninitialized,
    JoinableThread, SelfAssign, DuplicatedCond, StaticAssertUnchecked, DuplicatedBranches, RedundantExpr, CatchValue,
    MissingOverride, VirtualInCtor, BadComparator, NoexceptMove, RangeLoopCopy, DoubleLookup, StringConcatLoop,
    PointlessMove, TrivialDtor, ImplicitFallthrough, ArrayBounds, ContainerSizeEmpty, UseContains, UnusedField, Cpp,
    TemplateString, DeprecatedEnumEnum, DeprecatedEnumFloat, ArrayCompare, ShiftCountOverflow, ShiftCountNegative,
    FormatSecurity, WriteStrings, FunctionPointerCast, Narrowing, DiscardedQualifiers, PackedBitfieldLayout,
    InvalidNumberLiteral, InvalidPaste, SwitchNonInteger, ReadOnlyAssignment, RvalueRefToLvalue, ReorderInitList,
    ConstexprOffEnd, IncompleteParameter, RangeForListDecay, IntegerComplex, IncompatiblePointerTypes, Plugin,
    Count,
}

[Flags]
public enum WarnGroups : ushort
{
    None = 0, Default = 1, All = 2, AllCxx = 4, Extra = 8, ExtraC = 16, Unused = 32, Perf = 64, NotEverything = 128, KeepsForm = 256,
}

/// <summary>Which warnings are on, and which are errors: the state that -W options build.</summary>
public sealed class WarningOptions
{
    private static readonly (string Name, WarnGroups Groups)[] Table = MakeTable();
    private readonly bool[] _on = new bool[(int)Warn.Count], _set = new bool[(int)Warn.Count], _asked = new bool[(int)Warn.Count];
    private readonly List<(string Name, bool On)> _groups = [], _errors = [];
    private bool _cxx;

    /// <summary>-w</summary>
    public bool None { get; set; }
    /// <summary>-Werror</summary>
    public bool AllErrors { get; set; }

    public WarningOptions()
    {
        for (int k = 0; k < _on.Length; k++) _on[k] = (Table[k].Groups & WarnGroups.Default) != 0;
    }

    public static string Name(Warn w) => Table[(int)w].Name;
    public static WarnGroups Groups(Warn w) => Table[(int)w].Groups;
    public bool On(Warn w) => !None && _on[(int)w];
    /// <summary>Asked for by name or group, not just on by default.</summary>
    public bool Asked(Warn w) => On(w) && _asked[(int)w];

    private static bool IsGroup(string n) => n is "all" or "extra" or "unused" or "perf" or "everything";

    private bool InGroup(string group, int w)
    {
        WarnGroups g = Table[w].Groups;
        return group switch
        {
            "all" => (g & WarnGroups.All) != 0 || (_cxx && (g & WarnGroups.AllCxx) != 0),
            "extra" => (g & WarnGroups.Extra) != 0 || (!_cxx && (g & WarnGroups.ExtraC) != 0),
            "unused" => (g & WarnGroups.Unused) != 0,
            "perf" => (g & WarnGroups.Perf) != 0,
            _ => (g & (WarnGroups.Perf | WarnGroups.NotEverything)) == 0,
        };
    }

    private static string Alias(string n) => n switch
    {
        "return-stack-address" => "return-local-addr", "sizeof-array-argument" or "sizeof-pointer-div" => "sizeof-pointer",
        "range-loop-construct" => "range-loop-copy", "suggest-override" or "inconsistent-missing-override" => "missing-override",
        "fnptr-cast" => "function-pointer-cast", _ => n,
    };

    private static string PragmaAlias(string n) => Alias(n) switch
    {
        "unused-but-set-variable" => "unused-variable", "unused-but-set-parameter" => "unused-parameter", "deprecated" => "deprecated-declarations",
        "dangling-reference" or "dangling-pointer" => "dangling", "unused-member-function" => "unused-function",
        "tautological-compare" or "logical-op" => "redundant-expr", "reorder-ctor" => "reorder",
        "delete-non-abstract-non-virtual-dtor" => "delete-non-virtual-dtor", "format=" or "format=1" or "format=2" => "format", var a => a,
    };

    /// <summary>The name before the '=' of a warning that takes a level, else null.</summary>
    private static string? Leveled(string n)
    {
        int eq = n.IndexOf('=');
        return eq > 0 && LeveledNames.Contains(n[..eq]) ? n[..eq] : null;
    }

    private HashSet<string>? _pluginsOff;
    /// <summary>Whether the warnings of one plugin are on: not after -Wno-plugin-NAME.</summary>
    public bool OnFor(string plugin) => _pluginsOff?.Contains(plugin) != true;

    /// <summary>-W<paramref name="name"/> or -Wno-...; false when this compiler has no such warning.</summary>
    public bool Set(string name, bool on)
    {
        name = Alias(name);
        if (name.StartsWith("plugin-", StringComparison.Ordinal))
        {
            if (on) _pluginsOff?.Remove(name[7..]);
            else (_pluginsOff ??= []).Add(name[7..]);
            return true;
        }
        if (IsGroup(name))
        {
            _groups.Add((name, on));
            if (name != "perf") return true;
        }
        bool found = false;
        for (int k = 0; k < Table.Length; k++)
            if (Table[k].Name == name) { _set[k] = _on[k] = _asked[k] = on; _set[k] = true; found = true; }
        if (name == "format=2")
        {
            foreach (Warn w in (ReadOnlySpan<Warn>)[Warn.Format, Warn.FormatSecurity]) { _set[(int)w] = true; _on[(int)w] = _asked[(int)w] = on; }
            return true;
        }
        if (!found && Leveled(name) is { } bare) return Set(bare, on && !name.EndsWith("=0", StringComparison.Ordinal));
        return found;
    }

    /// <summary>-Werror=<paramref name="name"/> or -Wno-error=...; false when the name is unknown.</summary>
    public bool SetError(string name, bool on)
    {
        string n = Alias(Leveled(name) ?? name);
        if (!KnownName(n)) return false;
        if (on || !IsGroup(n)) _errors.Add((n, on));
        if (name == "format=2") _errors.Add(("format-security", on));
        if (on) Set(name, true);
        return true;
    }

    /// <summary>What the groups given mean for this language. Names given one by one win over groups.</summary>
    public void Resolve(bool cxx)
    {
        _cxx = cxx;
        foreach (var (group, on) in _groups)
            for (int k = 0; k < Table.Length; k++)
                if (!_set[k] && InGroup(group, k))
                {
                    _on[k] = _asked[k] = on;
                    if ((Table[k].Groups & WarnGroups.KeepsForm) != 0 && group == "all") _asked[k] = false;
                }
    }

    public bool IsError(Warn w)
    {
        for (int k = _errors.Count - 1; k >= 0; k--)
            if (_errors[k].Name == Name(w) || (IsGroup(_errors[k].Name) && InGroup(_errors[k].Name, (int)w))) return _errors[k].On;
        return AllErrors;
    }

    /// <summary>For what is an error unless turned down (GCC's permerror): 0 off, 1 a warning, 2 an error.</summary>
    public int Permitted(Warn w)
    {
        if (!_on[(int)w]) return 0;
        for (int k = _errors.Count - 1; k >= 0; k--) if (_errors[k].Name == Name(w)) return _errors[k].On ? 2 : 1;
        return 2;
    }

    private static bool KnownName(string n) =>
        IsGroup(n) || Array.Exists(Table, t => t.Name == n) || n.StartsWith("plugin-", StringComparison.Ordinal) || GccNames.Contains(n);

    /// <summary>Whether GCC or this compiler has a warning of that name.</summary>
    public static bool Known(string name) => name == "format=2" || KnownName(Alias(Leveled(name) ?? name));

    /// <summary>The warnings that a name in a #pragma means.</summary>
    public List<Warn> InPragma(string name)
    {
        name = PragmaAlias(name);
        var l = new List<Warn>();
        for (int k = 0; k < Table.Length; k++) if (IsGroup(name) ? InGroup(name, k) : Table[k].Name == name) l.Add((Warn)k);
        return l;
    }

    public static string? Suggestion(string name)
    {
        var s = new Suggester(name);
        foreach (var (n, _) in Table) s.Consider(n);
        foreach (string a in (ReadOnlySpan<string>)["return-stack-address", "sizeof-array-argument", "sizeof-pointer-div", "range-loop-construct", "suggest-override", "inconsistent-missing-override"]) s.Consider(a);
        return s.Unique ? s.Best : null;
    }

    private static readonly FrozenSet<string> LeveledNames = """
        abi aligned-new alloca-larger-than alloc-size-larger-than array-bounds array-parameter attribute-alias
        bidi-chars cast-align catch-value dangling-pointer format format-overflow format-truncation
        frame-larger-than hidden-declarations implicit-fallthrough larger-than leading-whitespace normalized
        overloaded-virtual placement-new sfinae-incomplete shadow shift-overflow stack-usage strict-aliasing
        strict-overflow stringop-overflow suggest-attribute trailing-whitespace uninit-variable-checking
        unused-but-set-parameter unused-but-set-variable unused-const-variable use-after-free vla-larger-than
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet();

    /// <summary>GCC's warnings that this compiler accepts and does not have.</summary>
    private static readonly FrozenSet<string> GccNames = """
        NSObject-attribute abbreviated-auto-in-template-arg abi abi-tag absolute-value address
        address-of-packed-member aggregate-return aggressive-loop-optimizations aligned-new all alloc-size
        alloc-size-larger-than alloc-zero alloca alloca-larger-than analyzer-allocation-size
        analyzer-deref-before-check analyzer-double-fclose analyzer-double-free
        analyzer-exposure-through-output-file analyzer-exposure-through-uninit-copy
        analyzer-fd-access-mode-mismatch analyzer-fd-double-close analyzer-fd-leak analyzer-fd-phase-mismatch
        analyzer-fd-type-mismatch analyzer-fd-use-after-close analyzer-fd-use-without-check analyzer-file-leak
        analyzer-free-of-non-heap analyzer-imprecise-fp-arithmetic analyzer-infinite-loop
        analyzer-infinite-recursion analyzer-jump-through-null analyzer-malloc-leak
        analyzer-mismatching-deallocation analyzer-null-argument analyzer-null-dereference
        analyzer-out-of-bounds analyzer-overlapping-buffers analyzer-possible-null-argument
        analyzer-possible-null-dereference analyzer-putenv-of-auto-var analyzer-shift-count-negative
        analyzer-shift-count-overflow analyzer-stale-setjmp-buffer analyzer-symbol-too-complex
        analyzer-tainted-allocation-size analyzer-tainted-array-index analyzer-tainted-assertion
        analyzer-tainted-divisor analyzer-tainted-offset analyzer-tainted-size analyzer-throw-of-unexpected-type
        analyzer-too-complex analyzer-undefined-behavior-ptrdiff analyzer-undefined-behavior-strtok
        analyzer-unsafe-call-within-signal-handler analyzer-use-after-free
        analyzer-use-of-pointer-in-stale-stack-frame analyzer-use-of-uninitialized-value
        analyzer-va-arg-type-mismatch analyzer-va-list-exhausted analyzer-va-list-leak
        analyzer-va-list-use-after-va-end analyzer-write-to-const analyzer-write-to-string-literal
        arith-conversion array-bounds array-compare array-parameter attribute-alias attribute-warning attributes
        auto-profile bad-function-cast bidi-chars bool-compare bool-operation builtin-declaration-mismatch
        builtin-macro-redefined c++-compat c++0x-compat c++11-compat c++11-extensions c++14-compat
        c++14-extensions c++17-compat c++17-extensions c++1z-compat c++20-compat c++20-extensions
        c++23-extensions c++26-compat c++26-extensions c++2a-compat c11-c23-compat c23-c2y-compat c90-c99-compat
        c99-c11-compat calloc-transposed-args cannot-profile cast-align cast-function-type cast-qual
        cast-user-defined catch-value changes-meaning char-subscripts chkp class-conversion class-memaccess
        clobbered comma-subscript comment comments compare-distinct-pointer-types complain-wrong-lang
        conditionally-supported conversion conversion-null coverage-invalid-line-number coverage-mismatch
        coverage-too-many-conditions coverage-too-many-paths cpp ctad-maybe-unsupported ctor-dtor-privacy
        dangling-else dangling-pointer dangling-reference date-time declaration-after-statement
        declaration-missing-parameter-type defaulted-function-deleted delete-incomplete delete-non-virtual-dtor
        deprecated deprecated-copy deprecated-copy-dtor deprecated-declarations deprecated-enum-enum-conversion
        deprecated-enum-float-conversion deprecated-literal-operator deprecated-non-prototype deprecated-openmp
        deprecated-variadic-comma-omission designated-init disabled-optimization discarded-array-qualifiers
        discarded-qualifiers div-by-zero double-promotion duplicate-decl-specifier duplicated-branches
        duplicated-cond effc++ elaborated-enum-base empty-body endif-labels enum-compare enum-conversion
        enum-int-mismatch error-implicit-function-declaration exceptions expansion-to-defined
        expose-global-module-tu-local external-tu-local extra extra-semi flex-array-member-not-at-end
        float-conversion float-equal format format-contains-nul format-diag format-extra-args format-nonliteral
        format-overflow format-security format-signedness format-truncation format-y2k format-zero-length
        frame-address frame-larger-than free-labels free-nonheap-object global-module hardened header-guard hsa
        if-not-aligned ignored-attributes ignored-qualifiers implicit implicit-fallthrough
        implicit-function-declaration implicit-int inaccessible-base incompatible-pointer-types
        infinite-recursion inherited-variadic-ctor init-list-lifetime init-self inline int-conversion
        int-in-bool-context int-to-pointer-cast interference-size invalid-constexpr invalid-imported-macros
        invalid-memory-model invalid-offsetof invalid-pch invalid-utf8 jump-misses-init keyword-macro
        larger-than leading-whitespace literal-suffix logical-not-parentheses logical-op long-long
        lto-type-mismatch main maybe-musttail-local-addr maybe-uninitialized memset-elt-size
        memset-transposed-args misleading-indentation mismatched-dealloc mismatched-new-delete mismatched-tags
        missing-attributes missing-braces missing-declarations missing-field-initializers
        missing-format-attribute missing-include-dirs missing-noreturn missing-parameter-name
        missing-parameter-type missing-profile missing-prototypes missing-requires missing-template-keyword
        missing-variable-declarations multichar multiple-inheritance multiple-parameter-fwd-decl-lists
        multistatement-macros musttail-local-addr namespaces narrowing nested-externs no-alloc-size-larger-than
        no-alloca-larger-than no-frame-larger-than no-larger-than no-stack-usage no-vla-larger-than noexcept
        noexcept-type non-c-typedef-for-linkage non-template-friend non-virtual-dtor nonnull nonnull-compare
        normalized nrvo null-dereference odr old-style-cast old-style-declaration old-style-definition
        openacc-parallelism openmp openmp-simd overflow overlength-strings overloaded-virtual override-init
        override-init-side-effects packed packed-bitfield-compat packed-not-aligned padded parentheses pedantic
        pessimizing-move placement-new pmf-conversions pointer-arith pointer-compare pointer-sign
        pointer-to-int-cast pragma-once-outside-header pragmas prio-ctor-dtor psabi range-loop-construct
        redundant-decls redundant-move redundant-tags register reorder restrict return-local-addr
        return-mismatch return-type scalar-storage-order self-move sequence-point sfinae-incomplete shadow
        shadow-compatible-local shadow-local shift-count-negative shift-count-overflow shift-negative-value
        shift-overflow sign-compare sign-conversion sign-promo sized-deallocation sizeof-array-argument
        sizeof-array-div sizeof-pointer-div sizeof-pointer-memaccess stack-protector stack-usage strict-aliasing
        strict-flex-arrays strict-null-sentinel strict-overflow strict-prototypes string-compare
        stringop-overflow stringop-overread stringop-truncation subobject-linkage suggest-attribute
        suggest-final-methods suggest-final-types suggest-override switch switch-bool switch-default switch-enum
        switch-outside-range switch-unreachable sync-nand synth system-headers tautological-compare
        template-body template-id-cdtor template-names-tu-local templates terminate traditional
        traditional-conversion trailing-whitespace trampolines trigraphs trivial-auto-var-init tsan type-limits
        undef unicode uninitialized unknown-pragmas unreachable-code unsafe-loop-optimizations
        unsuffixed-float-constants unterminated-string-initialization unused unused-but-set-parameter
        unused-but-set-variable unused-const-variable unused-function unused-label unused-local-typedefs
        unused-macros unused-result unused-value unused-variable use-after-free useless-cast varargs
        variadic-macros vector-operation-performance vexing-parse virtual-inheritance virtual-move-assign vla
        vla-larger-than vla-parameter volatile volatile-register-var write-strings xor-used-as-pow
        zero-as-null-pointer-constant zero-length-bounds
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet();

    private static (string, WarnGroups)[] MakeTable() =>
    [
        ("unused-variable", WarnGroups.Default | WarnGroups.All | WarnGroups.Unused),
        ("unused-parameter", WarnGroups.Extra | WarnGroups.Unused),
        ("return-type", WarnGroups.Default | WarnGroups.All),
        ("parentheses", WarnGroups.Default | WarnGroups.All),
        ("unused-result", WarnGroups.Default | WarnGroups.All),
        ("deprecated-declarations", WarnGroups.Default),
        ("asm-function-pointer", WarnGroups.Default),
        ("odr", WarnGroups.Default),
        ("return-local-addr", WarnGroups.Default | WarnGroups.All),
        ("dangling", WarnGroups.Default | WarnGroups.All),
        ("iterator-invalidation", WarnGroups.Default | WarnGroups.All),
        ("use-after-move", WarnGroups.Default | WarnGroups.All),
        ("unused-result", WarnGroups.All),
        ("resource-copy", WarnGroups.Default | WarnGroups.All),
        ("delete-non-virtual-dtor", WarnGroups.Default | WarnGroups.All),
        ("sign-compare", WarnGroups.AllCxx | WarnGroups.ExtraC),
        ("unreachable-code", WarnGroups.All),
        ("unused-function", WarnGroups.All | WarnGroups.Unused),
        ("unused-private-field", WarnGroups.All | WarnGroups.Unused),
        ("perf", WarnGroups.Perf),
        ("include", WarnGroups.NotEverything),
        ("padding", WarnGroups.All),
        ("attributes", WarnGroups.All),
        ("enum-compare", WarnGroups.Default | WarnGroups.All),
        ("format", WarnGroups.Default | WarnGroups.All),
        ("switch", WarnGroups.Default | WarnGroups.All),
        ("switch-enum", WarnGroups.None),
        ("unused-raii", WarnGroups.Default | WarnGroups.All),
        ("type-limits", WarnGroups.Default | WarnGroups.All),
        ("int-division", WarnGroups.Default | WarnGroups.All),
        ("sizeof-pointer", WarnGroups.Default | WarnGroups.All),
        ("reorder", WarnGroups.Default | WarnGroups.All),
        ("infinite-recursion", WarnGroups.Default | WarnGroups.All),
        ("uninitialized", WarnGroups.Default | WarnGroups.All),
        ("joinable-thread", WarnGroups.Default | WarnGroups.All),
        ("self-assign", WarnGroups.Default | WarnGroups.All),
        ("duplicated-cond", WarnGroups.Default | WarnGroups.All),
        ("static-assert-unchecked", WarnGroups.Default | WarnGroups.All),
        ("duplicated-branches", WarnGroups.All),
        ("redundant-expr", WarnGroups.All),
        ("catch-value", WarnGroups.Default | WarnGroups.All | WarnGroups.KeepsForm),
        ("missing-override", WarnGroups.AllCxx),
        ("virtual-in-ctor", WarnGroups.Default | WarnGroups.All),
        ("bad-comparator", WarnGroups.Default | WarnGroups.All),
        ("noexcept-move", WarnGroups.AllCxx),
        ("range-loop-copy", WarnGroups.AllCxx),
        ("double-lookup", WarnGroups.Perf),
        ("string-concat-loop", WarnGroups.Perf),
        ("pointless-move", WarnGroups.Perf),
        ("trivial-dtor", WarnGroups.Perf),
        ("implicit-fallthrough", WarnGroups.All),
        ("array-bounds", WarnGroups.Default | WarnGroups.All),
        ("container-size-empty", WarnGroups.AllCxx),
        ("use-contains", WarnGroups.AllCxx),
        ("unused-field", WarnGroups.All),
        ("cpp", WarnGroups.Default | WarnGroups.All),
        ("template-string", WarnGroups.Default | WarnGroups.All),
        ("deprecated-enum-enum-conversion", WarnGroups.Default | WarnGroups.All),
        ("deprecated-enum-float-conversion", WarnGroups.Default | WarnGroups.All),
        ("array-compare", WarnGroups.Default | WarnGroups.All),
        ("shift-count-overflow", WarnGroups.Default | WarnGroups.All),
        ("shift-count-negative", WarnGroups.Default | WarnGroups.All),
        ("format-security", WarnGroups.None),
        ("write-strings", WarnGroups.Default | WarnGroups.All),
        ("function-pointer-cast", WarnGroups.Default | WarnGroups.All),
        ("narrowing", WarnGroups.Default | WarnGroups.All),
        ("discarded-qualifiers", WarnGroups.Default | WarnGroups.All),
        ("packed-bitfield-layout", WarnGroups.Default),
        ("invalid-number-literal", WarnGroups.Default),
        ("invalid-paste", WarnGroups.Default),
        ("switch-non-integer", WarnGroups.Default),
        ("read-only-assignment", WarnGroups.Default),
        ("rvalue-reference-to-lvalue", WarnGroups.Default),
        ("reorder-init-list", WarnGroups.Default),
        ("constexpr-off-end", WarnGroups.Default),
        ("incomplete-parameter", WarnGroups.Default),
        ("range-for-list-decay", WarnGroups.Default),
        ("integer-complex", WarnGroups.Default),
        ("incompatible-pointer-types", WarnGroups.Default | WarnGroups.All),
        ("plugin", WarnGroups.Default | WarnGroups.All),
    ];
}
