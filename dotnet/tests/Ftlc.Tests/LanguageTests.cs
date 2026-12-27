using System.Text;
using Ftlc.Fuzz;
using Ftlc.Support;
using Xunit;

namespace Ftlc.Tests;

/// <summary>What GCC and Clang of the test machine cannot both judge: programs that check themselves and return 0.</summary>
public sealed class LanguageTests
{
    private static async Task RunAsync(string text, params (string Name, byte[] Data)[] files)
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        string dir = Directory.CreateTempSubdirectory("ftlc-test-").FullName;
        try
        {
            foreach (var (name, data) in files) await File.WriteAllBytesAsync(Path.Combine(dir, name), data, stop);
            string exe = Path.Combine(dir, "a.out");
            for (int o = 0; o <= 2; o += 2)
            {
                await File.WriteAllBytesAsync(exe, Compiler.Compile([new Source(Path.Combine(dir, "p.c"), Encoding.UTF8.GetBytes(text))], new CompileOptions { Level = o }), stop);
                File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Outcome r = await Proc.RunAsync(exe, [], 30, stop);
                Assert.True(r.Ok, $"-O{o}: {r.Text}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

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
