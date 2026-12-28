using Ftlc.Support;

namespace Ftlc.Cli;

/// <summary>The commands of ftlc, and its exit codes: 0 done, 1 errors in the program, 2 a wrong command line, 4 a bug in ftlc.</summary>
public static class Main
{
    /// <summary>Whether text for the terminal gets colors.</summary>
    public static bool UseColor(ColorMode mode, bool json)
    {
        if (json || mode == ColorMode.Never) return false;
        if (mode == ColorMode.Always) return true;
        if (Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 }) return false;
        if (Environment.GetEnvironmentVariable("FORCE_COLOR") is { Length: > 0 } f && f != "0") return true;
        return !Console.IsErrorRedirected && Environment.GetEnvironmentVariable("TERM") != "dumb";
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        bool json = args.Contains("--diagnostics-format=json"), color = UseColor(ColorMode.Auto, json);
        try
        {
            if (args is ["help", ..]) { Console.Out.Write(Help.Text(args.Length > 1 ? args[1] : null, color)); return 0; }
            if (args is ["upgrade", ..]) throw new UsageError("'ftlc upgrade' installs releases of the original FTLC: the C# port does not have it", 1);
            if (args is ["run", ..]) return await RunCommand.RunAsync(ResponseFiles.Expand(args, CommandLine.TakesValue)[1..], false, ct);
            if (DiffOpt(args)) return await RunCommand.RunAsync([.. args], true, ct);
            CommandLine o = CommandLine.Parse(args);
            color = UseColor(o.Color, o.Diagnostics.Json);
            return await CompileAsync(o, args, color, ct);
        }
        catch (UsageError e)
        {
            await Console.Error.WriteAsync(Driver.Format(json, color, true, e.Message));
            if (e.WithUsage && !json) await Console.Error.WriteAsync("\nUsage: ftlc [options] <file.c|file.o>...   (see ftlc --help)\n");
            return e.Exit;
        }
        catch (CompileError e)
        {
            await Console.Error.WriteAsync(Driver.Format(json, color, true, e.Diagnostic.Message));
            return 1;
        }
        catch (OperationCanceledException) { return 130; }
        catch (Exception e)
        {
            while (e is AggregateException && e.InnerException is { } inner) e = inner;
            await Console.Error.WriteLineAsync($"ftlc: internal compiler error ({e.GetType().Name}: {e.Message})\n{e.StackTrace}\nThis is a bug in FTLC's C# port.");
            return 4;
        }
    }

    private static bool DiffOpt(string[] args)
    {
        for (int k = 0; k < args.Length && args[k].StartsWith('-'); k++)
        {
            if (args[k] == "--diff-opt") return true;
            if (CommandLine.TakesValue(args[k])) k++;
        }
        return false;
    }

    /// <summary>One command line that compiles, or answers a question.</summary>
    public static async Task<int> CompileAsync(CommandLine o, IReadOnlyList<string> args, bool color, CancellationToken ct)
    {
        if (o.Target != null) Ftlc.Target.Select(o.Target);
        if (o.CharGiven) Ftlc.Target.SelectChar(!o.UnsignedChar);
        if (o.Answer != null) { Console.Out.Write(o.Answer(color && !Console.IsOutputRedirected)); return 0; }
        if (o.CacheCommand != null) return BuildCache.Command(o);
        if (o.VsCode != null) { await VsCode.EmitAsync(o.VsCode, ct); return 0; }
        if (o.Verbose) await Console.Error.WriteAsync(Help.Version());
        if (o.PgoTrain.Length > 0)
        {
            if (o is { CompileOnly: false, Preprocess: false, SyntaxOnly: false, Assembly: false }) return await TrainCommand.RunAsync(o, args, color, ct);
            o.Warnings.Add("--pgo-train has no effect: nothing is linked");
        }
        return await Driver.DeliverAsync(await BuildAsync(o, args, color, ct), o.Diagnostics.Json, color, ct);
    }

    /// <summary>The result of a command that compiles, from the cache if it is there.</summary>
    public static async Task<Outcome> BuildAsync(CommandLine o, IReadOnlyList<string> args, bool color, CancellationToken ct)
    {
        Front.Prepared.Source = typeof(Main).Assembly.GetManifestResourceStream;
        Task<RuntimeSource> warm = Task.Run(() => RuntimeSource.Instance, ct);      // while the sources are read
        BuildCache? cache = BuildCache.For(o, args, color);
        if (cache != null && cache.Lookup() is { } hit) return hit;
        Outcome r = await new Driver(o, color, ct).RunAsync();
        if (cache != null && r.Exit == 0) cache.Store(r);
        return r;
    }
}
