using System;

namespace PCExpansion.Logic.Collection;

internal static class CollectionShopRules
{
    internal static int Price(string slug) => slug switch
    {
        "doctor_machine" => 18000,
        "jiang_bai_hat" => 30000,
        _ => throw new ArgumentException("Unknown collection offer.", nameof(slug))
    };
    internal static bool FishIntroductionDue(int day, bool alreadyReserved) => day == 45 && !alreadyReserved;
    internal static bool VisitDue(int day) => day >= 70 && (day - 70) % 7 == 0;
    internal static bool DoctorUnlocked(int day, int qualifiedNights) => day >= 40 && qualifiedNights >= 7;
    internal static bool CanOffer(string slug, bool obtained, bool doctorUnlocked, bool hatMissed) =>
        !obtained && (slug == "doctor_machine" ? doctorUnlocked : slug == "jiang_bai_hat" && hatMissed);
    internal static bool CanAfford(string slug, int cash) => cash >= Price(slug);
}

internal enum CollectionBusinessOutcome { Committed, Refused, Stale, Waiting, Unknown, Failed }
internal enum CollectionQuestAction { Accept, Return, Cancel, Claim }
