using System;

namespace PCExpansion;

// The coordinator publishes its pending receipt BEFORE calling these operations.
// A callback returning or throwing is not proof of transfer: only readback is.
// Readback failures deliberately propagate, leaving that receipt unresolved.
internal static class WorkroomTransferProtocol
{
    internal enum DetachState { AtSource, OtherInventory, Detached }
    internal enum DeliveryState { Delivered, Detached, Unresolved }
    internal readonly struct DetachResult
    {
        internal DetachState State { get; }
        internal Exception? Failure { get; }
        internal DetachResult(DetachState state, Exception? failure)
        { State = state; Failure = failure; }
    }

    internal static DetachResult Detach(Action expel, Func<bool> atSource, Func<bool> hasParent)
    {
        Exception? failure = null;
        try { expel(); } catch (Exception ex) { failure = ex; }
        return new(atSource() ? DetachState.AtSource : hasParent() ? DetachState.OtherInventory : DetachState.Detached, failure);
    }

    internal static DeliveryState Deliver(Action accept, Func<bool> placedAndOwned, Func<bool> hasParent,
        Action<Exception> reportCallbackFailure)
    {
        try { accept(); } catch (Exception ex) { reportCallbackFailure(ex); }
        return placedAndOwned() ? DeliveryState.Delivered : hasParent() ? DeliveryState.Unresolved : DeliveryState.Detached;
    }
}
