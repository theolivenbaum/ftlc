# To do: the C# port of FTLC

`[x]` done, `[~]` in part, `[ ]` not done. What is not ported gives an error, never wrong code.

## 1. Port (C, x86-64 Linux)

- [x] Lexer, preprocessor, header macros
- [x] Parser and types; constant evaluation; builtins; the embedded runtime parses unchanged
- [x] IR and lowering, verifier (`FTLC_VERIFY=1`)
- [x] Passes: SROA and mem2reg, simplify, GVN, DCE, CFG clean-up, LICM, inlining, tail recursion, switch lowering
- [x] Register allocation with phi coalescing, x86-64 encoder, static ELF writer, driver
- [x] Vectorizers: loops, searches, straight code; missing: groups of 3 or 4, floating-point minimum as a reduction
- [x] SIMD intrinsics (`<immintrin.h>` and the like, without MMX and AVX-512); `-march=`: AVX2, FMA, BMI2, LZCNT are required
- [ ] `_Complex` arithmetic, `_BitInt`, decimal floats, `_Float16` and `_Float128` arithmetic
- [ ] `vector_size` types, general inline asm, nested functions
- [ ] Attributes that change the meaning: `alias`, `weak`, `mode`, `ms_abi`, `scalar_storage_order`
- [ ] A typedef with an alignment of its own, variable-length arrays in structs, `__int128` bit-fields
- [ ] `<fenv.h>` constants, signaling NaN constants, `__builtin_*_overflow_p`, storage classes in compound literals
- [ ] `__builtin_object_size` always answers "unknown", which is allowed but useless

## 2. Other targets

- [x] ARM64 Linux (`--target=a64-linux`): encoder, instruction selection, atomics, ELF; the corpus passes under qemu
- [x] ARM64 macOS (`--target=a64-macos`): Mach-O with an ad-hoc signature; the corpus passes in `dotnet/tests/macho.c` under
      qemu. Never run on a Mac
- [x] ARM64: loops and straight code use NEON; the SIMD intrinsics are those of x86 only (no `<arm_neon.h>`)
- [ ] ARM64: runtime of `_Float128`, LSE instructions without a check of the processor (ARMv8.1 is required, as in the original)
- [x] `wasm64-wasi`, `wasm32-wasi`: the corpus passes under node; loops and straight code use `simd128`, without
      a switch to turn it off; no `import_module`/`export_name` attributes
- [x] `x64-windows`: the corpus passes under wine, never run on Windows; no `dllimport`/`dllexport`, `-mwindows`

## 3. Not started

- [ ] C++ front end
- [ ] Plugins, lints, language server, objects and archives of other compilers

## 4. Correctness (see `dotnet/REVIEW.md`)

- [x] Corpus of C programs, expected output agreed on by GCC and Clang
- [x] Fuzzer: random programs, N-way comparison, assembly side by side, reduction
- [x] GCC's own execution tests and Csmith, by hand (GPL: not in this repository)
- [ ] Fix the bugs found in the original, in `src/`
- [ ] Fuzzer: unions, pointers between structs, `goto` in and out of loops, `long double` library calls

## 5. Measurements

- [x] Benchmarks after warm-up (`dotnet/tools/Ftlc.Bench`)
- [x] NativeAOT: works, one file of about 5 MB
