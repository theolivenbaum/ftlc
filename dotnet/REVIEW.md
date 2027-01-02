# Review of the generated code

State: C and C++ on all targets, against GCC 13 and 14, Clang 18 and the original FTLC 0.4.25.

## What was compared

| Source of programs | Size | Judge |
| --- | --- | --- |
| `tests/corpus` | 115 C and 132 C++ files, on every target that can run them, run by `dotnet test` | expected output on which GCC and Clang agree at `-O0` and `-O2` |
| `tools/Ftlc.Fuzz` | random programs without undefined behaviour; `--loops`: loops to vectorize; `--types`: unions, linked structs, loads and divisions that a test guards, recursion, calls through pointers, small structs by value, `goto`, `long double`, GNU vectors, `_BitInt` | `gcc -O0` and `clang -O2` have to agree; else the program is skipped |
| Csmith | several thousand programs | GCC |
| GCC `gcc.c-torture/execute` | about 1,700 programs | the test's own `abort` |
| GCC `gcc.dg` and `c-c++-common`, tests that run | 2,981 programs | the test's own `abort` |

The last three are not in this repository (GCC's tests are GPL). Of the 4,178 run tests of GCC that the original passes at `-O0` and
`-O2`, the port passes all but 4 at each of `-O0`, `-O2` and `-O3` (5 different ones): those have undefined behaviour, expect an
optimization, or are passed by a mistake of the original. Of GCC's run tests for x86 intrinsics (without AVX-512) that the original
passes, all but 5 of about 1,520: two need AVX-512.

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
| A value that a loop reads again and again was read as a byte at a wrong address by the vector loop | fuzzer | `vec_uniform_load` |
| `abs` of -32768 from an `i16` array was negative when a vector loop used it as an int | fuzzer, WebAssembly | `vec_abs_widens` |
| `_mm_insert_ps` took the first element when its operand was read from memory | GCC tests | `x86_insertps_memory` |
| A store of the old value was dropped, or moved, although a store of another type had changed the memory in between | GCC tests | `store_changes_type` |
| Constants stored just before a gather or a masked load were stored after it | GCC tests | `gather_after_stores` |
| `rint` was moved across a change of the rounding mode under `-frounding-math` | GCC tests | `rint_rounding_mode` |
| A branch between two vectors became a select that no back end has | GCC tests | `vector_of_two_arms` |
| Bit-fields of `_BitInt` types beyond 64 bits were laid out as if aligned to their size | random structs | `bitint_field_layout` |
| A loop that stores one `__m128i` again and again stored the wrong bytes | GCC tests | `x86_invariant_store` |
| The compiler stopped on a gather whose base is a sum that nothing else uses | GCC tests | `x86_invariant_store` |
| A store into a struct was dropped before a copy into that struct, although the copy's source may be the same struct | fuzzer `--types` | `store_before_self_copy` |
| A compare used the flags of an earlier value: both were spilled from the same scratch register (never merged; found by the self-build) | self-build | `spilled_flags` |
| The compiler did not end on a `switch` with two ways out and a case for the largest `long` | fuzzer | `switch_longest_case` |
| C++: virtual bases leaked when a constructor threw | reading | `cxx/virtual_base_unwinding` |
| C++: temporaries bound to `static` references, and arrays of a `static initializer_list`, dangled | GCC tests | `cxx/static_temporaries` |
| C++: inline functions and variables of several files were not merged; a destructor defined in another file was not found; `const` arrays in headers were defined twice | by hand | `cxx/units_inline`, `cxx/destructor_in_other_file`, `cxx/const_arrays_in_header` |
| C++, WebAssembly 32: the exception flag was read as 8 bytes; offsets in coroutine frames were those of 64 bits | corpus | `cxx/exceptions_in_handlers_and_arrays`, `cxx/coroutine_*` |
| C++: `const` variables used in a lambda by address or reference were not captured | GCC tests | `cxx/constants_captured` |
| C++: access rights of the surrounding class were lost after an instantiation in between | cereal | `cxx/access_after_instantiation` |
| C++: `std::function<R(A...)>` with an empty `A` took `R()` for a value | whole programs | `cxx/empty_pack_in_function_type` |
| C++: `std::cout << 0` was ambiguous (0 as `nullptr_t` counted as an exact match) | whole programs | `cxx/inline_namespace_defined_outside` |
| C++: templates of a namespace, and functions of its inline namespaces, defined outside it were taken for others | whole programs | `cxx/template_defined_outside`, `cxx/inline_namespace_defined_outside` |
| C++: `f(A auto)` and `f(B auto)` were one template; `using B::B` with a parameter or alias `B` was an error | whole programs | `cxx/abbreviated_by_concept`, `cxx/inherit_by_parameter` |
| C++: functions of the library whose overloads a template was the first to use were not visible in it | whole programs | `cxx/library_first_used_in_template` |
| C++: `T m{x}` in an implicit constructor or an aggregate did not find explicit constructors | whole programs | `cxx/member_braces_explicit` |
| C++: `auto x = v[i]` of a `vector<bool>` was a copy, not a proxy; a first fix broke insertion, which only the self-build showed | whole programs, self-build | `cxx/vector_bool_reference`, `cxx/vector_bool_insert` |
| C++, ARM64 and WebAssembly: `long double` in constant evaluation, literal operators and template arguments was 0 (x87 bytes on every target) | corpus on other targets | `cxx/constexpr_long_double` |
| C++, WebAssembly 32: in constant evaluation an address in a `long` was an error, and reading a static object back cleared the 4 bytes after each pointer | corpus on other targets | `cxx/program_idioms`, `cxx/constexpr_fields_after_pointers` |
| C++, WebAssembly 32: `std::function` lost the second half of callables of 9 to 16 bytes (two captured references) | corpus on other targets | `cxx/function_with_references` |
| C++: `int y(args...)` with an empty pack of values declared a function | GCC tests | `cxx/empty_pack_as_initializer` |
| C++: initializing an empty base wrote a zero over the member that shares its place: `overloaded{[e](A) {…}, [](B) {…}}` lost `e` | whole programs | `cxx/empty_bases_after_captures` |
| C++, WebAssembly: member functions were an internal error after their classes had been let go of (merge) | corpus on other targets | `cxx/lib-*` |
| C++, several files: a virtual call found no functions of other files (merge) | corpus | `cxx/units*` |
| C++: `for (auto b : v)` over a `vector<bool>` changed copies | against the original | `cxx/vector_bool_loop` |
| C++: `#embed` of more than 64 bytes and `<immintrin.h>` were errors after the C part was merged | self-build | `LanguageTests.EmbedInCxx`, `cxx/intrinsics` |
| Arguments of `printf` with side effects were evaluated from left to right on x86-64, unlike those of other calls | whole programs | `cxx/program_idioms` |
| C++: `s.append((size_t)-1, 'x')` shortened a string, `s.append(p, (size_t)-1)` crashed: the sum with the size wrapped around | against the original | `cxx/string_length_wraps` |
| `__load` read a `long double` through a `double` | by hand | `PluginTests.ALongDoubleHasAllItsBits` |
| C++, several files: the conversion functions of a class were one function to what binds the files: `operator string_view` ran `operator bool` | simdjson | `cxx/conversions_in_two_files` |
| C++: constructor, conversion and explicitly specialized templates of classes, defined outside, were errors; `explicit` was lost | simdjson | `cxx/constructor_template_outside`, `cxx/conversion_template_outside`, `cxx/explicit_template_outside` |
| C++: members of classes nested in class templates, defined outside, were errors or not found | Eigen, snappy | `cxx/nested_members_outside_template` |
| C++, several files: a body that binding the files made necessary was not read: undefined functions | double-conversion | `cxx/inline_body_read_when_linked` |
| C++: friends of a class template's instance that nothing had completed were not found; `alloca` needed its header | Eigen | `cxx/friend_of_unread_instance`, `cxx/alloca_from_stdlib` |
| C++: where both operands convert to pointers, the built-in `==` won against a user's that takes its object as it is | pugixml | `cxx/operator_against_conversions` |
| C++: `std::string` could be compared with and added to what converts to a pointer or character: `s == 0` counted as valid | Catch2 | `cxx/string_operators_deduce`, `cxx/wide_string_operators` |
| C++: packs of template template parameters in partial specializations matched single arguments only | Catch2 | `cxx/template_template_packs` |
| C++: `f(enable_if_t<D, U>*)` and `f(enable_if_t<!D, U>*)` with `D` of the class around were one template | Catch2 | `cxx/member_templates_by_class_argument` |
| C++ and C: a class without members of more than 16 bytes, given to a function of a C file, where it takes no bytes: the arguments after it were wrong | GCC tests | `driver/units` |
| A failed `assert` did not say in which function | simdjson | `driver/assert` |
| A name of the program's own (`REG_NEWLINE`, `EPERM`) was taken for a constant of a header that was not included | projects | `own_names` |
| Two files that include `<immintrin.h>` did not link; GNU `inline` functions of several files, and what sources need from archives | projects | `driver/units` |
| An undeclared function of the library was accepted when it was named but not called: `configure` found what is not there | projects | `driver/diagnostics` |
| C++: an implicit destructor was `noexcept` although a member's or base's is `noexcept(false)`: the program ended | work on the original | `cxx/implicit_destructor_noexcept`, `cxx/destructors_that_throw` |
| C++: an array member without an initializer in an aggregate was not destroyed when a later member's constructor threw | work on the original | `cxx/throw_after_array_member`, `cxx/throw_in_each_subobject` |
| No wrong result, but slow: `float` values that C computes in `double` (`sqrt(f)`, `f * 2.0`) were converted to `double` and back; products in loops waited for each other | by hand | `floats_by_double`, `chains_reordered` |
| No wrong result, but 49 times GCC's time: every computed `goto` stored what any label needs | Lua, QuickJS | `goto_interpreter` |
| No wrong result, but slow: values of `<immintrin.h>` were split into words; 128-bit sums without `adc`; structs of 16 bytes copied with one load right after two stores | QuickJS, libsodium | `carry_chains` |

## Bugs found in the original (`src/`)

Checked with 0.4.25 before the fixes; the results are the same at `-O0` and `-O2`. "Fixed" names the subject of the commit.

1. (Fixed: "Initializers: elided braces keep what was set, ranges are evaluated once") Wrong value: a plain value for an element or member that has members itself drops what was set in it before. No range is
   needed: `int m[2][2] = { [1][1] = 5, [1] = 7 };` gives `{7,0}` for `m[1]`, where GCC and Clang give `{7,5}`.

   ```c
   int a[3][2][2] = { [0 ... 2][0 ... 1][1] = 1, [1] = 2 };   // a[1] is {2,1,0,1}; FTLC: {2,0,0,0}
   ```

2. (Fixed: "Initializers: elided braces keep what was set, ranges are evaluated once") Wrong value: a range evaluates its value once for each element. GCC documents that it is evaluated once.

   ```c
   struct X m[2] = { [0 ... 1] = { f(), 4 } };                // FTLC calls f twice
   ```

3. (Fixed: "The sizes in a type name are evaluated once") Lost side effect: the size in a cast to a variably modified type is not evaluated.

   ```c
   int i = 1; int (*p)[2] = (int (*)[++i])0;                  // i is 2; FTLC: 1
   ```

4. (Fixed: "Alignment of wide _BitInt, errors for ms_struct and scalar_storage_order") `ms_struct` is ignored without a word; it is an
   error now. `__attribute__((aligned(256)))` on a function works: the code is aligned, but a function pointer is a small number and
   not its address (`docs/differences.md`), so a program cannot see it.
5. (Fixed: "Initializers: elided braces keep what was set, ranges are evaluated once") Valid programs rejected: `struct I { int x, y[4]; } o[2] = { [0 ... 1].y = 10 };` ("must be a brace list").
6. (Fixed: "arm64 macOS: unnamed bit-fields do not align a struct") On ARM64 macOS, unnamed and zero-width bit-fields align the struct (`target_bitfields_aapcs`, `src/targets.h:133`). Apple's
   ABI, as Clang has it for `arm64-apple-macos`, does not do that: `struct { char a; int : 5; }` has size 2 there, not 4.
7. (Fixed: "Atomic objects of several words are read and written in one piece") `_Atomic` structs of 16 bytes are copied in pieces and `_Atomic long double` is changed without a lock: threads see torn
   values and lose updates (`tests/corpus/bug_atomic_objects.c`; `ExprKind::Assign` in `src/ir/lower.cpp:2941` stops at 8 bytes).

8. (Fixed: "C: errors for conflicting functions, repeated enumerators, writes to const") What the C front end lets pass. With a warning only: assignment to a `const` parameter or member (`c_check_read_only`,
   `src/front/parse_exprs.cpp:36`), `switch` on a `double` (`parse_stmts.cpp:3767`), `1lul` and `1e` (`lexer_raw.cpp:1627`). Without a
   word: `void g(void); void g(int);`, an enumerator defined twice, a pointer compared with an integer (a warning now, as in GCC). Arguments
   to `void f();` in C23 are an error already. The first group are errors that `-Wno-error=read-only-assignment` (`switch-non-integer`,
   `invalid-number-literal`) turns back into warnings.
9. (Fixed: "-Winclude -Werror stops the compilation") `-Winclude -Werror -c` prints errors, exits with 0 and writes the object (`src/driver/main.cpp:3131`).
10. (Fixed: "-g: the closing brace of a function has a line") `-g`: a breakpoint on the closing `}` of a function stops in the next one. (Fixed: "-fsanitize=shift looks at all of the count and at constants") `-fsanitize=undefined` looks only at
    the low 32 bits of a shift count, and misses `3 << 31` as a constant.
11. C++: coroutine frames do not come from a program's own global `operator new` (`docs/differences.md` says so of
    containers, strings and `make_shared` only). The port does the same. (Fixed: "One clear error for a program's own std::coroutine_handle") A program
    that defines `std::coroutine_handle` itself instead of including `<coroutine>` is rejected, by the port too; it still is, but
    the error now says so. Promises aligned to more than 16 bytes get a frame aligned to 16; GCC 14 and Clang 18 do that as
    well, the port does not.

12. `_Complex int` is computed as `_Complex double` (its size is 16), with a warning; (Fixed: "Alignment of wide _BitInt, errors for ms_struct
    and scalar_storage_order") `_BitInt(65)` to `_BitInt(128)` are aligned to 16 bytes, not 8 (the layout of their bit-fields still
    differs from GCC's); `_Generic(1.0f64x, long double: 1, default: 0)` is 1, as `_Float64x` is the same type as `long double`;
    (fixed by the same commit: an error) `#pragma scalar_storage_order` is ignored without a word.
13. (Fixed: "Atomic objects of several words are read and written in one piece") `++` and `+=` on `_Atomic _Complex` and some `_Atomic _Float16` are not atomic. (Fixed: "Inline assembly: the x87 constraints t and u and a register variable on rsp") x87 constraints `t` and `u` are rejected.
14. (Fixed: "C: a tag declared in the condition of a statement is local to it") A `struct` declared in the condition of an `if` stays visible after it (`gcc.dg/c90-scope-1.c`); (Fixed: "The sizes in a type name are evaluated once") wrong results in
    `gcc.dg/vla-13.c` and `vla-16.c`; macros of headers are defined without an
    `#include` (kept: the library is one image, and it does not know which header a macro belongs to; `docs/differences.md` has this of types).
15. (Fixed: "std::pow and its kin for the types of <stdfloat>") C++: `std::pow(1.5f32, 2.25f32)` and the like never return: the template of `__FTL_MATH2L` (`src/rt/prelude/cmath.hpp`) calls
    itself for types without an overload of their own. (Fixed: "using std::ranges::name for an unknown name, #embed in a list of C++") `using std::ranges::blah;` with an unknown name is accepted.
    (Fixed: "using std::ranges::name for an unknown name, #embed in a list of C++") `#embed` on a line of its own in the braces of a `std::vector<unsigned char>` is rejected.

16. (Fixed: "Inline assembly: the x87 constraints t and u and a register variable on rsp") `register unsigned long sp __asm__("rsp");` reads as 0 outside of `asm`,
    and as a `+r` operand it set the stack pointer to 0.
17. (Fixed: "arm64 Linux: += on an _Atomic long double is atomic") On ARM64 Linux, `+=`, `++` and `--` on an
    `_Atomic long double` (a double in 16 bytes there) were a plain read and write: threads lost updates.
18. (Fixed: "The conditional operator on A and const A gives const A") `(c ? plain() : make()).f()` with `A plain(); const A make();` calls the non-const `f` when `A` has its own copy or move
    constructor (`cxx/const_prvalues`).
19. (Fixed: "A reference to a constant in a lambda is to the constant itself") In a generic lambda, `const int& b = a;` with a constant `a` of the function binds to a copy, not to `a`, when the lambda
    captures by reference (`cxx/constants_captured`); other lambdas are right.
20. (Fixed: "+= with a number on the left is the built-in operator") `n += x` with a number `n` also looked for an `operator+` of
    the class of `x`: rejected as ambiguous, or that operator was called instead of the conversion of `x`.
21. (Fixed: "_Noreturn is a keyword, not a macro") `_Noreturn` is a macro there, whose text is `_Noreturn __attribute__((noreturn))` (`src/front/preprocess.cpp:1488`), so `#` and
    `##` see that text once `noreturn` or `_Noreturn` has been expanded (`gcc.dg/c11-noreturn-2.c` calls `abort`).
22. (Fixed: "One clear error for a variadic function defined by asm", still not supported: the caller does not know, and passes the arguments FTLC's way) Wrong value: a variadic function that file-scope asm defines (`long va(int, ...);`) finds nothing where the psABI has its
    arguments; one with a structure by value is an error. The port passes both (`x86_asm_structs`).
23. (Fixed: "regex: re`$^` matches the empty string") ``re`$^` `` does not match the empty string: `any_bol` in `plugins/regex/re.cpp:694` and `:742` is never set.
24. (Fixed: "-E prints only the code that a literal in backticks stands for") `-E` prints a literal in backticks and then the code that it stands for, so its output does not compile.
25. (Fixed: "__load into an inline variable of a header is one variable") `inline constexpr T x = __load("f");` in a header that two source files include is "redefinition of 'x'"
    (`load_variable` from `src/front/parse_decls.cpp:7256` makes the variable without looking at `inline`); `docs/plugins.md` tells
    people to write this. The port accepts it.
26. (Fixed: "__load fills a long double") `__load` into a `long double` says "expected an object, got a number" (`src/plugin/load.cpp`). The port fills it.
27. (Fixed: "Format arguments: an index that does not fit a long is past the end") `format_args::get` and `format_context::arg`
    compared the index as a `long` (`src/rt/prelude/format.hpp`), so `get((size_t)-1)` read out of bounds, and
    `std::vformat("{18446744073709551617}", args)` printed argument 1. The port compiles the same file.
28. (Fixed: "Exceptions and virtual bases: implicit constructors destroy the virtual bases already built, delegating constructors and destructors that throw too") Implicit, inheriting and delegating constructors of classes with virtual
    bases: when a constructor threw, a virtual base that was built was not destroyed; a delegating one destroyed it twice. When a virtual
    base's destructor threw, the others were not destroyed. Found by `--cxx` (seed 15000374); `cxx/throw_in_each_subobject`,
    `cxx/delegating_virtual_bases`, `cxx/destructors_that_throw`.

Beyond these, neither Csmith nor the fuzzer found wrong code in the original. Its other failures in GCC's tests are
expectations that a standard compiler need not meet: arithmetic on bit-fields wider than `int`, optimizations, undefined
overflow, floating-point exceptions of folded operations. 

Real C++ libraries that the original rejects: range-v3 (`random.hpp:122`: no matching `operator()`); robin-map ("call to 'erase' is
ambiguous") compiles since "A constructor template does not add a second conversion to the first". `{fmt}` and spdlog compile and
run with `-DFMT_HEADER_ONLY`; without it "~format_error() is declared but never defined" is right, as it is in libfmt. In
`g++.old-deja` it passes 21 tests fewer than the port.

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

**Ranges without inner braces.** In `struct { int p, q; } z[2] = {[0 ... 1] = 1, 2}` the 2 belongs to `z[1]` alone for GCC and the
original, to both elements for Clang and the port. GNU's manual does not say; with braces (`= {1, 2}`) all agree.

**Order of arguments.** The language leaves it open. On x86-64 the original, GCC and the port evaluate the arguments of a call
from right to left when at least two of them have effects (or one has and another reads memory). In C++ the original and the port go
from left to right if more than one argument builds an object or an argument is of a class with effects, where GCC still goes from
the right. Clang goes from left to right,
and so does FTLC for ARM64. Operators, constructors' braces and `this` keep the order that C++ prescribes. The port went from
left to right at first, which was no error but made the FTLC it compiles differ from the original's output by 173 bytes.
`cxx/argument-order` and `cxx/eval-order` hold what must stay in the prescribed order.

GCC 14 also computed a chain of `_BitInt(33)` products wrongly at `-O0` in one large program of `--types` (seed 5000595; exact
arithmetic, Clang and the port agree; alone, the loop is right), and GCC 13 stops on some `(_Bool)` of `unsigned __int128` remainders.
GCC 13 folds `0.0 - (double)u` (and `0.0f - (float)i`) to `-(double)u`, which gives `-0.0` for 0. It also folds `(float)x - (float)x` to 0
for an `unsigned __int128` whose value is infinite as a `float`, where NaN is right. Where GCC and Clang disagreed on a fuzzer program
that was looked at, FTLC and the port agreed with Clang. GCC 13 also crashes on `(_Bool)((_Bool)0 + (x, (_Bool)0))`, and
Clang needs minutes for a `long double` constant with 11,000 digits.

## Speed

Milliseconds to compile, warmed up (`ftlc-bench compile`); the process rows include starting the process.

| | hello `-O0` | hello `-O2` | kernels `-O0` | kernels `-O2` |
| --- | --- | --- | --- | --- |
| Port, warm, in process | 5 | 6 | 10 | 25 |
| Port, NativeAOT process | 8 | 9 | 15 | 36 |
| Original, process | 3 | 3 | 6 | 13 |
| GCC, process | 23 | 25 | 46 | 234 |
| Clang, process | 46 | 48 | 56 | 125 |

A function of 24,000 `if`s takes 3 to 6 s at `-O2` (before: 12 to 45 s, or out of memory).

Compiling at `-O2` as a process, on a quiet machine: wall time, processor time and peak memory.

| | Port | Original |
| --- | --- | --- |
| hello in C | 8 ms, 11 ms | 3 ms, 3 ms |
| hello with `<iostream>` (GCC: 188 ms) | 21 ms, 27 ms | 6 ms, 6 ms |
| `println("hello")` | 15 ms, 20 ms | 5 ms, 4 ms |
| `cxx/lib-ranges` | 0.36 s, 0.49 s, 294 MB | 0.12 s, 0.19 s, 95 MB |
| `cxx/lib-format` | 0.31 s, 0.63 s, 262 MB | 0.12 s, 0.33 s, 125 MB |
| `cxx/lib-algorithms` | 0.26 s, 0.38 s, 170 MB | 0.05 s, 0.12 s, 72 MB |
| FTLC itself (`unity.cpp`) | 16.5 s, 42.6 s, 2.4 GB | 4.1 s, 11.6 s, 1.5 GB |

Both use nearly three processors for the last one. What the port does there one thing at a time is preprocessing, parsing and part
of the lowering (about 6 of the 17 s); the inliner works on the levels of the call graph in parallel, and gives the same bytes with
any number of threads. `FTLC_TIMES=1` prints wall and processor time, collections and memory by phase, `FTLC_TIMES=2` also what is alive.

Building the 40 projects takes 709 s of processor time (GCC: 1,626 s), and less than GCC for each of them. An object holds source text, so a
link compiles the whole program: headers that files share are kept and lexed once. Memory is the weak point: Cppcheck's test program, 128
files, takes 4.2 to 4.7 GB (GCC's largest process: 0.6 GB). After parsing 2.5 GB are alive, about 20 MB for each file, as each has its own
declarations of everything in its headers, and lowering adds 0.5 GB; no setting of the collector brings the peak further down.
Less would take declarations that files share, or to let go of a file's once its functions are lowered.

Time of the generated code against `gcc -O2`, geometric mean of 13 kernels on a quiet machine: port `-O2` 0.69 times, `-O3` 0.70,
original 0.80, GCC without vectorizing 1.47, Clang 0.95. Slower than the original: `nqueens` (26 %), `strings` (7 %).
Real programs are a harder test ([projects/RESULTS.md](projects/RESULTS.md)): over the 50 measurements that all compilers can make, the port takes
1.00 times GCC's time, the original 0.92, Clang 0.96. Furthest behind GCC: `eigen` (1.35), QuickJS and Lua calls (1.30, 1.21), GMP (1.2).
A large program tells more: FTLC built by the port at `-O2` compiles itself in 12.0 s of processor time, built by the original in 11.5 s:
4 % slower (it was 13 %). Counted by callgrind, which has no noise, it executes 2 % more instructions at `-O0` and 6 % more at `-O2`.
What brought that: `Homes.cs` (a value in a slot gets a register for the blocks where one is left), tests of bytes in memory, locals
that are used whole and in parts, counters that go on alike, `Pointed.cs` (`std::max` gives an address: loads go to where it is known),
arguments that arrive extended, thread-local arrays as operands, loop tests made again at the bottom, `CodegenTail.cs`.
Tried and left out: alignment of inner loops to 16 bytes (`strings` 4 % faster, `interp` 13 % and `sieve` 6 % slower, FTLC the same).

Profiles (`--pgo-train`): a program of branches and calls takes 0.552 s without one, 0.538 s with one; the original's 0.400 s. The
corpus gives the same output when trained and rebuilt on x86-64 (256 programs), ARM64 Linux (238) and WebAssembly (224).

Plugins cost time while compiling: a small pattern takes 48 ms (original 15 ms), 169 of them in one file 4.8 s (0.7 s); a CSV file of 50,000
rows fills an array of structs with a `string_view` in 1.4 s, as a table written by hand would (the original writes the bytes
directly: less than 0.1 s).

What closed the gaps to the original: wide constants in registers where a loop uses them, one multiplication for 32-bit divisions, signs
known from a loop's exit test (`Facts.Counted`), `Advance.Pointers` (an interpreter's pointer in one register), compares that do not
read back what was just spilled, and `TailCalls.cs` (`1 + count(l) + count(r)` as a loop).

Size of the executables at `-O2`, average over `tests/corpus`: 26.6 KB for 118 C programs (original 23.4), 42.4 KB for 172 C++
programs (original 37.3); FTLC itself 27.9 MB (original 25.5). Hello world has 1.7 KB in C, 3.2 KB with `<iostream>`, as the original's.
What did it: `Gates.cs` (the runtime's `__builtin_ftl_written` and its kin are decided for the whole program), `LowerPrintf.cs`, and
functions dropped once more after the last passes.

## Vectors

`IR/Vectorize*.cs` (loops), `VectorSearch.cs` (loops that end at what they read), `Slp.cs` (straight code) and `SinkStores.cs`
are written anew: the original recognizes patterns, these work on any loop whose operations have vector forms. Sums of
floating-point numbers keep their order, as in the original. ARM64 (NEON) and WebAssembly (`simd128`) use the same passes with 16
bytes; `Target` says which operations a back end has not. Checked by `tests/corpus/vec_*` and `x86_*` (every length,
start and overlap; 1,375 calls of intrinsics; also with a single vector register for everything, so that all else is spilled), `ftlc-fuzz --loops`, GCC's `gcc.dg/vect` (807 tests pass, none gives a wrong result,
the rest is rejected for GNU vector types or complex numbers) and GCC's run tests of the intrinsics.

Still scalar where GCC has vectors: groups of 3 or 4 (`rgba`, points), minimum and maximum of floating-point numbers as a
reduction, counters of 8 or 16 bits. Not there: `_m_*` of MMX (nor in the
original), AVX-512, processors without AVX2, FMA, BMI2 and LZCNT (`-march=x86-64` is refused).

NativeAOT works without warnings: one file of 20.5 MB, with the runtime's sources and the prepared C++ library inside.
