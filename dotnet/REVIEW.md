# Review of the generated code

State: C, x86-64 Linux, against GCC 13, Clang and the original FTLC 0.4.25.

## What was compared

| Source of programs | Size | Judge |
| --- | --- | --- |
| `tests/corpus` | 25 programs at `-O0` to `-O3`, run by `dotnet test` | expected output on which GCC and Clang agree at `-O0` and `-O2` |
| `tools/Ftlc.Fuzz` | random programs without undefined behaviour | `gcc -O0` and `clang -O2` have to agree; else the program is skipped |
| Csmith | several thousand programs | GCC |
| GCC `gcc.c-torture/execute` | about 1,700 programs | the test's own `abort` |
| GCC `gcc.dg` and `c-c++-common`, tests that run | 2,981 programs | the test's own `abort` |

The last three are not in this repository (GCC's tests are GPL). Of the 2,981 the port compiles about half and rejects
the rest with an error; mostly vector types, attributes and inline asm, which are not ported.

Comparing assembly: `ftlc-fuzz asm FILE [FUNCTION]` lists the port's code next to GCC's.

## Bugs found in the port (all fixed)

| Bug | Found by | Corpus program |
| --- | --- | --- |
| `sizeof(int[n + 1])` was 0: a size in a type name inside an expression was never computed | GCC tests | `bug_vla_in_expression` |
| `typeof` did not evaluate an operand of variably modified type | GCC tests | `bug_vla_in_expression` |
| Two initializers for one member hid a member without any: it kept what was on the stack | fuzzer | `bug_initializer_ranges` |
| `[0 ... 5].a[1 ... 2] = x` set only the first element | GCC tests | `bug_initializer_ranges` |
| A `switch` on a constant above `INT_MAX` took the default | fuzzer | `bug_switch_constant_unsigned` |
| A bit-field's promotion was lost through a comma, an assignment or `++` | Csmith | `bug_bitfield_promotion` |
| ARM64 Linux, WebAssembly: `*` and `/` of `long double _Complex` read the imaginary part from the padding | corpus | `complex` |
| The compiler did not end on a cycle of empty blocks | Csmith | `bug_empty_endless_loop` |
| A crash on inlining a call through a cast function pointer | GCC tests | `bug_torture` |
| `goto` out of the scope of a variable-length array never freed it | GCC tests | `bug_torture` |
| Side effects lost in `va_end` and the second argument of `__builtin_expect`; `push_macro` ignored | GCC tests | `bug_torture` |
| Decimal constants with thousands of digits | GCC tests | `bug_long_constants` |
| `+=` on `_Atomic __int128` and `_Atomic long double`, and copies of atomic structs, were not atomic | by hand | `bug_atomic_objects` |
| Reads of `_Atomic` objects were plain loads (ARM64 may reorder them; the optimizer may drop them) | reading | `bug_atomic_objects` |
| A handler set with `SA_SIGINFO` was installed as `SIG_IGN` | by hand | `bug_signal_info_handler` |
| A zero-width bit-field at the end of a struct did not count in its size | random structs | `bug_bitfield_zero_width_tail` |

## Bugs found in the original (`src/`, not fixed)

Checked with 0.4.25; the results are the same at `-O0` and `-O2`.

1. Wrong value: a plain element after a range drops the rest of that element.

   ```c
   int a[3][2][2] = { [0 ... 2][0 ... 1][1] = 1, [1] = 2 };   // a[1] is {2,1,0,1}; FTLC: {2,0,0,0}
   ```

2. Wrong value: a range evaluates its value once for each element. GCC documents that it is evaluated once.

   ```c
   struct X m[2] = { [0 ... 1] = { f(), 4 } };                // FTLC calls f twice
   ```

3. Lost side effect: the size in a cast to a variably modified type is not evaluated.

   ```c
   int i = 1; int (*p)[2] = (int (*)[++i])0;                  // i is 2; FTLC: 1
   ```

4. `__attribute__((aligned(256)))` on a function and `ms_struct` are ignored without a word.
5. Valid programs rejected: `struct I { int x, y[4]; } o[2] = { [0 ... 1].y = 10 };` ("must be a brace list").
6. On ARM64 macOS, unnamed and zero-width bit-fields align the struct (`target_bitfields_aapcs`, `src/targets.h:133`). Apple's
   ABI, as Clang has it for `arm64-apple-macos`, does not do that: `struct { char a; int : 5; }` has size 2 there, not 4.
7. `_Atomic` structs of 16 bytes are copied in pieces and `_Atomic long double` is changed without a lock: threads see torn
   values and lose updates (`tests/corpus/bug_atomic_objects.c`; `ExprKind::Assign` in `src/ir/lower.cpp:2941` stops at 8 bytes).

8. What the C front end lets pass. With a warning only: assignment to a `const` parameter or member (`c_check_read_only`,
   `src/front/parse_exprs.cpp:36`), `switch` on a `double` (`parse_stmts.cpp:3767`), `1lul` and `1e` (`lexer_raw.cpp:1627`). Without a
   word: `void g(void); void g(int);`, an enumerator defined twice, a pointer compared with an integer, arguments to `void f();` in C23.
9. `-Winclude -Werror -c` prints errors, exits with 0 and writes the object (`src/driver/main.cpp:3131`).
10. `-g`: a breakpoint on the closing `}` of a function stops in the next one. `-fsanitize=undefined` looks only at
    the low 32 bits of a shift count, and misses `3 << 31` as a constant.

Beyond these, neither Csmith nor the fuzzer found wrong code in the original. Its other failures in GCC's tests are
expectations that a standard compiler need not meet: arithmetic on bit-fields wider than `int`, optimizations, undefined
overflow, floating-point exceptions of folded operations. The searches covered C only: nothing is known about C++,
WebAssembly or Windows.

## Diagnostics against the original

`tests/compare-diagnostics.py PORT ORIGINAL DIRECTORY` compiles every file of a directory with both. With GCC's `gcc.dg` tests that carry
`dg-warning` or `dg-error` (2,037 files), and its `gcc.c-torture/execute` (1,627 files):

| | `gcc.dg` | `execute` |
| --- | --- | --- |
| Same verdict | 1,866 | 1,622 |
| Only the port rejects / accepts | 104 / 58 | 2 / 3 |
| Both reject: first error on the same line | 483 of 602 | 669 of 670 |
| Warnings of both / only the original / only the port | 712 / 418 / 122 | 65 / 19 / 8 |

Of the 418, 198 are in one file (`c90-intconst-1.c`) and 130 are about `_Complex` integers. About half of what only the port rejects
GCC accepts: `ifunc`, constants computed by calls of the math library, overflow in some constant expressions.

## Differences that are not bugs of FTLC

GCC 13 folds `0.0 - (double)u` to `-(double)u`, which gives `-0.0` for 0. Where GCC and Clang disagreed on a fuzzer program
that was looked at, FTLC and the port agreed with Clang. GCC 13 also crashes on `(_Bool)((_Bool)0 + (x, (_Bool)0))`, and
Clang needs minutes for a `long double` constant with 11,000 digits.

## Speed

Milliseconds to compile, warmed up (`ftlc-bench compile`); the process rows include starting the process.

| | hello `-O0` | hello `-O2` | kernels `-O2` |
| --- | --- | --- | --- |
| Port, warm, in process | 7 | 14 | 42 |
| Port, NativeAOT process | 40 | 54 | 98 |
| Original, process | 2.5 | 3 | 20 |
| GCC, process | 26 | 28 | 241 |
| Clang, process | 48 | 51 | 126 |

Time of the generated code against `gcc -O2`, geometric mean of 13 kernels: port `-O2` 1.89 times, original `-O2` 0.80, GCC
without vectorizing 1.47, Clang 0.97. The port has no vectorizer.

NativeAOT works without warnings: one file of 4.9 MB with the runtime sources inside.
