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
        internal bool Native { get; }
        internal Gift(string identifier, bool native = false)
        { Identifier = identifier; Native = native; }
    }

    internal sealed class Plan
    {
        internal IReadOnlyList<Gift> Gifts { get; }
        internal bool UnlockAssembler { get; }
        internal bool EnableServerRoom { get; }
        internal Plan(bool merchant, bool apprentice, bool crypto)
        {
            UnlockAssembler = merchant;
            EnableServerRoom = crypto;
            var gifts = new List<Gift>();
            if (merchant)
            {
                foreach (var guide in HandbookIds.NewEditions) gifts.Add(new Gift(guide));
                gifts.Add(new Gift("satchel", native: true));
                gifts.Add(new Gift("pcrepair.parts_mill"));
                gifts.Add(new Gift("pcrepair.contact_card_0504"));
                gifts.Add(new Gift("pcrepair.sign_computer"));
                gifts.Add(new Gift("pcrepair.computer_case_t1_broken"));
                gifts.Add(new Gift("pcrepair.component_cpu_t1"));
            }
            if (apprentice)
            {
                void AddNative(string id, int count)
                {
                    for (var i = 0; i < count; i++) gifts.Add(new Gift(id, native: true));
                }
                AddNative("screwdriver", 1);
                AddNative("wire_cutter", 1);
                AddNative("common_electronic", 3);
                AddNative("wire", 2);
                AddNative("nuts_metal", 2);
                AddNative("printer_plastic", 3);
                AddNative("scrap_metal", 4);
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
