// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion.FormalR02
{
    // One immutable runtime document. Native custody belongs to WorkroomStorage.
    // This writer only binds, publishes complete documents and prepares native saves.
    internal sealed partial class FormalStorage
    {
        internal const string Key = "pcrepair.workroom.storage.v2";
        private PlayerStore? owner;
        private string run = "";
        private int slot;
        private string? error;
        internal long Revision { get; private set; }
        internal PlayerStore? BoundOwner => owner;
        internal string? Failure => error;
        private PCExpansion.WorkroomStorageState.Document? managedView;
        internal long PreparedSaveRevision { get; private set; } = -1;
        internal JObject ManagedSnapshot() { Require(); return Copy(); }
        internal PCExpansion.WorkroomStorageState.Document ManagedView()
        {
            Require();
            return managedView ?? throw new InvalidOperationException("储物会话尚未绑定。");
        }
        internal void RequireManagedView(PCExpansion.WorkroomStorageState.Document expected)
        {
            Require();
            if (!IsManagedView(expected))
                throw new InvalidOperationException("工作间视图不属于当前发布版本。");
        }
        internal bool IsManagedView(PCExpansion.WorkroomStorageState.Document expected) => ReferenceEquals(expected, managedView);
        // Published plans own their headers and snapshots. Normal edits replace
        // these objects; no JSON mirror is maintained between saves.
        internal void CommitManaged(PCExpansion.WorkroomStorageState.Document next)
        { Require(); managedView = next; Revision++; }
        internal bool PrepareSave()
        {
            if (owner == null) { PreparedSaveRevision = Revision; return true; }
            Require();
            if (Pending) return false;
            if (PreparedSaveRevision == Revision) return true;
            using var performance = PCExpansion.PerformanceTrace.Begin(PCExpansion.PerformanceTrace.Part.PublishRaw);
            var encoded = PCExpansion.StorageDocumentCodec.WriteDocument(ManagedView(), PCExpansion.WorkroomStorageState.ValidateFormal);
            owner.modData ??= new Dictionary<string, string>();
            owner.modData[Key] = encoded.ToString(Formatting.None);
            PreparedSaveRevision = Revision;
            return true;
        }
        internal void ReplaceManaged(PCExpansion.WorkroomStorageState.Document next, long expectedRevision)
        {
            using var performance = PCExpansion.PerformanceTrace.Begin(PCExpansion.PerformanceTrace.Part.ReplaceManaged);
            Require();
            if (Revision != expectedRevision)
                throw new InvalidOperationException("储物发布版本已变化。");
            PCExpansion.StorageDocumentCodec.ValidatePlan(next, ManagedView());
            CommitManaged(next);
        }
        internal static JObject NewDocument() => new JObject
        {
            ["Version"] = 2, ["Items"] = new JArray(),
            ["Collection"] = new JObject { ["Version"] = 2, ["Entries"] = new JArray(), ["Progress"] = new JObject
            {
                ["Data"] = new JObject(), ["Boxes"] = new JObject(), ["Attempts"] = new JObject(),
                ["Repaired"] = new JArray(), ["SoldComputers"] = new JArray(), ["MiningDays"] = new JArray(),
                ["DoctorDays"] = new JArray(), ["Coins"] = new JArray(), ["ScavengeReceipts"] = new JArray(),
                ["FoodVisits"] = new JObject(), ["BareCaseT3Repaired"] = false, ["ScavengeDay"] = -1, ["ScavengeCount"] = 0
            } }
        };
        internal bool Ready => error == null && owner != null && (NativeSaveHooks.Active?.Current(owner) == true) && owner.runID == run && owner.saveSlotId == slot;
        internal bool Pending => error != null ||
            (managedView?.Items.Any(x => x.Place is "cleanup" or "delivery") ?? false);
        internal string Status => "箱内=" + (managedView?.Items.Count(x => x.Place == "box") ?? 0) + "；待决=" + Pending +
            (error == null ? "" : "；错误=" + error);

        internal void Bind(PlayerStore store)
        {
            if (owner != null && ReferenceEquals(owner, store) && run == store.runID && slot == store.saveSlotId) return;
            if (Pending) throw new InvalidOperationException("旧会话保管未决，不能丢弃后切档。");
            owner = store; run = store.runID; slot = store.saveSlotId;
            Revision++;
            var raw = ReadRaw(); error = null;
            managedView = new PCExpansion.WorkroomStorageState.Document();
            PreparedSaveRevision = -1;
            if (raw == null) return;
            try
            {
                var document = PCExpansion.StoredJson.ParseObject(raw);
                // COMPAT_SAVE_1412_CLEANUP: publish a changed document on the next ordinary save.
                var cleaned = PCExpansion.LegacySaveCleanup.Storage(document);
                managedView = PCExpansion.StorageDocumentCodec.ReadDocument(document, PCExpansion.WorkroomStorageState.ValidateFormal, out var collectionTypesChanged);
                if (!cleaned && !collectionTypesChanged) PreparedSaveRevision = Revision;
                // A normal save cannot contain pending records. Preserve an
                // unexpected one verbatim instead of guessing whether to issue it.
            }
            catch (Exception ex) { error = ex.Message; throw; }
        }
        private string? ReadRaw() => owner!.modData != null && owner.modData.TryGetValue(Key, out var value) ? value : null;
        private void Require()
        {
            if (!Ready) throw new InvalidOperationException("储物会话无效：" + error);
        }
        private JObject Copy()
        {
            return PCExpansion.StorageDocumentCodec.DocumentToken(ManagedView());
        }
        private static JArray Records(JObject value) => (JArray)value["Items"]!;
        internal JObject? FindByNative(int native) => Records(Copy()).Cast<JObject>().SingleOrDefault(x =>
            NativeItemCodec.Identities((JObject)x["Item"]!).Contains(native));
        internal static HashSet<int> LiveIdentities()
        {
            var result = new HashSet<int>();
            foreach (var item in EmporiumEntry.Instance.GetAllItems())
            {
                result.Add(item.uniqueId);
                // Native non-Mod effects need no reconstruction just to check
                // their identity. Mod tags can additionally own detached parts.
                if (Core.Clean(item.identifier).StartsWith("pcrepair.", StringComparison.Ordinal))
                    foreach (var id in NativeItemCodec.Identities(NativeItemCodec.Capture(item))) result.Add(id);
            }
            return result;
        }

        internal void RequireUnchanged()
        {
            using var performance = PCExpansion.PerformanceTrace.Begin(PCExpansion.PerformanceTrace.Part.StorageCheck);
            if (owner == null) return;
            Require();
        }
    }
}
