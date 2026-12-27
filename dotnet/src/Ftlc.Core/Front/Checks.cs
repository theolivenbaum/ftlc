using System.Collections.Frozen;
using Ftlc.Support;

namespace Ftlc.Front;

// Constraints of the language that no code depends on, for the user's code only.
public sealed partial class Parser
{
    private int _paramDepth = -1;       // of the function whose body is parsed

    /// <summary>Whether a name may be declared here: no other object, function or constant of this scope has it.</summary>
    private void CheckNew(int name, int pos)
    {
        if (_runtime || Lookup(name) is not { } old || !(old.Depth == Depth || (old.Depth == _paramDepth && Depth == _paramDepth + 1))) return;
        CompileError e = Err(pos, old.Kind is SymKind.Typedef or SymKind.Func ? $"'{_names.Name(name)}' redeclared as a different kind of symbol" : $"redefinition of '{_names.Name(name)}'");
        if (old is { Kind: SymKind.Var, V: { Pos: > 0 } v }) e.Second(v.Pos, 0, "first defined here");
        throw e;
    }

    private CompileError? BadWords(int longs, bool uns, bool sgn, bool shrt, bool isInt, bool chr, bool dbl, bool flt, bool other, int pos)
    {
        int kinds = (chr ? 1 : 0) + (dbl ? 1 : 0) + (flt ? 1 : 0) + (other ? 1 : 0), widths = (shrt ? 1 : 0) + (longs > 0 ? 1 : 0);
        bool ok = longs <= 2 && !(uns && sgn) && kinds <= 1 && widths <= 1
            && !(chr && (isInt || widths > 0)) && !(flt && (isInt || widths > 0 || uns || sgn)) && !(dbl && (isInt || shrt || longs > 1 || uns || sgn))
            && !(other && (isInt || widths > 0 || uns || sgn));
        return ok ? null : Err(pos, "invalid combination of type specifiers");
    }

    private void CheckFields(StructDef d, List<int> places)
    {
        if (_runtime) return;
        var seen = new Dictionary<int, int>();
        void Names(StructDef s, int pos)
        {
            foreach (Field f in s.Fields)
                if (f.Name == 0) { if (f.Ty.Unq.Struct is { } inner && f.BitWidth == 0) Names(inner, pos); }
                else if (!seen.TryAdd(f.Name, pos)) throw Err(pos, $"redeclaration of member '{_names.Name(f.Name)}'").Second(seen[f.Name], 0, "first declared here");
        }
        for (int k = 0; k < d.Fields.Count; k++)
        {
            Field f = d.Fields[k];
            if (f.Name == 0) { if (f.Ty.Unq.Struct is { } inner && f.BitWidth == 0) Names(inner, places[k]); }
            else if (!seen.TryAdd(f.Name, places[k])) throw Err(places[k], $"redeclaration of member '{_names.Name(f.Name)}'").Second(seen[f.Name], 0, "first declared here");
            if (f.Ty.IsComplete || f.BitWidth != 0) continue;
            if (f.Ty is not { Kind: TypeKind.Array, Count: < 0 }) throw Err(places[k], $"field '{_names.Name(f.Name)}' has incomplete type '{f.Ty}'");
            if (!d.IsUnion && k + 1 < d.Fields.Count) throw Err(places[k], "flexible array member not at end of struct");
        }
    }

    // ---- jumps into the scope of a variable-length array ----

    private sealed record VlaScope(Var V, VlaScope? Outer);

    private VlaScope? _vlaScope;
    private readonly List<(LabelDef Label, VlaScope? From, int Pos)> _gotos = [];
    private readonly Dictionary<LabelDef, VlaScope?> _labelScopes = [];
    private readonly Stack<VlaScope?> _switchScopes = new();

    private static Var? Entered(VlaScope? from, VlaScope? to)
    {
        for (VlaScope? s = to; s != null; s = s.Outer)
        {
            VlaScope? f = from;
            while (f != null && f != s) f = f.Outer;
            if (f == null) return s.V;
        }
        return null;
    }

    private void CheckJumps()
    {
        foreach (var (label, from, pos) in _gotos)
            if (_labelScopes.TryGetValue(label, out VlaScope? to) && Entered(from, to) is { } v)
                throw Err(pos, $"jump to label '{label.Name}' into the scope of the variable-length array '{v.Name}'").Second(v.Pos, 0, "declared here");
        _gotos.Clear();
        _labelScopes.Clear();
    }

    private void CheckCase(int pos)
    {
        if (Entered(_switchScopes.Peek(), _vlaScope) is { } v)
            throw Err(pos, $"jump to case label into the scope of the variable-length array '{v.Name}'").Second(v.Pos, 0, "declared here");
    }

    // ---- library functions without their header ----

    /// <summary>The standard headers that the file at hand includes.</summary>
    public IReadOnlySet<string> Included { get; set; } = FrozenSet<string>.Empty;

    private static readonly (string Headers, string Names)[] HeaderNames =
    [
        ("string.h memory.h", "memcpy memmove memset memcmp memchr strlen strcpy strncpy strcat strncat strcmp strncmp strchr strrchr strstr strspn strcspn strpbrk strtok strerror strdup strndup strcoll strxfrm strnlen"),
        ("stdlib.h malloc.h", "malloc calloc realloc free"),
        ("stdlib.h", "abort exit atexit atoi atol atoll atof strtol strtoll strtoul strtoull strtod strtof strtold qsort bsearch abs labs llabs div ldiv rand srand getenv system aligned_alloc at_quick_exit quick_exit _Exit"),
        ("stdio.h", "printf fprintf sprintf snprintf vprintf vfprintf vsprintf vsnprintf puts fputs putchar fputc putc getchar fgetc getc fgets scanf fscanf sscanf fopen fclose fflush fread fwrite fseek ftell rewind feof ferror clearerr perror remove rename tmpfile setvbuf setbuf ungetc"),
        ("math.h tgmath.h", "sqrt sqrtf pow powf exp expf log logf log10 log2 sin sinf cos cosf tan atan atan2 asin acos sinh cosh tanh floor floorf ceil ceilf fabs fabsf fmod round roundf trunc hypot cbrt fmin fmax lround llround exp2 log1p expm1 frexp ldexp modf"),
        ("ctype.h", "isalpha isdigit isalnum isspace isupper islower isxdigit ispunct isprint isgraph iscntrl isblank toupper tolower"),
        ("stdlib.h", "mkstemp mkdtemp mkostemp setenv unsetenv putenv realpath posix_memalign random srandom drand48 srand48 lrand48"),
        ("unistd.h sys/unistd.h", "read write close lseek getpid getppid fork execv execvp execve pipe dup dup2 unlink access sleep usleep getcwd chdir rmdir isatty sysconf fsync ftruncate getuid geteuid"),
        ("fcntl.h sys/fcntl.h", "open creat fcntl"),
        ("strings.h string.h memory.h", "strcasecmp strncasecmp"),
    ];

    private static readonly Lazy<FrozenDictionary<string, string>> HeadersOf = new(() =>
        HeaderNames.SelectMany(h => h.Names.Split(' ').Select(n => (n, h.Headers))).ToFrozenDictionary(x => x.n, x => x.Headers, StringComparer.Ordinal));

    /// <summary>A call of a library function that nothing declared, which C99 and later forbid.</summary>
    private void CheckIncluded(string name, int pos)
    {
        if (!Recovers || OldC || Engine!.ImplicitCalls || StdC < 199901 || K != Tok.LParen || !HeadersOf.Value.TryGetValue(name, out string? headers)) return;
        string[] h = headers.Split(' ');
        if (Array.Exists(h, Included.Contains)) return;
        throw Err(pos, $"implicit declaration of function '{name}'").Note($"include '<{h[0]}>' or provide a declaration of '{name}'");
    }
}
