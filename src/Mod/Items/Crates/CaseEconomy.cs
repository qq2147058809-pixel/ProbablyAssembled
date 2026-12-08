using System;
using System.Linq;
using PCExpansion.Logic.Workroom;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>配件分档价值、损坏回收、物资箱基础价和整机组装估价。</summary>
internal static class CaseEconomy
{
    // Native sale entry points must stop before quoting a partially refreshed case.
    // Only derived purchase permissions are revoked; identity, contents and cash stay untouched.
    internal readonly record struct EvaluatedCase(string? Label, IReadOnlyList<PartRecord> Parts);

    internal static bool TryEvaluateForSale(GameItem item) => TryReadSaleCase(item, out _);
    internal static bool TryReadSaleCase(GameItem item, out EvaluatedCase? evaluated)
    {
        evaluated = null;
        if (!ComputerCase.IsCase(item)) return true;
        try { evaluated = EvaluateCore(item); return true; }
        catch (Exception error)
        {
            item.DisableTag(AssemblerClients.PurchaseTag, false);
            item.DisableTag(UpperBuyerClients.PurchaseTag, false);
            Core.Log?.Warning("机箱交易估价失败，本次交易已停止：" + error);
            return false;
        }
    }


    internal const string MachinePriceFeatureId = "pcrepair.machine_profile";

    internal sealed class PartRecord
    {
        internal PartRecord(string typeTag, int tier, bool broken, long? value = null)
        {
            TypeTag = typeTag;
            Tier = tier;
            Broken = broken;
            Value = value;
        }

        internal string TypeTag { get; }
        internal int Tier { get; }
        internal bool Broken { get; }
        internal long? Value { get; }
    }

    /// <summary>统一表中的五档固定箱价；出货不抬价，行情、零售和议价由原报价路径处理。</summary>
    internal static long CratePrice(int tier) => HardwareEconomyPrices.UnopenedCrate(tier);

    private static long ContentsValue(List<PartRecord> parts) => MachineAssembly.Value(0,
        parts.Where(part => FindType(part.TypeTag) != null).Select(part =>
            part.Value ?? ComponentCatalog.ValueFor(FindType(part.TypeTag)!, part.Tier, part.Broken)));

    /// <summary>
    /// 工作间装配、拆卸和交易检查时刷新估价与标签。
    /// 损坏机箱锁定时固定箱价，解锁后永远为 0；仅完好机箱可获得组装标签。
    /// </summary>
    internal static void EvaluateCase(GameItem caseItem, WorkroomMachineFacts.Facts? known = null)
    {
        if (ComputerCase.IsCase(caseItem)) EvaluateCore(caseItem, known);
    }
    internal static EvaluatedCase EvaluateCore(GameItem caseItem, WorkroomMachineFacts.Facts? known = null)
    {
#if FORMAL_DIAGNOSTICS
        var diagnosticStart = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
#endif
            var tier = CaseUnboxing.TierOf(caseItem);
            var machine = known ?? WorkroomMachineFacts.Read(caseItem);
            // Stored contents are included in our aggregate base price.
            // Do not let native container/misc values count them a second time.
            caseItem.EnableTag("IGNORE_CHILD_VALUE", false);
            caseItem.lateUnitValue = 0;
            if (machine == null && caseItem.IsTag(ComponentCatalog.BrokenTag))
            {
                caseItem.RemoveItemFeatureByID(MachinePriceFeatureId);
                ComponentNative.SetTradeProperties(caseItem, false, false);
                var brokenValue = caseItem.IsTag(CaseUnboxing.LockedTagName) ? CratePrice(tier) : 0;
                if (caseItem.IsTag(ProductionOutput.CaseValueTag))
                {
                    if (caseItem.IsTag(CaseUnboxing.LockedTagName) || !long.TryParse(caseItem.GetTagReadonly(ProductionOutput.CaseValueTag).GetString(), out brokenValue) || brokenValue < 1)
                        throw new InvalidOperationException("制造空箱残值无效。");
                }
                caseItem.SetValue(brokenValue);
                var empty = Array.Empty<PartRecord>();
                AssemblerTrading.RefreshCaseLowerForWorkroom(caseItem, null, empty);
                return new EvaluatedCase(null, empty);
            }

            var caseType = FindType(ComponentCatalog.CaseTag);
            var baseValue = machine?.BodyValue ?? (caseType == null ? 0 : ComponentCatalog.ValueFor(caseType, tier, false));
            var parts = machine != null ? new List<PartRecord>(machine.Parts) : ReadCrateParts(caseItem);
            var label = machine == null ? SelectMachineLabel(parts) :
                machine.Complete ? SelectMachineLabel(parts) : null;
            // A loose empty case already has its saved body value. Reopening a sale preview
            // must not upgrade an old case to the current factory price.
            var normalValue = machine?.Value ?? (parts.Count == 0 ? caseItem.unitValue :
                checked(baseValue + ContentsValue(parts)));
            // The serialized machine value must always equal its saved body and parts.
            // Market premiums belong to quote getters, never to the item snapshot.
            caseItem.SetValue(normalValue);
            SetMachineProfileFeature(caseItem, label, MachineAssessment.BonusPercent(label));
            var eligibility = MachineAssessment.CaseTrade(machine?.BodyBroken == true,
                parts.Select(part => new MachinePartFacts(WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier, part.Broken)));
            ComponentNative.SetTradeProperties(caseItem, eligibility.HighEnd, eligibility.HighContraband);
            AssemblerTrading.RefreshCaseLowerForWorkroom(caseItem, label, parts);
            return new EvaluatedCase(label, parts);
#if FORMAL_DIAGNOSTICS
        }
        finally
        {
            FeedbackDiagnostics.CaseEvaluated(caseItem, diagnosticStart);
        }
#endif
    }

    private static void SetMachineProfileFeature(GameItem item, string? label, int percent)
    {
        if (percent <= 0 || string.IsNullOrEmpty(label))
        {
            item.RemoveItemFeatureByID(MachinePriceFeatureId);
            return;
        }

        var feature = item.FindItemFeatureByID(MachinePriceFeatureId);
        if (feature == null)
        {
            // Use the game's factory to initialize all fields required by its negotiation UI.
            feature = ItemFeatureList.Discount(percent);
            feature.identifier = MachinePriceFeatureId;
            item.AddItemFeature(feature);
        }

        feature.featureType = ItemFeature.FeatureType.Normale;
        feature.valueStage = ItemFeature.ValueStage.Final;
        ComponentNative.SetFeatureInitiallyShown(feature);
        feature.isPublicHidden = true;
        feature.isExposable = false;
        feature.SetExposed(true);
        feature.SetValueModifier(percent);
        var key = CaseDisplay.ProfileNameKey(label);
        var display = key == null ? label : LanguageText.Get(key);
        feature.SetPublicDisplay(display);
        feature.SetActualDisplay(display);
    }

    internal static int HighestStoredPartTier(GameItem caseItem)
    {
        var highest = 0;
        foreach (var part in ReadParts(caseItem)) highest = Math.Max(highest, part.Tier);
        return highest;
    }

    /// <summary>返回满足条件的唯一机型，用于检测成功反馈；机型判定和售价不依赖 Tooltip 标签。</summary>
    internal static string? MachineLabel(GameItem caseItem)
    {
        if (!ComputerCase.IsCase(caseItem) || caseItem.IsTag(ComponentCatalog.BrokenTag)) return null;
        InspectCase(caseItem, out var label);
        return label;
    }

    internal static List<PartRecord> InspectCase(GameItem caseItem, out string? label)
    {
        var machine = WorkroomMachineFacts.Read(caseItem);
        var parts = machine != null ? new List<PartRecord>(machine.Parts) : ReadCrateParts(caseItem);
        label = caseItem.IsTag(ComponentCatalog.BrokenTag) || (machine != null && !machine.Complete)
            ? null : SelectMachineLabel(parts);
        return parts;
    }

    private static string? SelectMachineLabel(List<PartRecord> parts) => MachineAssessment.Label(
        parts.Select(part => new MachinePartFacts(WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier, part.Broken)),
        ComponentCatalog.All.Where(type => !type.IsCase).Select(type => WorkroomMachineAssembly.KindForTag(type.Tag)));

    private static List<PartRecord> ReadParts(GameItem caseItem)
    {
        if (WorkroomMachineFacts.Read(caseItem) is { } machine) return new List<PartRecord>(machine.Parts);
        return ReadCrateParts(caseItem);
    }
    private static List<PartRecord> ReadCrateParts(GameItem caseItem)
    {
        var parts = new List<PartRecord>();
        foreach (var snapshot in WorkroomCrateContents.Read(caseItem))
        {
            var spec = ComponentCatalog.Find(snapshot.Identifier) ?? throw new InvalidOperationException("物资箱内容型号无效。");
            parts.Add(new PartRecord(spec.Owner.Tag, spec.Tier, !WorkroomComponentAssembly.Intact(snapshot), snapshot.Value));
        }
        return parts;
    }
    internal static List<PartRecord> Parts(GameItem caseItem) => ReadParts(caseItem);

    private static ComponentCatalog.Type? FindType(string tag)
    {
        foreach (var type in ComponentCatalog.All)
            if (type.Tag == tag) return type;
        return null;
    }
}
