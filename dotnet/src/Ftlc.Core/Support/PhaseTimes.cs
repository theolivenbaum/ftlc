using System.Diagnostics;

namespace Ftlc.Support;

/// <summary>FTLC_TIMES=1: what each phase takes, on standard error.</summary>
public static class PhaseTimes
{
    private static readonly bool On = Environment.GetEnvironmentVariable("FTLC_TIMES") == "1";
    private static long _at = Environment.TickCount64 - (On ? (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds : 0), _bytes;
    private static TimeSpan _cpu, _pause;
    private static int _gcs;

    public static void Mark(string phase)
    {
        if (!On) return;
        long now = Environment.TickCount64, bytes = GC.GetTotalAllocatedBytes();
        TimeSpan cpu = Environment.CpuUsage.TotalTime, pause = GC.GetTotalPauseDuration();
        int gcs = GC.CollectionCount(0);
        Console.Error.WriteLine($"{phase,-12} {now - _at,6} ms  cpu {(cpu - _cpu).TotalMilliseconds,6:F0}  collecting {(pause - _pause).TotalMilliseconds,6:F0} ({gcs - _gcs})  allocated {(bytes - _bytes) >> 20,6} MB  heap {GC.GetTotalMemory(false) >> 20,5} MB");
        (_at, _bytes, _cpu, _pause, _gcs) = (now, bytes, cpu, pause, gcs);
    }
}
