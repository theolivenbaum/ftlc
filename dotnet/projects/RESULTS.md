# Open source programs compiled by FTLC

2027-01-01, x86_64, 4 processors. Written by `dotnet/projects/run.py`.

## Correctness

`ok`: it builds, its own checks pass, and it prints what the trusted compilers' builds print.

| | port-O2 | original-O2 | gcc-O2 | clang-O2 |
| --- | --- | --- | --- | --- |
| bearssl | ok | ok | ok | ok |
| box2d | ok | ok | ok | ok |
| brotli | ok | ok | ok | ok |
| bzip2 | ok | ok | ok | ok |
| cadical | ok | ok | ok | ok |
| catch2 | ok | does not build | ok | ok |
| cjson | ok | ok | ok | ok |
| cppcheck | ok | does not build | ok | ok |
| double-conversion | ok | ok | ok | ok |
| duktape | ok | ok | ok | ok |
| eigen | ok | ok | ok | ok |
| expat | ok | ok | ok | ok |
| fmt | ok | does not build | ok | ok |
| gmp | ok | does not build | ok | ok |
| googletest | ok | does not build | ok | ok |
| jpeg | ok | ok | ok | ok |
| json | ok | does not build | ok | ok |
| leveldb | ok | does not build | ok | ok |
| libpng | ok | ok | ok | ok |
| libsodium | ok | ok | ok | ok |
| lua | ok | ok | ok | ok |
| lz4 | ok | ok | ok | ok |
| mbedtls | ok | ok | ok | ok |
| monocypher | ok | ok | ok | ok |
| mpfr | ok | does not build | ok | ok |
| mujs | ok | ok | ok | ok |
| pcre2 | ok | ok | ok | ok |
| pugixml | ok | does not build | ok | ok |
| quickjs | ok | ok | ok | ok |
| re2 | ok | ok | ok | ok |
| simdjson | ok | does not build | ok | ok |
| snappy | ok | ok | ok | ok |
| sqlite | ok | ok | ok | ok |
| tcc | ok | ok | ok | ok |
| tcl | ok | does not build | ok | ok |
| tinyxml2 | ok | ok | ok | ok |
| xz | ok | ok | ok | ok |
| yaml-cpp | ok | does not build | ok | ok |
| zlib | ok | ok | ok | ok |
| zstd | ok | ok | ok | ok |

## Speed of the programs

Processor time of the fastest of 5 runs; in parentheses against `gcc-O2`.

| | port-O2 | original-O2 | gcc-O2 | clang-O2 |
| --- | --- | --- | --- | --- |
| bearssl: ciphers | 7.42 s (0.99) | 7.24 s (0.96) | 7.50 s (1.00) | 7.28 s (0.97) |
| bearssl: public-keys | 5.06 s (0.95) | 4.94 s (0.92) | 5.35 s (1.00) | 5.15 s (0.96) |
| box2d: pile | 0.36 s (1.00) | 0.35 s (0.98) | 0.36 s (1.00) | 0.39 s (1.07) |
| brotli: decompress | 0.08 s (1.05) | 0.07 s (0.95) | 0.08 s (1.00) | 0.07 s (0.92) |
| brotli: quality11 | 0.50 s (1.05) | 0.53 s (1.10) | 0.48 s (1.00) | 0.50 s (1.03) |
| brotli: quality5 | 0.17 s (1.07) | 0.16 s (0.98) | 0.16 s (1.00) | 0.16 s (0.97) |
| bzip2: compress | 0.58 s (0.99) | 0.57 s (0.99) | 0.58 s (1.00) | 0.60 s (1.04) |
| bzip2: decompress | 0.53 s (1.00) | 0.50 s (0.96) | 0.53 s (1.00) | 0.52 s (0.98) |
| cadical: factors | 0.09 s (1.02) | 0.09 s (0.95) | 0.09 s (1.00) | 0.09 s (1.01) |
| cadical: random | 1.14 s (1.19) | 0.98 s (1.03) | 0.95 s (1.00) | 0.99 s (1.04) |
| catch2: tests | 0.03 s (0.46) | - | 0.06 s (1.00) | 0.05 s (0.97) |
| cjson: read-write | 0.45 s (0.49) | 0.42 s (0.47) | 0.91 s (1.00) | 0.92 s (1.01) |
| cppcheck: analyze | 0.83 s (1.11) | - | 0.75 s (1.00) | 0.71 s (0.95) |
| double-conversion: shortest | 1.20 s (0.95) | 0.88 s (0.69) | 1.27 s (1.00) | 1.19 s (0.94) |
| duktape: calls | 0.15 s (1.08) | 0.16 s (1.18) | 0.14 s (1.00) | 0.12 s (0.87) |
| duktape: strings | 0.36 s (1.16) | 0.30 s (0.98) | 0.31 s (1.00) | 0.37 s (1.20) |
| eigen: solvers | 0.22 s (1.35) | 0.15 s (0.92) | 0.17 s (1.00) | 0.13 s (0.77) |
| expat: parse | 0.52 s (1.06) | 0.46 s (0.95) | 0.49 s (1.00) | 0.43 s (0.87) |
| fmt: format | 0.36 s (1.19) | - | 0.30 s (1.00) | 0.30 s (1.00) |
| gmp: decimal | 0.21 s (1.20) | - | 0.18 s (1.00) | 0.16 s (0.90) |
| gmp: power | 0.06 s (1.18) | - | 0.05 s (1.00) | 0.05 s (0.89) |
| jpeg: decode | 0.09 s (0.87) | 0.09 s (0.90) | 0.10 s (1.00) | 0.10 s (1.01) |
| jpeg: encode | 0.15 s (0.99) | 0.14 s (0.96) | 0.15 s (1.00) | 0.15 s (0.99) |
| json: read-write | 0.52 s (0.62) | - | 0.83 s (1.00) | 0.89 s (1.07) |
| leveldb: fill-read | 1.18 s (1.01) | - | 1.16 s (1.00) | 1.22 s (1.05) |
| libpng: gamma | 0.53 s (1.04) | 0.50 s (0.99) | 0.51 s (1.00) | 0.46 s (0.91) |
| libpng: transform | 1.08 s (1.13) | 0.82 s (0.86) | 0.95 s (1.00) | 0.77 s (0.81) |
| libsodium: curves | 1.33 s (1.09) | 1.46 s (1.20) | 1.22 s (1.00) | 1.23 s (1.00) |
| libsodium: hash | 0.17 s (0.99) | 0.18 s (1.07) | 0.17 s (1.00) | 0.17 s (1.03) |
| lua: calls | 0.33 s (1.21) | 0.27 s (1.00) | 0.27 s (1.00) | 0.27 s (1.01) |
| lua: matrix | 0.11 s (1.10) | 0.11 s (1.06) | 0.10 s (1.00) | 0.10 s (0.95) |
| lua: mixed | 0.17 s (0.95) | 0.14 s (0.77) | 0.18 s (1.00) | 0.16 s (0.91) |
| lua: trees | 0.07 s (0.71) | 0.06 s (0.65) | 0.10 s (1.00) | 0.09 s (0.98) |
| lz4: decompress | 0.12 s (0.80) | 0.10 s (0.73) | 0.14 s (1.00) | 0.12 s (0.84) |
| lz4: fast | 0.20 s (1.00) | 0.17 s (0.86) | 0.20 s (1.00) | 0.19 s (0.96) |
| lz4: high | 0.68 s (1.14) | 0.61 s (1.02) | 0.60 s (1.00) | 0.62 s (1.03) |
| mbedtls: selftest | 0.27 s (0.92) | 0.20 s (0.68) | 0.29 s (1.00) | 0.19 s (0.64) |
| monocypher: tests | 0.69 s (0.99) | 0.65 s (0.94) | 0.69 s (1.00) | 0.70 s (1.01) |
| mpfr: functions | 89.16 s (1.12) | - | 79.28 s (1.00) | 70.55 s (0.89) |
| mujs: calls | 0.08 s (0.81) | 0.07 s (0.72) | 0.10 s (1.00) | 0.10 s (1.00) |
| pcre2: grep | 0.53 s (1.19) | 0.49 s (1.10) | 0.45 s (1.00) | 0.44 s (0.99) |
| pcre2: tests | 0.27 s (0.99) | 0.25 s (0.93) | 0.27 s (1.00) | 0.26 s (0.98) |
| pugixml: tests | 0.50 s (0.96) | - | 0.52 s (1.00) | 0.51 s (0.98) |
| quickjs: bigint | 0.02 s (0.81) | 0.02 s (0.76) | 0.03 s (1.00) | 0.03 s (0.99) |
| quickjs: calls | 0.08 s (1.30) | 0.07 s (1.18) | 0.06 s (1.00) | 0.07 s (1.08) |
| quickjs: objects | 0.62 s (1.08) | 0.55 s (0.97) | 0.57 s (1.00) | 0.58 s (1.01) |
| re2: search | 0.10 s (1.19) | 0.07 s (0.91) | 0.08 s (1.00) | 0.08 s (0.97) |
| simdjson: parse | 0.98 s (1.17) | - | 0.84 s (1.00) | 0.86 s (1.03) |
| snappy: round-trip | 1.26 s (1.03) | 1.19 s (0.97) | 1.23 s (1.00) | 1.00 s (0.82) |
| sqlite: main | 1.00 s (1.10) | 0.95 s (1.04) | 0.92 s (1.00) | 0.97 s (1.06) |
| sqlite: rtree | 4.16 s (1.05) | 4.41 s (1.12) | 3.95 s (1.00) | 4.24 s (1.08) |
| tcc: itself | 1.01 s (1.01) | 0.96 s (0.96) | 1.00 s (1.00) | 0.97 s (0.97) |
| tcl: procs | 0.32 s (1.07) | - | 0.30 s (1.00) | 0.32 s (1.07) |
| tinyxml2: read-write | 0.86 s (0.81) | 0.79 s (0.75) | 1.06 s (1.00) | 1.14 s (1.08) |
| xz: compress | 0.77 s (0.79) | 0.77 s (0.79) | 0.97 s (1.00) | 0.87 s (0.90) |
| xz: decompress | 0.22 s (1.02) | 0.22 s (0.99) | 0.22 s (1.00) | 0.22 s (0.98) |
| yaml-cpp: tests | 0.59 s (0.86) | - | 0.68 s (1.00) | 0.64 s (0.94) |
| zlib: compress | 0.38 s (0.98) | 0.39 s (0.99) | 0.39 s (1.00) | 0.38 s (0.97) |
| zlib: decompress | 0.20 s (0.94) | 0.20 s (0.94) | 0.21 s (1.00) | 0.19 s (0.90) |
| zstd: decompress | 0.12 s (1.15) | 0.10 s (0.98) | 0.10 s (1.00) | 0.10 s (0.96) |
| zstd: level15 | 0.23 s (0.96) | 0.19 s (0.81) | 0.23 s (1.00) | 0.22 s (0.93) |
| zstd: level3 | 0.06 s (1.16) | 0.05 s (0.94) | 0.05 s (1.00) | 0.05 s (0.99) |
| **geometric mean** | **0.99** (62) | **0.92** (50) | **1.00** (62) | **0.97** (62) |
| **mean of those that all have** | **1.00** (50) | **0.92** (50) | **1.00** (50) | **0.96** (50) |

## Building them

Processor time, and the size of the main program.

| | port-O2 | original-O2 | gcc-O2 | clang-O2 |
| --- | --- | --- | --- | --- |
| bearssl | 17.9 s, 649 KB | 4.9 s, 696 KB | 13.4 s, 658 KB | 14.8 s, 709 KB |
| box2d | 2.4 s, 144 KB | 0.9 s, 148 KB | 7.2 s, 245 KB | 6.6 s, 232 KB |
| brotli | 3.2 s, 1260 KB | 0.9 s, 969 KB | 10.6 s, 873 KB | 8.2 s, 892 KB |
| bzip2 | 0.4 s, 160 KB | 0.2 s, 142 KB | 1.8 s, 104 KB | 1.6 s, 116 KB |
| cadical | 10.1 s, 864 KB | 2.2 s, 638 KB | 47.6 s, 870 KB | 47.0 s, 886 KB |
| catch2 | 20.1 s, 5775 KB | - | 80.4 s, 4339 KB | 75.5 s, 3724 KB |
| cjson | 2.2 s, 90 KB | 1.0 s, 70 KB | 11.8 s, 37 KB | 9.7 s, 41 KB |
| cppcheck | 137.9 s, 7971 KB | - | 371.5 s, 6113 KB | 286.6 s, 5543 KB |
| double-conversion | 11.0 s, 14003 KB | 1.5 s, 13499 KB | 8.5 s, 20488 KB | 8.9 s, 20508 KB |
| duktape | 1.1 s, 662 KB | 0.7 s, 651 KB | 7.0 s, 508 KB | 7.5 s, 555 KB |
| eigen | 8.9 s, 1015 KB | 2.2 s, 730 KB | 20.2 s, 564 KB | 16.4 s, 695 KB |
| expat | 1.8 s, 322 KB | 0.9 s, 315 KB | 4.8 s, 222 KB | 3.8 s, 229 KB |
| fmt | 62.0 s, 207 KB | - | 122.8 s, 141 KB | 116.3 s, 155 KB |
| gmp | 36.0 s, 452 KB | - | 43.4 s, 335 KB | 48.5 s, 359 KB |
| googletest | 79.1 s | - | 205.3 s | 185.0 s |
| jpeg | 4.3 s, 246 KB | 2.8 s, 244 KB | 8.4 s, 289 KB | 8.9 s, 312 KB |
| json | 66.5 s, 392 KB | - | 198.6 s, 243 KB | 167.5 s, 320 KB |
| leveldb | 48.6 s, 486 KB | - | 55.2 s, 1097 KB | 51.5 s, 937 KB |
| libpng | 3.2 s, 316 KB | 1.3 s, 268 KB | 7.6 s, 330 KB | 6.9 s, 337 KB |
| libsodium | 14.0 s | 10.4 s | 21.2 s | 23.9 s |
| lua | 1.5 s, 545 KB | 0.7 s, 478 KB | 4.3 s, 299 KB | 3.7 s, 306 KB |
| lz4 | 1.4 s, 292 KB | 0.8 s, 262 KB | 6.3 s, 263 KB | 4.4 s, 280 KB |
| mbedtls | 6.3 s, 383 KB | 2.9 s, 447 KB | 12.6 s, 984 KB | 10.8 s, 951 KB |
| monocypher | 0.5 s, 2005 KB | 0.1 s, 1578 KB | 1.3 s, 1906 KB | 1.3 s, 1866 KB |
| mpfr | 68.8 s, 738 KB | - | 70.9 s, 560 KB | 79.3 s, 554 KB |
| mujs | 0.7 s, 523 KB | 0.4 s, 521 KB | 3.8 s, 353 KB | 3.6 s, 404 KB |
| pcre2 | 7.5 s, 790 KB | 4.6 s, 651 KB | 13.8 s, 571 KB | 12.3 s, 558 KB |
| pugixml | 5.4 s, 4500 KB | - | 22.1 s, 3507 KB | 16.8 s, 2932 KB |
| quickjs | 4.7 s, 1564 KB | 2.5 s, 1359 KB | 15.0 s, 1110 KB | 12.7 s, 1140 KB |
| re2 | 21.5 s, 452 KB | 6.9 s, 322 KB | 27.7 s, 529 KB | 26.1 s, 445 KB |
| simdjson | 0.7 s, 131 KB | - | 3.8 s, 164 KB | 2.9 s, 169 KB |
| snappy | 0.3 s, 71 KB | 0.1 s, 42 KB | 1.4 s, 68 KB | 1.4 s, 63 KB |
| sqlite | 12.5 s, 2177 KB | 6.4 s, 2409 KB | 29.3 s, 1751 KB | 27.2 s, 1932 KB |
| tcc | 0.8 s, 427 KB | 0.4 s, 410 KB | 3.8 s, 276 KB | 4.3 s, 358 KB |
| tcl | 17.7 s, 2488 KB | - | 36.1 s, 1853 KB | 32.8 s, 1730 KB |
| tinyxml2 | 0.6 s, 219 KB | 0.2 s, 184 KB | 2.6 s, 180 KB | 2.0 s, 193 KB |
| xz | 11.4 s, 389 KB | 8.3 s, 353 KB | 15.7 s, 270 KB | 17.7 s, 266 KB |
| yaml-cpp | 23.2 s, 11438 KB | - | 88.4 s, 7467 KB | 87.9 s, 7644 KB |
| zlib | 0.7 s, 97 KB | 0.3 s, 91 KB | 1.7 s, 107 KB | 1.6 s, 111 KB |
| zstd | 13.2 s, 1152 KB | 2.3 s, 969 KB | 17.9 s, 904 KB | 13.6 s, 868 KB |

## What failed

- catch2, original-O2: `catch2/src/catch2/internal/catch_unique_ptr.hpp:40:31: error: use of undeclared identifier 'unique_ptr' | 1 error; ftlc --fix fixes 1 | error: catch2/src/catch2/reporters/catch_reporter_multi.cpp`
- cppcheck, original-O2: `cppcheck/cli/signalhandler.cpp:63:22: error: expression is not an integer constant |     note: 1 follow-on error suppressed | 1 error`
- fmt, original-O2: `fmt/include/fmt/base.h:703:1: error: redefinition of 'basic_specs' | fmt/include/fmt/format.h:683:14: error: call to 'to_unsigned' is ambiguous | fmt/include/fmt/format.h:1709:41: error: call to 'to_unsigned' is ambiguous`
- gmp, original-O2: `gmp/mpz/inp_str.c:63:10: error: use of undeclared identifier '__gmpz_inp_str_nowhite' | 1 error`
- googletest, original-O2: `googletest/googletest/include/gtest/gtest-matchers.h:700:16: error: no matching member function for call to 'operator()(const int, const testing::gmock_matchers_test::{anonymous}::adl_test::MMatcher)' |      note: candidate 'template <class A, class B> operator()(A&&, B&&)': substituting the deduced types into its signature failed | 1 error`
- json, original-O2: ` 373 │             CHECK_THROWS_WITH_AS(j << ss, "[json.exception.parse_error.101] parse error at line 1, column 29: syntax error while parsing array - unexpected end of input; expected ']'", json::parse_error&); | json/single_include/nlohmann/json.hpp:5329:9: error: no matching constructor for call to 'std::filesystem::path(__ftl_ustring_view<char8_t`
- leveldb, original-O2: `leveldb/util/env_posix.cc:840:53: error: no member named 'memory_order_relaxed' in 'std::memory_order' | leveldb/util/env_posix.cc:857:54: error: no member named 'memory_order_relaxed' in 'std::memory_order' |  857 │     assert(!env_initialized_.load(std::memory_order::memory_order_relaxed));`
- mpfr, original-O2: `gmp/mpz/inp_str.c:63:10: error: use of undeclared identifier '__gmpz_inp_str_nowhite' | 1 error`
- pugixml, original-O2: `pugixml/tests/test.hpp:55:1: error: redefinition of 'xpath_node_set_tester' | pugixml/tests/test.hpp:173:20: error: functions that differ only in their return type cannot be overloaded ('pugi::xml_encoding' and 'pugih::xml_encoding') |     note: 1 follow-on error suppressed`
- simdjson, original-O2: `simdjson/singleheader/simdjson.h:12246:5: error: call to 'append' is ambiguous | 1 error`
- tcl, original-O2: `      help: order the members commentStart, commandStart, tokenPtr, string, end, interp, term, staticTokens, commentSize, commandSize, numWords, numTokens, tokensAvailable, errorType, incomplete (no fix-it: its member declarations are not on consecutive lines) |       help: order the members commentStart, commandStart, tokenPtr, string, end, interp, term, staticTokens, commentSize, commandSize, nu`
- yaml-cpp, original-O2: `yaml-cpp/test/specexamples.h:788:12: error: multiple definition of 'ex8_10' | 1 error`
