using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PCExpansion;

/// <summary>Read native tooltip content once; use snapshot facts only when fallback is requested.</summary>
internal static class WorkroomItemInformation
{
    private static string? previewMachine;

    internal static PixelWindow? PreviewWindow(GameItem item, GameSlotInventory power, GameGridInventory modules)
    {
        if (item.identifier != previewMachine) return null;
        // Native decoding and tooltips locate these two inventories by their position in the window.
        var window = MachineHelper.CreateMachineryWindow(false, MachineHelper.PowerPanel(power),
            MachineHelper.Panel(LanguageText.Get("production.service.modules"), modules, "module"));
        window.SetTitle(item.name);
        return window;
    }

    internal static ItemInformationPresentation.Content ReadNative(WorkroomItemCodec.Snapshot snapshot)
    {
        WorkroomItemCodec.Candidate? candidate = null;
        try
        {
            var previous = previewMachine;
            previewMachine = BatchServiceWorkroomHost.IsMachine(snapshot.Identifier) ? snapshot.Identifier : null;
            try { candidate = WorkroomItemCodec.Restore(snapshot); }
            finally { previewMachine = previous; }
            var element = candidate.Root.As<GameItemElement>()
                ?? throw new InvalidOperationException("物品不支持原版信息接口。");
            var basic = element.GetTooltip();
            if (basic == null) throw new InvalidOperationException("原版物品提示内容为空。");
            return ItemInformationPresentation.FromNative(basic.nakedText, basic.richTextForeground);
        }
        finally
        {
            // Cleanup must finish before the caller may cache the returned strings.
            if (candidate != null) WorkroomItemCodec.Destroy(candidate);
        }
    }

    internal static ItemInformationPresentation.Content FromSnapshot(WorkroomItemCodec.Snapshot item)
    {
        var root = item.Nodes.Count == 0 ? null : item.Nodes[0];
        var baseValue = item.Value;
        if (root != null && root.Scalars.TryGetValue("unitBaseValue", out var savedValue) && savedValue.TryLong(out var value))
            baseValue = value;
        var facts = new ItemInformationPresentation.Facts
        {
            Name = item.DisplayName,
            ValueText = LanguageText.Get("workroom.info.value", item.Value, baseValue),
            Count = item.Count,
            QuantityText = item.Count > 1 ? LanguageText.Get("workroom.info.quantity", item.Count) : "",
            Broken = item.Broken,
            ShortDescription = ScalarText(root, "shortDescription"),
            LongDescription = ScalarText(root, "longDescription"),
            Flavor = ScalarText(root, "flavorText"),
        };
        PresentCustomDescription(item, root, facts);
        if (GalleryCatalog.IsItem(item.Identifier))
        {
            facts.TypeMarkup = "[" + ItemInformationPresentation.Escape(LanguageText.Get("workroom.storage.category.gallery")) + "]";
            return ItemInformationPresentation.FromFacts(facts);
        }
        // Add the collection display category, then read the unchanged native type list.
        try
        {
            var save = JsonUtility.FromJson<SaveState>(item.Payload);
            var names = new List<string>();
            if (CollectionCatalog.Find(item.Identifier) != null)
            {
                var color = ColorUtility.ToHtmlStringRGB(RenderHandler.GetColorFromPalette(RenderHandler.ColorPalette.LightCyan));
                names.Add("<color=#" + color + ">[" +
                    ItemInformationPresentation.Escape(LanguageText.Get("item.category.collection")) + "]</color>");
            }
            foreach (var type in save.saveItems[0].itemTypes)
            {
                var name = TypeHelper.GetTypeDisplayName(type);
                if (string.IsNullOrWhiteSpace(name)) continue;
                var color = ColorUtility.ToHtmlStringRGB(TypeHelper.GetTypeColor(type));
                names.Add("<color=#" + color + ">[" + ItemInformationPresentation.Escape(name) + "]</color>");
            }
            if (names.Count != 0) facts.TypeMarkup = string.Join(" ", names);
        }
        catch (Exception ex) { Core.Debug("读取储存物品分类提示：" + ex.Message); }
        if (item.Broken) facts.BrokenText = WorkroomStorage.Text("broken");
        return ItemInformationPresentation.FromFacts(facts);
    }

    internal static void PresentCustomDescription(WorkroomItemCodec.Snapshot item, WorkroomItemCodec.Node? root,
        ItemInformationPresentation.Facts facts)
    {
        var galleryModel = GalleryCatalog.Find(item.Identifier);
        if (galleryModel != null || item.Identifier == GalleryCatalog.BoxId)
        {
            facts.ShortDescription = facts.LongDescription = GalleryItemDefinitions.Description(galleryModel);
            facts.GalleryItem = true;
            facts.SealedGalleryBox = galleryModel == null;
            facts.Flavor = "";
        }
        else if (ComponentCatalog.Find(item.Identifier) is { } spec)
        {
            var description = ComponentItemText.Description(spec);
            facts.ShortDescription = facts.LongDescription = root?.Machine is { } machine
                ? WorkroomMachineAssembly.AssembledDescription(description, machine, WorkroomMachineAssembly.Assess(machine))
                : ComponentItemText.WithDetails(description, spec, root?.Composition);
            facts.Flavor = ComponentItemText.Flavor(spec);
        }
        else if (WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _))
        {
            var definition = WorkroomComponentTemplates.Definition(item.Identifier);
            facts.ShortDescription = facts.LongDescription = WorkroomComponentParts.PartDescription(definition,
                item.Identifier.EndsWith("_broken", StringComparison.Ordinal), root?.Part?.Intact);
            facts.Flavor = WorkroomComponentParts.PartFlavor(item.Identifier);
        }
        else if (!SpecialHardwareText.TrySnapshot(item, facts)) return;
        facts.HardwareDescription = true;
    }

    private static string ScalarText(WorkroomItemCodec.Node? root, string name) =>
        root != null && root.Scalars.TryGetValue(name, out JToken value) && value.Type == JTokenType.String
            ? value.TextValue() ?? "" : "";
}
