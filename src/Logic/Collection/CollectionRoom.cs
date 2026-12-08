namespace PCExpansion.Logic.Collection;

internal enum CollectionRoomAction { Display, Withdraw }
internal enum CollectionRoomPlace { Other, Room, Box, Display }

internal sealed class CollectionTransferFacts
{
    internal readonly bool SettlementReady, ServerReady, Active;
    internal readonly int SourceContracts, BasePower, BaseHeat;
    internal readonly decimal ReservedWatts;
    internal CollectionTransferFacts(bool settlementReady, bool serverReady, bool active,
        int sourceContracts, decimal reservedWatts, int basePower, int baseHeat)
    {
        SettlementReady = settlementReady; ServerReady = serverReady; Active = active;
        SourceContracts = sourceContracts; ReservedWatts = reservedWatts; BasePower = basePower; BaseHeat = baseHeat;
    }
}

internal sealed class CollectionRoomInput
{
    internal readonly string TypeId;
    internal readonly bool Owned, Root;
    internal readonly CollectionRoomPlace Place;
    internal readonly CollectionTransferFacts Transfer;
    internal CollectionRoomInput(string typeId, bool owned, bool root,
        CollectionRoomPlace place, CollectionTransferFacts transfer)
    {
        TypeId = typeId; Owned = owned; Root = root; Place = place; Transfer = transfer;
    }
}

internal sealed class CollectionRoomPlan
{
    internal readonly string DisplayRefusal, WithdrawRefusal;
    internal CollectionRoomPlan(string display, string withdraw)
    { DisplayRefusal = display; WithdrawRefusal = withdraw; }
    internal string Refusal(CollectionRoomAction action) => action switch
    {
        CollectionRoomAction.Display => DisplayRefusal,
        CollectionRoomAction.Withdraw => WithdrawRefusal,
        _ => "unavailable"
    };
    internal bool Allows(CollectionRoomAction action) => Refusal(action).Length == 0;
}

// Exhibition location changes never alter acquisition history or item condition.
internal static class CollectionRoom
{
    internal const string E5 = "pcrepair.collection.e5_2666v3";
    internal const string Doctor = "pcrepair.collection.doctor_machine";
    internal static string WithdrawalRefusal(string typeId, CollectionTransferFacts facts)
    {
        if (typeId is not (E5 or Doctor)) return "";
        if (!facts.ServerReady) return "unavailable";
        if (typeId == E5 && facts.SourceContracts > 0) return "contracts";
        if (typeId == Doctor && facts.Active &&
            (facts.ReservedWatts * 1.15m > facts.BasePower || facts.ReservedWatts > facts.BaseHeat)) return "capacity";
        return "";
    }
    internal static CollectionRoomPlan QuoteGallery(CollectionRoomPlace place, bool cabinetOccupied)
    {
        var stored = place is CollectionRoomPlace.Box or CollectionRoomPlace.Room;
        return new(stored && !cabinetOccupied ? "" : "unavailable",
            place == CollectionRoomPlace.Display ? "" : "unavailable");
    }

    internal static CollectionRoomPlan Quote(CollectionRoomInput input)
    {
        if (!input.Owned || !input.Root) return new("store_first", "unavailable");
        var stored = input.Place is CollectionRoomPlace.Room or CollectionRoomPlace.Box;
        var display = !stored ? "store_first" : !input.Transfer.SettlementReady ? "settlement" : "";
        var withdraw = input.Place != CollectionRoomPlace.Display ? "unavailable" :
            !input.Transfer.SettlementReady ? "settlement" : WithdrawalRefusal(input.TypeId, input.Transfer);
        return new(display, withdraw);
    }
}
