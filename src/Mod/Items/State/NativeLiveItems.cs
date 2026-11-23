using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;

namespace PCExpansion
{
    // Extras for objects the native inventory already owns. This is never an
    // inventory, reward queue or permission to construct missing objects.
    internal sealed class NativeLiveItems
    {
        private readonly NativeSaveRuntime session;
        internal NativeLiveItems(NativeSaveRuntime session) { this.session = session; }
        internal const string Key = "pcexpansion.formal.live-items.v1";

        private sealed class ItemReferences : IEqualityComparer<GameItem>
        {
            internal static readonly ItemReferences Instance = new ItemReferences();
            public bool Equals(GameItem? x, GameItem? y) => ReferenceEquals(x, y);
            public int GetHashCode(GameItem item) => RuntimeHelpers.GetHashCode(item);
        }

        private static bool IsMod(GameItem item) => Core.Clean(item.identifier).StartsWith("pcrepair.", StringComparison.Ordinal);
        private void RequireOwner(PlayerStore store)
        {
            if (!session.Enabled || !session.OwnsDriver || !PlayerStore.HasInstance || !ReferenceEquals(PlayerStore.Instance, store) ||
                string.IsNullOrEmpty(store.runID)) throw new InvalidOperationException("完整状态侧车不属于当前真实存档会话。");
        }

        private static Dictionary<int, GameItem> Roots(out Dictionary<int, GameItem> unique, bool prepareSave = false)
        {
            var live = new HashSet<GameItem>(EmporiumEntry.Instance.GetAllItems(), ItemReferences.Instance);
            // InitialSave normally allocates these identities during encoding.
            // Publish precedes that encoder, so allocate at this write boundary;
            // restoration never repairs a missing or duplicate identity.
            if (prepareSave) foreach (var item in live) item.GetUniqueID();
            unique = new Dictionary<int, GameItem>();
            foreach (var item in live)
                if (item == null || unique.ContainsKey(item.uniqueId))
                    throw new InvalidOperationException("真实库存存在缺失物品或不同实例的重复身份，不能发布或应用完整状态。");
                else unique.Add(item.uniqueId, item);
            var result = new Dictionary<int, GameItem>();
            foreach (var item in live.Where(IsMod))
            {
                var seen = new HashSet<GameItem>(ItemReferences.Instance) { item };
                var ancestor = item.parentInventory?.GetParentItem();
                var covered = false;
                while (ancestor != null)
                {
                    if (!seen.Add(ancestor)) throw new InvalidOperationException("真实物品祖先图存在循环。");
                    if (IsMod(ancestor))
                    {
                        if (!live.Contains(ancestor)) throw new InvalidOperationException("真实库存扫描遗漏Mod祖先，不能猜测侧车根。");
                        covered = true;
                        break;
                    }
                    ancestor = ancestor.parentInventory?.GetParentItem();
                }
                if (!covered) result.Add(item.uniqueId, item);
            }
            return result;
        }

        private static int RootId(JObject snapshot)
        {
            if (snapshot["Nodes"] is not JArray nodes || nodes.Count == 0 || nodes[0] is not JObject root ||
                root["UniqueId"]?.Type != JTokenType.Integer)
                throw new InvalidOperationException("侧车根身份字段缺失或格式无效。");
            return root["UniqueId"]!.Value<int>();
        }

        private static void ValidateIdentities(JObject snapshot, Dictionary<int, GameItem> native, HashSet<int> identities)
        {
            var graph = new HashSet<int>(((JArray)snapshot["Nodes"]!).Cast<JObject>().Select(node => node["UniqueId"]!.Value<int>()));
            foreach (var id in NativeItemCodec.Identities(snapshot))
                if (!identities.Add(id) || (native.ContainsKey(id) && !graph.Contains(id)))
                    throw new InvalidOperationException("完整状态侧车含跨根或已分离/真实库存之间的重复原物身份。");
        }

        internal bool Publish(PlayerStore store)
        {
            if (!session.Enabled) return false;
            RequireOwner(store);
            if (!session.Current(store)) throw new InvalidOperationException("当前会话未通过门禁，不能发布完整状态侧车。");
            var run = store.runID; var slot = store.saveSlotId;
            var token = session.SessionToken;
            var roots = Roots(out var native, prepareSave: true);
            var items = new JArray();
            var identities = new HashSet<int>();
            foreach (var pair in roots.OrderBy(pair => pair.Key))
            {
                var snapshot = NativeItemCodec.Capture(pair.Value);
                if (RootId(snapshot) != pair.Key) throw new InvalidOperationException("捕获期间侧车根身份变化。");
                ValidateIdentities(snapshot, native, identities);
                items.Add(snapshot);
            }
            var next = new JObject
            {
                ["Version"] = 1, ["NativeTarget"] = NativeItemCodec.NativeTarget,
                ["Run"] = run, ["Slot"] = slot, ["Items"] = items
            };
            var raw = StoredJson.Encode(next);
            RequireOwner(store);
            if (!ReferenceEquals(session.SessionToken, token) || !session.Current(store) || store.runID != run || store.saveSlotId != slot)
                throw new InvalidOperationException("捕获完整状态期间会话变化，未发布侧车。");
            store.modData ??= new Dictionary<string, string>();
            store.modData[Key] = raw;
            if (!store.modData.TryGetValue(Key, out var actual) || actual != raw)
                throw new InvalidOperationException("完整状态侧车发布未获原文回读确认。");
            return true;
        }

        internal bool Restore(PlayerStore store)
        {
            if (!session.Enabled) return false;
            RequireOwner(store);
            var roots = Roots(out var native);
            if (store.modData == null || !store.modData.TryGetValue(Key, out var raw))
            {
                // A native save predating this Mod has no supplemental item
                // state. Only existing Mod objects require that state to restore.
                if (roots.Count == 0) return true;
                throw new InvalidOperationException("存档中的Mod物品缺少完整状态侧车；不会从空记录补发物品。");
            }
            var run = store.runID; var slot = store.saveSlotId;
            var document = StoredJson.ParseObject(raw);
            if (document["Version"]?.Type != JTokenType.Integer || document["Version"]!.Value<int>() != 1 ||
                document["NativeTarget"]?.Type != JTokenType.String || document["NativeTarget"]!.Value<string>() != NativeItemCodec.NativeTarget ||
                document["Run"]?.Type != JTokenType.String || document["Run"]!.Value<string>() != run ||
                document["Slot"]?.Type != JTokenType.Integer || document["Items"] is not JArray items)
                throw new InvalidOperationException("完整状态侧车版本、原生目标或会话/槽位不符；原文保留。");
            // COMPAT_SAVE_1412_CLEANUP: match the retired handbook removal from the native inventory graph.
            LegacySaveCleanup.Snapshots(items, records: false);
            var snapshots = new Dictionary<int, JObject>();
            var identities = new HashSet<int>();
            // Validate every record and the entire root set before applying any extras.
            foreach (var token in items)
            {
                if (token is not JObject snapshot) throw new InvalidOperationException("完整状态侧车含无效物品记录。");
                NativeItemCodec.Validate(snapshot);
                var id = RootId(snapshot);
                if (snapshots.ContainsKey(id) || !roots.TryGetValue(id, out var actual) ||
                    (string?)snapshot["Identifier"] != actual.identifier)
                    throw new InvalidOperationException("侧车原物缺失、重复或型号不符；不创建替代品。");
                ValidateIdentities(snapshot, native, identities);
                snapshots.Add(id, snapshot);
            }
            if (snapshots.Count != roots.Count) throw new InvalidOperationException("真实Mod原物与侧车根集合不一致，不能丢弃未匹配状态。");
            foreach (var pair in snapshots) NativeItemCodec.ApplyValidatedOnto(pair.Value, roots[pair.Key]);
            RequireOwner(store);
            var restoredRoots = Roots(out _);
            if (store.runID != run || store.saveSlotId != slot || !store.modData.TryGetValue(Key, out var after) || after != raw ||
                restoredRoots.Count != roots.Count || roots.Any(pair => !restoredRoots.TryGetValue(pair.Key, out var actual) || !ReferenceEquals(actual, pair.Value)))
                throw new InvalidOperationException("恢复期间实际会话、原文或原物集合变化；原文保留，停止开放会话。");
            // Apply current trade classification only after every original and its saved extras are verified.
            foreach (var item in native.Values) ComponentNative.RemoveIneligibleContraband(item);
            return true;
        }
    }
}
