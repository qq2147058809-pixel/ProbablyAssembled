using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

// A projection of the one FormalStorage writer. It never assigns modData.
internal sealed partial class WorkroomStorageState
{
    private readonly WorkroomStorage storage;
    private FormalStorage? writer;
    private FormalStorage BoundWriter => writer ?? throw new InvalidOperationException("储物投影尚未绑定原写入者。");
    internal WorkroomStorageState(WorkroomStorage storage) { this.storage = storage; }
    private PlayerStore? owner;
    private string run = "";
    private int slot;
    private WorkroomStateMapping.Projection projection = WorkroomStateMapping.Empty();
    private Document document => projection.Document;
    private long backendRevision => projection.WriterRevision;
    private Dictionary<string, Record> records => projection.Records;
    private Dictionary<string, Record> slots => projection.Slots;
    private Dictionary<int, Record> racks => projection.Racks;
    private List<Record> room => projection.Room;
    private List<Record> pending => projection.Pending;
    // The published grid is reused by drag collision queries until the next complete projection.
    private bool[] roomOccupancy => projection.RoomOccupancy;
    private bool[]? excludedOccupancy;
    private string? excludedId;
    internal long Epoch { get; private set; }
    internal long Revision => projection.Revision;
    internal long CatalogRevision => projection.CatalogRevision;
    internal long CollectionRevision => projection.CollectionRevision;
    internal string? Error { get; private set; }
    internal event Action? Changed;
    internal event Action? CollectionChanged;
    internal bool Ready { get { Refresh(); return SameOwner() && Error == null && BoundWriter.Ready; } }
    internal IReadOnlyList<Record> Items { get { Refresh(); return document.Items; } }
    internal IReadOnlyList<Record> RoomItems { get { Refresh(); return room; } }
    internal IReadOnlyList<Record> PendingRecords { get { Refresh(); return pending; } }
    internal CollectionLedger.Document Collection { get { Refresh(); return CollectionStateCodec.Parse(document.Collection); } }
    internal bool SameOwner() => ReferenceEquals(writer, storage.Writer) && owner != null && storage.SessionMatches(owner) && ReferenceEquals(NativeGameAccess.ExistingStore,owner) && owner.runID == run && owner.saveSlotId == slot;
    internal void Bind(PlayerStore store)
    {
        if (!storage.SessionMatches(store)) throw new InvalidOperationException("工作间只在正式会话就绪事件绑定。");
        if (SameOwner()) { Refresh(); return; }
        writer = storage.Writer; owner = store; run = store.runID; slot = store.saveSlotId; Epoch++;
        // A new admission must never expose the previous owner's derived indexes.
        projection = WorkroomStateMapping.Empty(Revision, CatalogRevision, CollectionRevision);
        excludedOccupancy = null; excludedId = null; Error = null;
        Refresh();
    }
    internal void Unbind()
    {
        owner = null; writer = null;
        projection = WorkroomStateMapping.Empty(Revision + 1, CatalogRevision + 1, CollectionRevision + 1);
        excludedOccupancy = null; excludedId = null; Error = null; Epoch++;
        Notify(true);
    }
    private void Refresh()
    {
        if (!SameOwner()) return;
        var writer = BoundWriter;
        if (!writer.Ready) { Error = writer.Failure ?? "data_error"; return; }
        if (backendRevision == writer.Revision) return;
        WorkroomStateMapping.Projection candidate;
        try
        {
            candidate = WorkroomStateMapping.Build(writer.ManagedView(), writer.Revision, projection);
        }
        catch (Exception ex) { Error = "data_error"; Core.Log?.Error("正式工作间原文保留，拒绝覆盖：" + ex.Message); throw; }

        // Publish the document reference, versions and all derived indexes together.
        // No state writes follow notification: listeners may synchronously publish again.
        projection = candidate;
        excludedOccupancy = null; excludedId = null; Error = null;
        Notify(candidate.CollectionChanged);
    }
    private bool HasCollections(Record record) => projection.HasCollections(record);
    private bool CollectionBindingsChanged(IReadOnlyList<Record> next)
    {
        var count = 0;
        foreach (var record in next)
        {
            if (!HasCollections(record)) continue;
            count++;
            if (!records.TryGetValue(record.Id, out var previous) || !ReferenceEquals(previous, record)) return true;
        }
        return count != projection.CollectionRecordIds.Count;
    }
    private void Notify(bool collections)
    {
        Dispatch(Changed); if (collections) Dispatch(CollectionChanged);
        static void Dispatch(Action? listeners)
        {
            if (listeners == null) return;
            foreach (Action listener in listeners.GetInvocationList()) try { listener(); } catch (Exception ex) { Core.Log?.Warning("工作间状态通知失败："+ex.Message); }
        }
    }
    internal Record? Find(string id) { Refresh(); return records.TryGetValue(id,out var value) ? value : null; }
    internal Record? FindSlot(string name) { Refresh(); return slots.TryGetValue(name,out var value) ? value : null; }
    internal Record? FindRack(int index) { Refresh(); return racks.TryGetValue(index,out var value) ? value : null; }
    internal void ValidatePersisted()
    {
        if (!Ready) throw new InvalidOperationException("工作间会话未就绪。");
        BoundWriter.RequireManagedView(document);
    }
    internal static Document ReadDocument(string raw) => StorageDocumentCodec.ReadDocument(raw,ValidateFormal);
    internal static void ValidateFormal(Document value)
    {
#if !FORMAL_R04
        if (value.Items.Any(record => record.Place == "rack")) throw new InvalidOperationException("机架保管尚未接入R04，原文保留。");
#else
        foreach (var record in value.Items.Where(record => record.Place == "rack"))
        {
            if (record.Item.Nodes.Count != 1 || !ServerRoomMachine.TryDefinition(record.Item.Identifier, out var definition))
                throw new InvalidOperationException("机架必须保管有效的专用机器原物。");
            // A bare body is racked before its first component is installed.
            // Validate the same empty configuration used by the rack commands;
            // do not manufacture an assembly record or a second item identity.
            var machine = record.Item.Nodes[0].Machine ?? new WorkroomMachineAssembly.MachineInfo
                { Version = 3, Kind = definition.Kind, Body = record.Item };
            ServerRoomMachine.ValidateInfo(machine, record.Item.Identifier, record.Item.Nodes[0].UniqueId);
        }
#endif
        var ledger = CollectionStateCodec.Parse(value.Collection);
        CollectionQuestsState.ValidateData(ledger.Progress.Data);
#if !FORMAL_R04
        if (ledger.Progress.Data.Keys.Any(key => key.StartsWith("shops.",StringComparison.Ordinal)))
            throw new InvalidOperationException("收藏商店合同尚未接入R04，原文保留。");
        foreach (var name in CollectionQuestsState.Names)
            if (CollectionQuestsState.Read(ledger.Progress.Data,name).Phase is "payment" or "reward")
                throw new InvalidOperationException("收藏委托仍有支付/交付待决，原文保留。");
#endif
        WorkroomComponentAssembly.ValidateSlots(value.Items);
        CollectionStateCodec.ValidateCustody(ledger,value.Items);
    }
    private Document NewPlan(List<Record> items, CollectionLedger.Document? collection)
    {
        // Existing pure plan algorithms intentionally replace record objects.
        // Preserve metadata outside their typed view for the same custody ID.
        var complete=new List<Record>(items.Count);
        foreach(var item in items)
        {
            if(records.TryGetValue(item.Id,out var previous)&&!ReferenceEquals(item,previous))
            {
                var copy=Copy(item);copy.Extra=previous.Extra;
                if(item.ReturnTo==null&&previous.ReturnTo==null)copy.HasReturnTo=previous.HasReturnTo;
                complete.Add(copy);
            }
            else complete.Add(item);
        }
        return new Document {Version=2,Items=complete,Collection=collection == null ? document.Collection :
            WorkroomJson.Token(collection) as JObject??throw new InvalidOperationException("收藏事实不是对象。"),Extra=document.Extra};
    }
    internal void Replace(List<Record> items) => ReplaceCore(items,null);
    internal void ReplaceCollections(List<Record> items,CollectionLedger.Document collection,long epoch,long revision)
    {
        if (epoch != Epoch || revision != Revision) throw new InvalidOperationException("收藏事务期间保管版本变化。");
        ReplaceCore(items,CollectionStateCodec.CloneValidated(collection));
    }
    private void ReplaceCore(List<Record> items,CollectionLedger.Document? collection)
    {
        if (!Ready) throw new InvalidOperationException("工作间会话未就绪。");
        var version = backendRevision;
        if (!BoundWriter.IsManagedView(document))
            throw new InvalidOperationException("工作间视图不属于当前发布版本。");
        // A plain move of an ordinary item leaves collection facts untouched.
        if (collection == null && CollectionBindingsChanged(items)) collection = CollectionStateCodec.Rebind(Collection,items);
        if (collection != null) CollectionStateCodec.ValidateHistory(Collection,collection);
        BoundWriter.ReplaceManaged(NewPlan(items,collection),version); Refresh(); BusinessRuntime.Wake();
    }
    internal void Add(Record item) => Replace(new List<Record>(Items) { item });
    internal void Remove(string id) => Replace(Items.Where(item => item.Id != id).ToList());
    internal void Move(string id,string place,int x=0,int y=0,WorkroomItemCodec.Snapshot? snapshot=null,string slotName="")
    {
        var old=Find(id) ?? throw new InvalidOperationException("保管记录不存在。");
        var replacement=Copy(old,place,slotName,snapshot); replacement.X=x; replacement.Y=y;
        Replace(Items.Select(item=>item.Id==id?replacement:item).ToList());
    }
    internal bool Fits(WorkroomItemCodec.Shape shape,int x,int y,string? excluding=null) => StorageDocumentCodec.Fits(RoomOccupancy(excluding),shape,x,y);
    internal bool FindSpace(Record item,out int x,out int y)
    {
        var occupied=RoomOccupancy(item.Id);
        for(y=0;y<Rows;y++) for(x=0;x<Columns;x++) if(StorageDocumentCodec.Fits(occupied,item.Item.Footprint,x,y)) return true;
        x=y=0; return false;
    }
    // 占格网格只在 Refresh 重建，拖拽/落位碰撞检测复用缓存；仅在排除某房间物品
    // 时按需计算一次 excludedOccupancy，避免每帧遍历全部保管记录。
    private bool[] RoomOccupancy(string? excluding)
    {
        Refresh();
        if (excluding == null || !records.TryGetValue(excluding, out var item) || item.Place != "room") return roomOccupancy;
        if (excludedOccupancy != null && excludedId == excluding) return excludedOccupancy;
        excludedId = excluding;
        return excludedOccupancy = Occupancy(room, excluding);
    }
    internal bool HasStoredItem(PlayerStore store,string identifier)
    {
        if (!ReferenceEquals(owner,store) || !Ready) throw new InvalidOperationException("储物持有检查不属于当前有效会话。");
        ValidatePersisted(); return Items.Any(record=>ContainsIdentifier(record.Item,identifier));
    }
    private static bool ContainsIdentifier(WorkroomItemCodec.Snapshot item,string identifier) => item.Identifier==identifier || item.Nodes.Any(node=>node.Identifier==identifier ||
        node.SlotItems.Any(child=>ContainsIdentifier(child,identifier)) || (node.Composition?.Any(child=>ContainsIdentifier(child,identifier))??false) ||
        (node.Machine?.Parts.Any(part=>ContainsIdentifier(part.Item,identifier))??false));
    internal void RemoveTransferred(string id,GameItem native)
    {
        storage.ApplyExternalPublication(PrepareTransferredRemoval(id,native));
        BusinessRuntime.Wake();
    }
    internal FormalStoragePublication PrepareTransferredRemoval(string id,GameItem native,object? placementTicket=null)
    {
        var record=Find(id)??throw new InvalidOperationException("交付记录不存在。");
        if(!ItemSnapshotFacts.Get(record.Item).Collections.Any())
        {
            var next=Items.Where(item=>item.Id!=id).ToList();
            return placementTicket==null ? PrepareExternalReplacement(next,Epoch,Revision) :
                PreparePlacementCompletion(next,null,Epoch,Revision,placementTicket);
        }
        if(native.parentInventory==null||!GeneralHelper.IsItemOwned(native))throw new InvalidOperationException("收藏原物交付归属未确认。");
        var actual=WorkroomItemCodec.Capture(native);
        if(!WorkroomItemCodec.Identities(actual).OrderBy(i=>i).SequenceEqual(WorkroomItemCodec.Identities(record.Item).OrderBy(i=>i))||
            !ItemSnapshotFacts.Get(actual).Collections.OrderBy(i=>i.Definition.TypeId).SequenceEqual(ItemSnapshotFacts.Get(record.Item).Collections.OrderBy(i=>i.Definition.TypeId)))
            throw new InvalidOperationException("收藏交付完整身份/状态不一致。");
        var ledger=Collection;
        foreach(var value in ItemSnapshotFacts.Get(record.Item).Collections)
        {
            var entry=ledger.Entries.Single(e=>e.TypeId==value.Definition.TypeId);
            if(entry.Status=="pending"&&record.Place==CollectionCustodyRules.PendingPlace) ledger=CollectionLedger.Acquire(ledger,entry.TypeId,entry.SourceId,value.NativeId,record.Id);
            ledger=CollectionLedger.TransferExternal(ledger,entry.TypeId,entry.InstanceId);
        }
        var remaining=Items.Where(item=>item.Id!=id).ToList();
        return placementTicket==null ? PrepareExternalCollectionReplacement(remaining,ledger,Epoch,Revision) :
            PreparePlacementCompletion(remaining,ledger,Epoch,Revision,placementTicket);
    }
}
