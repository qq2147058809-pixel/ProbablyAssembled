using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Reads current native assembler goods once at the purchase decision and synchronizes native acceptance tags.</summary>
internal static class AssemblerTrading
{
    private static bool SetWorkroomPurchaseTag(GameItem item, bool allowed)
    {
        if (allowed && !item.IsTag(AssemblerClients.PurchaseTag))
            item.EnableTag(AssemblerClients.PurchaseTag, false);
        else if (!allowed && item.IsTag(AssemblerClients.PurchaseTag))
            item.DisableTag(AssemblerClients.PurchaseTag, false);
        return allowed;
    }

    internal static bool RefreshLowerForWorkroom(GameItem? item)
    {
        if (item == null) return false;
        try
        {
            var id = Core.Clean(item.identifier);
            if (WorkroomComponentTemplates.TryPart(id, out _, out _, out _))
            {
                var info = WorkroomComponentParts.ReadPart(item);
                var allowed = item.unitCount == 1 && item.IsTag("PCREPAIR_COMPONENT_PART") &&
                    info != null && !info.Broken && !id.EndsWith("_broken", StringComparison.Ordinal) &&
                    !item.IsTag(ComponentCatalog.BrokenTag) && !item.IsTag("BROKEN_MACHINE");
                if (allowed)
                    WorkroomComponentParts.ValidatePart(new WorkroomItemCodec.Node { Identifier = id, Part = info });
                return SetWorkroomPurchaseTag(item, allowed);
            }
            if (ComputerCase.IsCase(item))
            {
                var parts = CaseEconomy.InspectCase(item, out var label);
                RefreshCaseLowerForWorkroom(item, label, parts);
                return item.IsTag(AssemblerClients.PurchaseTag);
            }
            var spec = ComponentCatalog.Find(id);
            if (spec == null || spec.Owner.IsCase) return SetWorkroomPurchaseTag(item, false);
            var valid = spec.Owner.Tag == ComponentCatalog.MotherboardTag
                ? WorkroomMachineAssembly.AllowsBoardPurchase(WorkroomMachineAssembly.Read(item),
                    spec.Tier, spec.Broken || item.IsTag(ComponentCatalog.BrokenTag), 1, 5)
                : !spec.Broken && !item.IsTag(ComponentCatalog.BrokenTag);
            return SetWorkroomPurchaseTag(item, valid);
        }
        catch
        {
            item.DisableTag(AssemblerClients.PurchaseTag, false);
            throw;
        }
    }

    internal static void RefreshCaseLowerForWorkroom(GameItem item, string? label,
        IReadOnlyList<CaseEconomy.PartRecord> parts)
    {
        var allowed = ComputerCase.IsCase(item) && !item.IsTag(ComponentCatalog.BrokenTag) &&
            ComponentNative.TierOf(item) is >= 1 and <= 3 &&
            (label is "整机" or "性价比机器" or "刀把机") &&
            parts.All(part => part.Tier <= 3 && !part.Broken);
        SetWorkroomPurchaseTag(item, allowed);
    }

    // Showcase invitation accepts complete qualifying computers only, never
    // loose components or the telephone visitor's dedicated devices.
    internal static bool IsEligibleShowcaseItem(GameItem? item) =>
        item != null && ComputerCase.IsCase(item) && IsAllowedAssemblerPurchase(item);

    internal static void ConfigurePurchaseRules(StoreClient client)
    {
        // 原版先查 tag / ID 清单，命中就直接接受，最后才查 willAcceptItemPreference。
        // 必须替换模板的 SUBSTANCE 清单，否则烟酒仍可绕过电脑收购委托。
        client.clientBuyingTagList = new System.Collections.Generic.List<string>();
        // 原版客户直接用 GameItem.IsTag 匹配此清单，资格必须同步到物品标签上。
        client.clientBuyingTagList.Add(AssemblerClients.PurchaseTag);
        client.clientBuyingIdList = new System.Collections.Generic.List<string>();
        client.clientBlackTagList = new System.Collections.Generic.List<string>();
        client.clientBlackIdList = new System.Collections.Generic.List<string>();
        client.willAcceptItem = (Func<GameItem, bool>)(item => IsAllowedFor(client, item));
        client.noAcceptingContraband = false;
        client.AcceptingContrabandOverride = true;
        client.isRequireVariety = false;
        client.isMultiBuyDisabled = false;
    }

    internal static void ConfigureTradeDialogue(StoreClient client)
    {
        // AddBasicDialog 已按旧模板生成交易对白，修改委托后还需要替换这些缓存对白。
        client.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            LanguageText.Get(AssemblerClients.IsPhoneAssembler(client)
                ? "npc.purchase.vesper.rules" : "text.79392d2f43d1") );
        client.placeRightItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            LanguageText.Get("text.386d849e56df") );
    }

    internal static bool IsAllowedAssemblerPurchase(GameItem? item)
    {
        try { return PurchaseRefusalReason(item) == null; }
        catch (Exception ex)
        {
            Core.Log?.Warning("装机佬收购资格判断失败：" + ex.Message);
            return false;
        }
    }

    private static bool DedicatedSaleReady(GameItem? item)
    {
        if (!ServerRoomHardware.IsHardware(item) || item!.unitCount != 1 ||
            !item.IsTag(ServerRoomHardware.MarkerTag) || item.IsTag(ComponentCatalog.BrokenTag) ||
            item.IsTag("BROKEN_MACHINE")) return false;
        if (!ServerRoomMachine.TryDefinition(Core.Clean(item.identifier), out var definition)) return false;
        var machine = WorkroomMachineAssembly.Read(item);
        return machine == null ? item.unitValue == definition.BaseValue :
            ServerRoomMachine.Assess(machine).CanSell && item.unitValue == ServerRoomMachine.Value(machine);
    }

    internal static bool IsAllowedFor(StoreClient? client, GameItem? item)
    {
        if (LuoxiMiningIntroduction.IsVisit(client)) return false;
        try
        {
            if (ServerRoomHardware.IsHardware(item))
                return AssemblerClients.IsPhoneAssembler(client) && DedicatedSaleReady(item);
            return PurchaseRefusalReason(item, AssemblerClients.IsPhoneAssembler(client)) == null;
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("机房专用机器收购核对失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>把电脑规则计算结果写成原版客户可直接识别的内部标签，不添加可见词条。</summary>
    internal static bool RefreshPurchaseEligibility(GameItem? item)
    {
        if (item == null) return false;
        try
        {
            var partId = Core.Clean(item.identifier);
            var isPart = WorkroomComponentTemplates.TryPart(partId, out _, out _, out _);
            if (!ComponentNative.IsComponent(item) && !ComputerCase.IsCase(item) &&
                !ServerRoomHardware.IsHardware(item) && !isPart && !item.IsTag("PCREPAIR_COMPONENT_PART")) return false;
            var allowed = ServerRoomHardware.IsHardware(item) ? DedicatedSaleReady(item) :
                isPart ? IsPhonePartPurchase(item, validateState: true) :
                IsAllowedAssemblerPurchase(item) || PurchaseRefusalReason(item, allowHighTier: true) == null;
            if (allowed && !item.IsTag(AssemblerClients.PurchaseTag)) item.EnableTag(AssemblerClients.PurchaseTag, false);
            else if (!allowed && item.IsTag(AssemblerClients.PurchaseTag)) item.DisableTag(AssemblerClients.PurchaseTag, false);
            return allowed;
        }
        catch (Exception ex)
        {
            try { item.DisableTag(AssemblerClients.PurchaseTag, false); }
            catch (Exception cleanup) { throw new AggregateException("装机佬收购资格清理失败。", ex, cleanup); }
            Core.Log?.Warning("同步装机佬收购标签失败：" + ex.Message);
            return false;
        }
    }

    private static bool IsPhonePartPurchase(GameItem item, bool validateState = false)
    {
        var id = Core.Clean(item.identifier);
        if (!WorkroomComponentTemplates.TryPart(id, out _, out _, out _) ||
            !item.IsTag("PCREPAIR_COMPONENT_PART") || !item.IsTag(WorkroomComponentParts.PartTag) ||
            item.unitCount != 1 || id.EndsWith("_broken", StringComparison.Ordinal) ||
            item.IsTag(ComponentCatalog.BrokenTag) || item.IsTag("BROKEN_MACHINE")) return false;
        if (!validateState) return true;
        var part = WorkroomComponentParts.ReadPart(item);
        if (part == null || part.Broken) return false;
        WorkroomComponentParts.ValidatePart(new WorkroomItemCodec.Node { Identifier = id, Part = part });
        return true;
    }

    internal static string? PurchaseRefusalReason(GameItem? item, bool allowHighTier = false)
    {
        if (item == null) return "没有物品";
        if (ServerRoomHardware.IsHardware(item)) return "机房专用设备仅洛夕回收";

        if (WorkroomComponentTemplates.TryPart(Core.Clean(item.identifier), out _, out _, out _))
            return allowHighTier && item.IsTag(AssemblerClients.PurchaseTag) && IsPhonePartPurchase(item) ?
                null : "散件只收完好电脑配件";

        // 单独散件只收完好电脑配件；原版其他客户行为保持不变。
        if (ComponentNative.IsComponent(item))
        {
            var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
            if (spec?.Owner.Tag == ComponentCatalog.MotherboardTag)
            {
                var board = WorkroomMachineAssembly.Read(item);
                if (WorkroomMachineAssembly.AllowsBoardPurchase(board, spec.Tier,
                    spec.Broken || item.IsTag(ComponentCatalog.BrokenTag), 1, allowHighTier ? 5 : 3)) return null;
                if (!allowHighTier && (board == null ? spec.Tier >= 4 :
                    WorkroomMachineAssembly.Assess(board).Parts.Any(part => part.Tier >= 4)))
                    return "高阶配件";
                return "缺少配件或 T 度搭配不合规";
            }
            var highTierConfiguration = false;
            if (!allowHighTier)
            {
                if (WorkroomMachineAssembly.Read(item) is { } machine)
                    foreach (var part in WorkroomMachineAssembly.Flatten(machine))
                        if (part.Tier >= 4) { highTierConfiguration = true; break; }
                if (!highTierConfiguration && spec != null && !spec.Owner.IsCase)
                    highTierConfiguration = WorkroomComponentParts.ConfigurationTier(item) >= 4;
            }
            return AssemblerCommerceRules.ComponentRefusal(
                spec?.Broken == true || item.IsTag(ComponentCatalog.BrokenTag), highTierConfiguration, allowHighTier);
        }

        if (!ComputerCase.IsCase(item)) return "不是电脑商品";
        // 估价流程会在刷新收购标签时调用此资格判断。这里不能再次同步机箱，
        // 因为 SyncCaseForTrading 会重跑估价，从而递归回本方法并耗尽调用栈。
        // 拖放回调会实时写入槽位标签，交易入口也会先同步仍打开的机箱。
        var parts = CaseEconomy.InspectCase(item, out var label);
        return CasePurchaseRefusalReason(item, label, parts, allowBottleneck: allowHighTier);
    }

    internal static void RefreshCasePurchaseEligibility(GameItem item, string? label,
        IReadOnlyList<CaseEconomy.PartRecord> parts)
    {
        // Shared native tag covers either assembler; IsAllowedFor still enforces the current client's rules.
        var allowed = ComputerCase.IsCase(item) && CasePurchaseRefusalReason(item, label, parts, allowBottleneck: true) == null;
        if (allowed && !item.IsTag(AssemblerClients.PurchaseTag)) item.EnableTag(AssemblerClients.PurchaseTag, false);
        else if (!allowed && item.IsTag(AssemblerClients.PurchaseTag)) item.DisableTag(AssemblerClients.PurchaseTag, false);
    }

    internal static string? CasePurchaseRefusalReason(GameItem item, string? label,
        IReadOnlyList<CaseEconomy.PartRecord> parts, bool allowBottleneck = false)
    {
        var high = false; var broken = false;
        foreach (var part in parts) { high |= part.Tier >= 4; broken |= part.Broken; }
        return AssemblerCommerceRules.CaseRefusal(new AssemblerCommerceRules.CaseFacts(
            label, ComponentNative.TierOf(item), item.IsTag(ComponentCatalog.BrokenTag), high, broken), allowBottleneck);
    }

    internal static Dialogue RefusalDialogue(StoreClient client, GameItem? item)
    {
        var reason = PurchaseRefusalReason(item, AssemblerClients.IsPhoneAssembler(client));
        var line = reason switch
        {
            "高阶配件" => LanguageText.Get("text.6a7bc1081071"),
            "刀把机" => LanguageText.Get("text.e6f3fbcb2abf"),
            _ => LanguageText.Get(AssemblerClients.IsPhoneAssembler(client)
                ? "npc.purchase.vesper.rules" : "text.4887c4447d04")
        };
        return new Dialogue().SetText(client.displayName, line);
    }

}
