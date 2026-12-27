namespace Ftlc.Support;
public static class PhaseTimer
{
    private static readonly bool On = Environment.GetEnvironmentVariable("FTLC_TIME") != null;
    private static readonly List<(string, long, long)> All = [];
    static PhaseTimer()
    {
        if (Environment.GetEnvironmentVariable("FTLC_GC") == null) return;
        var t = new Thread(() =>
        {
            long last = 0;
            while (true)
            {
                Thread.Sleep(3);
                var i = GC.GetGCMemoryInfo(GCKind.Any);
                if (i.Index == last) continue;
                last = i.Index;
                Console.Error.WriteLine($"GC {i.Index} gen{i.Generation} {i.PauseDurations[0].TotalMilliseconds} ms compact {i.Compacted} promoted {i.PromotedBytes >> 20} heap {i.HeapSizeBytes >> 20} frag {i.FragmentedBytes >> 20} g0 {i.GenerationInfo[0].SizeBeforeBytes >> 20}->{i.GenerationInfo[0].SizeAfterBytes >> 20} g1 {i.GenerationInfo[1].SizeBeforeBytes >> 20}->{i.GenerationInfo[1].SizeAfterBytes >> 20} g2 {i.GenerationInfo[2].SizeAfterBytes >> 20} loh {i.GenerationInfo[3].SizeAfterBytes >> 20}");
            }
        }) { IsBackground = true };
        t.Start();
    }
    public static void Mark(string s) { if (Environment.GetEnvironmentVariable("FTLC_STOP") == s) { GC.Collect(); Thread.Sleep(30000); } if (On && Environment.GetEnvironmentVariable("FTLC_LIVE") != null) s += $" live {GC.GetTotalMemory(true) >> 10}"; if (On) All.Add((s, System.Diagnostics.Stopwatch.GetTimestamp(), GC.GetTotalAllocatedBytes())); }
    public static void Dump()
    {
        if (!On) return;
        double start = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds; long now = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var (s, t, a) in All) Console.Error.WriteLine($"{start - (now - t) / 1e6,8:F2} {s} alloc {a >> 10} KB");
        Console.Error.WriteLine($"gc {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)} pause {GC.GetTotalPauseDuration().TotalMilliseconds} promoted {GC.GetGCMemoryInfo().PromotedBytes >> 10} KB committed {GC.GetGCMemoryInfo().TotalCommittedBytes >> 10}");
    }
}
