using System;

namespace PCExpansion;

// The admitted driver coordinates its two room runtimes; no global facade
// re-resolves a potentially different driver in the middle of a lifecycle step.
internal sealed partial class WorkroomDriver
{
    internal void BindServerRoomSession(PlayerStore store)
    {
        if (!Storage.SessionMatches(store))
            throw new InvalidOperationException("机房只在正式保管会话就绪后绑定。");
        ServerRoom.SessionReady(store);
        ServerOrders.SessionReady(store);
        ProductionSupplies.SessionReady(store);
        Procurement.SessionReady(store);
        WakeServerRoom(store);
    }

    internal void WakeServerRoom(PlayerStore store)
    {
        ServerRoom.WorldChanged(store);
        ServerOrders.WorldChanged(store);
        ProductionSupplies.WorldChanged(store);
        Procurement.WorldChanged(store);
    }

    internal bool BeforeServerRoomSave() =>
        ServerRoom.BeforeSave() && ServerOrders.BeforeSave() && ProductionSupplies.BeforeSave() && Procurement.BeforeSave() &&
        !ServerRoom.AssetPending && !ServerOrders.Pending;

    internal bool CanLeaveServerRoomSession() =>
        ServerRoom.BeforeSessionChange() && ServerOrders.BeforeSessionChange() && ProductionSupplies.BeforeSessionChange() && Procurement.BeforeSessionChange();

    internal void LeaveServerRoomSession()
    {
        Procurement.SessionLeaving();
        ProductionSupplies.SessionLeaving();
        ServerOrders.SessionLeaving();
        ServerRoom.SessionLeaving();
    }
}
