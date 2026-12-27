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

See the end of this file for the measured numbers and what is open.

### Open

- Coroutines, contracts, `import std`, modules.
- `__ftl_tls_atexit` (destructors of thread-local objects).
