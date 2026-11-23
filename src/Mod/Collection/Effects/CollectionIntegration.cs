using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>
/// Optional integration API v1. Current is an immutable managed snapshot.
/// Changed runs on the game thread. Consumers own their external subscriptions.
/// This API grants no gameplay effect and has no dependency on a third-party mod.
/// </summary>
public static class CollectionIntegration
{
    public const int ApiVersion = 1;
    public const string GoldenXiyaTypeId = "pcrepair.collection.golden_xiya";

    public sealed class Snapshot
    {
        internal Snapshot(long sessionEpoch, long revision, bool available, bool acquired, bool displayed)
        { SessionEpoch = sessionEpoch; Revision = revision; Available = available; Acquired = acquired; Displayed = displayed; }
        public long SessionEpoch { get; }
        public long Revision { get; }
        public bool Available { get; }
        public bool Acquired { get; }
        public bool Displayed { get; }
    }

    private static volatile Snapshot current = new(-1, 0, false, false, false);
    private static CollectionEffectsRuntime? owner;
    private static Snapshot? requested;
    private static bool publishing;
    public static Snapshot Current => current;
    public static event Action<Snapshot>? Changed;

    internal static void Bind(CollectionEffectsRuntime value) => owner = value;
    internal static void Unbind(CollectionEffectsRuntime value)
    { if (ReferenceEquals(owner, value)) owner = null; }

    internal static void Publish(CollectionEffectsRuntime value, CollectionEffectsRuntime.Projection projection)
    {
        if (!ReferenceEquals(owner, value)) return;
        var slot = projection.Ready ? projection.Presentation.Slots.FirstOrDefault(item => item.TypeId == GoldenXiyaTypeId) : null;
        requested = new Snapshot(projection.Epoch, 0, projection.Ready, slot?.EverObtained == true, slot?.IsDisplayed == true);
        if (publishing) return;
        publishing = true;
        var failures = new List<Exception>();
        try
        {
            var notifications = 0;
            while (requested != null)
            {
                var input = requested; requested = null;
                var before = current;
                if (before.SessionEpoch == input.SessionEpoch && before.Available == input.Available &&
                    before.Acquired == input.Acquired && before.Displayed == input.Displayed) continue;
                var next = new Snapshot(input.SessionEpoch, checked(before.Revision + 1), input.Available, input.Acquired, input.Displayed);
                current = next;
                if (++notifications > 8)
                {
                    Warn("收藏联动订阅连续修改状态，已停止本次递归通知；请只读查询。");
                    break;
                }
                var listeners = Changed;
                if (listeners == null) continue;
                foreach (Action<Snapshot> listener in listeners.GetInvocationList())
                    try { listener(next); } catch (Exception error) { failures.Add(error); }
            }
        }
        finally { publishing = false; }
        if (failures.Count != 0) throw new AggregateException("收藏联动通知未完成，已发布快照保留。", failures);
    }

    private static void Warn(string text)
    { Core.Log?.Warning(text); }
}
