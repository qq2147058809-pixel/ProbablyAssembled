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
        WakeServerRoom(store);
    }

    internal void WakeServerRoom(PlayerStore store)
    {
        ServerRoom.WorldChanged(store);
        ServerOrders.WorldChanged(store);
    }

    internal bool BeforeServerRoomSave() =>
        ServerRoom.BeforeSave() && ServerOrders.BeforeSave() &&
        !ServerRoom.AssetPending && !ServerOrders.Pending;

    internal bool CanLeaveServerRoomSession() =>
        ServerRoom.BeforeSessionChange() && ServerOrders.BeforeSessionChange();

    internal void LeaveServerRoomSession()
    {
        if (!CanLeaveServerRoomSession())
            throw new InvalidOperationException("机房资产或日结未决，不能清除会话。");
        ServerOrders.SessionLeaving();
        ServerRoom.SessionLeaving();
    }
}