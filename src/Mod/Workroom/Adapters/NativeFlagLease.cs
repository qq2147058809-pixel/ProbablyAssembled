#nullable disable
using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>Own only changed flags; retain failed restores for a later cleanup attempt.</summary>
internal sealed class NativeFlagLease
{
    private sealed class Flag
    {
        internal (UiReference Target, int Property) Key;
        internal Func<bool> Read, Alive;
        internal Action<bool> Write;
        internal bool Original, Held, Destroyed;
    }
    private readonly List<Flag> flags = new();
    private readonly HashSet<(UiReference, int)> keys = new();
    internal Func<bool> RestoreContext;
    internal int Count => flags.Count;
    internal bool Contains(UiReference key, int property) => keys.Contains((key, property));
    internal bool Held { get { foreach (var flag in flags) if (flag.Held) return true; return false; } }
    internal void Add(UiReference key, Func<bool> read, Action<bool> write, Func<bool> alive, int property = 0)
    {
        if (!Contains(key, property)) AddNew(key, read, write, alive, property);
    }
    internal void AddNew(UiReference key, Func<bool> read, Action<bool> write, Func<bool> alive, int property)
    {
        // Read before publishing the key so a failed native getter can be retried.
        var original = read();
        keys.Add((key, property));
        flags.Add(new Flag { Key = (key, property), Read = read, Write = write, Alive = alive, Original = original });
    }
    internal void Suspend()
    {
        var compact = false;
        try
        {
            foreach (var flag in flags)
            {
                if (!flag.Alive())
                {
                    flag.Destroyed = true;
                    keys.Remove(flag.Key);
                    compact = true;
                    continue;
                }
                if (!flag.Read()) continue;
                // A native timer can enable an originally disabled target.
                flag.Original = true;
                flag.Held = true;
                flag.Write(false);
            }
        }
        finally
        {
            // Keep reverse restore order, including when a native setter failed midway.
            if (compact) flags.RemoveAll(flag => flag.Destroyed);
        }
    }
    internal void Restore()
    {
        if (flags.Count == 0) return;
        var owned = RestoreContext?.Invoke() ?? true;
        Exception failure = null;
        for (var i = flags.Count - 1; i >= 0; i--)
        {
            var flag = flags[i];
            if (!flag.Held) continue;
            try
            {
                if (owned && flag.Alive() && !flag.Read()) flag.Write(flag.Original);
                flag.Held = false;
            }
            catch (Exception ex) { failure ??= ex; }
        }
        if (failure != null) throw failure;
    }
    internal void Clear() { flags.Clear(); keys.Clear(); RestoreContext = null; }
}
