using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal sealed partial class WorkroomStorage
{
    internal JObject ProductionState => State.ReadProduction();
    internal FormalStoragePublication PrepareProductionReplacement(IReadOnlyList<WorkroomStorageState.Record> items,
        JObject production, long epoch, long revision) => State.PrepareProductionReplacement(items, production, epoch, revision);
}

internal sealed partial class WorkroomStorageState
{
    internal const string ProductionKey = "Production";
    // Identity only: the published Extra tree is immutable. Consumers still get
    // a detached editable ledger from ReadProduction when this stamp changes.
    internal object? ProductionStamp
    {
        get
        {
            if (!Ready) throw new InvalidOperationException("生产会话尚未就绪。");
            return document.Extra[ProductionKey];
        }
    }
    internal bool OwnsNativeIdentity(int identity)
    {
        if (!Ready) throw new InvalidOperationException("生产会话尚未就绪。");
        return projection.NativeIdentities.Contains(identity);
    }
    internal JObject ReadProduction()
    {
        if (!Ready) throw new InvalidOperationException("生产会话尚未就绪。");
        return document.Extra[ProductionKey] is JObject value ? (JObject)value.DeepClone() :
            document.Extra[ProductionKey] == null ? new JObject() : throw new InvalidOperationException("生产账本不是对象。");
    }
    internal FormalStoragePublication PrepareProductionReplacement(IReadOnlyList<Record> items, JObject production,
        long epoch, long revision)
    {
        ValidatePersisted();
        if (Epoch != epoch || Revision != revision) throw new InvalidOperationException("生产账本已变化。");
        var plan = NewPlan(items.ToList(), CollectionBindingsChanged(items) ? CollectionStateCodec.Rebind(Collection, items) : null);
        plan.Extra = (JObject)document.Extra.DeepClone();
        plan.Extra[ProductionKey] = production.DeepClone();
        return BoundWriter.PrepareExternalPublication(plan, epoch, backendRevision, storage);
    }
}
