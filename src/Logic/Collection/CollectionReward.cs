using System;

namespace PCExpansion.Logic.Collection;

internal enum RewardChannel { Counter, Scavenging, Storage, QuestDesk }
internal enum RewardPreparation { Refused, Reserve, CreateSnapshot, ExistingSnapshot, Delivered }
internal enum RewardDestination { Wait, Native, Box }
internal enum RewardOutcome { Delivered, Exposed, Waiting, Refused, Unknown, Failed }

// Decisions use ledger/native facts supplied by Mod; no JSON, native objects or
// second mutable reward history live in this layer.
internal static class CollectionReward
{
    internal static RewardPreparation Prepare(bool exists, bool sameSource, bool sameCondition,
        string status, bool everObtained)
    {
        if (exists && (!sameSource || !sameCondition)) return RewardPreparation.Refused;
        if (!exists) return RewardPreparation.Reserve;
        if (everObtained) return RewardPreparation.Delivered;
        return status == "reserved" ? RewardPreparation.CreateSnapshot :
            status == "pending" ? RewardPreparation.ExistingSnapshot : RewardPreparation.Refused;
    }

    internal static RewardDestination Destination(RewardChannel channel, bool channelReady, bool canInsert, bool fits)
    {
        if (channel == RewardChannel.Storage) return RewardDestination.Box;
        if (!channelReady || !canInsert) return RewardDestination.Wait;
        if (fits) return RewardDestination.Native;
        return channel == RewardChannel.Counter ? RewardDestination.Box : RewardDestination.Wait;
    }

    internal static bool CanFinishSource(RewardOutcome outcome) => outcome == RewardOutcome.Delivered;
}
