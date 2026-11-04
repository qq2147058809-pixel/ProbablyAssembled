using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PCExpansion;

// Optional diagnostics probe, DEBUG-live-stutter-1030. Player builds keep only no-op scopes.
// Scope disposal only updates fixed counters. No log I/O or item enumeration in a scope.
// Inclusive timings overlap: do not sum a parent and its children.
internal static class PerformanceTrace
{
    internal enum Part
    {
        Store, Take, StorageRun, ComponentAssemble, ComponentDisassemble, MachineAssemble, MachineDisassemble,
        Scavenge, ScavengeBefore, ScavengeNative, ScavengeAfter, Receipt,
        UiFrame, View, Panels, InventoryDrag, EntryHover, OutlineRender,
        Capture, Restore, Destroy, StorageCheck, ReplaceManaged, PublishRaw, JsonRead, JsonWrite, UiGap,
        RestorePrepare, RestoreDecode, RestoreCallbacks, RestoreApply, RestoreVerify,
        Count
    }
#if FORMAL_DIAGNOSTICS
    private static readonly long[] total = new long[(int)Part.Count], maximum = new long[(int)Part.Count];
    private static readonly int[] calls = new int[(int)Part.Count];
    private static readonly int[] slowPart = new int[12];
    private static readonly long[] slowTime = new long[12], slowAt = new long[12];
    private static long started, nextFlush, lastUiTick;
    private static int reports, slowCount, gc0, gc1, gc2;
    private static bool stopped, noteworthy;
    private const int MaximumReports = 120;

    internal readonly struct Scope : IDisposable
    {
        private readonly long start;
        private readonly Part part;
        internal Scope(Part part, long start) { this.part = part; this.start = start; }
        public void Dispose()
        {
            if (start != 0) Record(part, start, Stopwatch.GetTimestamp());
        }
    }

    internal static Scope Begin(Part part, bool trigger = false)
    {
        if (stopped || started == 0 && !trigger) return default;
        var now = Stopwatch.GetTimestamp();
        if (started == 0)
        {
            started = now; nextFlush = now + 2 * Stopwatch.Frequency;
            gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        }
        if (now - started >= 15 * 60 * Stopwatch.Frequency) { stopped = true; return default; }
        return new Scope(part, now);
    }

    private static void Record(Part part, long start, long end)
    {
        var elapsed = end - start; var index = (int)part;
        total[index] += elapsed; calls[index]++;
        if (elapsed > maximum[index]) maximum[index] = elapsed;
        var slow = elapsed >= Stopwatch.Frequency / 50; // 20ms
        noteworthy |= slow || part <= Part.Receipt;
        if (slow)
        {
            if (slowCount < slowPart.Length)
            { slowPart[slowCount] = index; slowTime[slowCount] = elapsed; slowAt[slowCount] = end - started; }
            slowCount++;
        }
    }

    // Called before the existing UI update, outside all measured scopes.
    internal static void Flush()
    {
        if (started == 0 || reports >= MaximumReports) return;
        var now = Stopwatch.GetTimestamp();
        if (!stopped && lastUiTick != 0 && now - lastUiTick >= Stopwatch.Frequency / 20)
            Record(Part.UiGap, lastUiTick, now); // Gap between callbacks, not GPU or operation duration.
        lastUiTick = now;
        var report = Drain(now);
        if (report == null) return;
        try { Core.Log?.Msg(report); }
        catch { stopped = true; reports = MaximumReports; } // Probe failure cannot reset gameplay.
    }

    private static string? Drain(long now)
    {
        if (reports >= MaximumReports || now < nextFlush) return null;
        nextFlush = now + 2 * Stopwatch.Frequency;
        var final = stopped || now - started >= 15 * 60 * Stopwatch.Frequency;
        string? result = null;
        if (noteworthy || reports == 0 || final)
        {
            var text = new StringBuilder("[DEBUG-live-stutter-1030] inclusive; t=");
            text.Append(Ms(now - started)).Append("ms; report=").Append(++reports);
            text.Append("; gc=").Append(GC.CollectionCount(0) - gc0).Append('/')
                .Append(GC.CollectionCount(1) - gc1).Append('/').Append(GC.CollectionCount(2) - gc2);
            for (var i = 0; i < calls.Length; i++)
                if (calls[i] != 0)
                    text.Append("; ").Append((Part)i).Append(" n=").Append(calls[i])
                        .Append(" total=").Append(Ms(total[i])).Append(" max=").Append(Ms(maximum[i]));
            text.Append("; slow(endMs/part/ms)=");
            for (var i = 0; i < Math.Min(slowCount, slowPart.Length); i++)
                text.Append(Ms(slowAt[i])).Append('/').Append((Part)slowPart[i]).Append('/')
                    .Append(Ms(slowTime[i])).Append(',');
            if (slowCount > slowPart.Length) text.Append("omitted=").Append(slowCount - slowPart.Length);
            if (final || reports >= MaximumReports) { stopped = true; text.Append("; stopped"); }
            result = text.ToString();
        }
        Array.Clear(calls, 0, calls.Length); Array.Clear(total, 0, total.Length); Array.Clear(maximum, 0, maximum.Length);
        slowCount = 0; noteworthy = false;
        gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        if (final) reports = MaximumReports;
        return result;
    }

    private static string Ms(long ticks) => (ticks * 1000.0 / Stopwatch.Frequency).ToString("F2", CultureInfo.InvariantCulture);
#else
    internal readonly struct Scope : IDisposable
    {
        public void Dispose() { }
    }

    internal static Scope Begin(Part part, bool trigger = false) => default;
    internal static void Flush() { }
#endif
}
