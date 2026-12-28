namespace Ftlc;

public enum Arch : byte { X64, A64, Wasm }
public enum Os : byte { Linux, MacOS, Windows, Wasi }

/// <summary>What the program is compiled for (src/targets.h). A process has one target, set before the first compilation:
/// the types and the runtime's tokens depend on it.</summary>
public sealed record Target(string Name, Arch Arch, Os Os, int PtrSize, bool CharSigned, bool WcharSigned, bool X87, int LongDoubleSize)
{
    public static readonly Target X64Linux = new("x64-linux", Arch.X64, Os.Linux, 8, true, true, true, 16);
    public static readonly Target A64Linux = new("a64-linux", Arch.A64, Os.Linux, 8, false, false, false, 16);
    public static readonly Target A64MacOS = new("a64-macos", Arch.A64, Os.MacOS, 8, true, true, false, 8);
    public static readonly Target X64Windows = new("x64-windows", Arch.X64, Os.Windows, 8, true, true, true, 16);
    public static readonly Target Wasm64 = new("wasm64-wasi", Arch.Wasm, Os.Wasi, 8, true, true, false, 16);
    public static readonly Target Wasm32 = new("wasm32-wasi", Arch.Wasm, Os.Wasi, 4, true, true, false, 16);
    public static readonly Target[] All = [X64Linux, A64Linux, A64MacOS, X64Windows, Wasm64, Wasm32];

    private static Target? _current;

    /// <summary>Reading it fixes it.</summary>
    public static Target Current => _current ??= X64Linux;

    public static Target Of(string name) => Array.Find(All, x => x.Name == name)
        ?? throw new Support.CompileError($"error: unknown target '{name}' (known: {string.Join(", ", All.Select(x => x.Name))})");

    public static void Select(string name)
    {
        Target t = Of(name);
        if (_current != null && _current.Name != t.Name) throw new InvalidOperationException($"the target is already {_current.Name}");
        _current ??= t;
    }

    /// <summary>-funsigned-char, -fsigned-char: before anything is compiled.</summary>
    public static void SelectChar(bool signed)
    {
        if (Current.CharSigned != signed) _current = Current with { CharSigned = signed };
    }
    /// <summary>Instructions that the passes ask for: the high half of a 64-bit product, a fused multiply-add.</summary>
    public bool MulHigh => Arch != Arch.Wasm;
    public bool FusedMultiply => Arch != Arch.Wasm;

    /// <summary>The runtime's own files for this target: before and after the common ones.</summary>
    public string SysHeader => $"os/{OsName}_sys.h";
    public string[] RuntimeFiles => [$"arch/{(Arch switch { Arch.X64 => "x64", Arch.A64 => "a64", _ => "wasm" })}.c",
        // macOS and Windows replace the system calls and keep the rest of Linux's part.
        .. Os is Os.MacOS or Os.Windows ? ["os/linux.c"] : (ReadOnlySpan<string>)[], $"os/{OsName}.c"];
    private string OsName => Os.ToString().ToLowerInvariant();

    /// <summary>The bytes of the widest vectors to compute with; 0: the back end has none.</summary>
    public int VectorBytes => Arch == Arch.X64 ? 32 : 16;
    /// <summary>Whether VShlV, VShrV and VSarV exist.</summary>
    public bool LaneShifts => Arch != Arch.Wasm;
    /// <summary>Whether VMaskLoad and VMaskStore exist.</summary>
    public bool MaskedMemory => Arch == Arch.X64;
}
