using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
namespace PCExpansion;

[HarmonyPatch]
internal static class BusinessWorldEventsPatch
{
    private struct Observation
    {
        internal UiReference Store, Client, Head;
        internal bool Arrived;
        internal int Queued;
        internal bool Same(Observation other) => Store == other.Store && Client == other.Client &&
            Head == other.Head && Arrived == other.Arrived && Queued == other.Queued;
    }

    private static Observation Observe()
    {
        var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
        var queue = store?.storeClientManager?.clientStack;
        return new Observation { Store = store?.ReferenceKey() ?? UiReference.Zero,
            Client = store?.currentClientInstance?.ReferenceKey() ?? UiReference.Zero,
            Arrived = store?.isClientArrived == true, Queued = queue?.Count ?? 0,
            Head = queue != null && queue.Count != 0 ? queue[0]?.ReferenceKey() ?? UiReference.Zero : UiReference.Zero };
    }

    private static void Prefix(MethodBase __originalMethod, out Observation? __state)
    {
        __state = null;
        // TryCallNextClient can be an idle native poll. Its no-op calls (and
        // repeated UI hide/leave calls) must not restart every business module.
        if (__originalMethod.Name != "TryCallNextClient" && __originalMethod.Name != "GetNextClient" &&
            __originalMethod.Name != "HideClient" && __originalMethod.Name != "OnClientStartLeaving" &&
            __originalMethod.Name != "QueueClientLeaveAnimation") return;
        try
        {
            if (__originalMethod.Name == "GetNextClient")
            {
                var store = WorkroomNativeContext.ExistingStore();
                if (store?.storeClientManager?.clientStack?.Count > 1)
                {
                    // Ordering must be fixed before the native dequeue, not
                    // by a delayed callback after a different visitor arrives.
                    WorkroomDriver.Current?.ServerOrders.PrioritizeQueued(store);
                    WorkroomDriver.Current?.JiangbaiStory.Prioritize(store);
                }
            }
            __state = Observe();
        }
        catch (Exception ex) { try { Core.Debug("来客事件快照暂未就绪：" + ex.Message); } catch { } }
    }

    private static IEnumerable<MethodBase> TargetMethods()
    {
        // Signatures verified in the installed Assembly-CSharp interop assembly.
        // These callbacks wake a later observation; leaving-start is not proof
        // that the visitor is gone, and SaveGame completion is not inferred here.
        // Dismiss clears currentClientInstance before the nested UI callbacks;
        // their unchanged snapshots can suppress Wake, so observe dismissal itself.
        foreach (var name in new[] { "BeginDay", "OnShutterOpened", "GetNextClient", "TryCallNextClient",
            "OnItemBought", "OnItemsSold", "DismissCurrentClient" })
        {
            var arguments = name switch
            {
                "OnItemBought" => new[] { typeof(GameItem), typeof(int) },
                "OnItemsSold" => new[] { typeof(List<GameItem>) },
                "DismissCurrentClient" => new[] { typeof(bool), typeof(bool), typeof(bool) },
                _ => Type.EmptyTypes
            };
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), name, arguments) ?? throw new MissingMethodException(name);
        }
        foreach (var name in new[] { "OnArrived", "SetImmediatlyArrive", "StartLeavingStore", "StartLeavingStoreRight" })
            yield return AccessTools.DeclaredMethod(typeof(StoreClientMono), name, Type.EmptyTypes) ?? throw new MissingMethodException(name);
        yield return AccessTools.DeclaredMethod(typeof(StoreClientManager), "AddNextClient", new[] { typeof(StoreClient) }) ?? throw new MissingMethodException("AddNextClient");
        foreach (var name in new[] { "HideClient", "OnClientStartLeaving", "QueueClientLeaveAnimation" })
            yield return AccessTools.DeclaredMethod(typeof(StoreUIManager), name,
                name == "HideClient" ? Type.EmptyTypes : new[] { typeof(bool) }) ?? throw new MissingMethodException(name);
    }

    private static Exception? Finalizer(Exception? __exception, Observation? __state, MethodBase __originalMethod)
    {
        var cleanupFailed = false;
        if (__originalMethod.Name == "OnShutterOpened")
            try { var store = WorkroomNativeContext.ExistingStore(); if (store != null) WorkroomDriver.Current?.CollectionBusiness.OnOpenDay(store); }
            catch (Exception ex) { try { Core.Log?.Warning("收藏商人排队未完成：" + ex.Message); } catch { } }
        if (__originalMethod.Name is "HideClient" or "OnClientStartLeaving" or "QueueClientLeaveAnimation" or "DismissCurrentClient")
            try { WorkroomDriver.Current?.CollectionBusiness.ClientEnded(); }
            catch (Exception ex)
            {
                cleanupFailed = true;
                // Lifecycle cleanup must not replace a native exception or
                // prevent the remaining business modules from observing it.
                try { Core.Log?.Warning("收藏商人离场清理未完成：" + ex.Message); } catch { }
            }
        // A native operation can change state before throwing. The normal
        // module validators decide what actually committed on the next wake.
        if (!cleanupFailed && __state.HasValue)
            try { if (__state.Value.Same(Observe())) return __exception; }
            catch { /* Changed/unknown native ownership needs a later observation. */ }
        try { BusinessRuntime.Wake(); }
        catch (Exception ex) { try { Core.Log?.Warning("来客事件观察未完成：" + ex.Message); } catch { } }
        return __exception;
    }
}
