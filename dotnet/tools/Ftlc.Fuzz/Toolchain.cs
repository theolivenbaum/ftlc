using System.Diagnostics;
using System.Text;
using Ftlc.Support;

namespace Ftlc.Fuzz;

public sealed record Outcome(bool Ok, string Text)
{
    public static Outcome Fail(string why) => new(false, why);
}

/// <summary>One way to turn a C file into a program.</summary>
public abstract record Tool(string Name)
{
    public abstract Task<Outcome> BuildAsync(string source, string exe, CancellationToken ct);
}

public sealed record External(string Name, string Path, string[] Flags) : Tool(Name)
{
    public override async Task<Outcome> BuildAsync(string source, string exe, CancellationToken ct)
    {
        Outcome o = await Proc.RunAsync(Path, [.. Flags, source, "-o", exe, .. (string[])(Path.Contains("cc") || Path.Contains("clang") || Path.Contains("g++") ? ["-lm"] : [])], 60, ct);
        return o.Ok ? o : Outcome.Fail("compile: " + o.Text);
    }
}

/// <summary>The port, in this process: warm, so a program takes milliseconds.</summary>
public sealed record Port(int Level) : Tool($"port-O{Level}")
{
    public override async Task<Outcome> BuildAsync(string source, string exe, CancellationToken ct)
    {
        byte[] text = await File.ReadAllBytesAsync(source, ct);
        byte[] image;
        try
        {
            image = await Task.Run(() => Compiler.Compile([new Source(source, text)], new CompileOptions { Level = Level, Threads = 1, Symbols = true }), ct).WaitAsync(TimeSpan.FromSeconds(60), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Outcome.Fail("compile: " + (e is CompileError ? e.Message : e.ToString()));
        }
        await File.WriteAllBytesAsync(exe, image, ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new Outcome(true, "");
    }
}

public static class Proc
{
    public static async Task<Outcome> RunAsync(string path, IEnumerable<string> args, int seconds, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using Process p = Process.Start(new ProcessStartInfo(path, args)
                {
                    RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.Latin1,
                })!;
                p.StandardInput.Close();
                Task<string> o = p.StandardOutput.ReadToEndAsync(limit.Token), e = p.StandardError.ReadToEndAsync(limit.Token);
                try { await p.WaitForExitAsync(limit.Token); await Task.WhenAll(o, e); }
                catch (OperationCanceledException)
                {
                    try { p.Kill(true); } catch (InvalidOperationException) { }
                    ct.ThrowIfCancellationRequested();
                    return Outcome.Fail("timeout");
                }
                return p.ExitCode == 0 ? new Outcome(true, await o) : Outcome.Fail($"exit {p.ExitCode}\n{await e}{await o}");
            }
            // Another thread forked while this file was still open for writing.
            catch (System.ComponentModel.Win32Exception x) when (x.NativeErrorCode == 26 && attempt < 20) { await Task.Delay(10, ct); }
        }
    }
}
