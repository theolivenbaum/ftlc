# FTLC, and its C# port

`src/` is FTLC, a C23/C++23 compiler in C++ (about 175k lines of compiler, plus 72k lines of target runtime and
library in `src/rt`). `dotnet/` is a port of it to C# on .NET 11. The C++ tree is the reference: do not edit it as
part of port work. Fixes of its own bugs (listed in `dotnet/REVIEW.md`) go in commits of their own.

## Scope of the port

Ported: the C path for x86-64 Linux, ARM64 Linux and ARM64 macOS, end to end (preprocess, parse, IR, optimize, allocate,
encode, link, drive).
Not ported: see `TODO.md`. An unsupported feature must give one error, `error: FTLC does not support <feature>`,
never wrong code.

The C runtime is **not** rewritten (it may be edited when the port needs it). `src/rt/runtime/*.c`, `rt/arch/x64.c` and `rt/os/linux*` are embedded in the C#
assembly and compiled by the port together with the user's program, as FTLC does. So the port must accept every
`__builtin_ftl_*` that runtime uses.

## Layout

| Path | C++ counterpart |
| --- | --- |
| `dotnet/src/Ftlc.Core/Support` | `src/support` |
| `dotnet/src/Ftlc.Core/Front` | `src/front` (C parts of lexer, preprocess, parse_*, sema_*) |
| `dotnet/src/Ftlc.Core/IR` | `src/ir` (`ir.h`, `lower.cpp`, passes) |
| `dotnet/src/Ftlc.Core/Backend` | `src/backend`, `src/arch/x64`, `src/os/linux` |
| `dotnet/src/Ftlc.Core/Backend/A64` | `src/arch/a64`, `src/os/macos` (`BackEnd.cs` is where a target plugs in) |
| `dotnet/src/Ftlc` | `src/driver` (the command line; NativeAOT) |
| `dotnet/plugins` | `plugins/` (C# classes, linked with `-p:Plugins=true`; see `dotnet/PLUGINS.md`) |
| `dotnet/tools/Ftlc.Fuzz` | new: random programs, N-way comparison, reduction |
| `dotnet/tools/Ftlc.Bench` | new: warmed-up benchmarks |
| `dotnet/tests` | new: `corpus/*.c`, `driver/*.sh` (sessions with the command line), `plugins/` and the xunit runner; `expect.sh FILE.c` writes the expected output |
| `dotnet/projects` | new: real programs (SQLite, Lua, RE2 ...) as tests and benchmarks; only recipes and hashes, `run.py` downloads the sources |
| `dotnet/REVIEW.md` | new: bugs found in the port and in the original, measurements |

## Commands (from `dotnet/`)

```sh
dotnet build Ftlc.slnx -c Release
dotnet test tests/Ftlc.Tests -c Release
dotnet publish src/Ftlc -c Release -r linux-x64 -o out/aot      # NativeAOT, one file
dotnet run -c Release --project tools/Ftlc.Fuzz -- --help
dotnet run -c Release --project tools/Ftlc.Bench -- --help
projects/run.py run lua --compilers port,gcc                   # real programs, see projects/README.md
```

## Rules

- Target `net11.0`, `LangVersion` preview, nullable on, warnings are errors, `IsAotCompatible` on: no reflection,
  no runtime code generation.
- Hot paths take `ReadOnlySpan<byte>`/`Span<T>`; temporary buffers are `stackalloc` when small and bounded, else from
  `ArrayPool`. SIMD through `SearchValues` or `Vector128/256`, always with a scalar tail.
- Async only at I/O edges (driver, fuzzer, benchmarks). The compiler core is synchronous and CPU-parallel per function.
- Compilation is deterministic: the same input gives the same bytes, whatever the thread count.
- An IR pass keeps `Verifier` happy (`FTLC_VERIFY=1` checks after each pass).
- Every miscompile fixed gets a minimal program in `tests/corpus`, whose name says what broke.
- Expected output of a corpus program comes from GCC and Clang agreeing, never from FTLC.

## Working on several parts at once

- `Target.Current` (one per process, `--target=`) carries what differs between targets; do not test for x86-64 Linux by
  other means.
- New parts go in new files (partial classes of `Parser`, `Lower`; one file per IR pass), so that parallel work merges.
- Parity means what the original does, `docs/differences.md` included: what it rejects may stay rejected.
