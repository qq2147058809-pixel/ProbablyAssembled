using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// One Mod entry for strict saved syntax, detached editing and snapshot-to-custody projection.
// Pure transitions receive previously decoded data; all external edits reenter here before publication.
internal static class CollectionStateCodec
{
    internal static void Validate(CollectionLedger.Document document)
    {
        CollectionLedger.ValidateStructure(document);
        foreach (var field in document.Progress.Data) _ = StoredJson.Parse(field.Value);
    }

    internal static CollectionLedger.Document CloneValidated(CollectionLedger.Document document)
    {
        Validate(document);
        return CollectionLedger.Clone(document);
    }

    internal static void ValidateCustody(CollectionLedger.Document ledger, IReadOnlyList<WorkroomStorageState.Record> records)
    {
        Validate(ledger);
        CollectionCustodyRules.Validate(ledger, Project(records));
    }

    internal static CollectionLedger.Document Rebind(CollectionLedger.Document previous, IReadOnlyList<WorkroomStorageState.Record> records)
    {
        Validate(previous);
        var next = CollectionCustodyRules.Rebind(previous, Project(records));
        Validate(next);
        return next;
    }

    internal static void ValidateHistory(CollectionLedger.Document previous, CollectionLedger.Document next)
    {
        Validate(next);
        CollectionCustodyRules.ValidateHistory(previous, next);
    }

    private static IReadOnlyList<CollectionRecordFacts> Project(IReadOnlyList<WorkroomStorageState.Record> records)
    {
        var result = new CollectionRecordFacts[records.Count];
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            var objects = ItemSnapshotFacts.Get(record.Item).Collections;
            result[i] = new CollectionRecordFacts(record.Id, record.Place, record.Slot,
                CollectionCatalog.Find(record.Item.Identifier)?.TypeId ?? "", record.Item.Count,
                objects.Select(item => new CollectionObjectFacts(item.Definition.TypeId, item.NativeId, item.Broken)).ToArray());
        }
        return result;
    }

    internal static CollectionLedger.Document Parse(JToken element)
    {
        try
        {
            var document = Object(element, "Version", "Entries", "Progress");
            if (document["Version"].Type != JTokenType.Integer || !document["Version"].TryInt(out var version) ||
                version != 2 || document["Entries"].Type != JTokenType.Array) throw new JsonException("收藏结构版本或列表无效。");
            var result = new CollectionLedger.Document { Progress = ParseProgress(document["Progress"]) };
            foreach (var item in document["Entries"].Elements())
            {
                var fields = Object(item, "TypeId", "InstanceId", "SourceId", "SourceCondition", "Condition", "NativeId",
                    "RecordId", "Status", "EverObtained", "EverIntact");
                var id = fields["NativeId"];
                int? nativeId = id.Type == JTokenType.Null ? null :
                    id.Type == JTokenType.Integer && id.TryInt(out var value) ? value :
                    throw new JsonException("收藏原生身份类型无效。");
                result.Entries.Add(new CollectionLedger.Entry
                {
                    TypeId = String(fields, "TypeId"), InstanceId = String(fields, "InstanceId"),
                    SourceId = String(fields, "SourceId"), SourceCondition = String(fields, "SourceCondition"),
                    Condition = String(fields, "Condition"), NativeId = nativeId, RecordId = String(fields, "RecordId"),
                    Status = String(fields, "Status"), EverObtained = Boolean(fields, "EverObtained"),
                    EverIntact = Boolean(fields, "EverIntact")
                });
            }
            Validate(result); return result;
        }
        catch (InvalidOperationException error) { throw new JsonException("收藏身份记录无效。", error); }
    }
    private static Dictionary<string, JToken> Object(JToken element, params string[] names)
    {
        if (element.Type != JTokenType.Object) throw new JsonException("收藏结构必须为对象。");
        var result = new Dictionary<string, JToken>(StringComparer.Ordinal);
        foreach (var field in element.Properties())
            if (!names.Contains(field.Name, StringComparer.Ordinal) || !result.TryAdd(field.Name, field.Value))
                throw new JsonException("收藏结构存在未知或重复字段。");
        if (result.Count != names.Length) throw new JsonException("收藏结构缺少字段。");
        return result;
    }
    private static string String(Dictionary<string, JToken> fields, string key) =>
        fields[key].Type == JTokenType.String ? fields[key].TextValue()! : throw new JsonException("收藏字符串字段无效。");
    private static bool Boolean(Dictionary<string, JToken> fields, string key) =>
        fields[key].Type == JTokenType.Boolean ? fields[key].BoolValue() :
            throw new JsonException("收藏布尔字段无效。");

    private static CollectionProgress.Document ParseProgress(JToken element)
    {
        Exact(element, "Data", "Boxes", "Attempts", "Repaired", "SoldComputers", "MiningDays", "DoctorDays", "Coins", "ScavengeReceipts", "FoodVisits", "BareCaseT3Repaired", "ScavengeDay", "ScavengeCount");
        foreach (var box in element.Required("Boxes").Properties())
        {
            if (!int.TryParse(box.Name, out var id) || id < 0 || box.Name != id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new JsonException("盲盒实物身份键无效。");
            Exact(box.Value, "Tier", "Day", "Reward", "Opened");
        }
        foreach (var name in new[] { "Data", "Boxes", "Attempts", "FoodVisits" }) UniqueObject(element.Required(name));
        foreach (var name in new[] { "Repaired", "SoldComputers", "MiningDays", "DoctorDays", "Coins" })
        {
            var values = element.Required(name).Elements().Select(v => v.IntValue()).ToArray();
            if (values.Distinct().Count() != values.Length) throw new JsonException("收藏进度身份重复。");
        }
        var receipts = element.Required("ScavengeReceipts").Elements().Select(v => v.TextValue()).ToArray();
        if (receipts.Distinct(StringComparer.Ordinal).Count() != receipts.Length) throw new JsonException("拾荒凭据重复。");
        var result = WorkroomJson.Deserialize<CollectionProgress.Document>(element.ToString(Formatting.None)) ?? throw new JsonException("收藏进度为空。");
        return result;
    }
    private static void Exact(JToken element, params string[] names)
    {
        var fields = UniqueObject(element);
        if (fields.Count != names.Length || fields.Any(f => !names.Contains(f, StringComparer.Ordinal)))
            throw new JsonException("收藏进度字段缺失或未知。");
    }
    private static HashSet<string> UniqueObject(JToken element)
    {
        if (element.Type != JTokenType.Object) throw new JsonException("收藏进度必须为对象。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in element.Properties())
            if (!names.Add(field.Name)) throw new JsonException("收藏进度字段重复。");
        return names;
    }

}
