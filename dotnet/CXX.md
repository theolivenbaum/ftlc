# The C++ front end of the C# port

Reference: `src/front` (parse_*, sema_*), `src/ir/lower.cpp`, `exception_flag.cpp`, `coroutines.cpp`.
Library: `src/rt/prelude/*.hpp`, embedded and compiled with the program.

## Design

- **One `Parser`.** C++ is the partial-class files in `Front/Cxx/`: its own grammar (`X…` routines), over C's tokens, types,
  AST and semantic helpers. `_cxx` is true while C++ tokens are read; the C runtime is still read as C in the same run.
- **Lowered in the front end** to C's typed tree. Few new kinds: `Obj` (an object made in place), `Full` (a full expression,
  whose temporaries die at its end), `Live` (a temporary is alive from here), `Guard`, `Unwind`, `RetSlot`, `Init` with `A` null.
  `X.Lv` marks an lvalue result. `IR/LowerCxx.cs` keeps the chain of cleanups and makes the landing pads.
- **Templates are token ranges**, parsed again at each instantiation (`Src` = tokens and an index; `At` goes there and back).
  A signature is also read once as a pattern (`_pat`), where parameters are `TParam` types, `TInst` a template with dependent
  arguments, `Dep` anything opaque, `Expand` a pack expansion; deduction (`Deduction.Unify`) works on those.
  Bodies of templates are not looked at before they are instantiated.
- **Failure is an exception.** `_sfinae > 0` means that a `CompileError` is caught as "no match".
- **Bodies on demand.** `Refer(f)` asks for a function, `NeedBody`/`ReadBodies` read them later, `BodyNow` at once (constexpr, auto).
- **Exceptions** are a flag (`__ftl_exc`, thread-local) checked after each call that may throw, as in the original; the runtime
  part of it is in `overlay.hpp`. An exception that no handler on the way can see ends the program where it is thrown
  (`Function.Uncaught`): then there are no checks and no cleanups for it.
- **Names.** `Scope` (namespace, class, template, parameters, block) with `Sym` (type, template, function set, variable, value,
  pack …). The user's global scope is a child of the library's, so a user's name hides one that the library shows.
- **The library** (`CxxLibrary.cs`): its tokens and the index by name are made when the driver is built (`tools/Ftlc.Image` writes
  them, `Front/Prepared.cs` reads them; without the image it is lexed at the start); a declaration is parsed when its name is
  first looked up. The C runtime's functions and variables are declared, and the image's tokens decoded, in the same way: when
  something asks for them (`RuntimeFunction`, `RuntimeVar`). `//@section` lines say which headers show it: others stay `Hidden` to the user.
  Added files, before the prelude: `overlay.hpp` (runtime of exceptions, type_info …), `traits.hpp`, `builtins.hpp` (what the
  original answers in the compiler: `std::invoke`, `swap`, `visit`, `function` …); after it `vector.hpp`, `string.hpp`, `view.hpp`
  (`basic_string_view`), `more.hpp` (what libstdc++'s tests ask beyond the original).
  `//@replace NAME…` drops the prelude's own declarations of a name, and a function with a body here wins over one with the
  same signature there (which often only calls itself). `//@drop TEXT` drops one declaration. `//@change A ==> B` changes the
  prelude's text.
  `std::ranges::x` is `std::__ranges_x`, `std::views::x` is `std::__views_x` (`Scope.Prefix`).
  A library name that the user's headers do not show gives way to the program's own declaration in `std` (`Sym.Soft`).
- **What is linked**: a function in a table of virtual functions (`Reloc.Slot`, named by the function that introduced it) counts
  once something calls through that slot; with one target the call is direct (`Virtuals.cs`, `CxxSlots.cs`). A pointer of the
  library that nothing sets (`*_hook`) rules out what is behind it (`Gates.cs`). `IR/Exceptions.cs` finds what can throw and
  drops the other checks. Destructors of statics are a list of their own, not `atexit` (`CxxAtExit.cs`); the standard streams
  and objects that only free memory are not in it.
- **After lowering** the trees are let go (`Release.cs`), not with `-g` or `-Wunused-function`: `_parser` and `Func.Body` are null from then on.
- **Order of evaluation**: f(a, b) with effects in both goes from right to left on x86-64, as with GCC and the original, but
  not constructors, operators or braces, nor where more than one argument builds an object (`FromRight` in `CxxOverload.cs` and `Lower.cs`).
- **Thread-local objects** are initialized at first use (`OfThread` in `CxxNames.cs`).
- **Driver**: `UnitOptions.Cxx` (from `-x` or the extension) and `StdCxx`; the diagnostic engine shows the error.
- **ABI**: a class parameter is the address of the caller's temporary; `this` first; a class result through a hidden pointer.
  A small class that may be anywhere (trivially copied and destroyed) goes as its scalars instead and comes back as one if it has
  only one (`IR/LowerParts.cs`), whether called directly or through a pointer.
- **Literal formats** (`CxxFormat.cs`): `std::format`, `print` … with a literal and arguments of plain types are read and checked in
  the compiler and become one runtime call for each piece; everything else goes to the library's formatters.
- **Which constraint says more** (`CxxSubsume.cs`) is proved by cases, without writing out the normal forms.
  No mangling: functions are objects; `CxxLink.cs` binds several source files by signature.
- **Coroutines**: `CxxCoroutine.cs` makes two functions: the one that is called (allocates the frame, copies the parameters,
  makes the promise and the result) and an actor (`F.resume`, `FuncInfo.Actor`) with the body, where a suspension is a
  builtin. `IR/Coroutines.cs` splits the actor before any pass runs: what lives across a suspension moves to the frame, and the
  entry switches on the state. Later passes see plain functions. `destroy()` resumes with the flag of an exception that no
  handler catches, so one chain of cleanups serves both. Symmetric transfer is a jump at every level.
- **Contracts** (`CxxContract.cs`, `contract.hpp`; `-std=c++26`, `-fcontracts`): a check is C++ text from `contract.hpp`, read
  where the condition is known. Postconditions run at each `return` with the result in its place (`FuncInfo.Post`, `Result`).
  `LinkContracts` puts the program's `::handle_contract_violation` in the place of the library's.
- **`import std;`** (`CxxModule.cs`) shows all sections of the library, without macros. Other modules are an error.
- **After an error** (`CxxRecover.cs`): `GuardedX` around a statement or declaration, `GuardedBody` around a function; not while
  something is only tried (`_sfinae`, `_trial`: the sum over the bodies being read).
- **`-g`** (`CxxDebug.cs`): names with scopes and template arguments, bases, references; variables of a coroutine in its frame.
- **Warnings** (`CxxWarnings.cs`): C's (`Warnings*.cs`) asked at the same places of the C++ grammar, plus those of C++ only.
  Silent in the library and in instances of templates. A body read inside another keeps the outer one's notes (`WarnState`).
  Members that nothing uses are not read, so nothing is said about them, as in the original. In instances of templates only what
  the tokens say is told (`_warnInst`), once for each place. `CxxWarnLife.cs`: moves, views, iterators, guards, resources;
  `CxxWarnClass.cs`: padding, unused fields; `CxxWarnContainer.cs`: `size() == 0`, `contains`, comparators; `CxxWarnPerf.cs`: copies;
  `CxxWarnUnused.cs`: functions that a linked program never calls, deprecated classes.
- **Constant evaluation** (`CxxConst.cs`): an interpreter of the typed tree over byte-addressed objects.

## Files

| File | What |
| --- | --- |
| CxxTokens, CxxTypes, CxxUnit | headers and raw strings, the data types, a source file from start to end |
| CxxNames, CxxLookup | reading id-expressions; lookup, using-directives, ADL |
| CxxDecl, CxxClass, CxxSpecial | declarators and declarations; classes, layout, vtables; implicit members, comparisons |
| CxxExpr, CxxCast, CxxBuiltin | expressions; casts and RTTI; `__is_*`, `__builtin_*` |
| CxxConvert, CxxOverload, CxxInit | conversion sequences; overload resolution and calls; initialization, temporaries, statics |
| CxxStmt, CxxLambda, CxxCoroutine | statements, range-for, structured bindings, try; closures; coroutines |
| CxxTemplates, CxxDeduce | declaring and instantiating; deduction, constraints, ordering, CTAD |
| CxxOutside | members defined outside of class templates, of nested classes too: `OutsideOf` names the path from the template |
| CxxConst, CxxLibrary | constant evaluation; the library |
| CxxSlots, CxxAtExit, CxxNoexcept | tables of virtual functions; destructors at the end; what `noexcept` of a call is |
| CxxContract, CxxModule | contracts; `import std;` |
| CxxLink, CxxMemberTraits, CxxVector | binding several files by signature; `is_corresponding_member` and its like; GNU vectors and complex numbers |
| CxxPlugins, CxxCollect, CxxLoad | what plugins need: messages, `__collect`'s tables, `__load` as an initializer (`PLUGINS.md`) |
| CxxRecover, CxxDebug, CxxWarnings, CxxWarn* | going on after an error; names for `-g`; warnings |
| IR/Coroutines, IR/LowerCoroutine | the split into states and a frame; lowering of suspensions |

## Working on it

`FTLC_WHY=1` explains each rejected candidate of a failing call, `FTLC_WHY=2` prints every failed constraint, `FTLC_STACK=1`
shows where in the compiler an error comes from. `--emit-ir=NAME` prints a function. `ftlc-fuzz --cxx` compares random C++ programs with
other compilers. `dotnet/tests/expect.sh 'cxx/*.cpp'` writes the
expected output of the corpus; a first line `// library: libc++ 20` asks for a newer library than those of GCC 14 and Clang 18.

## State

Measured on the execution tests of GCC 13's `g++.dg` and `g++.old-deja` (the ones the original can be asked: no plugins,
sanitizers, OpenMP, modules), at `-O2`:

| Suite | Tests | Original | Port |
| --- | --- | --- | --- |
| g++.old-deja | 862 | 795 | 817 |
| g++.dg | 1452 | 1314 | 1306 |
| of it g++.dg/coroutines | 127 | 127 | 127 |

The library's execution tests of GCC 14 (`libstdc++-v3/testsuite`, `dg-do run`), of those that the original passes:

| Directory | Port / original | Directory | Port / original |
| --- | --- | --- | --- |
| 17_intro, 18_support, 19_diagnostics | 71 / 71 | 26_numerics | 225 / 225 |
| 20_util | 357 / 360 | 27_io | 169 / 170 |
| 21_strings, 22_locale | 180 / 182 | 28_regex, 29_atomics | 75 / 75 |
| 23_containers | 387 / 387 | 30_threads | 212 / 212 |
| 24_iterators, 25_algorithms | 179 / 180 | std, experimental, special_functions | 60 / 61 |

`tests/corpus/cxx/lib-names.cpp` names all 1816 names of the library that GCC 14 and the original both have.

Compile time (CPU, AOT build) at -O2, port and original: `<iostream>` hello world 25 to 30 ms and 6 ms (an empty C file: 9 ms, of
which 3 ms are the start of the process), `println("hello")` 21 ms and 4 ms, `lib-format.cpp` 0.67 s and 0.36 s, `lib-ranges.cpp`
0.63 s and 0.2 s, `lib-iostreams.cpp` 0.52 s and 0.27 s, `lib-algorithms.cpp` 0.43 s and 0.13 s, `src/unity.cpp` about 47 s and 12 s
(at 3.4 to 3.8 GB). Size: hello world 3.2 KB and 3.2 KB, `println("hello")` 1.5 KB and 1.7 KB, `println("{} and {}", 42, "x")` 2.1 KB
and 10.6 KB, `src/unity.cpp` 27.7 MB and 26.0 MB.

**The compiler itself**: the port compiles `src/unity.cpp` as it is, and the FTLC so made (at `-O1`, `-O2` and `-O3`) writes, for the C and C++
corpus and for `src/unity.cpp`, the same bytes as the original. To repeat it (delete the old binaries first, and look at the exit
code of each build; `GEN` has the generated headers, `REF` is
the original):

```sh
dotnet src/Ftlc/bin/Release/net11.0/ftlc.dll -std=c++23 -O0 -I../src -I$GEN ../src/unity.cpp -static -o u1
./u1 -std=c++23 -O3 -w -I../src -I$GEN ../src/unity.cpp -static -o a; $REF (same options) -o b; cmp a b
```

### Open

- A partial specialization of a member template defined outside of its class template gives `FTLC does not support …`.
- `#` of a name written with `\u` escapes gives the character, not the escape as it was written (also in C).
- A built-in operator that two conversions of a class make ambiguous (`struct X { operator int(); operator const char*(); }`,
  `X{} < X{}`) is not an error; `ranges::less` of such a class counts as valid.
- `std::pair<const int&, int>` from a pair, tuple or array of `long`, which would dangle, is constructible (also in the original);
  the result of `views::as_const` has no `base()`.
- `source_location::current()` in a member's initializer: function and line are GCC's, the column of an implicit constructor or
  `new E` is not.
- Modules other than `import std;` and `import std.compat;`. Contracts: GCC 13's syntax (`[[pre: x]]`) is an error; that two
  source files give one function different contracts is not noticed.
- Coroutines: `alloca` in one (an error; the original accepts it); `g++.dg/coroutines` that only compile: pr100772-b (`<cxxabi.h>` has
  no `abi`), pr103868, three with a lambda that deduces its result, pr101765.
- Warnings of the original that the port lacks: `-Wperf`'s notes on calls that were not inlined (they need what the inliner
  decided), and those that only soften an error or name a deprecated conversion: `-Wnarrowing`, `-Wdeprecated-enum-enum-conversion`,
  `-Wdeprecated-enum-float-conversion` and rarer ones.
- `c ? "abc" : "def"` to `char*` is an error, as in GCC and Clang (the original accepts it).
- Iterators of `vector<bool>` give `bool&`: `auto b = *it; b = x;`, or a lambda's `auto` parameter in `for_each`, change a copy. So
  does the original. (`v[i]` and `for (auto b : v)` are right.)
- `Box a, b("text")` with a deduced class: different results for the two are not diagnosed.
- The library's containers do not call a program's own global `operator new` (nor do the original's).
- Constant evaluation: a string longer than 22 characters or a vector that owns memory at run time is an error, as the
  standard has it for `constexpr` variables; some reads of uninitialized objects are not noticed.
- Destructors of the main thread's thread-local objects run through `atexit`, not before all those of statics.
- `std::filesystem` on Windows and WebAssembly is checked only in part; the library's programs that need threads, files or random
  devices do not run in the loader that stands in for macOS.
- A variadic virtual function of a second base; VLAs of class type.
- `x | std::views::reverse` of a program's class whose `begin` and `end` are functions beside it, not members, is an error.
- `backtrace` of `<execinfo.h>` finds no frames (the original does not declare it for C++ or C; in C it is an error here too).
- A destructor that throws while a function returns leaks the object already returned; one that throws in an aggregate.
- Tests that the original passes and the port does not (29). Wrong results of valid programs: `qualttp16` (partial
  specialization on a template template argument), `cv1` (`typeid` of a volatile array), `aggr7-eh/2/3` and `eh/return1` (above),
  `temp-extend1`, `ucnid-2/3`, `bindings1`. Rejected: `regparm1`, `srcloc15/16` (a program's own `std::source_location`),
  `implicit2`, `vla4`, `thunk1`, `thunk3`, `pr19650`, `builtins3/6/7/8`, `contracts3/6/7/22` (old syntax). Undefined behaviour or
  options the port lacks: `pr48695`, `return-8b`, `vptr-9`.
