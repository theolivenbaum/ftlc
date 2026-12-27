# Plugins of the C# port

In the original a plugin is a C++ file that a build fuses into the compiler (`docs/plugins.md`). NativeAOT cannot load
managed code either, so the port keeps that model: a plugin is a C# class, linked when the compiler is built. There is no
protocol, no process to start and nothing to load at run time.

```sh
dotnet publish src/Ftlc -c Release -r linux-x64 -p:Plugins=true -o out/aot-plugins
out/aot-plugins/ftlc --plugins          # csv, json, toml
```

Without `-p:Plugins=true` the compiler has no plugins, as the original's releases.

## What works

`__load("file")` is the whole initializer of a variable (global, static or automatic) in C:

```c
struct limits { int max_items; };
struct config { const char *name; int port; struct limits limits; };
static const struct config config = __load("example.toml");
struct product { const char *sku, *title; double price; int stock; };
static const struct product products[] = __load("example.csv");
static const auto money = __load("example.json");       // the type of the file's object
static const unsigned char logo[] = __load("logo.png"); // no plugin needed: bytes
```

- The file is looked for beside the including file, then in the include directories.
- Every value is checked against the type: missing and unknown keys, ranges, lengths. An error is at the place in the file.
- `__load_lax` accepts missing and unknown keys. A pattern (`"sub/*.json"`, `**`) loads one element per file.
- The files are dependencies for `-MD` and for the cache, and an object keeps them for the link.
- `__has_ftlc_plugin(json)` in `#if`; `--plugins` lists what is built in.

## Writing one

1. Add a class to `plugins/` that derives from `Ftlc.Plugins.Plugin` (`src/Ftlc.Core/Plugins/Plugin.cs`): `Name`, `Loaders`
   (extensions), and `Load`, which turns the bytes into a tree of `Node`. Report a mistake by throwing `PluginError` with the
   offset in the file.
2. If the format has no structure of its own, as CSV, override `Shape`: it sees the type and may rearrange the tree.
3. Add it to `Plugin.Use(...)` in `src/Ftlc/Program.cs`.

The compiler does the rest: it fits the tree to the type and writes the data. `plugins/Json.cs` is the shortest example.
A plugin must be a function of its input, or builds stop being reproducible.

## Not ported

- Tagged literals (`re`), providers (`__import`, `sql`), `__collect`, derives and emitters: in the original they exist in C++
  only, so they wait for the C++ front end. `--plugin-out` and `--plugin-trace` are accepted and have nothing to show.
- Warnings of plugins (`-Wplugin-<name>`): the three plugins have none.
