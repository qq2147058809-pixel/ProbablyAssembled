#nullable disable
using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>Own only changed flags; retain failed restores for a later cleanup attempt.</summary>
internal sealed class NativeFlagLease
{
    private sealed class Flag
    {
        internal Func<bool> Read, Valid;
        internal Action<bool> Write;
        internal bool Original, Held;
    }
    private readonly List<Flag> flags = new();
    private readonly HashSet<(UiReference, int)> keys = new();
    internal int Count => flags.Count;
    internal bool Held { get { foreach (var flag in flags) if (flag.Held) return true; return false; } }
    internal void Add(UiReference key, Func<bool> read, Action<bool> write, Func<bool> valid, int property = 0)
    {
        if (keys.Contains((key, property))) return;
        var original = read();
        keys.Add((key, property));
        flags.Add(new Flag { Read = read, Write = write, Valid = valid, Original = original });
    }
    internal void Suspend()
    {
        foreach (var flag in flags)
        {
            if (!flag.Valid() || !flag.Read()) continue;
            // A previously disabled target can be enabled by a native timer.
            // Preserve that new desired state rather than restoring stale false.
            flag.Original = true;
            flag.Held = true; // Set before native mutation: a setter can mutate and then throw.
            flag.Write(false);
        }
    }
    internal void Restore()
    {
        Exception failure = null;
        for (var i = flags.Count - 1; i >= 0; i--)
        {
            var flag = flags[i];
            if (!flag.Held) continue;
            try
            {
                if (flag.Valid() && !flag.Read()) flag.Write(flag.Original);
                flag.Held = false;
            }
            catch (Exception ex) { failure ??= ex; }
        }
        if (failure != null) throw failure;
    }
    internal void Clear() { flags.Clear(); keys.Clear(); }
}
