using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

internal static class ProductionMaterialCrate
{
    internal const string Id = "pcrepair.material_supply_crate";
    private const string Payload = "PCREPAIR_MATERIAL_SHIPMENT";
    private static OpenJob? pending;

    internal static void Initialize(GameItem item)
    {
        item.identifier = Id;
        item.identifierName = LanguageText.Get("production.supply.crate_name");
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = LanguageText.Get("production.supply.crate_desc");
        item.flavorText = "";
        item.RemoveAllGameItemType();
        item.SetGameItemType(ComponentNative.SuppliesType);
        item.SetValue(0);
        item.unitCount = 1;
        item.SetShape(new GridShapeBuilder(3, 3).SetDataFill(1).Build());
        item.SetSpriteQuick("", Id);
    }

    internal static void Pack(GameItem item, ProductionSupplyRules.Order order)
    {
        var count = order.Quantity - order.Purchased;
        item.ModifyTag(Payload, tag => tag.Enable().SetString(order.ItemId + ":" + count.ToString(CultureInfo.InvariantCulture)));
        item.SetValue(checked((long)count * order.UnitPrice));
        RefreshContents(item);
    }

    internal sealed class ContentsAttachment : ItemAttachment
    {
        internal override void Attach(GameItem item, bool rehydrating)
        {
            if (rehydrating) RefreshContents(item);
        }
    }
    private static void RefreshContents(GameItem item)
    {
        if (TryRead(item, out var material, out var count))
            item.shortDescription = item.longDescription = LanguageText.Get("production.supply.crate_contents", ProductionSupplyVisitors.Name(material), count);
    }

    private static bool Decode(string? value, out string material, out int count)
    {
        material = ""; count = 0;
        if (string.IsNullOrEmpty(value)) return false;
        var split = value.IndexOf(':');
        if (split < 1 || !int.TryParse(value.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out count)) return false;
        material = value.Substring(0, split);
        var limits = ProductionCatalog.SavedSupplyLimits(material);
        return limits != null && count >= 1 && count <= limits.MaximumQuantity;
    }

    // A posted shipment retains its saved identity even while its item factory is withdrawn.
    internal static bool TryReadShipment(GameItem item, out string material, out int count) =>
        Decode(item.identifier == Id && item.unitCount == 1 && item.IsTag(Payload) ?
            item.GetTagReadonly(Payload).valueString : null, out material, out count);

    internal static bool TryRead(GameItem item, out string material, out int count) =>
        TryReadShipment(item, out material, out count) && ProductionCatalog.SupplyAvailable(material);

    internal static bool TryRead(WorkroomItemCodec.Snapshot item, out string material, out int count)
    {
        var raw = item.Identifier == Id && WorkroomItemCodec.IsUnassembledSingle(item) &&
            WorkroomMachineAssembly.ActiveTag(item.Nodes[0], Payload) &&
            item.Nodes[0].State[Payload].TryGetValue("internalValueString", out var token) ? (string?)token : null;
        return Decode(raw, out material, out count) && ProductionCatalog.SupplyAvailable(material);
    }

    private sealed class OpenJob
    {
        internal WorkroomDriver Owner = null!;
        internal string Id = "", ItemId = "";
        internal int Count;
        internal long Epoch;
        internal readonly List<WorkroomStorageState.Record> Items = new();
    }

    internal static void Open(WorkroomDriver owner, string id)
    {
        var storage = owner.Storage;
        var record = storage.State.Find(id);
        if (pending != null || !owner.Enabled || storage.Busy || !storage.Ready ||
            record == null || record.Place is not ("box" or "room") || !TryRead(record.Item, out var material, out var count)) return;
        pending = new OpenJob { Owner = owner, Id = id, ItemId = material, Count = count, Epoch = storage.State.Epoch };
    }

    // Keep the unopened crate authoritative until every native item has been prepared.
    // Capturing a bounded number per frame avoids spawning an order's worth of inventory objects at once.
    internal static void Tick(WorkroomDriver owner)
    {
        var job = pending;
        if (job == null) return;
        var storage = owner.Storage;
        if (owner != job.Owner || !owner.Enabled || !storage.Ready || storage.State.Epoch != job.Epoch)
        { pending = null; return; }
        if (storage.Busy) return;
        try
        {
            var record = storage.State.Find(job.Id);
            if (record == null || record.Place is not ("box" or "room") || !TryRead(record.Item, out var id, out var count) ||
                id != job.ItemId || count != job.Count) { pending = null; return; }
            var snapshot = WorkroomComponentParts.CaptureFactory(() =>
            {
                var item = DirectoryMaster.Item(id, true) ?? throw new InvalidOperationException("供货物品工厂缺失。");
                GeneralHelper.SetItemOwned(item, true);
                return item;
            });
            if (snapshot.Identifier != id || !WorkroomItemCodec.IsUnassembledSingle(snapshot))
                throw new InvalidOperationException("开箱物品型号或数量无效。");
            job.Items.Add(new WorkroomStorageState.Record { Item = snapshot });
            if (job.Items.Count < count) return;
            if (!ReferenceEquals(record, storage.State.Find(job.Id)) || storage.State.Epoch != job.Epoch) { pending = null; return; }
            var next = storage.State.Items.Where(item => item.Id != job.Id).ToList();
            next.AddRange(job.Items);
            storage.State.Replace(next);
            pending = null;
        }
        catch (Exception error)
        {
            pending = null;
            Core.Log?.Warning("供货封箱开箱失败：" + error);
            storage.NotifyText(LanguageText.Get("production.supply.unavailable"));
        }
    }

    [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), "DoubleClickAction", new[] { typeof(GameItem), typeof(Vector2) })]
    private static class NativeOpen
    {
        private static bool Prefix(GameItem __0)
        {
            var owner = WorkroomDriver.Current;
            if (__0?.identifier != Id || owner?.Enabled != true) return true;
            if (pending != null || !GeneralHelper.IsItemOwned(__0) || __0.IsTag(ProductionSupplyRuntime.StockTag) ||
                !owner.InputLease.AllowShopItem(__0) || !TryRead(__0, out _, out _)) return false;
            var record = owner.Storage.StoreNative(__0);
            if (record != null) Open(owner, record);
            return false;
        }
    }
}
