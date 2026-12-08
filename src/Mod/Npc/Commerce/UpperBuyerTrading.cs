using System;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Current upper-buyer purchase facts and native acceptance-tag projection.</summary>
internal static class UpperBuyerTrading
{
    internal static void ConfigurePurchaseRules(StoreClient client)
    {
        // 只保留本 NPC 的隐藏收购标记，避免模板原有的奢侈品偏好混入电脑收购条件。
        client.clientBuyingTagList = new System.Collections.Generic.List<string>();
        client.clientBuyingTagList.Add(UpperBuyerClients.PurchaseTag);
        client.clientBuyingIdList = new System.Collections.Generic.List<string>();
        client.clientBlackTagList = new System.Collections.Generic.List<string>();
        client.clientBlackIdList = new System.Collections.Generic.List<string>();
        client.willAcceptItem = (Func<GameItem, bool>)IsAllowedPurchase;
        client.noAcceptingContraband = false;
        client.AcceptingContrabandOverride = true;
        client.isRequireVariety = false;
        client.isMultiBuyDisabled = false;
        // 原版直接把该值传给 Discount 的价值修正；负数才会让玩家买价下降。
        client.wholesaleDiscount = -10;
    }

    internal static Dialogue RefusalDialogue(StoreClient client, GameItem? item)
    {
        try
        {
            var spec = item == null ? null : ComponentCatalog.Find(Core.Clean(item.identifier));
            if (spec != null && !spec.Owner.IsCase && WorkroomComponentParts.ConfigurationTier(item!) <= 2)
                return new Dialogue().SetText(client.displayName,
                    LanguageText.Get("text.2c6bd05e0f43") );
        }
        catch (Exception ex) { Core.Log?.Warning("读取电脑拒收原因失败，使用通用对白：" + ex.Message); }

        return new Dialogue().SetText(client.displayName,
            LanguageText.Get("text.c9eaa60d077e") );
    }

    internal static bool HasLowTierPurchasePart(GameItem? item)
    {
        if (item == null) return false;
        if (ComputerCase.IsCase(item))
        {
            // 外壳档位不参与资格判断；只检查机箱内的实际配件。
            foreach (var part in CaseEconomy.Parts(item)) if (part.Tier is 1 or 2) return true;
            return false;
        }
        if (!ComponentNative.IsComponent(item)) return false;
        if (WorkroomMachineAssembly.Read(item) is { } machine)
        {
            foreach (var part in WorkroomMachineAssembly.Flatten(machine)) if (part.Tier is 1 or 2) return true;
            return false;
        }
        return WorkroomComponentParts.ConfigurationTier(item) is 1 or 2;
    }

    internal static bool IsAllowedPurchase(GameItem? item) => item != null && AllowedPurchase(item, null);

    private static bool AllowedPurchase(GameItem item, CaseEconomy.EvaluatedCase? evaluated)
    {
        try { return EvaluatePurchase(item, requireComponentMarker: true, evaluated); }
        catch (Exception ex)
        {
            Core.Log?.Warning("上城区电脑收购资格判断失败：" + ex.Message);
            return false;
        }
    }

    private static bool EvaluatePurchase(GameItem item, bool requireComponentMarker, CaseEconomy.EvaluatedCase? evaluated = null)
    {
        var component = ComponentCatalog.Find(Core.Clean(item.identifier));
        // Workroom projection classifies its own registered components; native
        // ordinary queries retain the original component-marker admission.
        if (ComponentNative.IsComponent(item) || (!requireComponentMarker && component != null && !component.Owner.IsCase))
        {
            if (component?.Owner.Tag == ComponentCatalog.MotherboardTag)
                return WorkroomMachineAssembly.AllowsBoardPurchase(WorkroomMachineAssembly.Read(item), component.Tier,
                    component.Broken || item.IsTag(ComponentCatalog.BrokenTag), 3, 5);
            return component != null && !component.Owner.IsCase && !component.Broken &&
                UpperBuyerRules.AllowsComponent(item.IsTag(ComponentCatalog.BrokenTag),
                    WorkroomComponentParts.ConfigurationTier(item));
        }

        return ComputerCase.IsCase(item) && !item.IsTag(ComponentCatalog.BrokenTag) &&
            UpperBuyerRules.AllowsCase(ReadCaseFacts(item, evaluated ?? CaseEconomy.EvaluateCore(item)));
    }

    private static UpperBuyerRules.CaseFacts ReadCaseFacts(GameItem item, CaseEconomy.EvaluatedCase evaluated)
    {
        var broken = false;
        var low = false;
        var highest = 0;
        foreach (var part in evaluated.Parts)
        {
            broken |= part.Broken;
            low |= part.Tier < 3;
            highest = Math.Max(highest, part.Tier);
        }
        return new UpperBuyerRules.CaseFacts(evaluated.Label, item.IsTag(ComponentCatalog.BrokenTag), broken, low, highest);
    }

    private static bool SetEligibility(GameItem item, bool allowed)
    {
        if (allowed && !item.IsTag(UpperBuyerClients.PurchaseTag)) item.EnableTag(UpperBuyerClients.PurchaseTag, false);
        else if (!allowed && item.IsTag(UpperBuyerClients.PurchaseTag)) item.DisableTag(UpperBuyerClients.PurchaseTag, false);
        return allowed;
    }

    internal static bool RefreshPurchaseEligibility(GameItem? item, CaseEconomy.EvaluatedCase? evaluated)
    {
        if (item == null || (!ComponentNative.IsComponent(item) && !ComputerCase.IsCase(item))) return false;
        try { return SetEligibility(item, AllowedPurchase(item, evaluated)); }
        catch (Exception ex)
        {
            Core.Log?.Warning("同步上城区收购资格标签失败：" + ex.Message);
            return false;
        }
    }

    // Unlike a UI query, failed workroom publication must revoke its derived
    // permission and report the original error to the caller.
    internal static bool RefreshPurchaseEligibilityForWorkroom(GameItem item)
    {
        try { return SetEligibility(item, EvaluatePurchase(item, requireComponentMarker: false)); }
        catch { item.DisableTag(UpperBuyerClients.PurchaseTag, false); throw; }
    }

    internal static bool IsEligibleShowcaseItem(GameItem? item) => HasShowcaseBuyer(item, includeAssembler: false);
    internal static bool HasShowcaseBuyer(GameItem? item, bool includeAssembler)
    {
        if (item == null) return false;
        try
        {
            var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
            if (spec?.Owner.Tag == ComponentCatalog.MotherboardTag &&
                WorkroomMachineAssembly.Read(item) is { } machine && machine.Kind == WorkroomMachineAssembly.Motherboard)
                return !item.IsTag(ComponentCatalog.BrokenTag) && !spec.Broken &&
                    WorkroomMachineAssembly.Assess(machine).UpperShowcaseEligible;
            if (spec != null && !spec.Owner.IsCase)
                return WorkroomComponentParts.ConfigurationTier(item) >= 4 && IsAllowedPurchase(item);
            if (!ComputerCase.IsCase(item) || item.IsTag(ComponentCatalog.BrokenTag)) return false;
            var evaluated = CaseEconomy.EvaluateCore(item);
            return UpperBuyerRules.Showcase(ReadCaseFacts(item, evaluated)) ||
                includeAssembler && AssemblerTrading.CasePurchaseRefusalReason(item, evaluated.Label, evaluated.Parts) == null;
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("电脑橱窗资格判断失败：" + ex.Message);
            return false;
        }
    }

    internal static bool HasEligibleShowcaseItem()
    {
        try
        {
            var items = EmporiumEntry.Instance?.showcaseElement?.childItems;
            if (items == null) return false;
            foreach (var item in items)
                if (IsEligibleShowcaseItem(item)) return true;
        }
        catch (Exception ex) { Core.Log?.Warning("检查展示窗高阶电脑配件失败：" + ex.Message); }
        return false;
    }
}
