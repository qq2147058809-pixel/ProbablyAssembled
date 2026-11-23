using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Configuration-only explanations share the actual buyer predicates. They do
// not inspect a live customer, modify eligibility tags, or create native items.
internal static class ComputerPurchaseDescription
{
    internal static IReadOnlyList<string>? InterestedBuyerKeys(WorkroomMachineAssembly.MachineInfo info,
        WorkroomMachineAssembly.Assessment assessment)
    {
        if (info.Kind != WorkroomMachineAssembly.Case || !assessment.Complete) return null;
        var parts = assessment.Parts;
        var tier = ComponentCatalog.Find(info.Body.Identifier)!.Tier;
        var label = MachineAssessment.Label(parts.Select(part => new MachinePartFacts(
            WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier, part.Broken)),
            ComponentCatalog.All.Where(type => !type.IsCase).Select(type => WorkroomMachineAssembly.KindForTag(type.Tag)));
        var lower = new AssemblerCommerceRules.CaseFacts(label, tier, false,
            parts.Any(part => part.Tier > 3), false);
        var upper = new UpperBuyerRules.CaseFacts(label, false, false,
            parts.Any(part => part.Tier < 3), parts.Max(part => part.Tier));
        var buyers = new List<string>();
        if (AssemblerCommerceRules.CaseRefusal(lower, true) == null) buyers.Add("text.e419ca83983b");
        if (UpperBuyerRules.AllowsCase(upper)) buyers.Add("computer.purchase.upper");
        if (AssemblerCommerceRules.CaseRefusal(lower) == null) buyers.Add("text.a36d8a69388a");
        return buyers;
    }

    internal static string Describe(WorkroomMachineAssembly.MachineInfo info, WorkroomMachineAssembly.Assessment assessment)
    {
        var buyers = InterestedBuyerKeys(info, assessment);
        if (buyers == null) return "";
        return buyers.Count == 0 ? LanguageText.Get("computer.purchase.none") :
            LanguageText.Get("computer.purchase.interested", string.Join(", ", buyers.Select(key => LanguageText.Get(key))));
    }
}
