using Ftlc.Front;
using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>Turns prepared IR into code; one instance per thread.</summary>
public interface ICodeGen
{
    FuncCode Run(Function f, bool optimize);
}

/// <summary>What the linker gets. <paramref name="Runtime"/> finds a runtime function that is among <paramref name="Code"/>;
/// <paramref name="Extra"/> are the variables of <see cref="BackEnd.RootVars"/>.</summary>
public sealed record LinkInput(IReadOnlyList<FuncCode> Code, Func Main, Func Exit, Func<string, Func> Runtime, Var[] Extra, bool Symbols, string OutputName, long MaxMemory = 0)
{
    public Dwarf? Debug { get; init; }
    public bool Gui { get; init; }
    /// <summary>Functions follow each other without padding.</summary>
    public bool Packed { get; init; }
    /// <summary>A WebAssembly module without main: the entry only initializes.</summary>
    public bool Reactor { get; init; }
    /// <summary>What the host finds by name, in order.</summary>
    public IReadOnlyList<(string Name, Func Fn)> Exports { get; init; } = [];
    /// <summary>A function that the entry code calls first.</summary>
    public Func? First { get; init; }
}

/// <summary>-g, -fno-omit-frame-pointer and -fstack-protector, with the function that reports a broken guard;
/// the pool of vector constants is shared by the threads of one compilation.</summary>
public readonly record struct CodeOptions(bool Debug, bool FramePointer, int StackProtector, Func? StackCheckFailed, VectorPool Vectors)
{
    public Codegen X64() => new(Vectors) { Debug = Debug, FramePointer = FramePointer, StackProtector = StackProtector, StackCheckFailed = StackCheckFailed };
}

/// <summary>Everything the compiler needs from a target after the optimizer. The front end and the IR passes ask
/// <see cref="Target.Current"/> instead.</summary>
public abstract class BackEnd
{
    private static BackEnd? _current;
    public static BackEnd Current => _current ??= For(Target.Current)
        ?? throw new Support.CompileError($"error: FTLC does not support the target {Target.Current.Name} yet (C# port)");

    /// <summary>The one place that knows which targets exist; null: not ported yet.</summary>
    private static BackEnd? For(Target t) => t.Arch switch
    {
        Arch.A64 => new A64BackEnd(t.Os),
        Arch.Wasm => new Wasm.WasmBackEnd(),
        _ => t.Os switch { Os.Linux => new X64LinuxBackEnd(), Os.Windows => new Windows.WindowsBackEnd(), _ => null },
    };

    public abstract ICodeGen NewGenerator(in CodeOptions o);

    /// <summary>A function without C code to compile: written in machine code here (its C body, if any, is ignored), or an
    /// import from the system.</summary>
    public abstract bool Provides(Func f);

    /// <summary>The runtime functions that a provided function calls.</summary>
    public virtual string[] Callees(Func f) => [];

    /// <summary>The code of a provided function; null: an import, which the linker resolves.</summary>
    public abstract FuncCode? Make(Func f, Func<string, Func> runtime);

    /// <summary>Runtime functions and variables that the entry code uses.</summary>
    public virtual string[] Roots => [];
    public virtual string[] RootVars => ["environ", "__ftl_envp"];

    /// <summary>The last IR passes, at every level.</summary>
    public virtual void Prepare(Function f) => Optimizer.Prepare(f);

    public abstract byte[] Link(LinkInput input);
}

public sealed class X64LinuxBackEnd : BackEnd
{
    public override ICodeGen NewGenerator(in CodeOptions o) => o.X64();
    public override bool Provides(Func f) => MachineCode.Is(f);
    public override string[] Callees(Func f) => MachineCode.Callee(f) is { } c ? [c] : [];
    public override FuncCode Make(Func f, Func<string, Func> runtime) => MachineCode.Make(f, MachineCode.Callee(f) is { } c ? runtime(c) : null);
    public override byte[] Link(LinkInput p) => new Linker { Debug = p.Debug, First = p.First, Packed = p.Packed }.Link(p.Code, p.Main, p.Exit, p.Extra, p.Symbols);
}
