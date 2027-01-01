# To do: the C# port of FTLC

`[x]` done, `[~]` in part, `[ ]` not done. What is not ported gives an error, never wrong code.

## 1. Port (C, x86-64 Linux)

- [x] Lexer, preprocessor, header macros
- [x] Parser and types; constant evaluation; builtins; the embedded runtime parses unchanged
- [x] IR and lowering, verifier (`FTLC_VERIFY=1`)
- [x] Passes: SROA and mem2reg, simplify, GVN, DCE, CFG clean-up, LICM, inlining, tail recursion, switch lowering
- [x] Scalar optimizer: alias classes, load and store forwarding, dead and merged stores, ranges, jump threading, unrolling,
  unswitching, partial and recursive inlining, pure calls, `printf` by piece, spill splitting, early returns without a frame. FTLC_VERIFY=1 with FTLC_DUMP=NAME prints
  a function after every pass
- [ ] Passes of the original without a counterpart: custom calling conventions (`register_args`), `bitloop`, `unroll_jam`;
  `sin` and the like of constants stay calls. Alignment of loops was tried and brought nothing. Against the original, `nqueens`
  lacks values that are saved only around the inner loops (a value in a slot is stored where it is made)
- [x] Registers for parts of a value's life, estimated block frequencies, rare blocks behind the rest, tail calls (x86-64)
- [x] Tail calls on ARM64
- [ ] Registers for parts of a life on ARM64; parsing in parallel
- [x] Sums and products of recursive calls as loops, constants of loops in registers, ranges of counters from the exit test
- [x] Register allocation with phi coalescing, x86-64 encoder, static ELF writer, driver
- [x] Vectorizers: loops, searches, straight code; missing: groups of 3 or 4, floating-point minimum as a reduction
- [x] SIMD intrinsics (`<immintrin.h>` and the like, without MMX and AVX-512); `-march=`: AVX2, FMA, BMI2, LZCNT are required
- [x] `_Complex`, `_BitInt(N)` up to 128 bits, `_Float16`, `__bf16`, `_Float32/64/32x/64x`, `_Float128`, fixed-size `vector_size` types
  (16 and 32 bytes in registers, others by element)
- [x] General inline asm for x86-64 (AT&T syntax, `asm goto`, at file scope, naked functions); one that cannot be assembled is
  an error where it is reached
- [x] `alias`, `weak`, `mode`, `cleanup`, `constructor`, `section`, `common`, `transparent_union`, `naked` ...; `#embed`, `constexpr`,
  `auto`, `_Pragma`, universal names, raw strings; the headers and builtins of the original
- [ ] As in the original, an error: decimal floats, nested functions, `ms_abi`, `scalar_storage_order`, `ifunc`,
  variable-length arrays in structs, `__builtin_apply*`, `__builtin_setjmp`; `target_clones` is a hint without effect
- [x] Assembly source files: `.s`, `.S` and `.sx`, `-x assembler` (x86-64)
- [ ] Calls in asm of C functions that are variadic or take structures, as in the original

## 2. Other targets

- [x] ARM64 Linux (`--target=a64-linux`): encoder, instruction selection, atomics, ELF; the corpus passes under qemu
- [x] ARM64 macOS (`--target=a64-macos`): Mach-O with an ad-hoc signature; the corpus passes in `dotnet/tests/macho.c` under
      qemu. Never run on a Mac
- [x] ARM64: loops and straight code use NEON; the SIMD intrinsics are those of x86 only (no `<arm_neon.h>`)
- [ ] ARM64: LSE instructions without a check of the processor (ARMv8.1 is required, as in the original)
- [x] `wasm64-wasi`, `wasm32-wasi`: the corpus passes under node; loops and straight code use `simd128`, without
      a switch to turn it off; commands and reactors, imports and exports by name
- [x] `x64-windows`: the corpus passes under wine, never run on Windows; `dllexport` exports, `dllimport` alone names no DLL:
      `import_module` does, as in the original

## 3. Around the compiler

- [x] Command line, response files, `-E`, `-M*`, `-S` (x86-64 and ARM64 Linux), `-Os`, `-c` and archives of FTLC's objects, `ftlc run`, cache, `-Winclude`, `--facts`
- [x] Diagnostics: carets, notes, fix-its (`--fix`), JSON, recovery; the C warnings and lints
- [x] `-g` (DWARF 4: lines, types, variables at `-O0`) on x86-64 Linux; on other targets a symbol table at most
- [x] `-fsanitize=undefined`, `-fstack-protector*` (x86-64), `-fhardened`, `-ftrapv`, `-fwrapv`
- [x] Plugins: `__load` with JSON, CSV and TOML, in C and C++ (`dotnet/PLUGINS.md`)
- [x] Plugins of C++: tagged literals (regex), template strings, `__import` (SQL), `__collect`, `--emit-vscode`
- [ ] Hooks of the original's plugins that no plugin in this repository uses and `docs/plugins.md` does not name: derive, check, emit
      (`--plugin-out`), explain; call sites in `__collect`
- [x] Profiles: `--pgo-train`, `-fprofile-generate`, `-fprofile-use` (not run on Windows and macOS)
- [ ] `ftlc upgrade` (it installs releases of the original)
- [ ] `-S` for Windows, macOS and WebAssembly, as in the original
- Not in the original either, so not missing: objects and archives of other compilers (`docs/differences.md`; the same error), a
  language server (there is only `--emit-vscode`, the highlighting of plugins, which the port has)

## 3a. C++ (see `dotnet/CXX.md` for what is open)

- [x] The language to C++23, the library from the original's sources; the port compiles the original itself into a compiler that
      writes the same bytes (`src/unity.cpp`: the check to repeat after each change of the optimizer or of C++)
- [x] Coroutines, C++26 contracts, `import std`, several errors per run, `-g`
- [x] Warnings: C's and those only C++ has (`dotnet/CXX.md` names the few that lack)
- [x] The other targets: ARM64 Linux and macOS, WebAssembly, Windows (coroutines and contracts too)
- [ ] Less common parts of the library
- [ ] Named modules other than `std`, as in the original

## 4. Correctness (see `dotnet/REVIEW.md`)

- [x] Corpus of C programs, expected output agreed on by GCC and Clang
- [x] Fuzzer: random programs (`--loops`, `--types`), N-way comparison, assembly side by side, reduction
- [x] GCC's own execution tests and Csmith, by hand (GPL: not in this repository)
- [~] Fix the bugs found in the original, in `src/`: `dotnet/REVIEW.md` says which are left
- [x] Fuzzer: unions, pointers between structs, `goto` in and out of loops, `long double` library calls, `_BitInt`, GNU vectors

## 5. Measurements

- [x] Benchmarks after warm-up (`dotnet/tools/Ftlc.Bench`)
- [x] NativeAOT: works, one file of about 20 MB
- [x] 40 open source projects as tests and benchmarks (`dotnet/projects`, results in `RESULTS.md`): all right at `-O0`, `-O2` and `-O3`
- [ ] Slower than GCC by 15 % or more there: Eigen's solvers, calls in QuickJS and Lua, GMP, `pcre2grep`, RE2, simdjson, fmt, CaDiCaL, zstd (level 3, decompression), strings in Duktape
