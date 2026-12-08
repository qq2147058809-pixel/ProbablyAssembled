using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Owns only the delegates installed in the actual directories passed to Register.
internal sealed class ItemCatalog
{
    private readonly Dictionary<string, Func<GameItem>> factories = new(StringComparer.Ordinal);
    private readonly HashSet<ModItemDirectory> directories = new();
    private Dictionary<string, Func<GameItem>>? platformFactories;
    private ModItemDirectory? currentDirectory;
    private bool platformWithdrawalPending;
    private bool platformActive => addon != null && ReferenceEquals(addon, AmdPlatformContent.Active);
    internal int Count => factories.Count + (platformActive ? platformFactories!.Count : 0);
    private AmdPlatformContent? addon;
    internal void StageAmd(IReadOnlyDictionary<string, byte[]> files)
    {
        if (addon != null) throw new InvalidOperationException("AMD 平台型号已提交。");
        if (platformWithdrawalPending) WithdrawPlatform();
        var candidate = new AmdPlatformContent(files);
        if (currentDirectory is { } directory)
        {
            if (!Installed(factories)) throw new InvalidOperationException("本体物品工厂尚未就绪。");
            RegisterPlatform(directory, candidate);
        }
        else addon = candidate;
    }

    internal void DisableAmd() => WithdrawPlatform(discardAddon: true);

    internal void PrepareFactories()
    {
        if (factories.Count != 0) return;
        foreach (var pair in ItemSetup.Definitions)
        { var definition = pair.Value; factories.Add(pair.Key, () => ItemSetup.CreateRegistered(definition)); }
    }
    private static bool Installed(Dictionary<string, Func<GameItem>> batch) =>
        batch.All(pair => DirectoryMaster.Has<GameItem>(pair.Key) &&
            ReferenceEquals(DirectoryMaster.GetFactory<GameItem>(pair.Key), pair.Value));
    internal bool Ready => !platformWithdrawalPending && factories.Count != 0 && Installed(factories) && (!platformActive || Installed(platformFactories!));

    internal void Register(ModItemDirectory directory)
    {
        if (platformWithdrawalPending) WithdrawPlatform();
        PrepareFactories();
        if (platformActive)
        {
            try
            {
                RegisterBatch(directory, factories);
                RegisterBatch(directory, platformFactories!);
                currentDirectory = directory;
            }
            catch (Exception registration) when (!Ready)
            {
                // DirectoryMaster may now resolve an ID to a different owner.
                WithdrawAfterFailure(registration);
                throw;
            }
            return;
        }
        RegisterBatch(directory, factories);
        currentDirectory = directory;
        if (addon != null) RegisterPlatform(directory, addon);
        ScavengingIntegration.CatalogRegistered();
    }

    private void RegisterPlatform(ModItemDirectory directory, AmdPlatformContent candidate)
    {
        var models = ComponentCatalog.CreatePlatform(candidate.Parts);
        var additions = new Dictionary<string, Func<GameItem>>(StringComparer.Ordinal);
        void Add(string id) => additions.Add(id, () => platformActive && ReferenceEquals(platformFactories, additions)
            ? ItemSetup.CreateRegistered(ItemSetup.Definitions[id])
            : throw new InvalidOperationException("AMD 物品工厂尚未就绪：" + id));
        foreach (var item in models.Items.Where(item => item.Model.Platform != null))
        {
            Add(item.Id);
            if (!item.Broken && item.Model.Platform!.IsCpu) Add(item.Model.Platform.DieId);
        }

        try { RegisterBatch(directory, additions); }
        catch (AggregateException)
        {
            // RegisterBatch retained ownership after a failed rollback.
            platformFactories = additions;
            platformWithdrawalPending = true;
            throw;
        }
        platformFactories = additions;
        try { candidate.Activate(models); }
        catch (Exception publication)
        {
            WithdrawAfterFailure(publication);
            throw;
        }
        addon = candidate;
        ScavengingIntegration.CatalogChanged();
    }

    private void RegisterBatch(ModItemDirectory directory, Dictionary<string, Func<GameItem>> batch)
    {
        // Set removes the first global match, so finish every conflict check before the first Set.
        foreach (var pair in batch)
        {
            if (directory.factoryDictionary.TryGetValue(pair.Key, out var local) && !ReferenceEquals(local, pair.Value) ||
                DirectoryMaster.Has<GameItem>(pair.Key) && !ReferenceEquals(DirectoryMaster.GetFactory<GameItem>(pair.Key), pair.Value))
                throw new InvalidOperationException("物品工厂冲突：" + pair.Key);
        }
        var acquired = new List<KeyValuePair<string, Func<GameItem>>>();
        directories.Add(directory);
        try
        {
            foreach (var pair in batch)
            {
                if (DirectoryMaster.Has<GameItem>(pair.Key)) continue;
                // A callback can fail after insertion. Record ownership intent before invoking native Set.
                acquired.Add(pair);
                if (!directory.Set(pair.Key, pair.Value) ||
                    !directory.factoryDictionary.TryGetValue(pair.Key, out var current) || !ReferenceEquals(current, pair.Value))
                    throw new InvalidOperationException("物品工厂登记未确认：" + pair.Key);
            }
            if (!Installed(batch)) throw new InvalidOperationException("物品工厂登记后实际目录已变化。");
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
        ScavengingIntegration.CatalogReleased();
        if (platformActive)
        {
            platformWithdrawalPending = true;
            DeactivatePlatform();
        }
        var cleanup = new OwnedUiCleanup();
        foreach (var directory in directories.ToArray())
        {
            if (platformFactories != null) RemoveBatch(directory, platformFactories, cleanup);
            RemoveBatch(directory, factories, cleanup);
            ForgetIfReleased(directory);
        }
        cleanup.ThrowIfFailed();
        factories.Clear();
        currentDirectory = null;
        addon = null;
        platformFactories = null;
        platformWithdrawalPending = false;
    }

    private void WithdrawAfterFailure(Exception original)
    {
        try { WithdrawPlatform(); }
        catch (AggregateException removal)
        {
            throw new AggregateException("AMD 目录登记及原生工厂清理均失败，等待重试。", original, removal);
        }
    }

    private void WithdrawPlatform(bool discardAddon = false)
    {
        platformWithdrawalPending = true;
        if (platformActive) DeactivatePlatform();
        // Drop the request before native removal: a retry must never reinstall a stopped addon.
        if (discardAddon) addon = null;
        if (platformFactories != null)
        {
            var cleanup = new OwnedUiCleanup();
            foreach (var directory in directories) RemoveBatch(directory, platformFactories, cleanup);
            cleanup.ThrowIfFailed();
            platformFactories = null;
        }
        platformWithdrawalPending = false;
    }

    private void DeactivatePlatform()
    {
        ItemSprites.ForgetPlatform(platformFactories!.Keys);
        AmdPlatformContent.Deactivate();
        ScavengingIntegration.CatalogChanged();
    }
    private static void RemoveBatch(ModItemDirectory directory, Dictionary<string, Func<GameItem>> batch, OwnedUiCleanup cleanup)
    {
        foreach (var pair in batch)
            cleanup.Run("item-catalog.remove:" + pair.Key, () => RemoveOwned(directory, pair));
    }
    private static void RemoveOwned(ModItemDirectory directory, KeyValuePair<string, Func<GameItem>> pair)
    {
        if (!directory.factoryDictionary.TryGetValue(pair.Key, out var current) || !ReferenceEquals(current, pair.Value)) return;
        if (!directory.Remove(pair.Key) && directory.factoryDictionary.TryGetValue(pair.Key, out current) && ReferenceEquals(current, pair.Value))
            throw new InvalidOperationException("原目录工厂未能注销：" + pair.Key);
    }
    private void ForgetIfReleased(ModItemDirectory directory)
    {
        bool Owns(KeyValuePair<string, Func<GameItem>> pair) =>
            directory.factoryDictionary.TryGetValue(pair.Key, out var current) && ReferenceEquals(current, pair.Value);
        if (!factories.Any(Owns) && platformFactories?.Any(Owns) != true) directories.Remove(directory);
    }
}
