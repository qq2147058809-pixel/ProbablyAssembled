using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Presentation receives its own immutable facts, independent of Logic or Mod DTOs.
internal static class CollectionPresentation
{
    internal static string ArtworkName(string typeId, bool broken) =>
        "collection_" + typeId.Substring("pcrepair.collection.".Length) + "_item_" +
        (broken ? "broken" : "intact");

    internal enum Status { Missing, Reserved, Pending, Broken, Displayed, Stored, Installed, External }

    internal readonly struct SlotFacts
    {
        internal readonly string TypeId, InstanceId, SourceId, RecordId, EntryStatus, Condition, Place;
        internal readonly int SlotIndex;
        internal readonly bool EverObtained, EverIntact, HasRecord, Root, DisplayPlace, PendingPlace;
        internal SlotFacts(string typeId, int slotIndex, string instanceId, string sourceId, string recordId,
            string entryStatus, string condition, bool everObtained, bool everIntact, string place,
            bool hasRecord, bool root, bool displayPlace, bool pendingPlace)
        {
            TypeId = typeId; SlotIndex = slotIndex; InstanceId = instanceId; SourceId = sourceId; RecordId = recordId;
            EntryStatus = entryStatus; Condition = condition; EverObtained = everObtained; EverIntact = everIntact;
            Place = place; HasRecord = hasRecord; Root = root; DisplayPlace = displayPlace; PendingPlace = pendingPlace;
        }
    }

    internal sealed class WithdrawalLock : IEquatable<WithdrawalLock>
    {
        internal WithdrawalLock(string typeId, string reasonKey, IEnumerable<string>? contractIds = null,
            int? earliestWithdrawalDay = null)
        {
            if (string.IsNullOrWhiteSpace(typeId) || string.IsNullOrWhiteSpace(reasonKey))
                throw new ArgumentException("收藏取出限制必须包含类型与原因。");
            TypeId = typeId; ReasonKey = reasonKey;
            ContractIds = Array.AsReadOnly((contractIds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal).ToArray());
            EarliestWithdrawalDay = earliestWithdrawalDay;
        }
        internal string TypeId { get; }
        internal string ReasonKey { get; }
        internal IReadOnlyList<string> ContractIds { get; }
        internal int? EarliestWithdrawalDay { get; }
        public bool Equals(WithdrawalLock? other) => other != null && TypeId == other.TypeId &&
            ReasonKey == other.ReasonKey && EarliestWithdrawalDay == other.EarliestWithdrawalDay &&
            ContractIds.SequenceEqual(other.ContractIds, StringComparer.Ordinal);
        public override bool Equals(object? other) => other is WithdrawalLock value && Equals(value);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(TypeId);
    }

    internal sealed class Slot
    {
        internal Slot(SlotFacts facts, WithdrawalLock? withdrawalLock)
        {
            TypeId = facts.TypeId; SlotIndex = facts.SlotIndex;
            InstanceId = facts.InstanceId; SourceId = facts.SourceId; RecordId = facts.RecordId;
            EverObtained = facts.EverObtained; EverIntact = facts.EverIntact;
            IsBroken = facts.Condition == "broken";
            IsDisplayed = facts.EntryStatus == "owned" && facts.HasRecord && facts.DisplayPlace;
            IsInstalled = facts.EntryStatus == "owned" && facts.HasRecord && (!facts.Root || facts.Place is "slot" or "rack");
            State = facts.EntryStatus switch
            {
                "" => Status.Missing, "reserved" => Status.Reserved, "pending" => Status.Pending,
                "external" => Status.External, _ => IsBroken ? Status.Broken : IsDisplayed ? Status.Displayed :
                    IsInstalled ? Status.Installed : Status.Stored
            };
            ClueKey = Key("clue");
            NameKey = EverObtained ? Key("name") : null;
            DescriptionKey = EverObtained ? Key("description") : null;
            EffectKey = EverObtained ? Key("effect") : null;
            Withdrawal = IsDisplayed ? withdrawalLock : null;
            CanDisplay = facts.EntryStatus == "owned" && facts.HasRecord && facts.Root && facts.Place is "box" or "room";
            CanWithdraw = IsDisplayed && Withdrawal == null;
            CanClaim = facts.EntryStatus == "pending" && facts.HasRecord && facts.PendingPlace;
        }
        private string Key(string suffix) => "collection." + TypeId.Substring("pcrepair.collection.".Length) + "." + suffix;
        internal string TypeId { get; }
        internal int SlotIndex { get; }
        internal string InstanceId { get; }
        internal string SourceId { get; }
        internal string RecordId { get; }
        internal Status State { get; }
        internal bool EverObtained { get; }
        internal bool EverIntact { get; }
        internal bool IsBroken { get; }
        internal bool IsDisplayed { get; }
        internal bool IsInstalled { get; }
        internal bool IsSilhouette => !EverObtained;
        internal string? NameKey { get; }
        internal string? DescriptionKey { get; }
        internal string? EffectKey { get; }
        internal string ClueKey { get; }
        internal bool CanDisplay { get; }
        internal bool CanWithdraw { get; }
        internal bool CanClaim { get; }
        internal WithdrawalLock? Withdrawal { get; }
        internal bool SameValues(Slot other) => TypeId == other.TypeId && SlotIndex == other.SlotIndex &&
            InstanceId == other.InstanceId && SourceId == other.SourceId && RecordId == other.RecordId &&
            State == other.State && EverObtained == other.EverObtained && EverIntact == other.EverIntact &&
            IsBroken == other.IsBroken && IsDisplayed == other.IsDisplayed && IsInstalled == other.IsInstalled &&
            CanDisplay == other.CanDisplay && CanWithdraw == other.CanWithdraw && CanClaim == other.CanClaim &&
            Equals(Withdrawal, other.Withdrawal);
    }

    internal sealed class Snapshot : IEquatable<Snapshot>
    {
        internal Snapshot(IEnumerable<Slot> slots)
        {
            Slots = Array.AsReadOnly(slots.ToArray());
            ObtainedCount = Slots.Count(value => value.EverObtained);
            IntactCount = Slots.Count(value => value.EverIntact);
            DisplayedCount = Slots.Count(value => value.IsDisplayed);
            CommemorativePlaqueUnlocked = Slots.Count != 0 && IntactCount == Slots.Count;
        }
        internal IReadOnlyList<Slot> Slots { get; }
        internal int ObtainedCount { get; }
        internal int IntactCount { get; }
        internal int DisplayedCount { get; }
        internal bool CommemorativePlaqueUnlocked { get; }
        public bool Equals(Snapshot? other)
        {
            if (other == null || Slots.Count != other.Slots.Count) return false;
            for (var i = 0; i < Slots.Count; i++) if (!Slots[i].SameValues(other.Slots[i])) return false;
            return true;
        }
        public override bool Equals(object? other) => other is Snapshot value && Equals(value);
        public override int GetHashCode() => ObtainedCount ^ IntactCount << 8 ^ DisplayedCount << 16;
    }

    internal static Snapshot Build(IReadOnlyList<SlotFacts> facts, IReadOnlyList<WithdrawalLock>? withdrawalLocks = null)
    {
        var locks = (withdrawalLocks ?? Array.Empty<WithdrawalLock>()).ToDictionary(value => value.TypeId, StringComparer.Ordinal);
        return new Snapshot(facts.Select(value =>
        {
            locks.TryGetValue(value.TypeId, out var restriction);
            return new Slot(value, restriction);
        }));
    }
}
