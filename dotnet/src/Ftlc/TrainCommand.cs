using System.Diagnostics;
using System.Globalization;
using Ftlc.IR;

namespace Ftlc.Cli;

/// <summary>--pgo-train=COMMAND: builds a program that counts, runs the command with it ({exe} is its path), and builds again with what
/// it measured.</summary>
public static class TrainCommand
{
    public static async Task<int> RunAsync(CommandLine o, IReadOnlyList<string> args, bool color, CancellationToken ct)
    {
        string dir = Directory.CreateTempSubdirectory("ftlc-pgo-").FullName;
        try
        {
            string exe = dir + "/exe", profile = exe + ".ftlprof";
            void Warn(string text) { if (!o.Diagnostics.Warnings.None) Console.Error.Write(Driver.Format(o.Diagnostics.Json, color, false, text)); }
            long t0 = Stopwatch.GetTimestamp();
            Outcome counting = await new Driver(CommandLine.Parse(args).WithProfile(ProfileUse.Generate, profile, exe), color, ct).RunAsync();
            if (counting.Exit != 0) return await Driver.DeliverAsync(counting, o.Diagnostics.Json, color, ct);
            counting.Err.Clear();       // The second build says it again.
            counting.Files.RemoveAll(f => f.Path != exe);
            if (await Driver.DeliverAsync(counting, o.Diagnostics.Json, color, ct) is var failed and not 0) return failed;
            long t1 = Stopwatch.GetTimestamp();
            var start = new ProcessStartInfo("/bin/sh", ["-c", o.PgoTrain.Replace("{exe}", "'" + exe.Replace("'", "'\\''") + "'")]);
            start.Environment["FTLC_PROFILE"] = profile;
            using Process p = Process.Start(start)!;
            await p.WaitForExitAsync(ct);
            long t2 = Stopwatch.GetTimestamp();
            bool measured = File.Exists(profile);
            if (!measured) Warn($"--pgo-train: the training run wrote no profile (exit {p.ExitCode}; did the program end with _exit?): the result is the plain build");
            Outcome r = await new Driver(CommandLine.Parse(args).WithProfile(measured ? ProfileUse.Use : ProfileUse.None, profile, null), color, ct).RunAsync();
            int exit = await Driver.DeliverAsync(r, o.Diagnostics.Json, color, ct);
            long t3 = Stopwatch.GetTimestamp();
            static string S(long a, long b, string format) => Stopwatch.GetElapsedTime(a, b).TotalSeconds.ToString(format, CultureInfo.InvariantCulture);
            if (o.Time) Console.Error.Write($"ftlc --pgo-train  instrumented compile {S(t0, t1, "F3")} s, training run {S(t1, t2, "F3")} s, final compile {S(t2, t3, "F3")} s, total {S(t0, t3, "F3")} s\n");
            if (o.TimeJson) Console.Error.Write($"{{\"pgo_gen\": {S(t0, t1, "F6")}, \"pgo_train\": {S(t1, t2, "F6")}, \"pgo_use\": {S(t2, t3, "F6")}, \"pgo_total\": {S(t0, t3, "F6")}}}\n");
            return exit;
        }
        finally { Directory.Delete(dir, true); }
    }
}
