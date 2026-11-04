namespace PCExpansion;

/// <summary>当前盲盒的固定抽取顺序；不包含窗口或机器装配槽位布局。</summary>
internal static class CaseContents
{
    // 重复类别代表各自的出货位置上限，不能套用机器装配槽数；
    // 新内容联合规划，各位置并非统计上独立抽取。
    internal static readonly string[] SlotTags =
    {
        ComponentCatalog.FanTag, ComponentCatalog.PsuTag, ComponentCatalog.MotherboardTag,
        ComponentCatalog.CpuTag, ComponentCatalog.CoolerTag,
        ComponentCatalog.RamTag, ComponentCatalog.RamTag, ComponentCatalog.RamTag, ComponentCatalog.RamTag,
        ComponentCatalog.GpuTag, ComponentCatalog.HddTag, ComponentCatalog.HddTag,
    };

    internal static bool HasAnyStoredContents(GameItem item)
    {
        if (WorkroomMachineFacts.Read(item) is { } machine && machine.PartCount > 0) return true;
        return WorkroomCrateContents.Read(item).Count != 0;
    }
}

/// <summary>
/// 机箱物品的判断辅助。具体机箱物品（5 级 × 完好/损坏）由 Components 统一注册，
/// 全部携带 PCREPAIR_CASE 标签，因此按标签识别即可覆盖所有分级与状态。
/// </summary>
internal static class ComputerCase
{
    internal static bool IsCase(GameItem? item) =>
        item != null && item.IsTag(ComponentCatalog.CaseTag);
}
