using System.Diagnostics;

namespace BatteryTray.Core;

/// <summary>
/// One honest line of memory numbers for the diagnostics log. Working set, private bytes and the managed heap
/// are different measurements; all three are logged so they are never confused. Read-only: no GC is forced
/// and no working set is trimmed.
/// </summary>
internal static class MemoryProbe
{
    public static string Describe(string? context = null)
    {
        using var process = Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "";
        int others = 0;
        try
        {
            var peers = name.Length > 0 ? Process.GetProcessesByName(name) : [];
            others = Math.Max(0, peers.Length - 1);
            foreach (var peer in peers) peer.Dispose();
        }
        catch (InvalidOperationException) { }
        return $"Memory: workingSet={Mb(process.WorkingSet64)} MB, private={Mb(process.PrivateMemorySize64)} MB, " +
            $"managedHeap={Mb(GC.GetTotalMemory(false))} MB, gcCommitted={Mb(gc.TotalCommittedBytes)} MB, " +
            $"gc0/1/2={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, " +
            $"handles={process.HandleCount}, threads={process.Threads.Count}, sameNameProcesses={others}{(string.IsNullOrEmpty(context) ? "" : ", ctx=" + context)}.";
    }

    private static long Mb(long bytes) => bytes / (1024 * 1024);
}
