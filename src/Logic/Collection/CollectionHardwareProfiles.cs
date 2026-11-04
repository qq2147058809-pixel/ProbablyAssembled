using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>收藏硬件唯一性能表；型号身份与展示效果分别计算。</summary>
internal static class CollectionHardwareProfiles
{
    internal const string DoctorIdentifier = "pcrepair.collection.doctor_machine";
    internal const string DoctorBrokenIdentifier = DoctorIdentifier + "_broken";
    internal sealed record Profile(string Identifier, string Kind, int Tier, long MemoryGB,
        decimal BaseCompute, long RequiredMemoryGB, decimal Watts,
        decimal Stable5090Multiplier, decimal Market5090Multiplier);

    private static readonly Dictionary<string, Profile> profiles = new(StringComparer.Ordinal)
    {
        ["pcrepair.collection.bridal_miku"] = new("pcrepair.collection.bridal_miku", "gpu", 5, 32, 60, 32, 190, 5, 1),
        ["pcrepair.collection.sponsor_4070"] = new("pcrepair.collection.sponsor_4070", "gpu", 5, 32, 60, 32, 190, 4, 4),
        ["pcrepair.collection.tactical_690"] = new("pcrepair.collection.tactical_690", "gpu", 4, 8, 39, 16, 190, 0, 0),
        ["pcrepair.collection.e5_2666v3"] = new("pcrepair.collection.e5_2666v3", "cpu", 3, 0, 25, 32, 45, 0, 0)
    };
    // Broken variants have no usable hardware profile.
    internal static bool TryComponent(string? identifier, out Profile profile)
    {
        if (identifier != null && profiles.TryGetValue(identifier, out var found)) { profile = found; return true; }
        profile = null!; return false;
    }
    internal static bool IsDoctorBody(string? identifier) => identifier is DoctorIdentifier or DoctorBrokenIdentifier;

    internal static bool CanInstall(string? identifier, string kind, string machineKind) =>
        TryComponent(identifier, out var profile) && profile.Kind == kind &&
        (kind == "gpu" || machineKind == "server");
}
