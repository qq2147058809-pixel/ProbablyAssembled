using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Progress.Data contains opaque JSON text; the Mod codec validates its syntax.
/// <summary>Pure identity history. Storage records remain the authority for physical location.</summary>
internal static class CollectionLedger
{
    internal sealed class Document
    {
        public int Version { get; set; } = 2;
        public List<Entry> Entries { get; set; } = new();
        public CollectionProgress.Document Progress { get; set; } = new();
    }
    internal sealed class Entry
    {
        public string TypeId { get; set; } = "";
        public string InstanceId { get; set; } = "";
        public string SourceId { get; set; } = "";
        public string SourceCondition { get; set; } = "";
        public string Condition { get; set; } = "";
        public int? NativeId { get; set; }
        public string RecordId { get; set; } = "";
        public string Status { get; set; } = "reserved";
        public bool EverObtained { get; set; }
        public bool EverIntact { get; set; }
    }

    internal static Document Clone(Document document)
    {
        ValidateStructure(document);
        return new Document { Version = document.Version, Entries = document.Entries.Select(Copy).ToList(), Progress = CollectionProgress.Clone(document.Progress) };
    }
    private static Entry Copy(Entry entry) => new()
    {
        TypeId = entry.TypeId, InstanceId = entry.InstanceId, SourceId = entry.SourceId,
        SourceCondition = entry.SourceCondition, Condition = entry.Condition, NativeId = entry.NativeId,
        RecordId = entry.RecordId, Status = entry.Status,
        EverObtained = entry.EverObtained, EverIntact = entry.EverIntact
    };

    internal static void ValidateStructure(Document document)
    {
        if (document == null || document.Version != 2 || document.Entries == null)
            throw new InvalidOperationException("收藏身份结构版本或列表无效。");
        CollectionProgress.ValidateStructure(document.Progress);
        var types = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<string>(StringComparer.Ordinal);
        var native = new HashSet<int>();
        foreach (var entry in document.Entries)
        {
            if (entry == null) throw new InvalidOperationException("收藏身份条目为空。");
            var definition = CollectionCatalog.Find(entry.TypeId);
            if (definition == null || definition.TypeId != entry.TypeId || !types.Add(entry.TypeId) ||
                !Guid.TryParseExact(entry.InstanceId, "N", out var identity) || identity == Guid.Empty ||
                identity.ToString("N") != entry.InstanceId || !instances.Add(entry.InstanceId) ||
                string.IsNullOrWhiteSpace(entry.SourceId) || entry.RecordId == null)
                throw new InvalidOperationException("收藏类型、身份或来源凭据无效或重复。");
            if (!ValidCondition(entry.SourceCondition, definition) || !ValidCondition(entry.Condition, definition) ||
                entry.SourceCondition == "intact" && entry.Condition != "intact")
                throw new InvalidOperationException("收藏完好状态无效或发生倒退。");
            if (entry.NativeId.HasValue && !native.Add(entry.NativeId.Value) ||
                entry.RecordId.Length != 0 && string.IsNullOrWhiteSpace(entry.RecordId))
                throw new InvalidOperationException("收藏实物或保管记录身份重复或无效。");
            switch (entry.Status)
            {
                case "reserved":
                    if (entry.NativeId.HasValue || entry.RecordId.Length != 0 || entry.EverObtained || entry.EverIntact ||
                        entry.Condition != entry.SourceCondition) throw InvalidStatus();
                    break;
                case "pending":
                    if (!entry.NativeId.HasValue || entry.RecordId.Length == 0 || entry.EverObtained || entry.EverIntact ||
                        entry.Condition != entry.SourceCondition) throw InvalidStatus();
                    break;
                case "owned":
                    if (!entry.NativeId.HasValue || entry.RecordId.Length == 0 || !entry.EverObtained) throw InvalidStatus();
                    break;
                case "external":
                    if (!entry.NativeId.HasValue || entry.RecordId.Length != 0 || !entry.EverObtained) throw InvalidStatus();
                    break;
                default: throw InvalidStatus();
            }
            if (entry.EverIntact != (entry.EverObtained && entry.Condition == "intact")) throw InvalidStatus();
        }
        foreach (var box in document.Progress.Boxes)
            if (box.Value.Reward.Length != 0 && !document.Entries.Any(entry => entry.TypeId == CollectionProgress.Type(box.Value.Reward) &&
                entry.SourceId == "box:" + box.Key && (!entry.EverObtained || box.Value.Opened)))
                throw new InvalidOperationException("盲盒收藏奖励与唯一预约不一致。");
    }
    private static bool ValidCondition(string condition, CollectionCatalog.Definition definition) =>
        condition == "intact" || condition == "broken" && definition.BrokenId != null;
    private static InvalidOperationException InvalidStatus() => new("收藏历史与保管状态不一致。");

    internal static Document Reserve(Document document, string typeId, string sourceId, string condition)
    {
        var next = Clone(document);
        var definition = CollectionCatalog.Find(typeId);
        if (definition == null || definition.TypeId != typeId || string.IsNullOrWhiteSpace(sourceId) ||
            !ValidCondition(condition, definition)) throw new InvalidOperationException("收藏来源预约无效。");
        var found = next.Entries.Find(entry => entry.TypeId == typeId);
        if (found != null)
        {
            if (found.SourceId != sourceId || found.SourceCondition != condition)
                throw new InvalidOperationException("该收藏已有其他来源或预约状态。");
            return next;
        }
        next.Entries.Add(new Entry { TypeId = typeId, InstanceId = Guid.NewGuid().ToString("N"),
            SourceId = sourceId, SourceCondition = condition, Condition = condition });
        ValidateStructure(next); return next;
    }

    internal static Document AttachPending(Document document, string typeId, string sourceId, int nativeId, string recordId)
    {
        var next = Clone(document); var entry = BySource(next, typeId, sourceId);
        if (entry.Status == "pending" || entry.Status == "owned")
        { RequireBinding(entry, nativeId, recordId); return next; }
        if (entry.Status != "reserved") throw InvalidStatus();
        entry.NativeId = nativeId; entry.RecordId = recordId; entry.Status = "pending";
        ValidateStructure(next); return next;
    }

    internal static Document Acquire(Document document, string typeId, string sourceId, int nativeId, string recordId)
    {
        var next = Clone(document); var entry = BySource(next, typeId, sourceId);
        if (entry.Status != "pending" && entry.Status != "owned") throw InvalidStatus();
        RequireBinding(entry, nativeId, recordId);
        entry.Status = "owned"; entry.EverObtained = true; entry.EverIntact = entry.Condition == "intact";
        ValidateStructure(next); return next;
    }

    internal static Document TransferExternal(Document document, string typeId, string instanceId)
    {
        var next = Clone(document); var entry = ByIdentity(next, typeId, instanceId);
        if (entry.Status == "external") return next;
        if (entry.Status != "owned") throw InvalidStatus();
        entry.RecordId = ""; entry.Status = "external";
        ValidateStructure(next); return next;
    }

    // A validated, already player-owned console physical is the acquisition;
    // no reward factory or temporary pending record is involved.
    internal static Document RegisterConsoleItem(Document document, string identifier, int nativeId)
    {
        var next = Clone(document);
        var definition = CollectionCatalog.Find(identifier)
            ?? throw new InvalidOperationException("未知的控制台收藏实物。");
        if (next.Entries.Any(entry => entry.TypeId == definition.TypeId))
            throw new InvalidOperationException("该收藏已有实物或获取预约，不能用控制台物品替换。");
        var condition = CollectionCatalog.IsBroken(identifier) ? "broken" : "intact";
        next.Entries.Add(new Entry { TypeId = definition.TypeId, InstanceId = Guid.NewGuid().ToString("N"),
            SourceId = "console:" + nativeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            SourceCondition = condition, Condition = condition, NativeId = nativeId,
            Status = "external", EverObtained = true, EverIntact = condition == "intact" });
        ValidateStructure(next);
        return next;
    }

    internal static Document MarkRepaired(Document document, string typeId, string instanceId)
    {
        var next = Clone(document); var entry = ByIdentity(next, typeId, instanceId);
        if (entry.Status != "owned" || entry.SourceCondition != "broken" || CollectionCatalog.Find(typeId)?.BrokenId == null)
            throw new InvalidOperationException("该收藏不能进行同身份修复。");
        entry.Condition = "intact"; entry.EverIntact = true;
        ValidateStructure(next); return next;
    }

    private static Entry BySource(Document document, string typeId, string sourceId)
    {
        var entry = document.Entries.Find(candidate => candidate.TypeId == typeId && candidate.SourceId == sourceId);
        return entry ?? throw new InvalidOperationException("收藏来源身份不匹配。");
    }
    private static Entry ByIdentity(Document document, string typeId, string instanceId)
    {
        var entry = document.Entries.Find(candidate => candidate.TypeId == typeId && candidate.InstanceId == instanceId);
        return entry ?? throw new InvalidOperationException("收藏唯一身份不匹配。");
    }
    private static void RequireBinding(Entry entry, int nativeId, string recordId)
    {
        if (entry.NativeId != nativeId || entry.RecordId != recordId) throw new InvalidOperationException("收藏实物保管绑定不匹配。");
    }

}
