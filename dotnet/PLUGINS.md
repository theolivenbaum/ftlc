# Plugins of the C# port

In the original a plugin is a C++ file that a build fuses into the compiler (`docs/plugins.md`). NativeAOT cannot load
managed code either, so the port keeps that model: a plugin is a C# class, linked when the compiler is built. There is no
protocol, no process to start and nothing to load at run time.

```sh
dotnet publish src/Ftlc -c Release -r linux-x64 -p:Plugins=true -o out/aot-plugins
out/aot-plugins/ftlc --plugins          # csv, json, re, sql, toml
```

Without `-p:Plugins=true` the compiler has no plugins, as the original's releases.

## What works

What `docs/plugins.md` describes: all five plugins (json, csv, toml, sql, re), and the hooks they use.

**`__load("file")`** is the whole initializer of a variable: global, static or automatic, in C and C++; in C++ also `constexpr`, of a
member or in a template.

```cpp
struct limits { int max_items; };
struct config { std::string_view name; int port; limits limits; };      // in C: const char *name
constexpr config c = __load("example.toml");
struct product { std::string_view sku, title; double price; std::optional<int> stock; };
constexpr product products[] = __load("example.csv");
constexpr auto money = __load("example.json");          // the type of the file's object
constexpr unsigned char logo[] = __load("logo.png");    // no plugin needed: bytes
```

- The file is looked for beside the including file, then in the include directories.
- Every value is checked against the type: missing and unknown keys, ranges, lengths. An error is at the place in the file.
- In C++ also `std::string_view`, `std::array`, `std::span`, `std::optional`; an enumeration takes its enumerators' names; a
  missing key leaves a field its default. A type that allocates, or that is no aggregate, is an error.
- `__load_lax` accepts missing and unknown keys. A pattern (`"sub/*.json"`, `**`) loads one element per file.
- The files are dependencies for `-MD` and for the cache, and an object keeps them for the link.
- `__has_ftlc_plugin(json)` in `#if`; `--plugins` lists what is built in.

In C++ only:

- **Literals**: ``re`[a-z]+` ``; without a tag, ``` `x is ${x}` ``` is a template string of the language.
- **`__import("schema.sql")`** declares what the plugin makes of a file; `__import_type("schema.sql")` is the one type of it.
- **`__collect(plugin::attribute)`** is a `std::span` of constants with an entry for each declaration of the program that is marked
  `[[plugin::attribute(...)]]`, in all its source files. No plugin of the repository has one; `tests/Ftlc.Tests/TestPlugin.cs` does.
- `--plugin-trace` prints what the plugins write, `-Wno-plugin-<name>` turns the warnings of one off, `--emit-vscode=<dir>` writes the
  highlighting.

## Writing one

1. Add a class to `plugins/` that derives from `Ftlc.Plugins.Plugin` (`src/Ftlc.Core/Plugins/Plugin.cs`) and override `Name` and:

   | For | Say | Write |
   | --- | --- | --- |
   | `__load` | `Loaders` (extensions) | `Load`: the bytes as a tree of `Node`; `Shape` and `Typed` if the format has no structure of its own, as CSV |
   | literals | `Literals` (tags), `Holes` | `Literal`: the expression, into a `Code` |
   | `__import` | `Providers` (extensions) | `Provide`: declarations, into a `Code` |
   | `__collect` | `Collects` (attributes, and the type of an entry) | `Collect`: the entries, from a `ProgramView` |

   `Support` is C++ in front of each file that uses the plugin, `SupportHeaders` the headers it needs, `Grammar` and `Language` are for
   VS Code.
2. Report a mistake by throwing `PluginError` with the offset in the file or literal. `Code.Add(text, at)` takes such an offset, too: an
   error in the C++ that the plugin wrote is then shown there.
3. Add it to `Plugin.Use(...)` in `src/Ftlc/Program.cs`.

`plugins/Json.cs` is the shortest example of a loader, `Sql.cs` of a provider, `Re.cs` of literals.
A plugin must be a function of its input, or builds stop being reproducible.

## How it works

- A literal is one token until the parser needs it (`LexerBackticks.cs`, `PreprocessorLiterals.cs`), then the plugin's tokens
  take its place. So do an import's (`PreprocessorImports.cs`).
- `__load` writes bytes in C (`ParserLoad.cs`) and an initializer in C++ (`Cxx/CxxLoad.cs`), which is parsed in its place.
- `__collect` reads an `extern` span; the table is compiled after all source files were read (`Cxx/CxxCollect.cs`), when linking.

## Not ported

- The hooks derive, check, emit (`--plugin-out` is accepted and has nothing to write) and explain, and call sites in a collector's
  view: `src/plugin/plugin.h` has them, `docs/plugins.md` does not, and no plugin in the repository uses them.
- In the output of `-E` a literal is already the code that it stands for (the original prints both, which does not compile).
