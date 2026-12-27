using System.Text;
using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>What ftlc says about itself. In the topics a tab parts an option from its description, and '@' begins a heading.</summary>
public static class Help
{
    public const string PublicVersion = "0.4.25";

    public static string Version() => $"ftlc {PublicVersion} ({Ftlc.Target.Current.Name}, C# port)\n";

    public static string Triple() => Ftlc.Target.Current switch
    {
        { Os: Os.Linux } t => (t.Arch == Arch.A64 ? "aarch64" : "x86_64") + "-linux-gnu", { Os: Os.MacOS } => "arm64-apple-darwin",
        { Os: Os.Windows } => "x86_64-w64-mingw32", { PtrSize: 4 } => "wasm32-wasi", _ => "wasm64-wasi",
    };

    public static string Plugins() => Ftlc.Plugins.Plugin.List();

    /// <summary>The topic that GCC's --help=NAME asks for.</summary>
    public static string GccTopic(string t) => t switch { "optimizers" => "speed", "common" or "params" or "others" => "all", "c" or "c++" => "language", _ => t };

    private static string Lines(string text, bool color)
    {
        var o = new StringBuilder();
        foreach (string line in text.TrimEnd('\n').Split('\n'))
        {
            if (line.StartsWith('@')) { o.Append(color ? $"\n\e[1;36m{line[1..]}:\e[0m\n" : $"\n{line[1..]}:\n"); continue; }
            int tab = line.IndexOf('\t');
            string flag = tab < 0 ? line : line[..tab], what = tab < 0 ? "" : line[(tab + 1)..];
            if (what.Length == 0) o.Append("  ").Append(flag).Append('\n');
            else o.Append("  ").Append(flag).Append(' ', Math.Max(1, 22 - flag.Length)).Append(color ? $"\e[2m{what}\e[0m\n" : what + "\n");
        }
        return o.ToString();
    }

    private static string GroupsText()
    {
        var o = new StringBuilder();
        (string Name, WarnGroups Groups)[] sets = [("On by default", WarnGroups.Default), ("-Wall adds", WarnGroups.All | WarnGroups.AllCxx),
            ("-Wextra adds", WarnGroups.Extra | WarnGroups.ExtraC), ("-Wperf adds", WarnGroups.Perf), ("By name only", 0)];
        var seen = new HashSet<string> { "perf" };
        foreach (var (name, groups) in sets)
        {
            o.Append('@').Append(name).Append('\n');
            string line = "";
            for (Warn w = 0; w < Warn.Count; w++)
            {
                string n = WarningOptions.Name(w);
                if ((groups != 0 && (WarningOptions.Groups(w) & groups) == 0) || !seen.Add(n)) continue;
                if (line.Length + n.Length + 1 > 71) { o.Append("  ").Append(line).Append('\n'); line = ""; }
                line += (line.Length == 0 ? "" : " ") + n;
            }
            if (line.Length > 0) o.Append("  ").Append(line).Append('\n');
        }
        return o.ToString();
    }

    public static string Text(string? topic, bool color)
    {
        string B = color ? "\e[1m" : "", D = color ? "\e[2m" : "", H = color ? "\e[1;36m" : "", R = color ? "\e[0m" : "";
        var o = new StringBuilder();
        if (topic is "--help" or "-h")
            return $"{H}Usage:  {R}ftlc help [<topic>]   {D}a topic's options and details{R}\n{H}Topics: {R}{string.Join(' ', Topics.Select(t => t.Name))} all\n";
        if (topic != null)
        {
            foreach (var (n, text) in Topics)
            {
                if (topic != "all" && topic != n) continue;
                string head = n == "env" ? "Environment" : char.ToUpperInvariant(n[0]) + n[1..];
                o.Append(o.Length == 0 ? "" : "\n").Append($"{H}{head}:{R}\n").Append(Lines(n == "warnings" ? text + "\n" + GroupsText() : text, color));
            }
            if (o.Length == 0) throw new UsageError($"no help topic '{topic}' (topics: {string.Join(", ", Topics.Select(t => t.Name))}, all)");
            return o.ToString();
        }
        o.Append($"{B}FTLC is a C compiler (C# port){R} {D}({PublicVersion}){R}\n\n");
        void Use(string first, string args, string what) => o.Append($"{H}{first}{R}{"ftlc " + args,-30}{D}{what}{R}\n");
        Use("Usage:  ", "[options] <files>...", $"compile and link a program ({(Ftlc.Target.Current.Os == Os.Windows ? "a.exe" : "a.out")})");
        Use("        ", "run <file> [args]...", "compile and run it (also a #! script)");
        Use("        ", "help [<topic>]", "more options and details");
        o.Append($"\n{H}Examples:{R}\n  ftlc hello.c && ./a.out\n  ftlc -Wall -o app main.c util.c\n\n{H}Common options:{R}\n").Append(Lines(Common, color));
        o.Append($"\n{H}Topics{R} (ftlc help <topic>):\n  ");
        foreach (var (n, _) in Topics) o.Append($"{D}{n}{R}  ");
        return o.Append($"{D}all{R}\n").ToString();
    }

    private const string Common = """
        -o <file>	write the program to <file> (default: a.out)
        -c	compile only: one .o file per source file
        -O0	no optimization: the fastest build
        -O3	full optimization (the default)
        -g	add debug information (-O0 unless -O is given)
        -std=<std>	language standard (default: gnu23)
        -I <dir>	search <dir> for #include files
        -D <name>[=<value>]	define a macro
        -Wall	more warnings; -Werror makes warnings errors
        --fix	apply the fixes the diagnostics suggest
        -j <n>	use <n> threads (default: one per core)
        """;

    private static readonly (string Name, string Text)[] Topics =
    [
        ("output", """
            -o <file>	write the program to <file> (default: a.out)
            -c	compile only: one .o file per source file
            -S	write an assembly listing (.s)
            -g	add debug information (-O0 unless -O is given)
            -E	preprocess only, to standard output
            -P	with -E: no line markers
            -dM	with -E: print the macros defined at the end
            -fsyntax-only	check the program, write nothing
            -MD, -MMD	also write make dependencies (.d), as gcc does
            -MF -MT -MQ -MP	the dependency file's name, targets, phony rules
            -l<name>, -L<dir>	link lib<name>.a, made by ftlc, from <dir>; -lm,
            	-lpthread, -lstdc++ need nothing
            -Wl,<options>	linker options: only -l and -L have an effect
            -static, -s	have no effect: FTLC's programs are static
            --cache	reuse the results of unchanged compiles
            	(FTLC_CACHE=1: always)
            --cache=off	do not use the cache (wins over FTLC_CACHE=1)
            --cache=stats	show where the cache is and how large
            --cache=clear	empty the cache
            --version, -V	print the version
            """),
        ("language", """
            -x <lang>	treat the next inputs as c, c++, assembler or
            	assembler-with-cpp (default: by extension)
            -std=<std>	language standard (default: gnu23)
            -ansi	C90 in C; __STRICT_ANSI__ in both languages
            -I <dir>	search <dir> for #include files
            -isystem <dir>	search <dir> for system headers
            -iquote <dir>	search <dir> for #include "..." files only
            -idirafter <dir>	search <dir> after the system headers
            -include <file>	include <file> before the source
            -D <name>[=<value>]	define a macro (default value: 1)
            -U <name>	undefine a macro
            -funsigned-char	plain char is unsigned
            -fwrapv	signed overflow wraps around
            -fno-strict-aliasing	accesses through other types may alias
            -fno-gnuc-macros	do not define __GNUC__ and the other GCC macros
            -pthread	define _REENTRANT (threads need nothing else)
            """),
        ("warnings", """
            -Wall	more warnings
            -Wextra	-Wunused-parameter (C: also -Wsign-compare)
            -Wunused	the unused-... warnings
            -Wperf	warnings on slow code (copies, calls not inlined)
            -Winclude	#include lines not needed, or headers used
            	without one
            -Weverything	every warning but -Wperf and -Winclude
            -W<name>, -Wno-<name>	turn one warning on or off (its name is shown
            	after it: [-W<name>])
            -Werror	make warnings errors
            -Werror=<name>	make one warning an error
            -w	no warnings
            --all-warnings	show every warning (by default 3 of each kind
            	once there are more than 20)
            #pragma	GCC diagnostic ignored, warning, error, push and
            	pop, as gcc does
            """),
        ("diagnostics", """
            --color=<when>	colors: auto (the default: on a terminal),
            	always, never (also -fdiagnostics-color=<when>;
            	NO_COLOR and FORCE_COLOR are honored)
            --diagnostics-format=json
            	print diagnostics as JSON, one object per line
            -ferror-limit=<n>	stop after <n> errors (default: 20; 0: no limit;
            	also -fmax-errors=<n>)
            --fix	apply the fixes the diagnostics suggest
            --fix-dry-run	print those fixes as a diff
            @Exit status
            0	success (warnings allowed)
            1	errors in the program (compile, link, -Werror)
            2	a wrong command line
            4	an internal compiler error: please report it
            """),
        ("speed", """
            -O0	no optimization: the fastest build
            -O1	optimize each function, inline nothing
            -O2	full optimization
            -O3	-O2 with more inlining (the default; also -O,
            	-Ofast and -Og)
            -Os, -Oz	optimize for size: -O3 without loop unrolling,
            	large inlining or alignment padding
            -j <n>	use <n> threads (default: one per core)
            --pgo-train=<cmd>	profile-guided build: build, run <cmd> ({exe}
            	is the program), rebuild with what it measured
            -fprofile-generate	build a program that records its profile
            -fprofile-use	build with the recorded profile
            --time	print how long each phase took
            --diff-opt <file> [args]
            	build at -O0 and -O3, run both, compare their
            	output (different output usually means undefined
            	behavior)
            --facts=<file>	write the optimizer's decisions (inlining,
            	vectorizing) to <file> as JSON
            """),
        ("target", """
            -march=<cpu>	the CPU to compile for (default: haswell;
            	native: this machine)
            -m<ext>, -mno-<ext>	turn one x86 extension on or off
            --target=<name>	x64-linux (default), a64-linux, a64-macos,
            	x64-windows, wasm64-wasi, wasm32-wasi
            -fsanitize=undefined	check for undefined behavior while the program
            	runs (gcc's checks and names)
            -ftrapv	signed overflow ends the program
            -fstack-protector	add stack canaries as gcc does (also -strong, -all)
            -fhardened	gcc's hardening: -fstack-protector-strong
            """),
        ("plugins", """
            --plugins	list the plugins built into this ftlc
            --plugin-trace	print what each plugin generates
            --plugin-out=<dir>	where plugins write their files
            	(default: <output>.out)
            -Wplugin-<name>	turn on a plugin's warnings (-Wno-plugin-<name>:
            	off)
            --emit-vscode=<dir>	write VS Code grammars for the plugins' syntax
            """),
        ("env", """
            NO_COLOR, FORCE_COLOR	colors off, or on through a pipe
            FTLC_CACHE=1	use the cache for every compile
            FTLC_CACHE_DIR	the cache's directory (default: ~/.cache/ftlc,
            	or under $XDG_CACHE_HOME)
            FTLC_CACHE_SIZE	the cache's largest size (default: 2G)
            FTLC_JOBS	the default thread count (as -j)
            FTLC_RUN_CACHE_MAX	how many programs 'ftlc run' keeps (default: 256)
            FTLC_DIFF_TIMEOUT	seconds each --diff-opt run may take
            SOURCE_DATE_EPOCH	sets __DATE__ and __TIME__
            TMPDIR	where temporary files go
            @Read by the programs FTLC builds
            FTLC_THREADS	the most threads the parallel algorithms use
            """),
    ];
}
