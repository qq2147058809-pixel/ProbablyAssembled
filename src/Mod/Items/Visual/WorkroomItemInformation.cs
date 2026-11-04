using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PCExpansion;

/// <summary>Read native tooltip content once; use snapshot facts only when fallback is requested.</summary>
internal static class WorkroomItemInformation
{
    internal static ItemInformationPresentation.Content ReadNative(WorkroomItemCodec.Snapshot snapshot)
    {
        WorkroomItemCodec.Candidate? candidate = null;
        try
        {
            candidate = WorkroomItemCodec.Restore(snapshot);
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
            Flavor = item.Identifier == NpcItemDefinitions.ContactCardId ? "" : ScalarText(root, "flavorText"),
        };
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

    private static string ScalarText(WorkroomItemCodec.Node? root, string name) =>
        root != null && root.Scalars.TryGetValue(name, out JToken value) && value.Type == JTokenType.String
            ? value.TextValue() ?? "" : "";
}
