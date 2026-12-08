// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using static PCExpansion.WorkroomItemCodec;

namespace PCExpansion
{
    internal static class ItemSnapshotCodec
    {
        private static readonly string[] SnapshotFields = { "Version", "NativeTarget", "Payload", "Name", "Identifier", "Count", "Value", "Sprite", "Atlas", "Broken", "Orientation", "Flipped", "Footprint", "Nodes" };
        private static readonly string[] NodeFields = { "Uuid", "UniqueId", "Identifier", "Scalars", "State", "ModifiedState", "Features", "SlotItems", "Composition", "Part", "DamageSeed", "Machine", "Effects", "EffectsNull" };
        private static readonly string[] PartFields = { "Version", "Family", "Kind", "Tier", "CapacityGB", "Specification", "Intact", "Current", "Broken" };
        private static readonly string[] MachineFields = { "Version", "Kind", "Body", "Parts" };
        internal static Snapshot ReadSnapshot(string raw) => ReadSnapshot(StoredJson.ParseObject(raw));
        internal static Snapshot ReadSnapshot(JObject raw)
        {
            ValidateSnapshot(raw);
            return SnapshotFrom(raw);
        }
        // A private, parsed save record can be converted after its original graph is validated.
        internal static Snapshot ReadStoredSnapshot(JObject raw, out bool changed)
        {
            ValidateSnapshot(raw);
            changed = CollectionMaterialMigration.NormalizeSnapshot(raw);
            return SnapshotFrom(raw);
        }
        internal static JObject WriteSnapshot(Snapshot value)
        {
            return EncodeSnapshot(value);
        }
        internal static bool EquivalentSnapshots(Snapshot left, Snapshot right)
        {
            // Native equivalence owns its normalization rules. Encoding exists
            // only for this native boundary, never as a second runtime state.
            return ReferenceEquals(left, right) || NativeItemCodec.Equivalent(WriteSnapshot(left), WriteSnapshot(right));
        }
        internal static void ValidateSnapshot(JObject raw)
        {
            RequireSnapshot(raw);
            NativeItemCodec.Validate(raw);
        }
        private static void RequireSnapshot(JObject raw)
        {
            Object(raw, SnapshotFields);
            if (Int(raw, "Version") != 2 || Text(raw, "NativeTarget") != NativeItemCodec.NativeTarget)
                throw Error("快照版本或原生目标未经验证");
            Object(raw["Payload"]);
            foreach (var key in new[] { "Name", "Identifier", "Sprite", "Atlas" }) Text(raw, key);
            Int(raw, "Count"); Long(raw, "Value"); Bool(raw, "Broken"); Int(raw, "Orientation"); Bool(raw, "Flipped");
            var shape = Object(raw["Footprint"], "Width", "Height", "Cells");
            Int(shape, "Width"); Int(shape, "Height"); Convert.FromBase64String(Text(shape, "Cells"));
            foreach (var token in Array(raw["Nodes"]))
            {
                var node = Object(token, NodeFields);
                Long(node, "Uuid"); Int(node, "UniqueId"); Text(node, "Identifier"); Object(node["Scalars"]);
                RequireTags(node["State"]); RequireTags(node["ModifiedState"]); Bool(node, "EffectsNull");
                foreach (var featureToken in Array(node["Features"]))
                {
                    var feature = Object(featureToken, "Scalars", "Fake", "Real");
                    Object(feature["Scalars"]);
                    foreach (var key in new[] { "Fake", "Real" }) if (feature[key]!.Type != JTokenType.Null) Object(feature[key]);
                }
                foreach (var effectToken in Array(node["Effects"]))
                {
                    if (effectToken.Type == JTokenType.Null) continue;
                    var effect = Object(effectToken, "Identifier", "Scalars", "Tags", "Callback", "InitCallback", "EndCallback");
                    Text(effect, "Identifier"); Object(effect["Scalars"]); RequireTags(effect["Tags"]);
                    Bool(effect, "Callback"); Bool(effect, "InitCallback"); Bool(effect, "EndCallback");
                }
                foreach (var item in Array(node["SlotItems"])) RequireSnapshot(Object(item));
                if (node["Composition"]!.Type != JTokenType.Null)
                    foreach (var item in Array(node["Composition"])) RequireSnapshot(Object(item));
                if (node["Part"]!.Type != JTokenType.Null) RequirePart(Object(node["Part"]));
                if (node["DamageSeed"]!.Type != JTokenType.Null) UInt(node, "DamageSeed");
                if (node["Machine"]!.Type != JTokenType.Null) RequireMachine(Object(node["Machine"]));
            }
        }
        private static void RequirePart(JObject part)
        {
            Object(part, PartFields);
            Int(part, "Version"); Text(part, "Family"); Text(part, "Kind"); Int(part, "Tier"); Int(part, "CapacityGB");
            Text(part, "Specification"); Long(part, "Intact"); Long(part, "Current"); Bool(part, "Broken");
        }
        private static void RequireMachine(JObject machine)
        {
            Object(machine, MachineFields); Int(machine, "Version"); Text(machine, "Kind"); RequireSnapshot(Object(machine["Body"]));
            foreach (var token in Array(machine["Parts"]))
            {
                var installed = Object(token, "Kind", "Index", "Item");
                Text(installed, "Kind"); Int(installed, "Index"); RequireSnapshot(Object(installed["Item"]));
            }
        }
        private static void RequireTags(JToken? value)
        {
            foreach (var property in Object(value).Properties()) Object(property.Value);
        }
        private static Snapshot SnapshotFrom(JObject raw) => new Snapshot
        {
            Version = Int(raw, "Version"), NativeTarget = Text(raw, "NativeTarget"), Payload = Object(raw["Payload"]).ToString(Formatting.None),
            Name = Text(raw, "Name"), Identifier = Text(raw, "Identifier"), Count = Int(raw, "Count"), Value = Long(raw, "Value"),
            Sprite = Text(raw, "Sprite"), Atlas = Text(raw, "Atlas"), Broken = Bool(raw, "Broken"),
            Orientation = Int(raw, "Orientation"), Flipped = Bool(raw, "Flipped"),
            Footprint = ShapeFrom(Object(raw["Footprint"])), Nodes = Array(raw["Nodes"]).Select(token => NodeFrom(Object(token))).ToList(),
            Extra = Extra(raw, SnapshotFields)
        };
        private static Shape ShapeFrom(JObject raw) => new Shape
        {
            Width = Int(raw, "Width"), Height = Int(raw, "Height"), Cells = Convert.FromBase64String(Text(raw, "Cells")),
            Extra = Extra(raw, "Width", "Height", "Cells")
        };
        private static Node NodeFrom(JObject raw) => new Node
        {
            Uuid = Long(raw, "Uuid"), UniqueId = Int(raw, "UniqueId"), Identifier = Text(raw, "Identifier"),
            Scalars = Fields(Object(raw["Scalars"])), State = Tags(Object(raw["State"])), ModifiedState = Tags(Object(raw["ModifiedState"])),
            Features = Array(raw["Features"]).Select(token => FeatureFrom(Object(token))).ToList(),
            SlotItems = Array(raw["SlotItems"]).Select(token => SnapshotFrom(Object(token))).ToList(),
            Composition = raw["Composition"]!.Type == JTokenType.Null ? null : Array(raw["Composition"]).Select(token => SnapshotFrom(Object(token))).ToList(),
            Part = raw["Part"]!.Type == JTokenType.Null ? null : PartFrom(Object(raw["Part"])),
            DamageSeed = raw["DamageSeed"]!.Type == JTokenType.Null ? (uint?)null : UInt(raw, "DamageSeed"),
            Machine = raw["Machine"]!.Type == JTokenType.Null ? null : MachineFrom(Object(raw["Machine"])),
            Effects = Array(raw["Effects"]).Select(token => token.Type == JTokenType.Null ? null : EffectFrom(Object(token))).ToList(),
            EffectsNull = Bool(raw, "EffectsNull"), Extra = Extra(raw, NodeFields)
        };
        private static Feature FeatureFrom(JObject raw) => new Feature
        {
            Scalars = Fields(Object(raw["Scalars"])),
            Fake = raw["Fake"]!.Type == JTokenType.Null ? null : Fields(Object(raw["Fake"])),
            Real = raw["Real"]!.Type == JTokenType.Null ? null : Fields(Object(raw["Real"])),
            Extra = Extra(raw, "Scalars", "Fake", "Real")
        };
        private static Effect EffectFrom(JObject raw) => new Effect
        {
            Identifier = Text(raw, "Identifier"), Scalars = Fields(Object(raw["Scalars"])), Tags = Tags(Object(raw["Tags"])),
            Callback = Bool(raw, "Callback"), InitCallback = Bool(raw, "InitCallback"), EndCallback = Bool(raw, "EndCallback"),
            Extra = Extra(raw, "Identifier", "Scalars", "Tags", "Callback", "InitCallback", "EndCallback")
        };
        private static WorkroomComponentParts.PartInfo PartFrom(JObject raw) => new WorkroomComponentParts.PartInfo
        {
            Version = Int(raw, "Version"), Family = Text(raw, "Family"), Kind = Text(raw, "Kind"), Tier = Int(raw, "Tier"),
            CapacityGB = Int(raw, "CapacityGB"), Specification = Text(raw, "Specification"), Intact = Long(raw, "Intact"),
            Current = Long(raw, "Current"), Broken = Bool(raw, "Broken"), Extra = Extra(raw, PartFields)
        };
        private static WorkroomMachineAssembly.MachineInfo MachineFrom(JObject raw)
        {
            var result = new WorkroomMachineAssembly.MachineInfo
            {
                Version = Int(raw, "Version"), Kind = Text(raw, "Kind"), Body = SnapshotFrom(Object(raw["Body"])),
                Parts = Array(raw["Parts"]).Select(token =>
                {
                    var part = Object(token);
                    return new WorkroomMachineAssembly.Installed { Kind = Text(part, "Kind"), Index = Int(part, "Index"),
                        Item = SnapshotFrom(Object(part["Item"])), Extra = Extra(part, "Kind", "Index", "Item") };
                }).ToList(), Extra = Extra(raw, MachineFields)
            };
            MachineBenchmarkRecord.ValidateStored(result);
            return result;
        }
        internal static JObject SnapshotToken(Snapshot value) => EncodeSnapshot(value);
        internal static JObject EncodeSnapshot(Snapshot value) => Merge(value.Extra,
            Pair("Version", value.Version), Pair("NativeTarget", value.NativeTarget), Pair("Payload", StoredJson.ParseObject(value.Payload)),
            Pair("Name", value.Name), Pair("Identifier", value.Identifier), Pair("Count", value.Count), Pair("Value", value.Value),
            Pair("Sprite", value.Sprite), Pair("Atlas", value.Atlas), Pair("Broken", value.Broken), Pair("Orientation", value.Orientation), Pair("Flipped", value.Flipped),
            Pair("Footprint", Merge(value.Footprint.Extra, Pair("Width", value.Footprint.Width), Pair("Height", value.Footprint.Height), Pair("Cells", Convert.ToBase64String(value.Footprint.Cells)))),
            Pair("Nodes", new JArray(value.Nodes.Select(NodeToken))));
        internal static JObject NodeToken(Node node) => Merge(node.Extra,
            Pair("Uuid", node.Uuid), Pair("UniqueId", node.UniqueId), Pair("Identifier", node.Identifier),
            Pair("Scalars", FieldsToken(node.Scalars)), Pair("State", TagsToken(node.State)), Pair("ModifiedState", TagsToken(node.ModifiedState)),
            Pair("Features", new JArray(node.Features.Select(FeatureToken))), Pair("SlotItems", new JArray(node.SlotItems.Select(SnapshotToken))),
            Pair("Composition", node.Composition == null ? JValue.CreateNull() : new JArray(node.Composition.Select(SnapshotToken))),
            Pair("Part", node.Part == null ? JValue.CreateNull() : PartToken(node.Part)), Pair("DamageSeed", node.DamageSeed.HasValue ? new JValue(node.DamageSeed.Value) : JValue.CreateNull()),
            Pair("Machine", node.Machine == null ? JValue.CreateNull() : MachineToken(node.Machine)),
            Pair("Effects", node.Effects == null ? JValue.CreateNull() : new JArray(node.Effects.Select(effect => effect == null ? (JToken)JValue.CreateNull() : EffectToken(effect)))),
            Pair("EffectsNull", node.EffectsNull));
        internal static JObject FeatureToken(Feature value) => Merge(value.Extra,
            Pair("Scalars", FieldsToken(value.Scalars)), Pair("Fake", value.Fake == null ? JValue.CreateNull() : FieldsToken(value.Fake)),
            Pair("Real", value.Real == null ? JValue.CreateNull() : FieldsToken(value.Real)));
        internal static JObject EffectToken(Effect value) => Merge(value.Extra,
            Pair("Identifier", value.Identifier), Pair("Scalars", FieldsToken(value.Scalars)), Pair("Tags", TagsToken(value.Tags)),
            Pair("Callback", value.Callback), Pair("InitCallback", value.InitCallback), Pair("EndCallback", value.EndCallback));
        internal static JObject PartToken(WorkroomComponentParts.PartInfo value) => Merge(value.Extra,
            Pair("Version", value.Version), Pair("Family", value.Family), Pair("Kind", value.Kind), Pair("Tier", value.Tier),
            Pair("CapacityGB", value.CapacityGB), Pair("Specification", value.Specification), Pair("Intact", value.Intact), Pair("Current", value.Current), Pair("Broken", value.Broken));
        internal static JObject MachineToken(WorkroomMachineAssembly.MachineInfo value) => MachineBenchmarkRecord.Include(value, Merge(value.Extra,
            Pair("Version", value.Version), Pair("Kind", value.Kind), Pair("Body", SnapshotToken(value.Body)),
            Pair("Parts", new JArray(value.Parts.Select(part => Merge(part.Extra, Pair("Kind", part.Kind), Pair("Index", part.Index), Pair("Item", SnapshotToken(part.Item))))))));
        internal static JToken ToToken(object? value)
        {
            if (value == null) return JValue.CreateNull();
            if (value is JToken token) return token.DeepClone();
            if (value is Snapshot snapshot) return SnapshotToken(snapshot);
            if (value is WorkroomMachineAssembly.MachineInfo machine) return MachineToken(machine);
            if (value is WorkroomComponentParts.PartInfo part) return PartToken(part);
            if (value is WorkroomComponentParts.ClaimInfo claim) return Merge(claim.Extra, Pair("Version", claim.Version), Pair("Source", claim.Source),
                Pair("Model", claim.Model), Pair("Tier", claim.Tier), Pair("CapacityGB", claim.CapacityGB));
            if (value is WorkroomCrateContents.Document crate) return Merge(crate.Extra, Pair("Version", crate.Version), Pair("Items", new JArray(crate.Items.Select(SnapshotToken))));
            if (value is IEnumerable<Snapshot> snapshots) return new JArray(snapshots.Select(SnapshotToken));
            if (value is string || value is bool || value.GetType().IsPrimitive || value is decimal) return new JValue(value);
            throw new NotSupportedException("未登记的正式工作间JSON类型：" + value.GetType().FullName);
        }
        internal static T? FromToken<T>(JToken token)
        {
            object? value;
            if (typeof(T) == typeof(Snapshot)) value = ReadSnapshot(Object(token));
            else if (typeof(T) == typeof(List<Snapshot>)) value = DistinctSnapshots(Array(token));
            else if (typeof(T) == typeof(WorkroomMachineAssembly.MachineInfo))
            {
                var raw = Object(token); RequireMachine(raw);
                NativeItemCodec.Validate(Object(raw["Body"]));
                var identities = new HashSet<int>(NativeItemCodec.Identities(Object(raw["Body"])));
                foreach (var part in Array(raw["Parts"]))
                {
                    var item = Object(part["Item"]); NativeItemCodec.Validate(item);
                    foreach (var id in NativeItemCodec.Identities(item)) if (!identities.Add(id)) throw Error("内部封套含重复原物身份");
                }
                value = MachineFrom(raw);
            }
            else if (typeof(T) == typeof(WorkroomComponentParts.PartInfo))
            { var raw = Object(token); RequirePart(raw); value = PartFrom(raw); }
            else if (typeof(T) == typeof(WorkroomComponentParts.ClaimInfo))
            {
                var raw = Object(token, "Version", "Source", "Model", "Tier", "CapacityGB");
                value = new WorkroomComponentParts.ClaimInfo { Version = Int(raw, "Version"), Source = Text(raw, "Source"), Model = Text(raw, "Model"),
                    Tier = Int(raw, "Tier"), CapacityGB = Long(raw, "CapacityGB"), Extra = Extra(raw, "Version", "Source", "Model", "Tier", "CapacityGB") };
            }
            else if (typeof(T) == typeof(WorkroomCrateContents.Document))
            {
                var raw = Object(token, "Version", "Items");
                if (Int(raw, "Version") != 1) throw Error("箱内容版本无效");
                value = new WorkroomCrateContents.Document { Version = 1, Items = DistinctSnapshots(Array(raw["Items"])), Extra = Extra(raw, "Version", "Items") };
            }
            else if (typeof(JToken).IsAssignableFrom(typeof(T))) value = token.DeepClone();
            else if (typeof(T) == typeof(string)) value = token.Type == JTokenType.Null ? null : token.Type == JTokenType.String ? token.Value<string>() : throw Error("字符串封套类型无效");
            else throw new NotSupportedException("未登记的正式工作间JSON类型：" + typeof(T).FullName);
            return (T?)value;
        }
        private static List<Snapshot> DistinctSnapshots(JArray items, HashSet<int>? identities = null)
        {
            var owned = identities ?? new HashSet<int>(); var result = new List<Snapshot>();
            foreach (var token in items)
            {
                var item = ReadSnapshot(Object(token));
                foreach (var id in WorkroomItemCodec.Identities(item)) if (!owned.Add(id)) throw Error("内部封套含重复原物身份");
                result.Add(item);
            }
            return result;
        }
        private static Dictionary<string, JToken> Fields(JObject value) => value.Properties().ToDictionary(p => p.Name, p => p.Value.DeepClone(), StringComparer.Ordinal);
        internal static Dictionary<string, Dictionary<string, JToken>> Tags(JObject value) => value.Properties().ToDictionary(p => p.Name, p => Fields(Object(p.Value)), StringComparer.Ordinal);
        private static JObject FieldsToken(Dictionary<string, JToken> value) => new JObject(value.Select(p => new JProperty(p.Key, p.Value.DeepClone())));
        private static JObject TagsToken(Dictionary<string, Dictionary<string, JToken>> value) => new JObject(value.Select(p => new JProperty(p.Key, FieldsToken(p.Value))));
        internal static JObject Extra(JObject value, params string[] known)
        {
            var names = new HashSet<string>(known, StringComparer.Ordinal);
            return new JObject(value.Properties().Where(p => !names.Contains(p.Name)).Select(p => new JProperty(p.Name, p.Value.DeepClone())));
        }
        internal static JProperty Pair(string key, object? value) => new JProperty(key, value);
        internal static JObject Merge(JObject extra, params JProperty[] fields)
        {
            var result = (JObject)extra.DeepClone();
            foreach (var field in fields)
            {
                if (result.Property(field.Name, StringComparison.Ordinal) != null) throw Error("未知字段覆盖必要字段：" + field.Name);
                result.Add(field);
            }
            return result;
        }
        internal static JObject Object(JToken? token, params string[] required)
        {
            var value = token as JObject ?? throw Error("记录字段必须为对象");
            foreach (var name in required) if (value.Property(name, StringComparison.Ordinal) == null) throw Error("记录缺少字段：" + name);
            return value;
        }
        internal static JArray Array(JToken? token) => token as JArray ?? throw Error("记录字段必须为数组");
        internal static string Text(JObject value, string key) => value[key]?.Type == JTokenType.String ? value[key]!.Value<string>()! : throw Error("字符串字段无效：" + key);
        internal static int Int(JObject value, string key) => value[key]?.Type == JTokenType.Integer ? value[key]!.Value<int>() : throw Error("整数字段无效：" + key);
        internal static long Long(JObject value, string key) => value[key]?.Type == JTokenType.Integer ? value[key]!.Value<long>() : throw Error("长整数字段无效：" + key);
        internal static uint UInt(JObject value, string key) => value[key]?.Type == JTokenType.Integer ? value[key]!.Value<uint>() : throw Error("种子字段无效：" + key);
        internal static bool Bool(JObject value, string key) => value[key]?.Type == JTokenType.Boolean ? value[key]!.Value<bool>() : throw Error("布尔字段无效：" + key);
        internal static InvalidOperationException Error(string text) => new InvalidOperationException(text + "；原记录保留，拒绝发布。");
        internal static Snapshot FromCaptured(JObject raw)
        {
            RequireSnapshot(raw);
            return SnapshotFrom(raw);
        }

        internal static string ReorientPayload(string payload, int previous, int orientation)
        {
            if (previous < 0 || previous > 3 || orientation < 0 || orientation > 3) throw new InvalidOperationException("物品方向无效。");
            StoredJson.ParseObject(payload);
            const string path = "saveItems[0].itemModifiedShape.<orientation>k__BackingField";
            using (var input = new StringReader(payload))
            using (var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None, MaxDepth = 512 })
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.PropertyName || reader.Path != path) continue;
                    if (!reader.Read() || reader.TokenType != JsonToken.Integer || Convert.ToInt32(reader.Value, CultureInfo.InvariantCulture) != previous)
                        throw new InvalidOperationException("保存形状方向与快照不一致。");
                    var lineStart = 0; var line = 1;
                    for (var i = 0; i < payload.Length && line < reader.LineNumber; i++)
                    {
                        if (payload[i] != '\r' && payload[i] != '\n') continue;
                        if (payload[i] == '\r' && i + 1 < payload.Length && payload[i + 1] == '\n') i++;
                        line++; lineStart = i + 1;
                    }
                    var end = lineStart + reader.LinePosition;
                    if (end <= 0 || end > payload.Length || payload[end - 1] != (char)('0' + previous))
                        throw new InvalidOperationException("无法确认保存方向的原文位置。");
                    var start = end - 1;
                    if (start > 0 && payload[start - 1] == '-') start--;
                    if (start > 0 && payload[start - 1] != ':' && !char.IsWhiteSpace(payload[start - 1]))
                        throw new InvalidOperationException("保存方向不是十进制整数原文。");
                    return payload.Substring(0, start) + orientation.ToString(CultureInfo.InvariantCulture) + payload.Substring(end);
                }
            throw new InvalidOperationException("物品保存形状缺少方向字段。");
        }

        internal const int MaxDecodedBytes = StoredJson.MaxDecodedBytes;
        internal static string Encode<T>(T value) => StoredJson.Encode(ToToken(value));
        internal static string DecodeJson(string raw) => StoredJson.DecodeJson(raw);
        internal static T? Decode<T>(string raw) => FromToken<T>(StoredJson.Parse(raw));
        internal static void Detach(Snapshot snapshot)
        {
            var raw = SnapshotToken(snapshot);
            NativeItemCodec.Detach(raw);
            var detached = ReadSnapshot(raw);
            snapshot.Payload = detached.Payload; snapshot.Nodes = detached.Nodes;
            ItemSnapshotFacts.Invalidate(snapshot);
        }
        internal static string ExpandPayload(Snapshot snapshot) => NativeItemCodec.ExpandPayload(WriteSnapshot(snapshot)).ToString(Formatting.None);
        internal static Dictionary<string, Dictionary<string, JToken>> ExpandState(Node node, Dictionary<string, Dictionary<string, JToken>> source)
        {
            // The host has validated the snapshot at the restore boundary.
            // This is the codec's node mapping, with no synthetic native graph.
            var mapped = NodeToken(node);
            mapped["State"] = new JObject(source.Select(tag => new JProperty(tag.Key,
                new JObject(tag.Value.Select(field => new JProperty(field.Key, field.Value.DeepClone()))))));
            var expanded = NativeItemCodec.ExpandedState(mapped, "State");
            return expanded.Properties().ToDictionary(tag => tag.Name,
                tag => ((JObject)tag.Value).Properties().ToDictionary(field => field.Name, field => field.Value.DeepClone(), StringComparer.Ordinal), StringComparer.Ordinal);
        }
    }
}
