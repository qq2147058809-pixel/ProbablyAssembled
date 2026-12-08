using System;

namespace PCExpansion.Logic.Collection;

internal static class CollectionShopRules
{
    internal const string DoctorOriginal = "doctor_machine";
    internal const string Hat = "jiang_bai_hat";
    internal const string Coprocessor = "array_coprocessor";
    internal const string ProductionMachine = "doctor_machine_production";

    internal static int Price(string slug) => slug switch
    {
        DoctorOriginal => 18000,
        Hat => 30000,
        Coprocessor => 8000,
        ProductionMachine => 20000,
        _ => throw new ArgumentException("Unknown collection offer.", nameof(slug))
    };

    internal static int FirstSaleDay(int propertyDay, bool migratedWithGift) =>
        checked(propertyDay + (migratedWithGift ? 1 : 8));

    internal static bool VisitDue(int day, int firstSaleDay) =>
        firstSaleDay >= 0 && day >= firstSaleDay && (day - firstSaleDay) % 7 == 0;

    internal static bool FishIntroductionDue(int day, int propertyDay, bool pending, bool waitForSale, bool saleDue) =>
        propertyDay >= 0 && day > propertyDay && pending && (!waitForSale || saleDue);

    internal static bool DoctorUnlocked(int day) => day >= 40;

    internal static bool Replenishes(string slug) => slug is Coprocessor or ProductionMachine;

    internal static bool CanOffer(string slug, bool obtained, bool doctorUnlocked, bool sale, bool hatStock, bool productionStock) =>
        !obtained && (slug switch
        {
            DoctorOriginal => doctorUnlocked,
            Hat => sale && hatStock,
            Coprocessor => sale,
            ProductionMachine => sale && productionStock,
            _ => false
        });
}

internal enum CollectionBusinessOutcome { Committed, Refused, Stale, Waiting, Unknown, Failed }
internal enum CollectionQuestAction { Accept, Return, Cancel, Claim }
