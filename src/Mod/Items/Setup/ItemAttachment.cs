namespace PCExpansion;

// Shared stateless capabilities. Rehydrate never runs helpers that rewrite saved tags or combine delegates.
internal abstract class ItemAttachment
{
    internal abstract void Attach(GameItem item, bool rehydrating);
}
internal sealed class PassiveMaterialAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        item.mayThisTargetItemFunc = null; item.canThisTargetItemFunc = null; item.onThisTargetItemFunc = null;
        item.mayActivateSlotItemFunc = null; item.canActivateSlotItemFunc = null; item.onActivateSlotItemFunc = null;
    }
}
internal sealed class ComponentAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
        if (spec!.Owner.IsCase) ComputerItemInteraction.ConfigureContainer(item);
        else { item.mayThisTargetItemFunc = null; item.canThisTargetItemFunc = null; item.onThisTargetItemFunc = null; }
    }
}
internal sealed class MachineContainerAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating) => ComputerItemInteraction.ConfigureContainer(item);
}
internal sealed class GuideAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        item.onActivateSlotItemFunc = null;
        if (!rehydrating)
            try { BookHelper.InitGuide(item); }
            catch (System.Exception error) { ItemSetup.PresentationFailed(item, error); }
    }
}
internal sealed class ShowcaseAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    { if (!rehydrating) ShowcaseHelper.InitShowcaseSpecialItem(item, NpcItemDefinitions.ComputerSignShowcaseType); }
}
internal sealed class SeizureContainerAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        item.mayThisTargetItemFunc = null; item.canThisTargetItemFunc = null; item.onThisTargetItemFunc = null;
        if (rehydrating) return;
        var content = DirectoryUtils.CreateInventoryWindow(item.identifier == SeizureBoxes.LargeId ? 10 : 5, 3, true);
        item.SetContentWindow(content.Item1);
        ContainerHelper.InitContainerItem(content.Item2, item);
    }
}
internal sealed class PartPresentationAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        if (!rehydrating) return;
        var definition = WorkroomComponentTemplates.Definition(Core.Clean(item.identifier));
        var info = WorkroomComponentParts.ReadPart(item)
            ?? throw new System.InvalidOperationException("恢复的叶子部件缺少元数据。");
        WorkroomComponentParts.ValidatePart(new WorkroomItemCodec.Node { Identifier = Core.Clean(item.identifier), Part = info });
        try { WorkroomComponentParts.UpdateText(item, definition, info.Broken, info.Intact); }
        catch (System.Exception error) { ItemSetup.PresentationFailed(item, error); }
    }
}
internal sealed class CollectionPresentationAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        if (!rehydrating) return;
        WorkroomMachineAssembly.MachineInfo? machine = null;
        if (item.IsTag(WorkroomMachineAssembly.Tag))
        {
            // Refresh's economic/tag changes belong to explicit assembly commands.
            // Rebuild only the same derived name/description for an already assembled Doctor body.
            machine = WorkroomMachineAssembly.Read(item)
                ?? throw new System.InvalidOperationException("收藏机器缺少已保存的组装记录。");
        }
        var canRun = machine != null && ServerRoomMachine.Assess(machine).CanRun;
        try
        {
            CollectionItemDefinitions.UpdateText(item, CollectionCatalog.Find(Core.Clean(item.identifier))!);
            if (machine != null)
            {
                var name = LanguageText.Get("collection.doctor_machine.name");
                item.identifierName = name; item.SetName(name);
                var text = LanguageText.Get("serverroom.item.assembled_description", machine.Parts.Count,
                    LanguageText.Get(canRun ? "serverroom.item.ready" : "serverroom.item.incomplete"));
                item.shortDescription = text; item.longDescription = text;
            }
            CollectionItemDefinitions.ApplyArtwork(item);
        }
        catch (System.Exception error) { ItemSetup.PresentationFailed(item, error); }
    }
}
internal sealed class NpcPresentationAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        if (rehydrating)
            try { NpcItemDefinitions.RefreshPresentation(item); }
            catch (System.Exception error) { ItemSetup.PresentationFailed(item, error); }
    }
}

internal sealed class SavedSpriteAttachment : ItemAttachment
{
    internal override void Attach(GameItem item, bool rehydrating)
    {
        if (rehydrating)
            try { item.SetSpriteQuick(item.spriteAtlasPath, item.spritePath); }
            catch (System.Exception error) { ItemSetup.PresentationFailed(item, error); }
    }
}