namespace Ftlc.Support;
public static class PhaseTimer
{
    private static readonly bool On = Environment.GetEnvironmentVariable("FTLC_TIME") != null;
    private static readonly List<(string, long, long)> All = [];
    public static void Mark(string s) { if (On) All.Add((s, System.Diagnostics.Stopwatch.GetTimestamp(), GC.GetTotalAllocatedBytes())); }
    public static void Dump()
    {
        if (!On) return;
        double start = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds; long now = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var (s, t, a) in All) Console.Error.WriteLine($"{start - (now - t) / 1e6,8:F2} {s} alloc {a >> 10} KB");
        Console.Error.WriteLine($"gc {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)} pause {GC.GetTotalPauseDuration().TotalMilliseconds} promoted {GC.GetGCMemoryInfo().PromotedBytes >> 10} KB committed {GC.GetGCMemoryInfo().TotalCommittedBytes >> 10}");
    }
}
