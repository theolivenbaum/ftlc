# To do: the C# port of FTLC

`[x]` done, `[~]` in part, `[ ]` not done. What is not ported gives an error, never wrong code.

## 1. Port (C, x86-64 Linux)

- [x] Lexer, preprocessor, header macros
- [x] Parser and types; constant evaluation; builtins; the embedded runtime parses unchanged
- [x] IR and lowering, verifier (`FTLC_VERIFY=1`)
- [x] Passes: SROA and mem2reg, simplify, GVN, DCE, CFG clean-up, LICM, inlining, tail recursion, switch lowering
- [x] Register allocation with phi coalescing, x86-64 encoder, static ELF writer, driver
- [ ] Vectorizers (the largest gap in speed against the original)
- [ ] `_Complex` arithmetic, `_BitInt`, decimal floats, `_Float16` and `_Float128` arithmetic
- [ ] `vector_size` types and SIMD intrinsics, general inline asm, nested functions
- [ ] Attributes that change the meaning: `alias`, `weak`, `mode`, `ms_abi`, `scalar_storage_order`
- [ ] A typedef with an alignment of its own, variable-length arrays in structs, `__int128` bit-fields
- [ ] `<fenv.h>` constants, signaling NaN constants, `__builtin_*_overflow_p`, storage classes in compound literals
- [ ] `__builtin_object_size` always answers "unknown", which is allowed but useless

## 1b. Other targets (`--target=`)

- [x] `wasm64-wasi`, `wasm32-wasi`: runs the corpus under node; no `simd128`, no `import_module`/`export_name` attributes
- [x] `x64-windows`: runs the corpus under wine, never yet on Windows itself; no `dllimport`/`dllexport`, `-mwindows`

## 2. Not started

- [ ] C++ front end
- [ ] ARM64, macOS
- [ ] Plugins, lints, language server, objects and archives of other compilers

## 3. Correctness (see `dotnet/REVIEW.md`)

- [x] Corpus of C programs, expected output agreed on by GCC and Clang
- [x] Fuzzer: random programs, N-way comparison, assembly side by side, reduction
- [x] GCC's own execution tests and Csmith, by hand (GPL: not in this repository)
- [ ] Fix the bugs found in the original, in `src/`
- [ ] Fuzzer: unions, pointers between structs, `goto` in and out of loops, `long double` library calls

## 4. Measurements

- [x] Benchmarks after warm-up (`dotnet/tools/Ftlc.Bench`)
- [x] NativeAOT: works, one file of about 5 MB
