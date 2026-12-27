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
  part of it is in `overlay.hpp`.
- **Names.** `Scope` (namespace, class, template, parameters, block) with `Sym` (type, template, function set, variable, value,
  pack …). The user's global scope is a child of the library's, so a user's name hides one that the library shows.
- **The library** (`CxxLibrary.cs`): all of it is lexed and indexed by name once per process; a declaration is parsed when its
  name is first looked up. `//@section` lines say which headers show it: others stay `Hidden` to the user.
  Added files, before the prelude: `overlay.hpp` (runtime of exceptions, type_info …), `traits.hpp`, `builtins.hpp` (what the
  original answers in the compiler: `std::invoke`, `swap`, `visit`, `function` …); after it `vector.hpp`, `string.hpp`.
  `//@replace NAME…` drops the prelude's own declarations of a name, and a function with a body here wins over one with the
  same signature there (which often only calls itself).
  `std::ranges::x` is `std::__ranges_x`, `std::views::x` is `std::__views_x` (`Scope.Prefix`).
  A library name that the user's headers do not show gives way to the program's own declaration in `std` (`Sym.Soft`).
- **Order of evaluation**: f(a, b) with effects in both goes from right to left on x86-64, as with GCC and the original, but
  not constructors, operators or braces (`FromRight` in `CxxOverload.cs` and `Lower.cs`).
- **Thread-local objects** are initialized at first use (`OfThread` in `CxxNames.cs`).
- **Driver**: `UnitOptions.Cxx` (from `-x` or the extension) and `StdCxx`; the diagnostic engine shows the error.
- **ABI**: a class parameter is the address of the caller's temporary; `this` first; a class result through a hidden pointer.
  No mangling: functions are objects; `CxxUnit.LinkUnits` binds several source files by signature.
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
| CxxConst, CxxLibrary | constant evaluation; the library |

## Working on it

`FTLC_WHY=1` explains each rejected candidate of a failing call, `FTLC_WHY=2` prints every failed constraint, `FTLC_STACK=1`
shows where in the compiler an error comes from. `--emit-ir=NAME` prints a function. `dotnet/tests/expect.sh 'cxx/*.cpp'` writes the
expected output of the corpus.

## State

Measured on the execution tests of GCC 13's `g++.dg` and `g++.old-deja` (the ones the original can be asked: no plugins,
sanitizers, OpenMP, modules). "Of" is the number of tests, of which the original passes 2109.

| Suite | Tests | Original | Port |
| --- | --- | --- | --- |
| g++.old-deja | 862 | 795 | 791 |
| g++.dg | 1452 | 1314 | 1052 (coroutines are 127 of the difference) |

Hello world with `<iostream>`, AOT build on the busy shared machine: 0.20 s and 36 KB (the original: 0.01 s, 3.8 KB).

**The compiler itself**: the port compiles `src/unity.cpp` as it is, and the FTLC so made (`-O0`) writes, for the C and C++
corpus and for `src/unity.cpp -O3`, the same bytes as the original. To repeat it (`GEN` has the generated headers, `REF` is
the original):

```sh
dotnet src/Ftlc/bin/Release/net11.0/ftlc.dll -std=c++23 -O0 -I../src -I$GEN ../src/unity.cpp -static -o u1
./u1 -std=c++23 -O3 -w -I../src -I$GEN ../src/unity.cpp -static -o a; $REF (same options) -o b; cmp a b
```

### Two areas that other agents have taken (cxxco: A, then recovery, `-g` and warnings; cxxlib: B)

**A. Coroutines, then contracts, then `import std`.**
Files: `Front/Cxx/CxxCoroutine.cs` (now a stub), new `IR/Coroutines.cs`, `CxxContract.cs`, `CxxModule.cs`. Reference:
`src/front/sema_coroutines.cpp`, `src/ir/coroutines.cpp`, `src/front/sema_contracts.cpp`, modules: `grep module src/front/*.cpp`,
`prelude/coroutine.hpp`. Hooks: `XItem` in `CxxStmt.cs` reports the keywords;
`ReadBody` in `CxxStmt.cs` is where a function body becomes known. Measure: `g++.dg/coroutines` (127 tests, none passes),
`g++.dg/contracts`, `std::generator`.

**B. The library beyond the common core**: `format`/`print`, `chrono`, `locale`, `regex`, `filesystem`, `random`, then
`ranges`/`views`, `mdspan`, `flat_map`, `pmr`, `<thread>` and friends, `move_only_function`. Files: `Front/Cxx/*.hpp` (`overlay`,
`traits`, `builtins`, `vector`, `string`), `CxxLibrary.cs`, new `.hpp` files next to them. Reference: `src/rt/prelude/*.hpp`,
and what the original answers in the compiler (`sema_library.cpp`, `sema_*`). Measure: programs as people write them,
against `g++-14` and `clang++`, into `tests/corpus/cxx/lib-*.cpp`; a program that names everything a header declares.

**Neither changes** (the core, where work goes on): `CxxOverload`, `CxxDeduce`, `CxxTemplates`, `CxxConvert`, `CxxLookup`,
`CxxNames`, `CxxClass`, `CxxDecl`, `CxxInit`, `CxxConst`, beyond a fix of a few lines with its own corpus program; a bigger
fault found there goes into the list below with a small program. Nor `src/`, nor the IR passes and back ends. A and B do
not meet: B leaves `coroutine.hpp` and `<generator>` to A.

### Open

- Coroutines, contracts, `import std`, modules.
- After an error in a C++ file nothing more is parsed: one error per run, and no warnings. `ParserRecover.cs` does it for C.
- `-g` for C++: positions only as far as C's code goes; not tested.
- Constant evaluation: reads of uninitialized objects, the active member of a union, constants that own memory at run time.
- Destructors of the main thread's thread-local objects run through `atexit`; their order among statics is approximate.
- A variadic virtual function of a second base; bit-fields wider than their type; VLAs of class type.
- `friend` operators declared `operator ->*`, specialized member functions defined after use as `template<> void S::f(T*)`,
  template template parameters that differ in arity, `A<bool(1)>`, partial specialization on `-N`, a throwing destructor of a
  returned object, an implicit `operator=` that overrides a virtual one.
- Targets other than x86-64 Linux (an error).
