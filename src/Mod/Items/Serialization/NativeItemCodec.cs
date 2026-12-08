using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using PCExpansion.FormalR02;
using static PCExpansion.StoredJson;

namespace PCExpansion
{
    // Native graph JSON stays at the JsonUtility boundary. The detached tree owns
    // every internal item; display summaries never substitute for these records.
    internal static class NativeItemCodec
    {
        [ThreadStatic] private static int quietMachineDepth;

        private readonly struct QuietMachineScope : IDisposable
        {
            private readonly bool active;
            internal QuietMachineScope(bool active) { this.active = active; if (active) quietMachineDepth++; }
            public void Dispose() { if (active) quietMachineDepth--; }
        }

        [HarmonyLib.HarmonyPatch(typeof(AudioManager), nameof(AudioManager.Play3), new[] { typeof(string) })]
        private static class MachineSlotSound
        {
            private static bool Prefix(string __0) => quietMachineDepth == 0 ||
                __0 is not ("battery_insert" or "battery_removed" or "module_insert" or "module_remove");
        }

        internal const string CompositionTag = "PCREPAIR_COMPONENT_COMPOSITION_V3";
        internal const string MachineTag = "PCREPAIR_MACHINE_ASSEMBLY_V3";
        internal const string CrateTag = "PCREPAIR_CRATE_CONTENTS_V1";
        internal const string PartTag = "PCREPAIR_COMPONENT_PART_STATE_V1";
        internal const string SeedTag = "PCREPAIR_COMPONENT_DAMAGE_SEED_V1";
        private static readonly string[] AssemblyTags = { MachineTag, CompositionTag, CrateTag };
        private static readonly FieldInfo Heap = RequiredField(typeof(SaveManager).GetField("itemHeap", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly), "itemHeap");
        private static readonly FieldInfo Dict = RequiredField(typeof(SaveManager).GetField("itemDict", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly), "itemDict");
        private static readonly FieldInfo Uuid = RequiredField(typeof(SaveManager).GetField("currentUUID", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly), "currentUUID");
        private static readonly FieldInfo TagString = RequiredField(typeof(TagState).GetField("internalValueString", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly), "internalValueString");
        internal const string NativeTarget = "DD313F73681D5146581F5DC6F981AEC22E925C4602CD93C1E99FDEE2D38F9152";
        private static readonly Dictionary<Type, Dictionary<string, MemberInfo>> Members = new Dictionary<Type, Dictionary<string, MemberInfo>>();
        internal sealed class Candidate
        {
            internal GameItem Root = null!;
            internal List<GameItem> Nodes = new List<GameItem>();
            internal readonly WorkroomStorage Custodian;
            internal readonly PlayerStore Owner;
            internal readonly string Run;
            internal readonly int Slot;
            internal bool Cleaned;
            internal readonly HashSet<GameItem> Destroyed = new HashSet<GameItem>();
            internal readonly HashSet<GameItem> UncertainDestroy = new HashSet<GameItem>();
            internal Candidate(PlayerStore owner) { Custodian = WorkroomDriver.Current?.Storage ?? throw Error("候选没有原库存拥有者"); Owner = owner; Run = owner.runID; Slot = owner.saveSlotId; }
            internal bool SameOwner => PlayerStore.HasInstance && ReferenceEquals(PlayerStore.Instance, Owner) && Owner.runID == Run && Owner.saveSlotId == Slot;
        }

        private const string CollectionPrefix = "pcrepair.collection.";
        private const string CollectionMarker = "PCREPAIR_COLLECTION", CollectionBroken = "PCREPAIR_COLLECTION_BROKEN";
        [ThreadStatic] private static CandidateDestroyLease? candidateDestruction;
        private static bool CollectionTagActive(JObject state, string tag) => (bool?)state[tag]?["valueEnabled"] == true;
        private static void ValidateCollectionIdentity(JObject node)
        {
            var id = (string)node["Identifier"]!; var state = (JObject)node["State"]!;
            var gallery = GalleryCatalog.IsItem(id);
            if (gallery || id.StartsWith(GalleryCatalog.Prefix, StringComparison.Ordinal) ||
                CollectionTagActive(state, GalleryItemDefinitions.MarkerTag) || CollectionTagActive(state, GalleryItemDefinitions.ExhibitTag))
            {
                if (!gallery || !CollectionTagActive(state, GalleryItemDefinitions.MarkerTag) ||
                    CollectionTagActive(state, GalleryItemDefinitions.ExhibitTag) != (id != GalleryCatalog.BoxId) ||
                    CollectionTagActive(state, CollectionMarker) || node["Machine"] is JObject || node["Part"] is JObject ||
                    node["Composition"] is JArray || ((JArray)node["SlotItems"]!).Count != 0)
                    throw Error("旗舰藏品或封盒的身份、标记或原物结构不符");
                return;
            }
            var definition = CollectionCatalog.Find(id);
            if (definition == null)
            {
                if (id.StartsWith(CollectionPrefix, StringComparison.Ordinal) || CollectionTagActive(state, CollectionMarker))
                    throw new InvalidOperationException("未知收藏身份或收藏标签与型号不符，保留原记录。");
                return;
            }
            if (!CollectionTagActive(state, CollectionMarker) || CollectionTagActive(state, CollectionBroken) != CollectionCatalog.IsBroken(id))
                throw new InvalidOperationException("收藏身份标签或破损状态与型号不符。");
            if (node["Part"] is JObject || node["Composition"] is JArray || ((JArray)node["SlotItems"]!).Count != 0)
                throw new InvalidOperationException("收藏实物不能伪装为可消耗部件或物资箱。");
        }
        private static IDisposable AllowCandidateDestroy(GameItem item, PlayerStore owner) => new CandidateDestroyLease(item, owner);
        internal static bool CandidateDestroyAllowed(GameItem target) => candidateDestruction?.Allows(target) == true;
        private sealed class CandidateDestroyLease : IDisposable
        {
            private readonly CandidateDestroyLease? previous = candidateDestruction;
            private readonly GameItem item;
            private readonly PlayerStore owner;
            private readonly string run;
            private readonly int slot;
            internal CandidateDestroyLease(GameItem item, PlayerStore owner)
            { this.item = item; this.owner = owner; run = owner.runID; slot = owner.saveSlotId; candidateDestruction = this; }
            internal bool Allows(GameItem target) => ReferenceEquals(item, target) && PlayerStore.HasInstance &&
                ReferenceEquals(PlayerStore.Instance, owner) && owner.runID == run && owner.saveSlotId == slot;
            public void Dispose() { candidateDestruction = previous; }
        }

        private sealed class HeapLease : IDisposable
        {
            private readonly object? heap = Heap.GetValue(null), dict = Dict.GetValue(null), uuid = Uuid.GetValue(null);
            private readonly string json = SaveManager.saveJson;
            private readonly PlayerStore owner;
            private readonly List<ItemFeature> features;
            internal HeapLease(PlayerStore store)
            {
                owner = store; features = store.savedItemFeatureList;
                try
                {
                    Heap.SetValue(null, new Dictionary<GameItem, long>());
                    Dict.SetValue(null, new Dictionary<long, GameItem>());
                    Uuid.SetValue(null, 0L);
                    SaveManager.saveJson = "";
                    owner.savedItemFeatureList = new List<ItemFeature>();
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            {
                Heap.SetValue(null, heap); Dict.SetValue(null, dict); Uuid.SetValue(null, uuid);
                SaveManager.saveJson = json; owner.savedItemFeatureList = features;
            }
        }

        internal static JObject Capture(GameItem root) => Capture(root, out _);
        internal static JObject Capture(GameItem root, out List<GameItem> liveNodes)
        {
            liveNodes = new List<GameItem>();
            var owner = CurrentStore();
            if (root == null || root.unitCount <= 0) throw Error("无效物品");
            using (var lease = new HeapLease(owner))
            {
                var saved = SaveManager.EncodeNodes(root);
                var heap = (Dictionary<GameItem, long>)Heap.GetValue(null)!;
                if (saved == null || saved.Count == 0 || !heap.TryGetValue(root, out var rootUuid)) throw Error("物品图为空");
                var index = saved.FindIndex(n => n.uuid == rootUuid);
                if (index < 0) throw Error("物品图根缺失");
                if (index != 0) { var first = saved[index]; saved.RemoveAt(index); saved.Insert(0, first); }
                var byUuid = heap.ToDictionary(p => p.Value, p => p.Key);
                var nodes = new JArray();
                var parsedAssembly = new Dictionary<string, JToken>(StringComparer.Ordinal);
                foreach (var native in saved)
                {
                    if (!byUuid.TryGetValue(native.uuid, out var live) || live.identifier != native.identifier) throw Error("物品图身份不一致");
                    liveNodes.Add(live);
                    var node = new JObject
                    {
                        ["Uuid"] = native.uuid, ["UniqueId"] = live.uniqueId, ["Identifier"] = live.identifier,
                        ["Scalars"] = Scalars(live, typeof(GameItem)), ["State"] = Tags(live.state), ["ModifiedState"] = Tags(live.modifiedState),
                        ["Features"] = Features(live), ["Effects"] = Effects(live), ["EffectsNull"] = live.effects == null,
                        ["SlotItems"] = new JArray(), ["Composition"] = JValue.CreateNull(), ["Part"] = JValue.CreateNull(),
                        ["DamageSeed"] = JValue.CreateNull(), ["Machine"] = JValue.CreateNull()
                    };
                    if (Active(node["State"], PartTag)) node["Part"] = ParseObject(ReadTag(live, PartTag));
                    if (Active(node["State"], SeedTag))
                    {
                        if (!uint.TryParse(ReadTag(live, SeedTag), NumberStyles.None, CultureInfo.InvariantCulture, out var seed)) throw Error("损坏种子无效");
                        node["DamageSeed"] = seed;
                    }
                    foreach (var tag in AssemblyTags)
                    {
                        if (!Active(node["State"], tag)) continue;
                        var raw = ReadTag(live, tag);
                        if (!parsedAssembly.TryGetValue(raw, out var data))
                            parsedAssembly.Add(raw, data = Parse(raw));
                        if (tag == MachineTag) node["Machine"] = RequireObject(data, "机器封套");
                        else if (tag == CompositionTag) node["Composition"] = RequireArray(data, "组成封套");
                        else
                        {
                            var envelope = RequireObject(data, "箱内容封套");
                            if (Int(envelope, "Version") != 1) throw Error("箱内容版本无效");
                            node["SlotItems"] = RequireArray(envelope["Items"], "箱内容").DeepClone();
                        }
                    }
                    nodes.Add(node);
                }
                var shape = root.modifiedShape ?? root.shape;
                var result = new JObject
                {
                    ["Version"] = 2, ["NativeTarget"] = NativeTarget,
                    ["Payload"] = ParseObject(JsonUtility.ToJson(new SaveState { saveItems = saved })),
                    ["Identifier"] = root.identifier, ["Name"] = NativeItemInteraction.NameForCapture(root), ["Count"] = root.unitCount,
                    ["Value"] = root.unitValue, ["Sprite"] = root.spritePath ?? "", ["Atlas"] = root.spriteAtlasPath ?? "",
                    ["Broken"] = root.IsTag("PCREPAIR_BROKEN") || root.IsTag("BROKEN_MACHINE"),
                    ["Orientation"] = shape.orientation, ["Flipped"] = shape.flipped,
                    ["Footprint"] = Footprint(shape), ["Nodes"] = nodes
                };
                DetachCaptured(result, parsedAssembly);
                Validate(result);
                return result;
            }
        }

        internal static Candidate Restore(JObject snapshot)
        {
            using var slotSounds = new QuietMachineScope(BatchServiceWorkroomHost.IsMachine((string)snapshot["Identifier"]!));
            using var restoration = PCExpansion.ItemSetup.EnterRehydration();
            PlayerStore owner;
            SaveState native;
            {
#if FORMAL_WORKROOM
                using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.RestorePrepare);
#endif
                Validate(snapshot);
                RequireFactories(snapshot);
                owner = CurrentStore();
                native = JsonUtility.FromJson<SaveState>(ExpandPayload(snapshot).ToString(Formatting.None));
                if (native == null || native.saveItems == null) throw Error("原生物品图为空");
            }
            var candidate = new Candidate(owner);
            using (var lease = new HeapLease(owner))
            {
                try
                {
                    {
#if FORMAL_WORKROOM
                        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.RestoreDecode);
#endif
                        candidate.Root = SaveManager.DecodeNodes(native.saveItems);
                        var dict = (Dictionary<long, GameItem>)Dict.GetValue(null)!;
                        foreach (var saved in native.saveItems)
                        {
                            if (!dict.TryGetValue(saved.uuid, out var item) || item == null || item.identifier != saved.identifier) throw Error("物品定义或子图缺失");
                            candidate.Nodes.Add(item);
                        }
                    }
                    if (!candidate.SameOwner) throw Error("解码期间会话变化");
                    if (candidate.Nodes.Count == 0 || !ReferenceEquals(candidate.Root, candidate.Nodes[0])) throw Error("物品图根不一致");
                    {
#if FORMAL_WORKROOM
                        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.RestoreCallbacks);
#endif
                        foreach (var item in candidate.Nodes)
                        {
                            MachineHelper.LoadUpgrade(item); SpriteHelper.UpdateWaterContainerSprite(item);
                            GeneralHelper.LoadLockItem(item); GeneralHelper.LoadNonOwnedToolTag(item); GeneralHelper.LoadHazardousWasteTag(item);
                            LockHelper.LoadLockedContainer(item); MachineBrokenHelper.LoadBrokenMachine(item);
                            MachineHelper.OnLoad(item); MachineTurboBoosterAdv.LoadTurboBoostEligibleTag(item);
                            item.onLoaded?.Invoke(item);
                        }
                    }
                    if (!candidate.SameOwner) throw Error("物品加载回调期间会话变化");
                    {
#if FORMAL_WORKROOM
                        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.RestoreApply);
#endif
                        var nodes = RequireArray(snapshot["Nodes"], "节点");
                        for (var i = 0; i < candidate.Nodes.Count; i++)
                        {
                            ApplyNode(candidate.Nodes[i], native.saveItems[i], (JObject)nodes[i]);
                        }
                    }
                    {
#if FORMAL_WORKROOM
                        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.RestoreVerify);
#endif
                        var actual = Capture(candidate.Root);
                        if (!Equivalent(snapshot, actual))
                            throw Error("恢复后完整物品信息不一致：" + DescribeDifference(snapshot, actual));
                    }
                    // Saved state is restored and strictly verified before current derived trade rules apply.
                    foreach (var item in candidate.Nodes) ComponentNative.RemoveIneligibleContraband(item);
                    return candidate;
                }
                catch
                {
                    var dict = (Dictionary<long, GameItem>)Dict.GetValue(null)!;
                    foreach (var item in dict.Values)
                        if (item != null && !candidate.Nodes.Contains(item)) candidate.Nodes.Add(item);
                    Destroy(candidate);
                    throw;
                }
            }
        }

        // Restore extra instance state on an already decoded original. This
        // never allocates an item or substitutes an absent native inventory.
        // Only NativeLiveItems calls this after validating the complete private document.
        internal static void ApplyValidatedOnto(JObject snapshot, GameItem root)
        {
            var owner = CurrentStore();
            using var lease = new HeapLease(owner);
            var actual = SaveManager.EncodeNodes(root);
            var heap = (Dictionary<GameItem, long>)Heap.GetValue(null)!;
            var actualNodes = actual.ToDictionary(x => x.uniqueId);
            var actualByUuid = actual.ToDictionary(x => x.uuid);
            var liveByUuid = heap.ToDictionary(x => x.Value, x => x.Key);
            var savedItems = RequireArray(snapshot["Payload"]!["saveItems"], "保存图");
            var savedByUuid = savedItems.Cast<JObject>().ToDictionary(x => Long(x, "uuid"));
            var expected = JsonUtility.FromJson<SaveState>(ExpandPayload(snapshot).ToString(Formatting.None));
            if (actual.Count != savedItems.Count || root.uniqueId != Int((JObject)RequireArray(snapshot["Nodes"], "节点")[0], "UniqueId"))
                throw Error("附加状态的实际原图或根身份不符");
            var map = new List<GameItem>();
            foreach (var token in savedItems)
            {
                var saved = (JObject)token; var identity = Int(saved, "uniqueId");
                if (!actualNodes.TryGetValue(identity, out var native) || native.identifier != Text(saved, "identifier") ||
                    native.unitCount != Int(saved, "unitCount") || native.childItems.Count != RequireArray(saved["childItems"], "子图").Count)
                    throw Error("附加状态缺少同一实际原物");
                var children = RequireArray(saved["childItems"], "子图");
                for (var i = 0; i < children.Count; i++)
                    if (!actualByUuid.TryGetValue(native.childItems[i], out var child) ||
                        child.uniqueId != Int(savedByUuid[children[i]!.Value<long>()], "uniqueId"))
                        throw Error("附加状态与原生子图归属不符");
                var encoded = ParseObject(JsonUtility.ToJson(native));
                foreach (var key in new[] { "itemShape", "itemModifiedShape", "childItemInventoryNode" })
                    if (!JToken.DeepEquals(saved[key], encoded[key])) throw Error("附加状态与原生形状/槽位不符");
                map.Add(liveByUuid[native.uuid]);
            }
            var nodes = RequireArray(snapshot["Nodes"], "节点");
            for (var i = 0; i < map.Count; i++) ApplyNode(map[i], expected.saveItems[i], (JObject)nodes[i]);
            if (!Equivalent(snapshot, Capture(root))) throw Error("附加状态恢复后完整核对不符");
        }

        internal static void ApplyNode(GameItem item, SaveItemNode saved, JObject node)
        {
            item.SetShape(saved.itemShape.Build()); item.modifiedShape = saved.itemModifiedShape.Build();
            item.RemoveAllGameItemType(); foreach (var type in saved.itemTypes) item.SetGameItemType(type);
            ApplyScalars(item, typeof(GameItem), RequireObject(node["Scalars"], "标量"));
            ExpandedStates(node, out var state, out var modifiedState);
            item.state = RestoreTags(state);
            item.modifiedState = RestoreTags(modifiedState);
            item.itemFeatures = RestoreFeatures(RequireArray(node["Features"], "特性"));
            item.effects = RestoreEffects(node); item.SetSpriteQuick(item.spriteAtlasPath, item.spritePath);
        }

        internal static void Destroy(Candidate candidate)
        {
            if (candidate.Cleaned) return;
            using var slotSounds = new QuietMachineScope(candidate.Root != null && BatchServiceWorkroomHost.IsMachine(candidate.Root.identifier));
            try { DestroyCore(candidate); }
            catch { candidate.Custodian.RetainCandidateCleanup(candidate); throw; }
            candidate.Custodian.CompleteCandidateCleanup(candidate);
        }

        private static void DestroyCore(Candidate candidate)
        {
            if (!candidate.SameOwner) throw Error("候选属于旧会话，禁止销毁");
            // A root may be unset when decode failed after allocating children.
            var nodes = candidate.Nodes.ToList();
            if (candidate.Root != null && !nodes.Contains(candidate.Root)) nodes.Insert(0, candidate.Root);
            var set = new HashSet<GameItem>(nodes);
            foreach (var item in nodes)
            {
                if (candidate.Destroyed.Contains(item)) continue;
                if (candidate.UncertainDestroy.Contains(item) || item is GameItemElement element && element.IsDestroyed())
                    throw Error("原生销毁已开始但未确认完成，保留清理屏障");
                if (item.parentInventory != null)
                {
                    var parent = item.parentInventory.GetParentItem();
                    if (parent == null || !set.Contains(parent) || !item.parentInventory.childItems.Contains(item)) throw Error("候选已归真实库存，禁止销毁");
                }
            }
            Exception? failure = null;
            for (var i = nodes.Count - 1; i >= 0; i--)
            {
                var item = nodes[i];
                if (candidate.Destroyed.Contains(item)) continue;
                try
                {
                    using (AllowCandidateDestroy(item, candidate.Owner)) item.Destroy();
                    candidate.Destroyed.Add(item);
                }
                catch (Exception ex) { candidate.UncertainDestroy.Add(item); failure = failure ?? ex; }
            }
            if (failure != null) throw new InvalidOperationException("候选清理未完成，须保留并阻止保存", failure);
            candidate.Cleaned = true;
        }

        internal static void Validate(JObject snapshot)
        {
            ValidateSnapshot(snapshot, new HashSet<int>());
        }

        private static void ValidateSnapshot(JObject snapshot, HashSet<int> identities)
        {
            if (Int(snapshot, "Version") != 2 || Text(snapshot, "Identifier").Length == 0 || Int(snapshot, "Count") <= 0) throw Error("快照版本或型号数量无效");
            // No unproven cross-runtime reinterpretation of native graph fields.
            if (Text(snapshot, "NativeTarget") != NativeTarget) throw Error("快照原生目标尚未验证");
            var nodes = RequireArray(snapshot["Nodes"], "节点");
            var payload = RequireObject(snapshot["Payload"], "Payload");
            var native = RequireArray(payload["saveItems"], "原生节点");
            if (nodes.Count == 0 || nodes.Count != native.Count) throw Error("图节点数量不一致");
            var uuids = new HashSet<long>(); var edges = new Dictionary<long, List<long>>();
            foreach (var token in nodes)
            {
                var node = RequireObject(token, "节点");
                if (!uuids.Add(Long(node, "Uuid")) || !identities.Add(Int(node, "UniqueId"))) throw Error("节点身份重复");
            }
            var incoming = uuids.ToDictionary(n => n, n => 0);
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = (JObject)nodes[i]; var saved = RequireObject(native[i], "原生节点");
                var scalars = RequireObject(node["Scalars"], "标量");
                if (Long(node, "Uuid") != Long(saved, "uuid") || Int(node, "UniqueId") != Int(saved, "uniqueId") || Text(node, "Identifier") != Text(saved, "identifier") || Int(scalars, "unitCount") != Int(saved, "unitCount")) throw Error("图身份或数量不一致");
                foreach (var key in new[] { "unitValue", "unitBaseValue", "lateUnitValue", "backupUnitValue" })
                    if (Long(scalars, key) != Long(saved, key)) throw Error("图价格字段不一致");
                ValidateScalars(scalars, typeof(GameItem));
                ValidateTags(RequireObject(node["State"], "状态")); ValidateTags(RequireObject(node["ModifiedState"], "修改状态"));
                foreach (var featureToken in RequireArray(node["Features"], "特性"))
                {
                    var feature = RequireObject(featureToken, "特性"); ValidateScalars(RequireObject(feature["Scalars"], "特性字段"), typeof(ItemFeature));
                    foreach (var key in new[] { "Fake", "Real" })
                    { var condition = OptionalObject(feature[key], "特性条件"); if (condition != null) ValidateScalars(condition, typeof(ItemCondition)); }
                }
                var effects = RequireArray(node["Effects"], "效果");
                if (Bool(node, "EffectsNull") && effects.Count != 0) throw Error("效果null状态不一致");
                foreach (var effectToken in effects)
                    if (effectToken.Type != JTokenType.Null)
                    {
                        var effect = RequireObject(effectToken, "效果"); Text(effect, "Identifier"); ValidateScalars(RequireObject(effect["Scalars"], "效果标量"), typeof(CombatAbilityEffect)); ValidateTags(RequireObject(effect["Tags"], "效果标签"));
                        Bool(effect, "Callback"); Bool(effect, "InitCallback"); Bool(effect, "EndCallback");
                    }
                ShapeFootprint(RequireObject(saved["itemShape"], "形状"));
                var footprint = ShapeFootprint(RequireObject(saved["itemModifiedShape"], "修改形状"));
                if (i == 0 && (Text(snapshot, "Identifier") != Text(node, "Identifier") || Int(snapshot, "Count") != Int(scalars, "unitCount") || Long(snapshot, "Value") != Long(scalars, "unitValue") || !Equal(footprint, snapshot["Footprint"]) || Int(snapshot, "Orientation") != Int((JObject)saved["itemModifiedShape"]!, "<orientation>k__BackingField") || Bool(snapshot, "Flipped") != Bool((JObject)saved["itemModifiedShape"]!, "<flipped>k__BackingField"))) throw Error("根元数据与原生图不一致");
                var children = RequireArray(saved["childItems"], "子节点"); var inventories = RequireArray(saved["childItemInventoryNode"], "子库存索引");
                if (children.Count != inventories.Count || inventories.Any(t => t.Type != JTokenType.Integer)) throw Error("子库存索引无效");
                var types = RequireArray(saved["itemTypes"], "物品类型"); if (types.Any(t => t.Type != JTokenType.String)) throw Error("物品类型无效");
                var targets = new List<long>();
                foreach (var child in children)
                {
                    if (child.Type != JTokenType.Integer || !incoming.ContainsKey(child.Value<long>())) throw Error("图子节点缺失");
                    var id = child.Value<long>(); incoming[id]++; targets.Add(id);
                }
                edges.Add(Long(node, "Uuid"), targets);
                ValidateNested(node, identities);
                if (i == 0 && node["Part"] is JObject rootPart && (Long(rootPart, "Current") != Long(snapshot, "Value") || Bool(rootPart, "Broken") != Bool(snapshot, "Broken"))) throw Error("子件根价格或损坏元数据不一致");
                if (i == 0 && node["Machine"] is JObject rootMachine)
                {
                    var parts = RequireArray(rootMachine["Parts"], "安装件");
                    var total = Long(RequireObject(rootMachine["Body"], "本体"), "Value");
                    foreach (var installed in parts) total = checked(total + Long(RequireObject(installed["Item"], "内部件"), "Value"));
                    if (total != Long(snapshot, "Value") || (SnapshotBroken((JObject)rootMachine["Body"]!) || parts.Any(p => SnapshotBroken((JObject)p["Item"]!))) != Bool(snapshot, "Broken")) throw Error("机器根价值或损坏元数据不一致");
                }
                foreach (var tag in AssemblyTags) CheckReference(node, saved, tag);
            }
            var root = Long((JObject)nodes[0], "Uuid");
            if (incoming[root] != 0 || incoming.Any(p => p.Key != root && p.Value != 1)) throw Error("图重复归属");
            var seen = new HashSet<long>(); var todo = new Stack<long>(); todo.Push(root);
            while (todo.Count != 0) { var id = todo.Pop(); if (!seen.Add(id)) throw Error("物品图循环"); foreach (var child in edges[id]) todo.Push(child); }
            if (seen.Count != nodes.Count) throw Error("物品图不完整");
        }

        private static void ValidateNested(JObject node, HashSet<int> identities)
        {
            ValidateCollectionIdentity(node);
            var slots = RequireArray(node["SlotItems"], "箱内容");
            var composition = OptionalArray(node["Composition"], "组成"); var machine = OptionalObject(node["Machine"], "机器");
            if ((slots.Count > 0 ? 1 : 0) + (composition != null ? 1 : 0) + (machine != null ? 1 : 0) > 1) throw Error("嵌套封套冲突");
            var part = OptionalObject(node["Part"], "子件");
            if (part != null)
            {
                if (Int(part, "Version") != 3 || Long(part, "Intact") < 0 || Long(part, "Current") < 0 || Int(part, "CapacityGB") < 0 || Text(part, "Family").Length == 0 || Text(part, "Kind").Length == 0) throw Error("子件元数据无效");
                Int(part, "Tier"); Text(part, "Specification"); Bool(part, "Broken");
                if (!PCExpansion.WorkroomComponentTemplates.TryPart(Text(node, "Identifier"), out var family, out var kind, out var tier) || Text(part, "Family") != family.Key || Text(part, "Kind") != kind || Int(part, "Tier") != tier) throw Error("子件型号与元数据不符");
                var definition = PCExpansion.WorkroomComponentTemplates.Definition(Text(node, "Identifier"));
                if (Int(part, "CapacityGB") != definition.CapacityGB || Text(part, "Specification") != definition.Specification || Text(node, "Identifier") != PCExpansion.WorkroomComponentTemplates.ItemId(definition, Bool(part, "Broken"))) throw Error("子件规格或状态不符");
                if (!Active(node["State"], PartTag) || !Equal(Parse(Text(RequireObject(node["State"]![PartTag], "子件标签"), "internalValueString")), part)) throw Error("子件标签与封套不一致");
            }
            else if (Active(node["State"], PartTag) || PCExpansion.WorkroomComponentTemplates.TryPart(Text(node, "Identifier"), out _, out _, out _)) throw Error("子件封套缺失");
            if (node["DamageSeed"] == null) throw Error("缺少种子字段");
            if (node["DamageSeed"]!.Type != JTokenType.Null)
            {
                var seed = node["DamageSeed"]!.Value<uint>();
                if (!Active(node["State"], SeedTag) || Text(RequireObject(node["State"]![SeedTag], "种子标签"), "internalValueString") != seed.ToString(CultureInfo.InvariantCulture)) throw Error("种子与标签不一致");
            }
            else if (Active(node["State"], SeedTag)) throw Error("种子封套缺失");
            foreach (var item in slots) ValidateSnapshot(RequireObject(item, "箱内物品"), identities);
            if (slots.Count > 0)
            {
                if (PCExpansion.ComponentCatalog.Find(Text(node, "Identifier"))?.Owner.IsCase != true || slots.Count > 12) throw Error("箱内容本体或数量无效");
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var token in slots)
                {
                    var item = (JObject)token; var inner = RequireArray(item["Nodes"], "箱内节点");
                    if (ComponentCatalog.FindSaved(Text(item, "Identifier")) is not { } spec || spec.Owner.IsCase || Int(item, "Count") != 1 || inner.Count != 1 || HasAnyNested((JObject)inner[0])) throw Error("箱内容不是独立整件");
                    var key = spec.Owner.Tag; counts[key] = counts.TryGetValue(key, out var count) ? count + 1 : 1;
                    var maximum = key == PCExpansion.ComponentCatalog.RamTag ? 4 : key == PCExpansion.ComponentCatalog.HddTag ? 2 : 1;
                    if (counts[key] > maximum) throw Error("箱内容类别超额");
                }
            }
            if (slots.Count > 0 && (!Active(node["State"], "PCREPAIR_LOCKED") || !Active(node["State"], "PCREPAIR_SPAWNED"))) throw Error("箱内容与锁状态不一致");
            if ((Active(node["State"], "PCREPAIR_LOCKED") || Active(node["ModifiedState"], "PCREPAIR_LOCKED")) && slots.Count == 0) throw Error("锁定箱缺少完整内容");
            if (composition != null)
            {
                if (composition.Count < 2 || composition.Count > 8) throw Error("组成数量无效");
                foreach (var item in composition) ValidateSnapshot(RequireObject(item, "组成部件"), identities);
                if (!PCExpansion.WorkroomComponentTemplates.TryWhole(Text(node, "Identifier"), out var family, out _, out _)) throw Error("成品型号不支持组成");
                var kinds = new List<string>();
                foreach (var token in composition)
                {
                    var item = (JObject)token; var inner = RequireArray(item["Nodes"], "组成节点");
                    if (Int(item, "Count") != 1 || inner.Count != 1 || HasAnyNested((JObject)inner[0]) || !PCExpansion.WorkroomComponentTemplates.TryPart(Text(item, "Identifier"), out var partFamily, out var kind, out _) || partFamily != family) throw Error("组成包含无效或不同类别部件");
                    kinds.Add(kind);
                }
                if (family.Kinds.Any(kind => kinds.Count(k => k == kind) < family.MinCount(kind) || kinds.Count(k => k == kind) > family.MaxCount(kind))) throw Error("组成数量不符合配方");
            }
            if (machine != null)
            {
                var family = Text(machine, "Kind");
#if FORMAL_R04
                if (PCExpansion.ServerRoomMachine.IsKind(family))
                {
                    var info = PCExpansion.ItemSnapshotCodec.FromToken<PCExpansion.WorkroomMachineAssembly.MachineInfo>(machine)
                        ?? throw Error("专用机器封套为空");
                    PCExpansion.ServerRoomMachine.ValidateInfo(info, Text(node, "Identifier"), Int(node, "UniqueId"));
                    foreach (var dedicatedPart in RequireArray(machine["Parts"], "安装件"))
                        ValidateSnapshot(RequireObject(dedicatedPart["Item"], "内部物品"), identities);
                    return;
                }
#endif
                if (Int(machine, "Version") != 3 || family != "motherboard" && family != "case") throw Error("机器版本或类别未经验证");
                var body = RequireObject(machine["Body"], "机器本体");
                ValidateSnapshot(body, new HashSet<int>());
                var bodyNodes = RequireArray(body["Nodes"], "本体节点");
                if (bodyNodes.Count != 1 || Text(body, "Identifier") != Text(node, "Identifier") || Int((JObject)bodyNodes[0], "UniqueId") != Int(node, "UniqueId") || OptionalObject(bodyNodes[0]["Machine"], "本体机器") != null || OptionalArray(bodyNodes[0]["Composition"], "本体组成") != null || RequireArray(bodyNodes[0]["SlotItems"], "本体内容").Count != 0) throw Error("机器本体不是根实体镜像");
                if (ComponentCatalog.FindSaved(Text(body, "Identifier")) is not { } bodySpec || bodySpec.Owner.Tag != (family == "case" ? PCExpansion.ComponentCatalog.CaseTag : PCExpansion.ComponentCatalog.MotherboardTag)) throw Error("机器本体类别不符");
                var parts = RequireArray(machine["Parts"], "安装件"); if (parts.Count == 0) throw Error("机器缺少安装件");
                var slotsSeen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in parts)
                {
                    var installed = RequireObject(item, "安装件"); var kind = Text(installed, "Kind"); var index = Int(installed, "Index");
                    if (kind.Length == 0 || index < 0 || !slotsSeen.Add(kind + "." + index.ToString(CultureInfo.InvariantCulture))) throw Error("安装槽重复或无效");
                    var partItem = RequireObject(installed["Item"], "内部物品"); ValidateSnapshot(partItem, identities);
                    var spec = ComponentCatalog.FindSaved(Text(partItem, "Identifier"));
                    var stem = kind == "ssd" ? "component_hdd" : kind == "motherboard" ? "component_motherboard" : "component_" + kind;
                    var allowed = family == "motherboard" ? new[] { "cpu", "cooler", "gpu", "ram", "ssd" } : new[] { "motherboard", "psu", "fan" };
                    var maximum = family == "motherboard" ? kind == "gpu" || kind == "ssd" ? bodySpec.Tier >= 4 ? 2 : 1 : kind == "ram" ? bodySpec.Tier >= 3 ? 4 : 2 : 1 : kind == "fan" ? Math.Max(1, bodySpec.Tier - 1) : 1;
                    var inner = RequireArray(partItem["Nodes"], "内部节点");
                    // The snapshot was validated above. Reuse the same registered
                    // hardware eligibility as ordinary staging without re-entering
                    // this codec through a DTO read/validation round trip.
                    var collection = family == "motherboard" && kind == "gpu" && inner.Count == 1 &&
                        PCExpansion.CollectionHardwareProfiles.CanInstall(Text(partItem, "Identifier"), kind, family) &&
                        !Bool(partItem, "Broken") && !PCExpansion.CollectionCatalog.IsBroken(Text(partItem, "Identifier")) &&
                        !HasAnyNested((JObject)inner[0]) &&
                        !Active(inner[0]["State"], "PCREPAIR_COLLECTION_BROKEN") &&
                        !Active(inner[0]["ModifiedState"], "PCREPAIR_COLLECTION_BROKEN") &&
                        !Active(inner[0]["State"], PCExpansion.ComponentCatalog.BrokenTag) &&
                        !Active(inner[0]["ModifiedState"], PCExpansion.ComponentCatalog.BrokenTag);
                    var matches = spec?.Owner.Stem == stem || collection;
                    if (!allowed.Contains(kind) || index >= maximum || !matches || Int(partItem, "Count") != 1 || inner.Count != 1 || RequireArray(inner[0]["SlotItems"], "内部箱内容").Count != 0 || kind != "motherboard" && inner[0]["Machine"] is JObject) throw Error("机器内部物品与槽位不符");
                }
            }
        }


        private static bool HasAnyNested(JObject node) => node["Composition"] is JArray || node["Machine"] is JObject || RequireArray(node["SlotItems"], "箱内容").Count != 0;
        internal static void RequireFactories(JObject snapshot)
        {
            foreach (var record in snapshot.DescendantsAndSelf().OfType<JObject>().Where(record => record["Nodes"] is JArray))
                foreach (var token in (JArray)record["Nodes"]!)
                {
                    var id = (string)token["Identifier"]!;
                    if (!DirectoryMaster.Has<GameItem>(id) || !ComponentCatalog.AmdEnabled &&
                        (id.StartsWith(ComponentCatalog.AmdCpuPrefix, StringComparison.Ordinal) || id.StartsWith(ComponentCatalog.AmdBoardPrefix, StringComparison.Ordinal) ||
                         id.StartsWith(ComponentCatalog.AmdDiePrefix, StringComparison.Ordinal) && ProductionCatalog.SavedSupplyLimits(id)?.Cpu != null))
                        throw Error("完整物品图含尚未接入的工厂：" + id);
                }
        }
        private static bool SnapshotBroken(JObject snapshot)
        {
            var node = (JObject)RequireArray(snapshot["Nodes"], "节点")[0];
            if (Bool(snapshot, "Broken")) return true;
            if (node["Composition"] is JArray composition && composition.Any(t => SnapshotBroken((JObject)t))) return true;
            if (node["Machine"] is JObject machine) return SnapshotBroken((JObject)machine["Body"]!) || ((JArray)machine["Parts"]!).Any(p => SnapshotBroken((JObject)p["Item"]!));
            return false;
        }

        internal static IEnumerable<int> Identities(JObject snapshot)
        {
            foreach (var token in RequireArray(snapshot["Nodes"], "节点"))
            {
                var node = RequireObject(token, "节点"); yield return Int(node, "UniqueId");
                foreach (var part in RequireArray(node["SlotItems"], "箱内容")) foreach (var id in Identities((JObject)part)) yield return id;
                var composition = OptionalArray(node["Composition"], "组成");
                if (composition != null) foreach (var part in composition) foreach (var id in Identities((JObject)part)) yield return id;
                var machine = OptionalObject(node["Machine"], "机器");
                if (machine != null) foreach (var part in RequireArray(machine["Parts"], "安装件")) foreach (var id in Identities(RequireObject(part["Item"], "内部物品"))) yield return id;
            }
        }

        internal static bool Equivalent(JObject a, JObject b)
        {
            // Native UUID is local to each isolated encoding heap, but node order
            // and all actual UUID edges remain part of this comparison.
            var omitted = new HashSet<JProperty>();
            CollectComparisonOmissions(a, omitted); CollectComparisonOmissions(b, omitted);
            return Text(a, "Identifier") == Text(b, "Identifier") && Int(a, "Count") == Int(b, "Count") &&
                Compare(a["Payload"], b["Payload"]) && Compare(a["Nodes"], b["Nodes"]);

            bool Compare(JToken? left, JToken? right)
            {
                if (left == null || right == null) return left == null && right == null;
                if (left.Type != right.Type) return false;
                if (left is JObject lo && right is JObject ro)
                {
                    var count = 0;
                    foreach (var property in lo.Properties())
                    {
                        if (omitted.Contains(property)) continue;
                        var other = ro.Property(property.Name, StringComparison.Ordinal);
                        if (other == null || omitted.Contains(other) || !Compare(property.Value, other.Value)) return false;
                        count++;
                    }
                    foreach (var property in ro.Properties()) if (!omitted.Contains(property)) count--;
                    return count == 0;
                }
                if (left is JArray la && right is JArray ra)
                {
                    if (la.Count != ra.Count) return false;
                    for (var i = 0; i < la.Count; i++) if (!Compare(la[i], ra[i])) return false;
                    return true;
                }
                return Equal(left, right);
            }
        }

        private static JObject ComparisonView(JObject snapshot)
        {
            var view = (JObject)snapshot.DeepClone();
            var omitted = new HashSet<JProperty>();
            CollectComparisonOmissions(view, omitted);
            foreach (var property in omitted) property.Remove();
            return view;
        }

        private static void CollectComparisonOmissions(JObject snapshot, HashSet<JProperty> omitted)
        {
            Visit(snapshot, true);
            void Visit(JObject item, bool placedRoot)
            {
                // Only the outer root moves between player inventory and box.
                // Keep child positions, original shape, cells, rotation and flip.
                if (placedRoot)
                {
                    var saved = (JObject)item["Payload"]!["saveItems"]![0]!;
                    var shape = (JObject)saved["itemModifiedShape"]!;
                    // Both sides previously replaced these coordinates with 0.
                    // Omitting them has the same comparison result without writes.
                    var x = shape.Property("<minX>k__BackingField");
                    var y = shape.Property("<minY>k__BackingField");
                    if (x != null) omitted.Add(x);
                    if (y != null) omitted.Add(y);
                }
                foreach (var node in ((JArray)item["Nodes"]!).Cast<JObject>())
                {
                    // Native GetTagReadonly calls modifiedState.GetTag, which
                    // inserts this exact inactive empty string-tag default.
                    // Retain disabled tags carrying any value or custom field.
                    foreach (var property in ((JObject)node["ModifiedState"]!).Properties())
                        if ((bool?)property.Value["valueEnabled"] == false && Equal(property.Value,
                            Scalars(new TagState(property.Name, TagSystem.StringToDisplayString(property.Name)), typeof(TagState))))
                            omitted.Add(property);
                    foreach (var child in ((JArray)node["SlotItems"]!).Cast<JObject>()) Visit(child, false);
                    if (node["Composition"] is JArray composition)
                        foreach (var child in composition.Cast<JObject>()) Visit(child, false);
                    if (node["Machine"] is JObject machine)
                        foreach (var part in ((JArray)machine["Parts"]!).Cast<JObject>()) Visit((JObject)part["Item"]!, false);
                }
            }
        }

        internal static string DescribeDifference(JObject expected, JObject actual)
        {
            expected = ComparisonView(expected); actual = ComparisonView(actual);
            var differences = new List<string>();
            foreach (var key in new[] { "Identifier", "Count", "Payload", "Nodes" })
                Compare(expected[key], actual[key], key);
            return string.Join("；", differences);

            void Compare(JToken? left, JToken? right, string path)
            {
                if (differences.Count >= 6 || Equal(left, right)) return;
                if (left is JObject lo && right is JObject ro)
                {
                    foreach (var name in lo.Properties().Select(p => p.Name).Union(ro.Properties().Select(p => p.Name), StringComparer.Ordinal))
                        Compare(lo[name], ro[name], path + "." + name);
                    return;
                }
                if (left is JArray la && right is JArray ra && la.Count == ra.Count)
                {
                    for (var i = 0; i < la.Count; i++) Compare(la[i], ra[i], path + "[" + i + "]");
                    return;
                }
                differences.Add(path + "：记录=" + Display(left) + "，实际=" + Display(right));
            }
            string Display(JToken? token)
            {
                var value = token == null ? "<缺字段>" : token.ToString(Formatting.None);
                return value.Length <= 96 ? value : value.Substring(0, 96) + "…";
            }
        }

        internal static void Detach(JObject snapshot) => DetachCaptured(snapshot, null);

        private static void DetachCaptured(JObject snapshot, Dictionary<string, JToken>? parsedAssembly)
        {
            var nodes = RequireArray(snapshot["Nodes"], "节点"); var native = RequireArray(snapshot["Payload"]!["saveItems"], "原生节点");
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = (JObject)nodes[i];
                foreach (var tag in AssemblyTags)
                {
                    if (!HasRecord(node, tag)) continue;
                    var record = Record(node, tag);
                    // State, modified state and native payload normally contain
                    // the same compressed text. Validate it once in this operation;
                    // any different text still takes the complete comparison.
                    string? verifiedRaw = null;
                    string Rewrite(string raw)
                    {
                        if (raw != verifiedRaw)
                        {
                            // Capture has just decoded this exact text. Reuse that
                            // local parse, but still compare every complete record;
                            // changed source text must be decoded and checked too.
                            var parsed = parsedAssembly != null && parsedAssembly.TryGetValue(raw, out var captured) ? captured : Parse(raw);
                            if (!Equal(parsed, record)) throw Error("活动标签与捕获记录不一致");
                            verifiedRaw = raw;
                        }
                        return Reference(tag);
                    }
                    foreach (var key in new[] { "State", "ModifiedState" })
                        if (Active(node[key], tag))
                        {
                            var fields = RequireObject(node[key]![tag], "装配标签"); fields["internalValueString"] = Rewrite(Text(fields, "internalValueString"));
                        }
                    RewriteNative((JObject)native[i], tag, Rewrite);
                }
            }
        }

        internal static JObject ExpandPayload(JObject snapshot)
        {
            var payload = (JObject)snapshot["Payload"]!.DeepClone(); var saved = (JArray)payload["saveItems"]!; var nodes = (JArray)snapshot["Nodes"]!;
            for (var i = 0; i < nodes.Count; i++)
                foreach (var tag in AssemblyTags)
                    if (HasRecord((JObject)nodes[i], tag))
                    {
                        var raw = Encode(Record((JObject)nodes[i], tag));
                        RewriteNative((JObject)saved[i], tag, previous => previous == Reference(tag) ? raw : throw Error("装配引用无效"));
                    }
            return payload;
        }

        internal static JObject ExpandedState(JObject node, string key)
        {
            var state = (JObject)node[key]!.DeepClone();
            foreach (var tag in AssemblyTags)
                if (Active(state, tag)) state[tag]!["internalValueString"] = Encode(Record(node, tag));
            return state;
        }

        internal static void ExpandedStates(JObject node, out JObject state, out JObject modifiedState)
        {
            state = (JObject)node["State"]!.DeepClone();
            modifiedState = (JObject)node["ModifiedState"]!.DeepClone();
            foreach (var tag in AssemblyTags)
            {
                var baseActive = Active(state, tag); var modifiedActive = Active(modifiedState, tag);
                if (!baseActive && !modifiedActive) continue;
                // Both tag copies consume the same record in this synchronous
                // application step. Do not retain it across native callbacks.
                var raw = Encode(Record(node, tag));
                if (baseActive) state[tag]!["internalValueString"] = raw;
                if (modifiedActive) modifiedState[tag]!["internalValueString"] = raw;
            }
        }

        private static void CheckReference(JObject node, JObject saved, string tag)
        {
            var has = HasRecord(node, tag);
            foreach (var key in new[] { "State", "ModifiedState" })
            {
                var active = Active(node[key], tag);
                if (key == "State" && has != active || active && (!has || Text(RequireObject(node[key]![tag], "引用标签"), "internalValueString") != Reference(tag))) throw Error("装配引用与完整记录不符");
            }
            var keys = RequireArray(saved["_keys"], "原生标签键"); var values = RequireArray(saved["_values"], "原生标签值");
            if (keys.Count != values.Count) throw Error("原生标签列表长度不符");
            var count = 0;
            for (var i = 0; i < keys.Count; i++)
                if (keys[i].Value<string>() == tag && Bool(RequireObject(values[i], "原生标签"), "valueEnabled"))
                {
                    count++;
                    if (!has || Text((JObject)values[i], "internalValueString") != Reference(tag)) throw Error("原生装配引用不一致");
                }
            if (count != (has ? 1 : 0)) throw Error("原生装配引用数量不一致");
        }

        private static void RewriteNative(JObject node, string tag, Func<string, string> rewrite)
        {
            var keys = RequireArray(node["_keys"], "原生标签键"); var values = RequireArray(node["_values"], "原生标签值");
            if (keys.Count != values.Count) throw Error("原生标签长度不一致");
            var count = 0;
            for (var i = 0; i < keys.Count; i++)
                if (keys[i].Value<string>() == tag && Bool(RequireObject(values[i], "原生标签"), "valueEnabled"))
                { values[i]["internalValueString"] = rewrite(Text((JObject)values[i], "internalValueString")); count++; }
            if (count != 1) throw Error("活动原生装配标签数量无效");
        }

        private static bool HasRecord(JObject node, string tag) => tag == MachineTag ? node["Machine"] is JObject : tag == CompositionTag ? node["Composition"] is JArray : RequireArray(node["SlotItems"], "箱内容").Count != 0;
        // Private read-only view: callers only compare or encode these records.
        // The crate wrapper owns its child copy; no view is exported or retained.
        private static JToken Record(JObject node, string tag) => tag == MachineTag ? node["Machine"]! : tag == CompositionTag ? node["Composition"]! : new JObject { ["Version"] = 1, ["Items"] = node["SlotItems"]!.DeepClone() };
        private static string Reference(string tag) => tag == MachineTag ? "@pc.snapshot.machine.v3" : tag == CompositionTag ? "@pc.snapshot.composition.v3" : "@pc.snapshot.crate.v1";
        private static bool Active(JToken? state, string tag) => state is JObject obj && obj[tag] is JObject fields && fields["valueEnabled"]?.Type == JTokenType.Boolean && fields["valueEnabled"]!.Value<bool>();
        private static string ReadTag(GameItem item, string tag) => (string)TagString.GetValue(item.state.GetTag(tag))!;

        private static JObject Scalars(object value, Type type)
        {
            var result = new JObject();
            foreach (var pair in ScalarMembers(type))
            {
                var member = pair.Value;
                var scalar = member is PropertyInfo property ? property.GetValue(value, null) : ((FieldInfo)member).GetValue(value);
                result[pair.Key] = ScalarToken(scalar);
            }
            return result;
        }

        private static Dictionary<string, MemberInfo> ScalarMembers(Type type)
        {
            if (Members.TryGetValue(type, out var found)) return found;
            if (type != typeof(GameItem) && type != typeof(TagState) && type != typeof(ItemFeature) && type != typeof(ItemCondition) && type != typeof(CombatAbilityEffect)) throw Error("未允许的标量类型");
            var result = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
            var properties = type == typeof(GameItem) ? typeof(GameItem).GetProperties(BindingFlags.Public | BindingFlags.Instance) :
                type == typeof(TagState) ? typeof(TagState).GetProperties(BindingFlags.Public | BindingFlags.Instance) :
                type == typeof(ItemFeature) ? typeof(ItemFeature).GetProperties(BindingFlags.Public | BindingFlags.Instance) :
                type == typeof(ItemCondition) ? typeof(ItemCondition).GetProperties(BindingFlags.Public | BindingFlags.Instance) :
                type == typeof(CombatAbilityEffect) ? typeof(CombatAbilityEffect).GetProperties(BindingFlags.Public | BindingFlags.Instance) :
                throw Error("未允许的标量类型");
            foreach (var property in properties)
                if (property.DeclaringType == type && property.CanRead && property.GetSetMethod(false) != null && property.GetIndexParameters().Length == 0 && property.Name != "valueString" && property.Name != "spriteChanged" && IsScalar(property.PropertyType)) result.Add(property.Name, property);
            // The Mono source exposes fields where the IL2CPP wrapper exposed
            // properties. Keep its legacy alias for read-only backing members.
            var fields = type == typeof(GameItem) ? typeof(GameItem).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) :
                type == typeof(TagState) ? typeof(TagState).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) :
                type == typeof(ItemFeature) ? typeof(ItemFeature).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) :
                type == typeof(ItemCondition) ? typeof(ItemCondition).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) :
                type == typeof(CombatAbilityEffect) ? typeof(CombatAbilityEffect).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) :
                throw Error("未允许的标量类型");
            foreach (var field in fields)
            {
                if (field.IsInitOnly || !IsScalar(field.FieldType) || field.Name == "spriteChanged") continue;
                var name = field.Name;
                if (name.StartsWith("<", StringComparison.Ordinal) && name.EndsWith(">k__BackingField", StringComparison.Ordinal))
                {
                    var plain = name.Substring(1, name.IndexOf('>') - 1);
                    if (plain == "spriteChanged") continue;
                    if (result.ContainsKey(plain)) continue;
                    name = "_" + plain + "_k__BackingField";
                }
                if (!result.ContainsKey(name)) result.Add(name, field);
            }
            Members.Add(type, result); return result;
        }

        private static bool IsScalar(Type type) => type == typeof(string) || type == typeof(bool) || type == typeof(int) || type == typeof(long) || type == typeof(float) || type == typeof(double) || type.IsEnum;
        private static JToken ScalarToken(object? value)
        {
            if (value == null) return JValue.CreateNull();
            if (value is float single && (float.IsNaN(single) || float.IsInfinity(single))) return new JValue(single.ToString("R", CultureInfo.InvariantCulture));
            if (value is double number && (double.IsNaN(number) || double.IsInfinity(number))) return new JValue(number.ToString("R", CultureInfo.InvariantCulture));
            if (value.GetType().IsEnum) return new JValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            // Match JTokenWriter's typed double constructor, including this
            // installed JSON library's normalization of double negative zero.
            if (value is double finite) return new JValue(finite);
            // ScalarMembers admits only primitive values and enums handled
            // above; no object serializer is needed for each captured field.
            return new JValue(value);
        }

        private static void ApplyScalars(object value, Type type, JObject fields)
        {
            var members = ScalarMembers(type);
            foreach (var pair in fields)
            {
                if (!members.TryGetValue(pair.Key, out var member)) throw Error("不支持的实例字段：" + pair.Key);
                var target = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;
                object? scalar;
                if (pair.Value == null || pair.Value.Type == JTokenType.Null) scalar = null;
                else if (target.IsEnum) scalar = Enum.ToObject(target, pair.Value.Value<long>());
                else if (target == typeof(float) && pair.Value.Type == JTokenType.String) scalar = float.Parse(pair.Value.Value<string>()!, CultureInfo.InvariantCulture);
                else if (target == typeof(double) && pair.Value.Type == JTokenType.String) scalar = double.Parse(pair.Value.Value<string>()!, CultureInfo.InvariantCulture);
                else scalar = pair.Value.ToObject(target);
                if (member is PropertyInfo writable) writable.SetValue(value, scalar, null); else ((FieldInfo)member).SetValue(value, scalar);
            }
        }

        private static void ValidateScalars(JObject fields, Type type)
        {
            var members = ScalarMembers(type);
            if (fields.Count != members.Count || fields.Properties().Any(p => !members.ContainsKey(p.Name))) throw Error("实例标量字段集合不完整或未经验证");
            foreach (var pair in fields)
            {
                var member = members[pair.Key]; var target = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;
                var token = pair.Value!;
                if (target == typeof(string)) { if (token.Type != JTokenType.String && token.Type != JTokenType.Null) throw Error("实例字符串类型无效"); }
                else if (target == typeof(bool)) { if (token.Type != JTokenType.Boolean) throw Error("实例布尔类型无效"); }
                else if (target == typeof(int) || target == typeof(long) || target.IsEnum)
                {
                    if (token.Type != JTokenType.Integer) throw Error("实例整数类型无效");
                    if (target == typeof(int)) token.Value<int>(); else token.Value<long>();
                }
                else if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float && !(token.Type == JTokenType.String && new[] { "NaN", "Infinity", "-Infinity" }.Contains(token.Value<string>()))) throw Error("实例浮点类型无效");
            }
        }

        private static void ValidateTags(JObject tags)
        {
            foreach (var pair in tags) ValidateScalars(RequireObject(pair.Value, "标签"), typeof(TagState));
        }

        private static JObject Tags(TagSystem? state)
        {
            var result = new JObject();
            if (state?.dict != null) foreach (var pair in state.dict) result.Add(pair.Key, Scalars(pair.Value ?? throw Error("空标签"), typeof(TagState)));
            return result;
        }
        private static TagSystem RestoreTags(JObject fields)
        {
            var state = new TagSystem();
            foreach (var pair in fields) { var tag = new TagState(pair.Key, pair.Key); ApplyScalars(tag, typeof(TagState), RequireObject(pair.Value, "标签字段")); state.dict.Add(pair.Key, tag); }
            return state;
        }
        private static JArray Features(GameItem item)
        {
            var result = new JArray();
            if (item.itemFeatures != null) foreach (var feature in item.itemFeatures)
            {
                if (feature == null) throw Error("空特性");
                result.Add(new JObject { ["Scalars"] = Scalars(feature, typeof(ItemFeature)), ["Fake"] = feature.fakeCondition == null ? JValue.CreateNull() : Scalars(feature.fakeCondition, typeof(ItemCondition)), ["Real"] = feature.realCondition == null ? JValue.CreateNull() : Scalars(feature.realCondition, typeof(ItemCondition)) });
            }
            return result;
        }
        private static List<ItemFeature> RestoreFeatures(JArray features)
        {
            var result = new List<ItemFeature>();
            foreach (var token in features)
            {
                var saved = RequireObject(token, "特性"); var feature = new ItemFeature(); ApplyScalars(feature, typeof(ItemFeature), RequireObject(saved["Scalars"], "特性字段"));
                feature.fakeCondition = RestoreCondition(saved["Fake"]); feature.realCondition = RestoreCondition(saved["Real"]); result.Add(feature);
            }
            return result;
        }
        private static ItemCondition? RestoreCondition(JToken? saved)
        {
            if (saved?.Type == JTokenType.Null) return null;
            var result = new ItemCondition(); ApplyScalars(result, typeof(ItemCondition), RequireObject(saved, "特性条件")); return result;
        }
        private static JArray Effects(GameItem item)
        {
            var result = new JArray();
            if (item.effects != null) foreach (var effect in item.effects)
            {
                if (effect == null) { result.Add(JValue.CreateNull()); continue; }
                var saved = new JObject { ["Identifier"] = effect.identifier, ["Scalars"] = Scalars(effect, typeof(CombatAbilityEffect)), ["Tags"] = Tags(effect), ["Callback"] = effect.callback != null, ["InitCallback"] = effect.initCallback != null, ["EndCallback"] = effect.endCallback != null };
                if (effect.callback != null || effect.initCallback != null || effect.endCallback != null) EffectTemplate(saved);
                result.Add(saved);
            }
            return result;
        }
        private static CombatAbilityEffect EffectTemplate(JObject saved)
        {
            var id = Text(saved, "Identifier");
            if (!DirectoryMaster.Has<CombatAbilityEffect>(id)) throw Error("回调效果缺少目录定义");
            var effect = DirectoryMaster.CombatAbilityEffect(id);
            if (effect == null || Bool(saved, "Callback") && effect.callback == null || Bool(saved, "InitCallback") && effect.initCallback == null || Bool(saved, "EndCallback") && effect.endCallback == null) throw Error("效果回调无法重建");
            return effect;
        }
        private static List<CombatAbilityEffect> RestoreEffects(JObject node)
        {
            if (Bool(node, "EffectsNull")) return null!;
            var result = new List<CombatAbilityEffect>();
            foreach (var token in (JArray)node["Effects"]!)
            {
                if (token.Type == JTokenType.Null) { result.Add(null!); continue; }
                var saved = (JObject)token;
                var callbacks = Bool(saved, "Callback") || Bool(saved, "InitCallback") || Bool(saved, "EndCallback");
                var effect = callbacks || DirectoryMaster.Has<CombatAbilityEffect>(Text(saved, "Identifier")) ? EffectTemplate(saved) : new CombatAbilityEffect();
                ApplyScalars(effect, typeof(CombatAbilityEffect), RequireObject(saved["Scalars"], "效果字段"));
                var tags = RestoreTags(RequireObject(saved["Tags"], "效果标签"));
                effect.dict.Clear(); foreach (var pair in tags.dict) effect.dict.Add(pair.Key, pair.Value);
                if (!Bool(saved, "Callback")) effect.callback = null; if (!Bool(saved, "InitCallback")) effect.initCallback = null; if (!Bool(saved, "EndCallback")) effect.endCallback = null;
                result.Add(effect);
            }
            return result;
        }

        private static JObject Footprint(GridShape shape)
        {
            var width = shape.globalWidth; var height = shape.globalHeight;
            if (width <= 0 || height <= 0 || (long)width * height > 65536) throw Error("占格尺寸无效");
            var cells = new byte[width * height];
            for (var y = 0; y < height; y++) for (var x = 0; x < width; x++) cells[y * width + x] = shape.Get(x + shape.minX, y + shape.minY);
            return new JObject { ["Width"] = width, ["Height"] = height, ["Cells"] = Convert.ToBase64String(cells) };
        }
        private static JObject ShapeFootprint(JObject shape)
        {
            var width = Int(shape, "<width>k__BackingField"); var height = Int(shape, "<height>k__BackingField");
            var orientation = Int(shape, "<orientation>k__BackingField"); var flipped = Bool(shape, "<flipped>k__BackingField");
            Int(shape, "<minX>k__BackingField"); Int(shape, "<minY>k__BackingField");
            var outside = Int(shape, "outside"); var data = RequireArray(shape["data"], "形状格");
            if (width <= 0 || height <= 0 || (long)width * height > 65536 || orientation < 0 || orientation > 3 || data.Count != (long)width * height || outside < 0 || outside > 255) throw Error("原生形状无效");
            var globalWidth = (orientation & 1) == 0 ? width : height; var globalHeight = (orientation & 1) == 0 ? height : width; var cells = new byte[width * height];
            for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
            {
                var raw = data[y * width + x]; if (raw.Type != JTokenType.Integer || raw.Value<int>() < 0 || raw.Value<int>() > 255) throw Error("形状格无效");
                var localX = flipped ? width - 1 - x : x; int gx, gy;
                switch (orientation) { case 1: gx = y; gy = width - 1 - localX; break; case 2: gx = width - 1 - localX; gy = height - 1 - y; break; case 3: gx = height - 1 - y; gy = localX; break; default: gx = localX; gy = y; break; }
                cells[gy * globalWidth + gx] = raw.Value<byte>();
            }
            if (!cells.Any(n => n != 0)) throw Error("空物品形状");
            return new JObject { ["Width"] = globalWidth, ["Height"] = globalHeight, ["Cells"] = Convert.ToBase64String(cells) };
        }

        private static JObject RequireObject(JToken? value, string name) => value as JObject ?? throw Error(name + "不是对象");
        private static JArray RequireArray(JToken? value, string name) => value as JArray ?? throw Error(name + "不是数组");
        private static JObject? OptionalObject(JToken? value, string name) => value?.Type == JTokenType.Null ? null : RequireObject(value, name);
        private static JArray? OptionalArray(JToken? value, string name) => value?.Type == JTokenType.Null ? null : RequireArray(value, name);
        private static string Text(JObject value, string key) => value[key]?.Type == JTokenType.String ? value[key]!.Value<string>()! : throw Error("字符串字段无效：" + key);
        private static int Int(JObject value, string key) => value[key]?.Type == JTokenType.Integer ? value[key]!.Value<int>() : throw Error("整数字段无效：" + key);
        private static long Long(JObject value, string key) => value[key]?.Type == JTokenType.Integer ? value[key]!.Value<long>() : throw Error("长整数字段无效：" + key);
        private static bool Bool(JObject value, string key) => value[key]?.Type == JTokenType.Boolean ? value[key]!.Value<bool>() : throw Error("布尔字段无效：" + key);
        private static FieldInfo RequiredField(FieldInfo? field, string name) => field ?? throw Error("原生字段不存在：" + name);
        private static PlayerStore CurrentStore() => PlayerStore.HasInstance && PlayerStore.Instance != null ? PlayerStore.Instance : throw Error("当前店铺会话不存在");
        private static InvalidOperationException Error(string message) => new InvalidOperationException(message + "；原记录保留，拒绝继续物品交接。");
    }
}
