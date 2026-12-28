using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>What the user got wrong before there was a program to look at. The text comes after "ftlc: error: ".</summary>
public sealed class UsageError(string message, int exit = 2, bool withUsage = false) : Exception(message)
{
    public int Exit => exit;
    /// <summary>Whether the usage line is worth showing too.</summary>
    public bool WithUsage => withUsage;
}

public enum Lang : byte { ByExtension, C, Cxx, Asm, AsmCpp }

public enum ColorMode : byte { Auto, Always, Never }

public sealed record Input(string Path, Lang Lang);

/// <summary>What the arguments mean. <see cref="Parse"/> reads no files but @-files, prints nothing and does not exit: it can be
/// tested. The options are GCC's (docs/command-line.md); errors and warnings have the original's words.</summary>
public sealed class CommandLine
{
    // ---- what to do ----
    public List<Input> Inputs { get; } = [];
    public string? Output { get; private set; }
    public bool CompileOnly { get; private set; }
    public bool Preprocess { get; private set; }
    public bool NoLineMarkers { get; private set; }
    public bool DumpMacros { get; private set; }
    public bool Assembly { get; private set; }
    public bool SyntaxOnly { get; private set; }
    public bool EmitIr { get; private set; }
    public string? EmitIrOf { get; private set; }
    public bool Time { get; private set; }
    public bool TimeJson { get; private set; }
    public string? Facts { get; private set; }
    public string? VsCode { get; private set; }
    public bool Verbose { get; private set; }
    public string? Target { get; private set; }
    /// <summary>What <see cref="Target"/> names: some options depend on it. <see cref="Ftlc.Target.Current"/> is not chosen yet.</summary>
    public Target For { get; private set; } = Ftlc.Target.X64Linux;
    /// <summary>The program's file without -o.</summary>
    public string DefaultOutput => For.Os == Os.Windows ? "a.exe" : "a.out";
    /// <summary>-Wl,--max-memory=N, in bytes; 0: no limit.</summary>
    public long MaxMemory { get; private set; }
    public bool Reactor { get; private set; }
    public List<string> Exports { get; } = [];
    public bool WindowsGui { get; private set; }
    /// <summary>--help, --version and others that answer a question: the text to print, and nothing else is done.</summary>
    public Func<bool, string>? Answer { get; private set; }

    // ---- dependencies ----
    public bool Deps { get; private set; }
    public bool DepsOnly { get; private set; }
    public bool UserDeps { get; private set; }
    public bool PhonyDeps { get; private set; }
    public string DepFile { get; private set; } = "";
    public string DepTarget { get; private set; } = "";
    /// <summary>-Wp,-MD: the target is named after the source, not after the output.</summary>
    public bool SourceDepTarget { get; private set; }

    // ---- the language ----
    public List<string> IncludeDirs { get; private set; } = [];
    public int QuoteCount { get; private set; }
    public int SystemFrom { get; private set; }
    /// <summary>NAME, NAME=VALUE or -NAME, in order.</summary>
    public List<string> Defines { get; } = [];
    public List<string> Forced { get; } = [];
    /// <summary>__STDC_VERSION__; 0 for C90.</summary>
    public int StdC { get; private set; } = 202311;
    /// <summary>The year of the C++ standard.</summary>
    public int StdCxx { get; private set; } = 2023;
    private bool? _contracts;
    private int _semantic = 3;
    /// <summary>C++26 contracts: 0 off, 1 ignore, 2 observe, 3 enforce, 4 quick_enforce.</summary>
    public int Contracts => _contracts ?? StdCxx >= 2026 ? _semantic : 0;
    public bool StrictC { get; private set; }
    public bool OldC { get; private set; }
    public bool Gnu89Inline { get; private set; }
    public List<(string From, string To)> PrefixMap { get; } = [];
    public bool UnsignedChar { get; private set; }
    public bool CharGiven { get; private set; }

    // ---- code ----
    public int Level { get; private set; } = 3;
    public bool LevelGiven { get; private set; }
    public bool ForSize { get; private set; }
    public bool Debug { get; private set; }
    public X64Isa Machine { get; } = new();
    public bool Wrapv { get; private set; }
    public bool StrictAliasing { get; private set; } = true;
    public bool DeleteNullChecks { get; private set; } = true;
    public bool RoundingMath { get; private set; }
    public bool Common { get; private set; }
    public bool FramePointer { get; private set; }
    public bool Hardened { get; private set; }
    /// <summary>What an object must keep for the link, where its code is made: the -f options and -g.</summary>
    public List<string> CodeFlags { get; } = [];

    /// <summary>Takes over the options of an object that is linked.</summary>
    public void Adopt(CommandLine unit)
    {
        Debug |= unit.Debug;
        Wrapv |= unit.Wrapv;
        StrictAliasing &= unit.StrictAliasing;
        DeleteNullChecks &= unit.DeleteNullChecks;
        RoundingMath |= unit.RoundingMath;
        FramePointer |= unit.FramePointer;
        Hardened |= unit.Hardened;
        StackProtector = Math.Max(StackProtector, unit.StackProtector);
        Sanitize |= unit.Sanitize;
        SanitizeAborts |= unit.SanitizeAborts;
        SanitizeTraps |= unit.SanitizeTraps;
    }
    /// <summary>0 none, 1 -fstack-protector, 2 -strong, 3 -all.</summary>
    public int StackProtector { get; private set; }
    public Checks Sanitize { get; private set; }
    /// <summary>The checks that end the program (-fno-sanitize-recover).</summary>
    public Checks SanitizeAborts { get; private set; }
    public bool SanitizeTraps { get; private set; }
    public bool WholeRuntime { get; private set; }

    // ---- how ----
    public int Jobs { get; private set; } = Environment.ProcessorCount;
    /// <summary>null: as FTLC_CACHE says.</summary>
    public bool? Cache { get; private set; }
    public string? CacheCommand { get; private set; }
    public DiagnosticOptions Diagnostics { get; } = new();
    public ColorMode Color { get; private set; }
    public List<(int At, string Name)> Libs { get; } = [];
    public List<string> LibDirs { get; } = [];
    /// <summary>-fprofile-generate, -fprofile-use, and their file; empty: the output's name and .ftlprof.</summary>
    public IR.ProfileUse Profile { get; private set; }
    public string ProfilePath { get; private set; } = "";
    /// <summary>--pgo-train: the command that runs the program for its profile.</summary>
    public string PgoTrain { get; private set; } = "";
    /// <summary>The same command with a profile, and for the program that only counts another output.</summary>
    public CommandLine WithProfile(IR.ProfileUse use, string path, string? output)
    {
        (Profile, ProfilePath) = (use, path);
        if (output != null) (Output, Deps) = (output, false);
        return this;
    }
    public string PluginOut { get; private set; } = "";
    public bool PluginTrace { get; private set; }
    /// <summary>What to warn about before compiling.</summary>
    public List<string> Warnings { get; } = [];

    private readonly List<string> _quote = [], _system = [], _after = [], _hardening = [], _noEffect = [], _unknown = [];
    private readonly Func<string, string?> _env;

    private CommandLine(Func<string, string?> env) => _env = env;

    private static bool Starts(string a, string p) => a.StartsWith(p, StringComparison.Ordinal);
    private static bool Digits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);
    private static void AddOnce(List<string> l, string s) { if (!l.Contains(s)) l.Add(s); }

    public static bool TakesValue(string a) => a is "-o" or "-x" or "-I" or "-j" or "-l" or "-L" or "-MF" or "-MT" or "-MQ" or "-isystem"
        or "-iquote" or "-idirafter" or "-D" or "-U" or "-include" or "--color" or "--colour" or "-Xlinker" or "-Xassembler" or "--param"
        or "--pgo-train";

    public static CommandLine Parse(IReadOnlyList<string> args, Func<string, string?>? env = null)
    {
        var o = new CommandLine(env ?? Environment.GetEnvironmentVariable);
        if (args.Count == 0) o.Answer = c => Help.Text(null, c);
        else o.Read(o.ExpandWp(ResponseFiles.Expand(args, TakesValue)));
        return o;
    }

    // ---- -Wp, ----

    private List<string> ExpandWp(List<string> args)
    {
        if (!args.Exists(a => Starts(a, "-Wp,"))) return args;
        List<string> head = [], tail = [];
        int k = 0;
        bool target = false;
        string[] joinable = ["-D", "-U", "-I", "-iquote", "-isystem", "-idirafter"];
        for (; k < args.Count && args[k] != "--"; k++)
        {
            string a = args[k];
            target |= Starts(a, "-MT") || Starts(a, "-MQ");
            if (!Starts(a, "-Wp,"))
            {
                head.Add(a);
                if (TakesValue(a) && k + 1 < args.Count) head.Add(args[++k]);
                continue;
            }
            string[] p = a[4..].Split(',');
            for (int i = 0; i < p.Length; i++)
            {
                string q = p[i];
                bool joined = Array.Exists(joinable, j => q.Length > j.Length && Starts(q, j));
                bool value = joinable.Contains(q) || q is "-MF" or "-MT" or "-MQ" or "-MD" or "-MMD";
                if (!joined && !value && q is not ("-MP" or "-P" or "-nostdinc" or "-nostdinc++"))
                    throw new UsageError($"'-Wp,{q}': not an option FTLC knows (FTLC accepts in -Wp, the preprocessor options it implements: -D -U -I -iquote -isystem -idirafter -MD -MMD -MF -MT -MQ -MP -P -nostdinc -nostdinc++)");
                tail.Add(q);
                if (!value) continue;
                if (i + 1 == p.Length) throw new UsageError($"'-Wp,{q}': missing argument");
                target |= q is "-MT" or "-MQ";
                if (q is "-MD" or "-MMD") { tail.Add("-MF"); SourceDepTarget = true; }
                tail.Add(p[++i]);
            }
        }
        SourceDepTarget &= !target;
        return [.. head, .. tail, .. args.Skip(k)];
    }

    // ---- the options ----

    private void Read(List<string> args)
    {
        Lang lang = Lang.ByExtension;
        bool sspGiven = false, unknownOff = false;
        if (args.FindLast(a => Starts(a, "--target=")) is { } target) For = Ftlc.Target.Of(target[9..]);
        if (For.Arch == Arch.Wasm) args = [.. args.Where(a => !WasmFeature(a))];
        for (int i = 0; i < args.Count && Answer == null; i++)
        {
            string a = args[i];
            if (Starts(a, "--std=")) a = a[1..];
            if (a.Length == 0 || a[0] != '-' || a == "-") { Inputs.Add(new Input(a, lang)); continue; }
            if (a == "--")
            {
                while (++i < args.Count) Inputs.Add(new Input(args[i], lang));
                break;
            }
            if (For.Name != "x64-linux" && TargetOption(a, args, ref i)) continue;
            bool more = i + 1 < args.Count;
            if (a.StartsWith("-f") && !a.Contains("diagnostics") && a is not "-fsyntax-only" && !Starts(a, "-ferror") && !Starts(a, "-fmax") && !Starts(a, "-fprofile-")) CodeFlags.Add(a);
            if (TakesValue(a) && !more) throw new UsageError(a is "-D" or "-U" ? $"'{a}': missing macro name" : $"'{a}': missing argument");
            // The value of an option that may be joined to it.
            string Value(int n) => a.Length > n ? a[n..] : args[++i];

            switch (a)
            {
                case "-Os" or "-Oz": (Level, LevelGiven, ForSize) = (2, true, true); continue;
                case "-O" or "-Ofast" or "-Og": (Level, LevelGiven, ForSize) = (3, true, false); continue;
                case "-c": CompileOnly = true; continue;
                case "-E": Preprocess = true; continue;
                case "-P": NoLineMarkers = true; continue;
                case "-dM": DumpMacros = true; continue;
                case "-S": Assembly = true; continue;
                case "-fsyntax-only": SyntaxOnly = true; continue;
                case "-MD" or "-MMD": (Deps, UserDeps) = (true, a == "-MMD"); continue;
                case "-MP": PhonyDeps = true; continue;
                case "-M" or "-MM": (Preprocess, Deps, DepsOnly, UserDeps) = (true, true, true, a == "-MM"); continue;
                case "-dumpmachine": Answer = _ => Help.Triple() + "\n"; continue;
                case "-dumpversion": Answer = _ => "16\n"; continue;
                case "-dumpfullversion": Answer = _ => "16.2.0\n"; continue;
                case "-print-search-dirs": Answer = _ => "install: \nprograms: \nlibraries: \n"; continue;
                case "-include": Forced.Add(args[++i]); continue;
                case "-Xlinker" or "-Xassembler" or "--param": i++; continue;
                case "-nostdinc" or "-nostdinc++" or "-save-temps" or "-fmodules-ts": continue;
                case "-fno-gnuc-macros":
                    Defines.AddRange(["-__GNUC__", "-__GNUC_MINOR__", "-__GNUC_PATCHLEVEL__", "-__GNUG__", "-__GXX_ABI_VERSION", "-__GNUC_STDC_INLINE__", "-__GNUC_GNU_INLINE__"]);
                    continue;
                case "-fstack-protector" or "-fstack-protector-strong" or "-fstack-protector-all" or "-fno-stack-protector":
                    sspGiven = true;
                    if (!HasStackProtector && a[2] != 'n') AddOnce(_hardening, a);
                    StackProtector = a switch { "-fstack-protector" => 1, "-fstack-protector-strong" => 2, "-fstack-protector-all" => 3, _ => 0 };
                    continue;
                case "-fhardened": Hardened = true; continue;
                case "-ftrapv": Sanitize |= Checks.SignedOverflow; SanitizeAborts |= Checks.SignedOverflow; continue;
                case "-fshort-enums" or "-fpack-struct": throw new UsageError($"FTLC does not support '{a}'");
                case "-mexec-model=command" or "-mexec-model=reactor" when For.Arch == Arch.Wasm: Reactor = a.EndsWith("reactor", StringComparison.Ordinal); continue;
                case "-mexec-model=reactor" or "-mexec-model=command": throw new UsageError($"'{a}' is a WebAssembly option: this ftlc does not write WebAssembly");
                case "-fx87-long-double" or "-fstrict-std" or "-fopenmp-simd" or "-fno-openmp-simd": continue;
                case "-fno-x87-long-double": throw new UsageError("FTLC does not support -fno-x87-long-double yet (C# port)");
                case "-fcontracts" or "-fno-contracts": _contracts = a == "-fcontracts"; continue;
                case "-pie" or "-static-pie": AddOnce(_noEffect, a + " has no effect: FTLC's executables load at a fixed address"); continue;
                case "--emit-ir": EmitIr = true; continue;
                case "--time": Time = true; continue;
                case "--time=json": TimeJson = true; continue;
                case "--pgo-train": PgoTrain = args[++i]; continue;
                case "-h" or "--help": Answer = c => Help.Text(null, c); continue;
                case "--version" or "-V": Answer = _ => Help.Version(); continue;
                case "-v": Verbose = true; continue;
                case "--plugins": Answer = _ => Help.Plugins(); continue;
                case "--plugin-trace": PluginTrace = true; continue;
                case "--cache" or "--cache=on": Cache = true; continue;
                case "--cache=off": Cache = false; continue;
                case "--cache=stats" or "--cache=clear": CacheCommand = a[8..]; continue;
                case "--raw-diagnostics" or "--all-candidates" or "--lib-frames": continue;
                case "--color" or "--colour": SetColor(args[++i], false); continue;
                case "-fdiagnostics-color" or "-fcolor-diagnostics": Color = ColorMode.Always; continue;
                case "-fno-diagnostics-color" or "-fno-color-diagnostics": Color = ColorMode.Never; continue;
                case "-w": Diagnostics.Warnings.None = true; continue;
                case "--all-warnings": Diagnostics.AllWarnings = true; continue;
                case "--fix": Diagnostics.Fix = FixMode.Apply; continue;
                case "--fix-dry-run": Diagnostics.Fix = FixMode.DryRun; continue;
                case "--old-c": OldC = true; continue;
                case "--whole-runtime": WholeRuntime = true; continue;
                case "-Werror": Diagnostics.Warnings.AllErrors = true; continue;
                case "-Wno-error": Diagnostics.Warnings.AllErrors = false; continue;
                case "-Wfatal-errors": Diagnostics.ErrorLimit = 1; continue;
                case "-Wno-implicit-function-declaration" or "-Wno-error=implicit-function-declaration" or "-Wno-int-conversion": continue;
                case "-Wno-unknown-warning-option" or "-Wno-unknown-warning" or "-Wunknown-warning-option" or "-Wunknown-warning":
                    unknownOff = a[2] == 'n';
                    continue;
                case "-ansi": (StrictC, StdC) = (true, 0); continue;
                case "-s" or "-pipe" or "-m64" or "-rdynamic" or "-no-pie" or "-mfpmath=sse" or "-momit-leaf-frame-pointer" or "-mno-omit-leaf-frame-pointer": continue;
                case "-pthread": Defines.Insert(0, "_REENTRANT"); continue;
                case "-shared": throw new UsageError($"'{a}': FTLC does not support shared libraries (it writes static executables)");
                case "-pg" or "--coverage": throw new UsageError($"'{a}': FTLC does not support profiling or coverage");
                case "-m32" or "-mx32" or "-m16": throw new UsageError($"'{a}': this ftlc writes 64-bit programs only");
                case "-nostdlib" or "-nodefaultlibs" or "-nostartfiles":
                    throw new UsageError($"'{a}': FTLC does not support it: every program gets FTLC's own C and C++ runtime");
            }

            if (Starts(a, "-O") && Digits(a[2..])) (Level, LevelGiven, ForSize) = ((int)Math.Min(3, ulong.TryParse(a[2..], out ulong lv) ? lv : 3), true, false);
            else if (Starts(a, "-o")) Output = Value(2);
            else if (Starts(a, "-j"))
            {
                string n = Value(2);
                if (!Digits(n)) throw new UsageError($"'-j {n}': expected a number of threads");
                SetJobs(n);
            }
            else if (Starts(a, "-MF")) DepFile = Value(3);
            else if (Starts(a, "-MT") || Starts(a, "-MQ"))
            {
                string v = Value(3);
                DepTarget += (DepTarget.Length == 0 ? "" : " ") + (a[2] == 'Q' ? MakeQuote(v) : v);
            }
            else if (Starts(a, "-fdeps-")) throw new UsageError($"FTLC does not support '{a}' yet (C# port)");
            else if (Starts(a, "-fmodule-mapper=")) { }
            else if (Starts(a, "-print-prog-name=") || Starts(a, "-print-file-name=")) Answer = _ => a[17..] + "\n";
            else if (Starts(a, "-isystem")) _system.Add(Value(8));
            else if (Starts(a, "-iquote")) _quote.Add(Value(7));
            else if (Starts(a, "-idirafter")) _after.Add(Value(10));
            else if (Starts(a, "-Wl,") || Starts(a, "-Wa,")) LinkerOptions(a);
            else if (Starts(a, "-l")) Libs.Add((Inputs.Count, Value(2)));
            else if (Starts(a, "-L")) LibDirs.Add(Value(2));
            else if (Starts(a, "--target=")) Target = a[9..];
            else if (Starts(a, "--emit-ir=")) (EmitIr, EmitIrOf) = (true, a[10..]);
            else if (Starts(a, "-f")) FOption(a);
            else if (Starts(a, "-g"))
            {
                if (!Starts(a, "-gz") && !Starts(a, "-gsplit") && !Starts(a, "-gcolumn") && !Starts(a, "-gno-") && !Starts(a, "-grecord") && !Starts(a, "-gstrict") && a != "-gpubnames")
                    Debug = a != "-g0";
                    CodeFlags.Add(a);
            }
            else if (Starts(a, "-mtls-dialect=") || Starts(a, "-pedantic") || Starts(a, "-static") || Starts(a, "--param=") || Starts(a, "-mprefer-vector-width=")) { }
            else if (Starts(a, "-x"))
            {
                string l = Value(2);
                lang = l switch
                {
                    "c" or "c-header" or "cpp-output" => Lang.C, "c++" or "c++-header" or "c++-cpp-output" => Lang.Cxx, "none" => Lang.ByExtension,
                    "assembler" => Lang.Asm, "assembler-with-cpp" => Lang.AsmCpp,
                    _ => throw new UsageError($"'-x {l}': expected c, c++, assembler or assembler-with-cpp"),
                };
            }
            else if (Starts(a, "-I")) IncludeDirs.Add(Value(2));
            else if (Starts(a, "-D") || Starts(a, "-U")) MacroOption(a, Value(2));
            else if (Starts(a, "--cache=")) throw new UsageError($"'{a}': expected on, off, stats or clear");
            else if (Starts(a, "--facts=")) Facts = a[8..];
            else if (Starts(a, "--pgo-train=")) PgoTrain = a[12..];
            else if (Starts(a, "--help=")) Answer = c => Help.Text(Help.GccTopic(a[7..]), c);
            else if (Starts(a, "--emit-vscode=")) VsCode = a[14..];
            else if (Starts(a, "--plugin-out=")) PluginOut = a[13..];
            else if (Starts(a, "--color=") || Starts(a, "--colour=")) SetColor(a[(a.IndexOf('=') + 1)..], false);
            else if (Starts(a, "--diagnostics-format="))
            {
                string v = a[21..];
                if (v is not ("json" or "text")) throw new UsageError($"'{a}': expected text or json");
                Diagnostics.Json = v == "json";
                Diagnostics.AllWarnings |= Diagnostics.Json;
            }
            else if (Starts(a, "-W")) WarningOption(a);
            else if (Machine.Apply(a)) { }
            else if (Starts(a, "-march=")) throw new UsageError($"'{a}': unknown CPU (for example haswell, x86-64-v3, znver4, native)");
            else if (Starts(a, "-std=")) Standard(a);
            else throw Unrecognized(a);
        }
        if (Answer != null || CacheCommand != null) return;
        Finish(sspGiven, unknownOff);
    }

    private void SetJobs(string n) => Jobs = int.TryParse(n, out int j) && j > 0 ? Math.Min(j, 256) : Environment.ProcessorCount;

    private void SetColor(string v, bool gnu) => Color = v switch
    {
        "always" => ColorMode.Always, "never" => ColorMode.Never, "auto" => ColorMode.Auto,
        _ => throw new UsageError($"{(gnu ? "-fdiagnostics-color" : "--color")} expects auto, always or never, not {v}"),
    };

    private void LinkerOptions(string a)
    {
        if (a[2] != 'l') return;
        string[] w = a[4..].Split(',');
        for (int k = 0; k < w.Length; k++)
        {
            if (!Starts(w[k], "-l") && !Starts(w[k], "-L")) continue;
            char kind = w[k][1];
            string v = w[k].Length > 2 ? w[k][2..] : k + 1 < w.Length ? w[++k] : "";
            if (v.Length == 0) continue;
            if (kind == 'l') Libs.Add((Inputs.Count, v)); else LibDirs.Add(v);
        }
        if (For.Arch == Arch.Wasm) { WasmLinker(a, w); return; }
        if (a.Contains(",--export=", StringComparison.Ordinal)) throw new UsageError($"'{a}' is a WebAssembly option: this ftlc does not write WebAssembly");
        if (a.Contains(",stack-size=", StringComparison.Ordinal))
            throw new UsageError($"FTLC does not support '{a}': the main thread's stack size comes from the system (ulimit -s)");
    }

    private bool HasStackProtector => For.Arch == Arch.X64;

    /// <summary>Options that only the other targets have.</summary>
    private bool TargetOption(string a, List<string> args, ref int i)
    {
        if (For.Arch != Arch.X64 && Starts(a, "-mbranch-protection="))
        {
            if (a != "-mbranch-protection=none") AddOnce(_hardening, a);
            return true;
        }
        if (For.Arch == Arch.A64 && (Starts(a, "-march=") || Starts(a, "-mcpu=") || a.EndsWith("outline-atomics", StringComparison.Ordinal))) return true;
        if (For.Os == Os.Windows && a is ("-mwindows" or "-mconsole")) { WindowsGui = a == "-mwindows"; return true; }
        if (For.Os != Os.MacOS) return false;
        if (Starts(a, "-mmacosx-version-min=")) return true;
        if (a is not ("-arch" or "-isysroot")) return false;
        if (++i >= args.Count) throw new UsageError($"'{a}': missing argument");
        if (a == "-arch" && args[i] != "arm64") throw new UsageError($"'-arch {args[i]}': this ftlc builds arm64 programs only");
        return true;
    }

    private void WasmLinker(string a, string[] w)
    {
        for (int k = 0; k < w.Length; k++)
        {
            if (Starts(w[k], "--export=")) Exports.Add(w[k][9..]);
            else if (Starts(w[k], "--max-memory="))
            {
                if (!long.TryParse(w[k].AsSpan(13), System.Globalization.NumberStyles.None, null, out long n) || n == 0 || n % 65536 != 0 || (For.PtrSize == 4 && n > 1L << 32))
                    throw new UsageError($"'{a}': the size must be a multiple of 65536 bytes{(For.PtrSize == 4 ? ", at most 4 GiB" : "")}", 1);
                MaxMemory = n;
            }
            else if (w[k] == "-z" && k + 1 < w.Length && Starts(w[k + 1], "stack-size="))
            {
                if (!long.TryParse(w[++k].AsSpan(11), System.Globalization.NumberStyles.None, null, out long n) || n > 8 << 20)
                    throw new UsageError($"'{a}': the stack of FTLC's WebAssembly modules is a fixed 8 MiB", 1);
            }
            else if (!Starts(w[k], "-l") && !Starts(w[k], "-L"))
            {
                string word = w[k] == "-z" && k + 1 < w.Length ? "-z " + w[++k] : w[k];
                _noEffect.Add($"'{word}' in {a} is ignored: FTLC's WebAssembly linker acts on -l, -L, --export=NAME, --max-memory=N and -z stack-size=N");
            }
        }
    }

    /// <summary>-msimd128 and its like: true when the option changes nothing.</summary>
    private bool WasmFeature(string a)
    {
        if (!Starts(a, "-m")) return false;
        bool off = Starts(a, "-mno-");
        string f = a[(off ? 5 : 2)..];
        bool used = f is "simd128" or "bulk-memory" or "bulk-memory-opt" or "sign-ext" or "nontrapping-fptoint" or "multivalue" or "tail-call"
            or "exception-handling" or "mutable-globals" || (f == "memory64" && For.PtrSize == 8);
        if (!used && f is not ("memory64" or "relaxed-simd" or "reference-types" or "extended-const" or "multimemory" or "atomics" or "fp16" or "gc"
            or "wide-arithmetic" or "call-indirect-overlong")) return false;
        if (used && off) throw new UsageError($"'{a}': FTLC's WebAssembly modules may use {f}: it cannot be turned off", 1);
        if (!used && !off) throw new UsageError($"'{a}': FTLC's WebAssembly modules do not use {f}", 1);
        return true;
    }

    private void MacroOption(string a, string d)
    {
        if (d.Length == 0) throw new UsageError($"'{a}': missing macro name");
        bool define = a[1] == 'D';
        int end = define ? d.AsSpan().IndexOfAny('=', '(') : -1;
        string name = end < 0 ? d : d[..end];
        if (name.Length == 0 || char.IsAsciiDigit(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$' || c >= 0x80))
            throw new UsageError($"'{a}': macro names must be identifiers");
        if (!define) { Defines.Add("-" + d); return; }
        if (name == "_FORTIFY_SOURCE" && d != "_FORTIFY_SOURCE=0") AddOnce(_noEffect, $"-D{d} has no effect: FTLC's C library has no fortified functions");
        else if (name == "_GLIBCXX_ASSERTIONS") AddOnce(_noEffect, $"-D{d} has no effect: FTLC's C++ library has no assertion mode");
        Defines.Add(d.Replace('\n', ' ').Replace('\r', ' '));
    }

    private void Standard(string a)
    {
        int v = StdVersion(a[5..]);
        if (v < 0) throw new UsageError($"'{a}': unknown language standard (for example c17, c23, c++20, c++23)");
        if (a.Contains("++", StringComparison.Ordinal)) { StdCxx = v; return; }
        (StdC, StrictC) = (v, !Starts(a, "-std=gnu"));
    }

    /// <summary>__STDC_VERSION__ (0: C90) or the year of a C++ standard; -1 when there is no such standard.</summary>
    public static int StdVersion(string v)
    {
        static int C(string s) => s switch
        {
            "89" or "90" => 0, "99" or "9x" => 199901, "11" or "1x" => 201112, "17" or "18" => 201710, "2x" or "23" => 202311, "2y" => 202500, _ => -1,
        };
        static int Cxx(string s) => s switch
        {
            "98" => 1998, "03" => 2003, "0x" or "11" => 2011, "1y" or "14" => 2014, "1z" or "17" => 2017, "2a" or "20" => 2020, "2b" or "23" => 2023,
            "2c" or "26" => 2026, _ => -1,
        };
        if (Starts(v, "iso9899:"))
            return v[8..] switch { "1990" => 0, "199409" => 199409, "1999" or "199x" => 199901, "2011" => 201112, "2017" or "2018" => 201710, "2024" => 202311, _ => -1 };
        if (Starts(v, "c++") || Starts(v, "gnu++")) return Cxx(v[(v.IndexOf("++", StringComparison.Ordinal) + 2)..]);
        return Starts(v, "gnu") ? C(v[3..]) : Starts(v, "c") ? C(v[1..]) : -1;
    }

    // ---- -W ----

    private void WarningOption(string a)
    {
        WarningOptions w = Diagnostics.Warnings;
        void Unknown(string prefix, string name)
        {
            string? s = WarningOptions.Suggestion(name);
            _unknown.Add($"unknown warning option '{a}'" + (s == null ? "" : $"; did you mean '{prefix}{s}'?"));
        }
        if (a is "-Wno-implicit-function-declaration" or "-Wno-error=implicit-function-declaration") Diagnostics.ImplicitCalls = true;
        else if (Starts(a, "-Werror=")) { if (!w.SetError(a[8..], true)) Unknown("-Werror=", a[8..]); }
        else if (Starts(a, "-Wno-error=")) w.SetError(a[11..], false);
        else if (Starts(a, "-Wno-")) w.Set(a[5..], false);
        else if (!w.Set(a[2..], true) && a.Length > 2 && !WarningOptions.Known(a[2..])) Unknown("-W", a[2..]);
    }

    // ---- -f ----

    private bool Switch(string a, string name, ref bool flag, bool on = true)
    {
        bool no = Starts(a, "-fno-");
        if (a.AsSpan(no ? 5 : 2) is var r && !r.SequenceEqual(name)) return false;
        flag = on != no;
        return true;
    }


    private void FOption(string a)
    {
        bool aliasing = StrictAliasing, nulls = DeleteNullChecks, wrapv = Wrapv, rounding = RoundingMath, uchar = UnsignedChar, gnu89 = Gnu89Inline, common = Common;
        if (Switch(a, "strict-aliasing", ref aliasing) || Switch(a, "delete-null-pointer-checks", ref nulls) || Switch(a, "wrapv", ref wrapv)
            || Switch(a, "strict-overflow", ref wrapv, false) || Switch(a, "rounding-math", ref rounding) || Switch(a, "unsigned-char", ref uchar)
            || Switch(a, "signed-char", ref uchar, false) || Switch(a, "gnu89-inline", ref gnu89) || Switch(a, "common", ref common))
        {
            CharGiven |= a.EndsWith("signed-char");
            (StrictAliasing, DeleteNullChecks, Wrapv, RoundingMath, UnsignedChar, Gnu89Inline, Common) = (aliasing, nulls, wrapv, rounding, uchar, gnu89, common);
            return;
        }
        if (Starts(a, "-fsanitize") || Starts(a, "-fno-sanitize")) { SanitizeOption(a); return; }
        if (Starts(a, "-fdiagnostics-color=")) { SetColor(a[20..], true); return; }
        if (Starts(a, "-fpack-struct=")) throw new UsageError($"FTLC does not support '{a}'");
        if (Starts(a, "-fexec-charset=") || Starts(a, "-finput-charset="))
        {
            if (a[(a.IndexOf('=') + 1)..].ToUpperInvariant() is not ("UTF-8" or "UTF8")) throw new UsageError($"FTLC does not support '{a}'");
            return;
        }
        if (Starts(a, "-fcontract-evaluation-semantic="))
        {
            _semantic = Array.IndexOf(["ignore", "observe", "enforce", "quick_enforce"], a[31..]) + 1;
            if (_semantic == 0) throw new UsageError($"'{a}': unknown contract evaluation semantic");
            return;
        }
        if (Starts(a, "-ferror-limit=") || Starts(a, "-fmax-errors="))
        {
            string n = a[(a.IndexOf('=') + 1)..];
            if (!Digits(n)) throw new UsageError($"'{a}': expected a number of errors");
            Diagnostics.ErrorLimit = int.TryParse(n, out int v) && v > 0 ? v : int.MaxValue;
            return;
        }
        if (Starts(a, "-fmacro-prefix-map=") || Starts(a, "-ffile-prefix-map="))
        {
            string m = a[(a.IndexOf('=') + 1)..];
            int eq = m.IndexOf('=');
            if (eq < 0) throw new UsageError($"'{a}': expected OLD=NEW");
            PrefixMap.Add((m[..eq], m[(eq + 1)..]));
            return;
        }
        if (Starts(a, "-fprofile-generate") || Starts(a, "-fprofile-use"))
        {
            int n = a[10] == 'g' ? 18 : 13;
            if (a.Length > n && a[n] != '=') throw new UsageError($"unrecognized command-line option '{a}'");
            (Profile, ProfilePath) = (a[10] == 'g' ? IR.ProfileUse.Generate : IR.ProfileUse.Use, a.Length > n ? a[(n + 1)..] : "");
            return;
        }
        if (a is "-fno-omit-frame-pointer" or "-fomit-frame-pointer") FramePointer = a[2] == 'n';
        if (a is "-fopenmp" or "-fopenacc" || Starts(a, "-fopenmp-")) throw new UsageError($"'{a}': FTLC does not support OpenMP or OpenACC");
        if (a is "-fpic" or "-fPIC" or "-fpie" or "-fPIE")
        {
            AddOnce(_noEffect, a + " has no effect: FTLC's executables load at a fixed address");
            string n = a[3] == 'P' ? "2" : "1";
            Defines.InsertRange(0, a[4] is 'e' or 'E' ? [$"__pic__={n}", $"__PIC__={n}", $"__pie__={n}", $"__PIE__={n}"] : [$"__pic__={n}", $"__PIC__={n}"]);
        }
        bool? warn = Accepted(a);
        if (warn == null) throw new UsageError($"'{a}': not an option FTLC knows (FTLC accepts the -f options it implements and those that change nothing in its output)");
        if (warn == true) AddOnce(_hardening, a);
    }

    /// <summary>Of an option that changes nothing: whether that is worth a warning. Null: there is no such option.</summary>
    private static bool? Accepted(string a)
    {
        string rest = a[2..];
        foreach (string e in AcceptedOptions)
        {
            bool warn = e[0] == '!';
            string p = warn ? e[1..] : e, r = rest;
            if (p[0] == '~') { p = p[1..]; if (Starts(r, "no-")) r = r[3..]; }
            if (p[^1] == '*' ? Starts(r, p[..^1]) : r == p) return warn;
        }
        return null;
    }

    // '~': also with no-; '!': warns; '*': any end.
    private static readonly string[] AcceptedOptions = """
        flto flto=* no-lto ~fat-lto-objects use-linker-plugin ~PIC ~pic ~PIE ~pie visibility=* visibility-inlines-hidden no-plt
        lto lto=* lto-partition=* no-gnu-unique
        ~semantic-interposition ~function-sections ~data-sections use-ld=* unroll-loops unroll-all-loops ~tree-vectorize
        ~tree-loop-vectorize ~tree-slp-vectorize ~inline ~inline-* ~ipa-* ~omit-frame-pointer ~optimize-sibling-calls strength-reduce
        ~tree-loop-distribute-patterns ~schedule-insns ~schedule-insns2 ~prefetch-loop-arrays ~peel-loops vect-cost-model=*
        simd-cost-model=* template-depth=* constexpr-depth=* constexpr-ops-limit=* ~fast-math ~finite-math-only ~signed-zeros
        ~associative-math ~reciprocal-math ~unsafe-math-optimizations ~math-errno fp-contract=* ~trapping-math excess-precision=*
        ~exceptions ~rtti ~asynchronous-unwind-tables ~unwind-tables ~threadsafe-statics concepts coroutines no-short-enums hosted
        contracts-client-check=none contracts-definition-check=on ~contract-checks-outlined ~contract-disable-optimized-checks
        ~contracts-conservative-ipa strong-eval-order strong-eval-order=all signed-bitfields use-cxa-atexit sized-deallocation
        aligned-new extended-identifiers ~diagnostics-* ~color-diagnostics message-length=* debug-prefix-map=* profile-prefix-map=*
        canon-prefix-map ~working-directory track-macro-expansion* ~canonical-system-headers no-ident ~verbose-asm record-gcc-switches
        stack-usage ~show-column ~var-tracking ~var-tracking-assignments ~debug-types-section ~eliminate-unused-debug-types
        ~dwarf2-cfi-asm ~stack-clash-protection ~stack-check stack-check=* !stack-protector* cf-protection=none !cf-protection*
        trivial-auto-var-init=uninitialized !trivial-auto-var-init=* zero-call-used-regs=skip !zero-call-used-regs=*
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private void SanitizeOption(string a)
    {
        if (a == "-fsanitize-undefined-trap-on-error") { SanitizeTraps = true; return; }
        bool off = Starts(a, "-fno-");
        string opt = a[(off ? 5 : 2)..];
        int eq = opt.IndexOf('=');
        string name = eq < 0 ? opt : opt[..eq];
        Checks bits = 0;
        foreach (string c in (eq < 0 ? "all" : opt[(eq + 1)..]).Split(','))
        {
            Checks one = c switch
            {
                "undefined" => Checks.Undefined, "all" => Checks.Undefined | Checks.FloatCast, "signed-integer-overflow" => Checks.SignedOverflow,
                "shift" => Checks.ShiftBase | Checks.ShiftExponent, "shift-base" => Checks.ShiftBase, "shift-exponent" => Checks.ShiftExponent,
                "integer-divide-by-zero" => Checks.DivZero, "null" => Checks.Null, "bounds" or "bounds-strict" => Checks.Bounds,
                "vla-bound" => Checks.VlaBound, "return" => Checks.Return, "unreachable" => Checks.Unreachable, "bool" => Checks.Bool,
                "builtin" => Checks.Builtin, "float-cast-overflow" => Checks.FloatCast, "pointer-overflow" => Checks.PointerOverflow,
                "nonnull-attribute" => Checks.Nonnull, "returns-nonnull-attribute" => Checks.ReturnsNonnull, "enum" => Checks.Enum,
                "alignment" => Checks.Alignment, _ => 0,
            };
            bits |= one;
            if (one != 0) continue;
            if (c == "vptr" && !off && name == "sanitize") throw new UsageError("FTLC does not support '-fsanitize=vptr' (it has -fsanitize=undefined)");
            if (c is "object-size" or "vptr" or "float-divide-by-zero" or "" || off || name == "sanitize-recover") continue;
            if (c is "address" or "thread" or "leak" or "hwaddress") throw new UsageError($"FTLC does not support '-f{name}={c}' (it has -fsanitize=undefined)");
            throw new UsageError($"'-f{name}={c}' is not supported by FTLC yet (FTLC has the -fsanitize=undefined checks)");
        }
        if (name == "sanitize") { if (off) Sanitize &= ~bits; else Sanitize |= bits; }
        else if (name == "sanitize-recover") { if (off) SanitizeAborts |= bits; else SanitizeAborts &= ~bits; }
        else if (name == "sanitize-trap") SanitizeTraps = !off;
        else throw new UsageError($"unrecognized command-line option '{a}'");
    }

    private static UsageError Unrecognized(string a)
    {
        int eq = a.IndexOf('=');
        var s = new Suggester(eq < 0 ? a : a[..eq]);
        foreach (string k in "--help --version --fix --fix-dry-run --time --diff-opt --cache --color --diagnostics-format --facts --emit-ir --plugins --plugin-trace --plugin-out --raw-diagnostics --all-candidates --lib-frames --all-warnings --pgo-train -Wall -Wextra -Werror -Weverything -Wperf -Winclude -ferror-limit -fstrict-std -march -std -include -pthread".Split(' '))
            s.Consider(k);
        return new UsageError($"unrecognized command-line option '{a}'" + (s.Unique ? $"; did you mean '{s.Best}'?" : ""));
    }

    // ---- after the last option ----

    private void Finish(bool sspGiven, bool unknownOff)
    {
        if (Hardened && !sspGiven)
        {
            StackProtector = 2;
            if (!HasStackProtector) _hardening.Add("-fstack-protector-strong (from -fhardened)");
        }
        if (!HasStackProtector) StackProtector = 0;
        if (!Diagnostics.Warnings.None)
        {
            if (!unknownOff) Warnings.AddRange(_unknown);
            Warnings.AddRange(_hardening.Select(h => h + " is ignored: " + (!HasStackProtector && Starts(h, "-fstack-protector") ? "stack canaries are not implemented for " + For.Name : "FTLC does not implement this hardening")));
            Warnings.AddRange(_noEffect);
        }
        if (Inputs.Count == 0)
        {
            if (Verbose) { Answer = _ => Help.Version(); return; }
            if (VsCode != null) return;
            throw new UsageError("no input files", withUsage: true);
        }
        foreach (Input f in Inputs)
        {
            string n = Path.GetFileName(f.Path);
            if (f.Lang == Lang.ByExtension && (n.EndsWith(".so", StringComparison.Ordinal) || n.Contains(".so.", StringComparison.Ordinal) || n.EndsWith(".dylib", StringComparison.Ordinal)))
                throw new UsageError($"'{f.Path}': FTLC does not support shared libraries", 1);
        }
        foreach (string? o in (string?[])[Output, DepFile, Facts])
            if (!string.IsNullOrEmpty(o) && o != "-" && File.Exists(o) && Inputs.Find(f => f.Path != "-" && SameFile(f.Path, o)) is { } same)
                throw new UsageError($"input file '{same.Path}' is the same as output file", 1);
        Directories();
        for (int k = 0; k < Inputs.Count; k++)
            if (Inputs[k] is { Path: "-", Lang: Lang.ByExtension })
            {
                if (!Preprocess) throw new UsageError("-x c or -x c++ is required when the input is standard input ('-')");
                Inputs[k] = new Input("-", Lang.C);
            }
        Diagnostics.FixInputs = [.. Inputs.Select(f => f.Path)];
        if (!LevelGiven)
        {
            if (Debug) Level = 0;
            else if (_env("FTLC_REQUIRE_LEVEL") is { Length: > 0 } && Inputs.Exists(f => !IsObject(f.Path)))
                throw new UsageError("no -O flag (FTLC_REQUIRE_LEVEL is set): add -O0 or -O3");
        }
        if (StackProtector != 0) Defines.Insert(0, StackProtector switch { 1 => "__SSP__", 2 => "__SSP_STRONG__=3", _ => "__SSP_ALL__=2" });
        if (UnsignedChar) Defines.Insert(0, "__CHAR_UNSIGNED__");
        if (StrictC) Defines.Insert(0, "__STRICT_ANSI__");
        if (StdC != 202311)
        {
            Defines.Insert(0, StdC == 0 ? "-__STDC_VERSION__" : $"__STDC_VERSION__={StdC}L");
            OldC |= StdC < 199901;
        }
        Defines.InsertRange(0, Machine.Defines());
        if (Jobs == Environment.ProcessorCount && _env("FTLC_JOBS") is { } jobs && Digits(jobs)) SetJobs(jobs);
        Cache ??= _env("FTLC_CACHE") is { Length: > 0 } c && c != "0";
    }

    public static bool IsObject(string p) => p.EndsWith(".o", StringComparison.Ordinal) || p.EndsWith(".a", StringComparison.Ordinal)
        || p.EndsWith(".obj", StringComparison.Ordinal) || p.EndsWith(".lo", StringComparison.Ordinal);

    private static string? Real(string p)
    {
        try
        {
            p = Path.GetFullPath(p);
            FileSystemInfo i = Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p);
            if (!i.Exists) return null;
            return (i.ResolveLinkTarget(true)?.FullName ?? p).TrimEnd('/');
        }
        catch (IOException) { return null; }
    }

    private static bool SameFile(string a, string b) => Real(a) is { } x && x == Real(b);

    /// <summary>One list, in the order of the search; a directory that is given twice counts once, and as a system one if it is one.</summary>
    private void Directories()
    {
        List<string> all = [.. _quote, .. IncludeDirs, .. _system, .. _after], kept = [];
        string?[] ids = [.. all.Select(Real)];
        int nq = _quote.Count, sys = nq + IncludeDirs.Count;
        bool System(string id) => Array.IndexOf(ids, id, sys) >= 0;
        for (int k = 0; k < nq; k++)
            if (ids[k] is not { } id || (!System(id) && !(k + 1 == nq && nq < ids.Length && id == ids[nq]))) kept.Add(all[k]);
        QuoteCount = SystemFrom = kept.Count;
        var seen = new HashSet<string>();
        for (int k = nq; k < all.Count; k++)
        {
            if (ids[k] is { } id && ((k < sys && System(id)) || !seen.Add(id))) continue;
            kept.Add(all[k]);
            if (k < sys) SystemFrom = kept.Count;
        }
        IncludeDirs = kept;
    }

    /// <summary>A name as a make rule needs it.</summary>
    public static string MakeQuote(string s)
    {
        var o = new System.Text.StringBuilder();
        for (int k = 0; k < s.Length; k++)
        {
            char c = s[k];
            if (c is ' ' or '\t')
            {
                for (int b = k; b > 0 && s[b - 1] == '\\'; b--) o.Append('\\');
                o.Append('\\');
            }
            else if (c == '$') o.Append('$');
            else if (c == '#') o.Append('\\');
            o.Append(c);
        }
        return o.ToString();
    }
}

/// <summary>@FILE arguments: the words of the file, which may name files again.</summary>
public static class ResponseFiles
{
    public static List<string> Expand(IReadOnlyList<string> args, Func<string, bool> takesValue)
    {
        var o = new List<string>();
        if (!args.Any(a => a.StartsWith('@'))) { o.AddRange(args); return o; }
        // What follows the file of "ftlc run FILE" is for the program.
        int at = 0;
        bool running = false, settled = false;
        foreach (string a in args)
        {
            if (settled && running) { o.Add(a); continue; }
            Add(a, o, 0);
            for (; !settled && at < o.Count; at++)
            {
                string x = o[at];
                if ((at == 0 && x == "run") || x == "--diff-opt") running = true;
                else if (x.Length == 0 || x[0] != '-' || x is "-" or "--") settled = true;
                else if (takesValue(x)) at++;
            }
        }
        return o;
    }

    private static void Add(string a, List<string> o, int depth)
    {
        if (a.Length < 2 || a[0] != '@') { o.Add(a); return; }
        if (depth >= 16) throw new UsageError($"too many nested @-files (a loop?): '{a[1..]}'", 1);
        if (Directory.Exists(a[1..])) throw new UsageError($"@-file refers to a directory: '{a[1..]}'", 1);
        if (!File.Exists(a[1..])) { o.Add(a); return; }
        foreach (string w in Words(File.ReadAllText(a[1..]))) Add(w, o, depth + 1);
    }

    /// <summary>Words between white space; quotes and backslashes as GCC reads them.</summary>
    public static List<string> Words(string text)
    {
        var o = new List<string>();
        var w = new System.Text.StringBuilder();
        bool word = false;
        char quote = '\0';
        for (int k = 0; k < text.Length; k++)
        {
            char c = text[k];
            if (c == '\\' && k + 1 < text.Length) { w.Append(text[++k]); word = true; }
            else if (quote != 0) { if (c == quote) quote = '\0'; else w.Append(c); }
            else if (c is '\'' or '"') { quote = c; word = true; }
            else if (c is ' ' or '\t' or '\n' or '\r' or '\f' or '\v')
            {
                if (word) o.Add(w.ToString());
                w.Clear();
                word = false;
            }
            else { w.Append(c); word = true; }
        }
        if (word) o.Add(w.ToString());
        return o;
    }
}
