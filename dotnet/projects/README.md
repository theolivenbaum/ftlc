# Real programs as tests

`run.py` fetches open source projects, builds each with several compilers, runs the project's own tests, compares what they
print, and measures speed. Nothing of those projects is in this repository: `sources.tsv` says where each release is and what
its SHA-256 must be, `recipes/NAME.sh` how it is built, checked and measured. Everything goes to `work/`, which git ignores.

```sh
cd dotnet
dotnet publish src/Ftlc -c Release -r linux-x64 -o out/aot     # the compiler under test
projects/run.py list                                           # the projects
projects/run.py run lua zlib                                   # two of them, port against GCC and Clang
projects/run.py run --ref PATH/TO/ORIGINAL --runs 5            # all, with the original too, each time the best of 5
projects/run.py run re2 --compilers port,gcc --levels 0,3 --runs 0    # no measurements
projects/run.py fetch                                          # only download and unpack
projects/run.py report                                         # the report of the last run again
```

It needs Linux on x86-64, Python 3.10, `gcc`, `g++`, `make`, `m4` and, unless left out with `--compilers`, `clang`. The last
results are in [RESULTS.md](RESULTS.md).

**Output**, in `work/` or where `--out` says: `results.json` (everything) and `results.md` (the tables). For each build
`work/build/NAME/COMPILER-LEVEL/` has the program, and next to it its `.build.log`, `.check.out` and `.check.log`. The exit code
is 1 when the port fails to build a project or its output is not the expected one.

**What counts as right.** A check prints what does not depend on time or addresses. GCC and Clang have to print the same: that is
the expected output, and a compiler that prints something else has failed. Where they differ ("trusted compilers disagree")
nothing is concluded. Tests that fail with GCC too are part of the expected output.

**Measurements.** Each `time_of` in a recipe is run `--runs` times with every compiler in turn, and the shortest time counts.
Leave the machine alone meanwhile.

## A new project

1. A line in `sources.tsv`: name, version, URL, SHA-256, file name; separated by tabs. Use a URL that stays: a release at the
   project's own site, or `https://snapshot.debian.org/file/SHA1`.
2. `recipes/NAME.sh`, from this:

```sh
# what it is; what of it is run          <- the description in the list
# language: c++                          <- or nothing for C
# needs: NAME googletest                 <- other archives, if any
S=$SRC/NAME                              # the sources: read them, write nothing there
build() { objects CC "-I$S" $S/*.c; link CC main; }
check() { ./main --self-test; }          # text that is the same each time; not 0 is a failure
bench() { time_of parse './main $DATA/json'; }
```

`common.sh` has the functions: `objects CC|CXX FLAGS FILES...` compiles into `o/` with `$JOBS` at a time, `link` joins them,
`gtest` builds GoogleTest. `$CC`, `$CXX` and `$OPT` are the compiler and its level, `$DATA` has generated inputs (`data.py`: the
same bytes on every machine). A recipe that leaves out a test says why.
