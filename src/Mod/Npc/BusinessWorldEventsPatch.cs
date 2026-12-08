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
        internal CollectionBusinessRuntime.MerchantDismissal? Dismissing;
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

    private static void Prefix(object __instance, MethodBase __originalMethod, out Observation? __state)
    {
        __state = null;
        if (__originalMethod.Name == "DismissCurrentClient")
        {
            var business = WorkroomDriver.Current?.CollectionBusiness;
            __state = new Observation { Dismissing = business?.CaptureMerchantDismissal((PlayerStore)__instance) };
            return;
        }
        // TryCallNextClient can be an idle native poll. Its no-op calls (and
        // repeated UI hide/leave calls) must not restart every business module.
        if (__originalMethod.Name != "TryCallNextClient" && __originalMethod.Name != "GetNextClient" &&
            __originalMethod.Name != "HideClient" && __originalMethod.Name != "OnClientStartLeaving" &&
            __originalMethod.Name != "QueueClientLeaveAnimation") return;
        if (__originalMethod.Name == "GetNextClient")
        {
            PlayerStore? store = null;
            try { store = WorkroomNativeContext.ExistingStore(); }
            catch (Exception error) { Core.Log?.Warning("读取来客排序场景失败：" + error); }
            if (store?.storeClientManager?.clientStack?.Count > 1)
            {
                try { WorkroomDriver.Current?.ServerOrders.PrioritizeQueued(store); }
                catch (Exception error) { Core.Log?.Warning("预订队列排序失败：" + error); }
                try { WorkroomDriver.Current?.JiangbaiStory.Prioritize(store); }
                catch (Exception error) { Core.Log?.Warning("江白队列排序失败：" + error); }
            }
        }
        try { __state = Observe(); }
        catch (Exception error) { Core.Log?.Warning("来客事件前读取队列失败：" + error); }
    }

    private static IEnumerable<MethodBase> TargetMethods()
    {
        // Signatures verified in the installed Assembly-CSharp assembly.
        // These callbacks wake a later observation; leaving-start is not proof
        // that the visitor is gone, and SaveGame completion is not inferred here.
        // Dismiss clears currentClientInstance before the nested UI callbacks;
        // their unchanged snapshots can suppress Wake, so observe dismissal itself.
        // BuyOutStore and OnMortgagePaidOff both set IsPropertyPaid before calling OnStoreOwned.
        foreach (var name in new[] { "BeginDay", "OnShutterOpened", "OnStoreOwned", "GetNextClient", "TryCallNextClient",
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
            yield return ModReflect.Target(typeof(StoreUIManager), name,
                name == "HideClient" ? Type.EmptyTypes : new[] { typeof(bool) }) ?? throw new MissingMethodException(name);
    }

    private static void Postfix(object __instance, MethodBase __originalMethod)
    {
        if (__originalMethod.Name == "OnStoreOwned")
            WorkroomDriver.Current?.CollectionBusiness.OnPropertyOwned((PlayerStore)__instance);
        if (__originalMethod.Name is "OnArrived" or "SetImmediatlyArrive")
        {
            var store = WorkroomNativeContext.ExistingStore();
            if (store != null) WorkroomDriver.Current?.CollectionBusiness.ClientStarted(store);
        }
    }

    private static Exception? Finalizer(Exception? __exception, Observation? __state, MethodBase __originalMethod)
    {
        var name = __originalMethod.Name;
        if (name == "OnShutterOpened" && __exception == null)
            try { var store = WorkroomNativeContext.ExistingStore(); if (store != null) WorkroomDriver.Current?.CollectionBusiness.OnOpenDay(store); }
            catch (Exception error) { Core.Log?.Warning("收藏开店安排失败：" + error); }
        var dismissal = __state?.Dismissing;
        var departed = dismissal != null && dismissal.Runtime.MerchantDismissalCurrent(dismissal);
        if (departed || name is "HideClient" or "OnClientStartLeaving" or "QueueClientLeaveAnimation")
            try { (dismissal?.Runtime ?? WorkroomDriver.Current?.CollectionBusiness)?.ClientEnded(); }
            catch (Exception error) { Core.Log?.Warning("来客结束观察失败：" + error); }
        var changed = true;
        if (__state.HasValue && name != "DismissCurrentClient")
            try { changed = !__state.Value.Same(Observe()); }
            catch (Exception error) { Core.Log?.Warning("来客事件后读取队列失败：" + error); }
        if (changed || __exception != null)
            try { BusinessRuntime.Wake(); }
            catch (Exception error) { Core.Log?.Warning("来客变化通知失败：" + error); }
        if (departed) dismissal!.Runtime.MerchantDismissed(dismissal);
        return __exception;
    }
}
