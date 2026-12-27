# To do: the C# port of FTLC

`[x]` done, `[~]` in part, `[ ]` not done. "Not ported" features give an error, never wrong code.

## 1. Port (C, x86-64 Linux)

- [x] Lexer, preprocessor, header macros
- [x] Parser and types; constant evaluation; builtins; the embedded runtime parses unchanged
- [ ] IR and lowering
- [ ] Verifier (`FTLC_VERIFY=1`)
- [ ] Passes: SROA and mem2reg, simplify, GVN, DCE, CFG clean-up, LICM, inlining, tail recursion, switch lowering
- [ ] Register allocation, x86-64 encoder, ELF writer
- [ ] Driver

## 2. Correctness

- [ ] Corpus of C programs, expected output agreed on by GCC and Clang
- [ ] Fuzzer: random programs, N-way comparison, assembly comparison, reduction
- [ ] Review of the bugs found, in the port and in the original

## 3. Measurements

- [ ] Benchmarks after warm-up
- [ ] NativeAOT
