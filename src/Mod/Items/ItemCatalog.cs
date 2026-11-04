using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Owns only the delegates installed in the actual directories passed to Register.
internal sealed class ItemCatalog
{
    private readonly Dictionary<string, Func<GameItem>> factories = new(StringComparer.Ordinal);
    private readonly HashSet<ModItemDirectory> directories = new();
    internal int Count => factories.Count;
    internal ItemCatalog()
    {
        foreach (var pair in ItemSetup.Definitions)
        { var definition = pair.Value; factories.Add(pair.Key, () => ItemSetup.CreateRegistered(definition)); }
    }
    internal bool Ready => factories.All(pair => DirectoryMaster.Has<GameItem>(pair.Key) &&
        ReferenceEquals(DirectoryMaster.GetFactory<GameItem>(pair.Key), pair.Value));
    internal void Register(ModItemDirectory directory)
    {
        // Set removes the first global match, so finish every conflict check before the first Set.
        foreach (var pair in factories)
        {
            if (directory.factoryDictionary.TryGetValue(pair.Key, out var local) && !ReferenceEquals(local, pair.Value) ||
                DirectoryMaster.Has<GameItem>(pair.Key) && !ReferenceEquals(DirectoryMaster.GetFactory<GameItem>(pair.Key), pair.Value))
                throw new InvalidOperationException("物品工厂冲突：" + pair.Key);
        }
        var acquired = new List<KeyValuePair<string, Func<GameItem>>>();
        directories.Add(directory);
        try
        {
            foreach (var pair in factories)
            {
                if (DirectoryMaster.Has<GameItem>(pair.Key)) continue;
                // A callback can fail after insertion. Record ownership intent before invoking native Set.
                acquired.Add(pair);
                if (!directory.Set(pair.Key, pair.Value) ||
                    !directory.factoryDictionary.TryGetValue(pair.Key, out var current) || !ReferenceEquals(current, pair.Value))
                    throw new InvalidOperationException("物品工厂登记未确认：" + pair.Key);
            }
            if (!Ready) throw new InvalidOperationException("物品工厂登记后实际目录已变化。");
        }
        catch (Exception failure)
        {
            var cleanup = new OwnedUiCleanup();
            foreach (var pair in acquired.AsEnumerable().Reverse())
                cleanup.Run("item-catalog.rollback:" + pair.Key, () => RemoveOwned(directory, pair));
            try { cleanup.ThrowIfFailed(); }
            catch (Exception rollback) { throw new AggregateException("物品目录登记失败，原目录拥有者保留待清理。", failure, rollback); }
            ForgetIfReleased(directory);
            throw;
        }
    }
    internal void Unregister()
    {
        var cleanup = new OwnedUiCleanup();
        foreach (var directory in directories.ToArray())
        {
            foreach (var pair in factories)
                cleanup.Run("item-catalog.remove:" + pair.Key, () => RemoveOwned(directory, pair));
            ForgetIfReleased(directory);
        }
        cleanup.ThrowIfFailed();
    }
    private static void RemoveOwned(ModItemDirectory directory, KeyValuePair<string, Func<GameItem>> pair)
    {
        if (!directory.factoryDictionary.TryGetValue(pair.Key, out var current) || !ReferenceEquals(current, pair.Value)) return;
        if (!directory.Remove(pair.Key) && directory.factoryDictionary.TryGetValue(pair.Key, out current) && ReferenceEquals(current, pair.Value))
            throw new InvalidOperationException("原目录工厂未能注销：" + pair.Key);
    }
    private void ForgetIfReleased(ModItemDirectory directory)
    {
        if (!factories.Any(pair => directory.factoryDictionary.TryGetValue(pair.Key, out var current) && ReferenceEquals(current, pair.Value)))
            directories.Remove(directory);
    }
}