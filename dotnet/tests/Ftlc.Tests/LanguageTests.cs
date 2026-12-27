using System.Text;
using Ftlc.Fuzz;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>What GCC and Clang of the test machine cannot both judge: programs that check themselves and return 0.</summary>
public sealed class LanguageTests
{
    private static Task RunAsync(string text, params (string Name, byte[] Data)[] files) => RunAsync(text, null, files);

    private static async Task RunAsync(string text, string? output, params (string Name, byte[] Data)[] files)
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        string dir = Directory.CreateTempSubdirectory("ftlc-test-").FullName;
        try
        {
            foreach (var (name, data) in files) await File.WriteAllBytesAsync(Path.Combine(dir, name), data, stop);
            string exe = Path.Combine(dir, "a.out");
            for (int o = 0; o <= 2; o += 2)
            {
                await File.WriteAllBytesAsync(exe, Compiler.Compile([new Source(Path.Combine(dir, text.StartsWith("// C++", StringComparison.Ordinal) ? "p.cpp" : "p.c"), Encoding.UTF8.GetBytes(text))], new CompileOptions { Level = o }), stop);
                File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Outcome r = await Proc.RunAsync(exe, [], 30, stop);
                Assert.True(r.Ok, $"-O{o}: {r.Text}");
                if (output != null) Assert.Equal(output, r.Text);
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>GCC and Clang each reject some of these sums in static initializers.</summary>
    [Fact]
    public Task LabelSums() => RunAsync("""
        #include <stdio.h>
        typedef __UINTPTR_TYPE__ uptr;
        extern int e1, e2;
        int c1 = &e1 == &e1, c2 = &e1 != &e2;
        static long f(int k) {
          static const uptr one = ((char *)&&l1 - (char *)&&l1) - 1;
          static const uptr none = ((char *)&&l2 - (char *)&&l3) + ((char *)&&l3 - (char *)&&l2) + 5;
          static const long far = ((char *)&&l2 - (char *)&&l3) + ((char *)&&l1 - (char *)&&l2) + 7;
          static const int at[] = { (char *)&&l1 - (char *)&&l3 + 7, (int)(((char *)&&l2 - (char *)&&l1) - ((char *)&&l3 - (char *)&&l1) + 7) };
          static void *const to[] = { &&l1, &&l2, &&l3 };
          if (k < 3) goto *to[k];
          return 100 + (long)one + (long)none + (far == at[0]) + (far - 7 == (char *)&&l1 - (char *)&&l3) + (at[1] - 7 == (char *)&&l2 - (char *)&&l3);
        l1: return 1;
        l2: return 2;
        l3: return 3;
        }
        int e1, e2;
        int main(void) { printf("%ld %ld %ld %ld %d %d\n", f(0), f(1), f(2), f(3), c1, c2); }
        """, "1 2 3 107 1 1\n");

    [Fact]
    public Task Embed()
    {
        byte[] data = [.. Enumerable.Range(0, 300).Select(k => (byte)(k * 7))];
        return RunAsync("""
            static const unsigned char a[] = {
            #embed "data.bin"
            };
            struct { char n; unsigned char b[400]; short t[3]; } s = { 1, {
            #embed "data.bin" prefix(9,) suffix(,7)
            }, {
            #embed "data.bin" limit(1+2)
            } };
            static const short w[] = {
            #embed "data.bin"
            , 5 };
            int e[] = { 1,
            #embed "empty.bin" if_empty(42)
            };
            #if __has_embed("data.bin") != __STDC_EMBED_FOUND__ || __has_embed("no.bin") || __has_embed("empty.bin") != __STDC_EMBED_EMPTY__
            #error
            #endif
            #if __has_embed("data.bin" limit(0)) != 2 || __has_embed("data.bin" foo::x(1))
            #error
            #endif
            static int last(int n, ...) {
              __builtin_va_list ap; __builtin_va_start(ap, n);
              for (int k = 1; k < 300; k++) n = __builtin_va_arg(ap, int);
              __builtin_va_end(ap);
              return n;
            }
            int main(void) {
              if (sizeof a != 300 || sizeof w != 602 || e[1] != 42 || sizeof e != 8) return 1;
              for (int k = 0; k < 300; k++) if (a[k] != (unsigned char)(k * 7) || s.b[k + 1] != a[k] || w[k] != a[k]) return 2;
              if (s.b[0] != 9 || s.b[301] != 7 || s.b[302] || s.t[2] != 14 || w[300] != 5) return 3;
              return last(
            #embed "data.bin"
              ) != (unsigned char)(299 * 7);
            }
            """, ("data.bin", data), ("empty.bin", []));
    }

    [Fact]
    public Task EmbedInCxx()
    {
        byte[] data = [.. Enumerable.Range(0, 300).Select(k => (byte)(k * 7))];
        return RunAsync("""
            // C++
            #include <vector>
            extern const char a[];
            const char a[] = {
            #embed "data.bin"
            };
            static constexpr unsigned char b[] = {
            #embed "data.bin"
            };
            const int c[] = {
            #embed "data.bin"
            };
            const std::vector<unsigned char> v = {
            #embed "data.bin"
            };
            template <class T> int f() { static const unsigned char q[] = { 7, 8,
            #embed "data.bin"
            , 1 }; return q[3] == 7 && q[302] == 1 ? sizeof q : 0; }
            struct S { unsigned char d[300] = {
            #embed "data.bin"
            }; };
            template <class... T> int last(T... t) { return (0, ..., t); }
            static_assert(sizeof b == 300 && b[299] == (unsigned char)(299 * 7) && S().d[299] == b[299]);
            int main() {
              for (int k = 0; k < 300; k++) if ((unsigned char)a[k] != b[k] || c[k] != b[k] || v[k] != b[k] || b[k] != (unsigned char)(k * 7)) return 1;
              if (v.size() != 300 || f<int>() != 303 || f<char>() != 303) return 2;
              return last(
            #embed "data.bin"
              ) != b[299];
            }
            """, ("data.bin", data));
    }

    /// <summary>Constant objects of any type; GCC 14 does not have their members in constant expressions.</summary>
    [Fact]
    public Task Constexpr() => RunAsync("""
        #include <stdio.h>
        struct P { int x; short y[3]; double d; void* p; unsigned b : 3; };
        constexpr struct P p = {1, {2, 3, 4}, 2.5, nullptr, 5};
        constexpr int tab[] = {4, 5, 6}; constexpr char str[] = "hey"; constexpr float f = 1.5f; constexpr long double ld = 1.25L; constexpr __int128 big = (__int128)1 << 100;
        static_assert(p.y[1] == 3); static_assert(tab[2] == 6 && sizeof tab == 12); static_assert(str[1] == 'e'); static_assert(f * 2 == 3); static_assert(ld == 1.25L); static_assert((int)(big >> 98) == 4); static_assert(p.d == 2.5);
        int arr[p.x + tab[0]]; constexpr int* np = nullptr; constexpr _Bool bo = 7 > 3; enum { E = tab[1] };
        static const int* addr(const int* q) { return q + 1; }
        int main(void) {
          constexpr int k = 3; constexpr struct P q = {.x = 9, .d = 0.5}; static constexpr unsigned char u = 255; constexpr int loc[2] = {7, 8};
          int z[k]; const int* a = &k; static int st[loc[1]]; switch (3) { case k: puts("k"); break; case q.x: puts("q"); }
          printf("%zu %zu %zu %d %d %d %g\n", sizeof arr, sizeof z, sizeof st, *a, *addr(tab), E, q.d); printf("%d %d\n", np == nullptr, _Generic(&k, const int*: 1, int*: 2));
          for (int i = 0; i < 2; i++) printf("%d ", loc[i]); for (int i = 0; i < 3; i++) printf("%d %d ", tab[i], p.y[i]); printf("%d %d\n", u, p.b);
          printf("%d\n", (constexpr int){5}); static_assert(sizeof(int[u]) == 1020); auto t = k; t++; printf("%d %Lg %d\n", t, ld, bo);
        }
        """, """
        k
        20 12 32 3 5 5 0.5
        1 1
        7 8 4 2 5 3 6 4 255 5
        5
        4 1.25 1

        """);

    [Fact]
    public Task Queries() => RunAsync("""
        #if __has_c_attribute(nodiscard) < 202003 || !__has_c_attribute(gnu::packed) || __has_c_attribute(foo) || !__has_c_attribute(__maybe_unused__)
        #error
        #endif
        #if !__has_attribute(__packed__) || __has_attribute(bar) || __has_include_next("nope.h") || !__has_include(<stdio.h>) || !__has_feature(c_atomic)
        #error
        #endif
        #if !__has_builtin(__builtin_cpu_supports) || __has_builtin(__builtin_nothing_at_all_d64)
        #error
        #endif
        int main(void) { return !__builtin_cpu_supports("sse2") || sizeof __BASE_FILE__ != sizeof __FILE__; }
        """);
}
