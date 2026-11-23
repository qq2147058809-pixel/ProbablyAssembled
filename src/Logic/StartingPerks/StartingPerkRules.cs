using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PCExpansion.Logic.StartingPerks;

internal static class StartingPerkRules
{
    internal const string Source = "pcexpansion";
    internal const string EfficientRecycling = Source + ".efficient_recycling";
    internal const string ComputerApprentice = Source + ".computer_apprentice";
    internal const string CryptoExpert = Source + ".crypto_expert";

    internal readonly struct Definition
    {
        internal string Name { get; }
        internal string Id => Source + "." + Name;
        internal int Cost { get; }
        internal Definition(string name, int cost) { Name = name; Cost = cost; }
    }

    internal static readonly IReadOnlyList<Definition> Definitions =
        new ReadOnlyCollection<Definition>(new[] {
            new Definition("efficient_recycling", 1),
            new Definition("computer_apprentice", 1),
            new Definition("crypto_expert", 1)
        });

    internal readonly struct Gift
    {
        internal string Identifier { get; }
        internal bool RepairMaterial { get; }
        internal Gift(string identifier, bool repairMaterial = false)
        { Identifier = identifier; RepairMaterial = repairMaterial; }
    }

    internal sealed class Plan
    {
        internal IReadOnlyList<Gift> Gifts { get; }
        internal bool UnlockAssembler { get; }
        internal bool EnableServerRoom { get; }
        internal Plan(bool apprentice, bool crypto, IEnumerable<string> repairMaterials)
        {
            UnlockAssembler = apprentice;
            EnableServerRoom = crypto;
            var gifts = new List<Gift>();
            if (apprentice)
            {
                gifts.Add(new Gift("pcrepair.contact_card_0504"));
                foreach (var guide in HandbookIds.NewEditions) gifts.Add(new Gift(guide));
                foreach (var material in repairMaterials) gifts.Add(new Gift(material, true));
            }
            if (crypto)
            {
                gifts.Add(new Gift("pcrepair.mining_case_t1"));
                gifts.Add(new Gift("pcrepair.component_gpu_t1"));
            }
            Gifts = gifts.AsReadOnly();
        }
    }
}
