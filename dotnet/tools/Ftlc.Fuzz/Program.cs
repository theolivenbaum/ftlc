using System.Diagnostics;
using System.Threading.Channels;
using Ftlc.Fuzz;

const string Usage = """
    usage: ftlc-fuzz [options]                 generate programs and compare compilers
           ftlc-fuzz check FILE... [options]   compare the compilers on given C files
           ftlc-fuzz gen SEED                  print a program
           ftlc-fuzz asm FILE [FUNCTION]       code of the port next to GCC's
      --seed N       first seed (default: from the clock)
      --count N      programs (default: until interrupted or --seconds)
      --seconds N    stop after that time
      --jobs N       programs at a time (default: half of the processors)
      --types        more of unions, linked structs, goto, long double, GNU vectors and _BitInt (C23)
      --loops        programs of vectorizable loops only
      --cxx          C++ programs (g++ and clang++ are the judges); also for gen and check
      --ref PATH     also test this FTLC binary (the C++ one)
      --no-port      test only the reference
      --out DIR      failing programs, whole and reduced (default: fuzz-out)
      --no-reduce    keep them as they are
    A program counts only when GCC -O0 and Clang -O2 agree on its output (in C++, Clang is asked when the port and GCC differ).
    """;

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
var files = new List<string>();
int seed = Environment.TickCount & 0xFFFFFF, count = int.MaxValue, jobs = Math.Max(1, Environment.ProcessorCount / 2), seconds = 0;
string? reference = null;
string dir = "fuzz-out", command = "fuzz";
bool port = true, reduce = true, loops = false, types = false, cxx = false;
for (int k = 0; k < args.Length; k++)
{
    int Number() => int.Parse(args[++k]);
    switch (args[k])
    {
        case "check" or "gen" or "asm" when k == 0: command = args[k]; break;
        case "--seed": seed = Number(); break;
        case "--count": count = Number(); break;
        case "--seconds": seconds = Number(); break;
        case "--jobs": jobs = Number(); break;
        case "--ref": reference = args[++k]; break;
        case "--types": types = true; break;
        case "--loops": loops = true; break;
        case "--cxx": cxx = true; break;
        case "--no-port": port = false; break;
        case "--out": dir = args[++k]; break;
        case "--no-reduce": reduce = false; break;
        case "--help" or "-h": Console.WriteLine(Usage); return 0;
        default: files.Add(args[k]); break;
    }
}
Node Make(int from) => cxx ? new GeneratorCxx(from).Generate() : loops ? new Generator(from).GenerateLoops() : types ? new Generator(from).GenerateTypes() : new Generator(from).Generate();
if (command == "gen") { Console.Write(Make(int.Parse(files[0]))); return 0; }
if (command == "asm") return await Listing.ShowAsync(files[0], files.Count > 1 ? files[1] : null, cancel.Token);

if (seconds > 0) cancel.CancelAfter(TimeSpan.FromSeconds(seconds));
Directory.CreateDirectory(dir);
var tools = new List<Tool>();
if (port) for (int k = 0; k < 4; k += cxx ? 2 : 1) tools.Add(new Port(k));
if (reference != null) foreach (string o in (string[])["-O0", "-O2", "-O3"]) tools.Add(new External("ref" + o, reference, ["-w", o]));
var checker = new Checker(tools, cxx);
await checker.PrepareAsync(cancel.Token);
string ext = cxx ? ".cpp" : ".c";
var clock = Stopwatch.StartNew();
int done = 0, bad = 0, skipped = 0;
var found = new Dictionary<string, int>();
var queue = Channel.CreateBounded<(string Name, Node Program)>(jobs * 2);
Task producer = Task.Run(async () =>
{
    try
    {
        if (command == "check") foreach (string f in files) await queue.Writer.WriteAsync((Path.GetFileNameWithoutExtension(f), File.ReadAllText(f)), cancel.Token);
        else for (int k = 0; k < count; k++) await queue.Writer.WriteAsync(((seed + k).ToString(), Make(seed + k)), cancel.Token);
    }
    catch (OperationCanceledException) { }
    finally { queue.Writer.Complete(); }
});
Task[] workers = [.. Enumerable.Range(0, jobs).Select(w => Task.Run(async () =>
{
    try
    {
        await foreach (var (name, program) in queue.Reader.ReadAllAsync(cancel.Token))
        {
            Report r = await checker.CheckAsync(program, w, cancel.Token);
            Interlocked.Increment(ref done);
            if (r.Skipped != null)
            {
                Interlocked.Increment(ref skipped);
                Console.WriteLine($"{name}: skipped: {r.Skipped}");
                if (command != "check") await File.WriteAllTextAsync(Path.Combine(dir, name + ".skipped" + ext), program.ToString(), cancel.Token);
                continue;
            }
            if (r.Failures.Count == 0) continue;
            Interlocked.Increment(ref bad);
            string all = string.Join(", ", r.Failures.Select(f => f.Tool.Name));
            lock (found) foreach (var f in r.Failures) found[f.Tool.Name] = found.GetValueOrDefault(f.Tool.Name) + 1;
            Console.WriteLine($"{name}: FAILED {all}: {r.Failures[0].Why}");
            await File.WriteAllTextAsync(Path.Combine(dir, name + ext), program.ToString(), cancel.Token);
            if (!reduce || command == "check") continue;
            Node small = await new Reducer(checker, r.Failures[0].Tool, w).RunAsync(program, cancel.Token);
            await File.WriteAllTextAsync(Path.Combine(dir, name + ".min" + ext), $"// {all}: {r.Failures[0].Why.ReplaceLineEndings(" ")}\n{small}", CancellationToken.None);
        }
    }
    catch (OperationCanceledException) { }
}))];
await Task.WhenAll([producer, .. workers]);
Console.WriteLine($"{done} programs in {clock.Elapsed.TotalSeconds:F0} s: {bad} failed, {skipped} skipped {string.Join(", ", found.Select(f => $"{f.Key} {f.Value}"))}");
return bad > 0 ? 1 : 0;
