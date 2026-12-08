using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using Palette = RenderHandler.ColorPalette;

namespace PCExpansion;

// Both native basic and advanced tooltips consume this original builder.
[HarmonyPatch(typeof(GameItemElement), "GetTooltipBasic")]
internal static class ProductionMachineTooltip
{
    private static readonly Dictionary<ComponentCatalog.Item, (string Locale, bool Ready, string Text)> catalogDescriptions = new();

    // Native saves retain the old description. Translate only the tooltip read,
    // so loading an existing box record still compares the original saved scalars.
    private static string TooltipName(GameItem item, bool preferCustomName)
    {
        var id = Core.Clean(item.identifier);
        if (!GalleryCatalog.IsItem(id) || preferCustomName && GeneralHelper.HasCustomName(item))
            return item.GetDisplayName(preferCustomName);
        return GalleryItemDefinitions.Name(GalleryCatalog.Find(id));
    }

    private static string TooltipDescription(GameItem item)
    {
        if (item.identifier == ProductionCycleMachine.ScannerId)
            return LanguageText.Get("production.component_scanner.description");
        var id = Core.Clean(item.identifier);
        if (GalleryCatalog.IsItem(id)) return GalleryItemDefinitions.Description(GalleryCatalog.Find(id));
        if (ComponentCatalog.Find(id) is { } spec)
        {
            var locale = LanguageText.LocaleCode;
            var ready = LanguageText.Ready;
            if (!catalogDescriptions.TryGetValue(spec, out var saved) || saved.Locale != locale || saved.Ready != ready)
                catalogDescriptions[spec] = saved = (locale, ready, ComponentItemText.Description(spec));
            return saved.Text;
        }
        if (WorkroomComponentTemplates.TryPart(id, out _, out _, out _))
            return WorkroomComponentParts.PartPurpose(id);
        // The native nonempty test must also succeed for old items with empty saved text.
        if (ServerRoomMachine.TryDefinition(id, out var body))
            return CollectionHardwareProfiles.IsDoctorBody(id)
                ? SpecialHardwareText.CollectionDescription(id, CollectionCatalog.Find(id)!)
                : SpecialHardwareText.DedicatedDescription(body);
        return SpecialHardwareText.TryNativeDescription(item, out var description) ? description : item.shortDescription;
    }

    private static string TooltipFlavor(GameItem item)
    {
        var id = Core.Clean(item.identifier);
        if (ComponentCatalog.Find(id) is { } spec) return ComponentItemText.Flavor(spec);
        if (WorkroomComponentTemplates.TryPart(id, out _, out _, out _)) return WorkroomComponentParts.PartFlavor(id);
        return SpecialHardwareText.TryNativeFlavor(item, out var flavor) ? flavor : item.flavorText;
    }

    private sealed record SavedDescription(string Identifier, int Identity, string? Tag, string? Raw,
        string Locale, bool Ready, string Base, string Text);
    private static readonly ConditionalWeakTable<GameItem, SavedDescription> descriptions = new();

    private static string DescriptionWithDetails(GameItem item, string description)
    {
        var id = Core.Clean(item.identifier);
        var spec = ComponentCatalog.Find(id);
        string? tag;
        if (spec != null)
        {
            if (item.IsTag(WorkroomMachineAssembly.Tag)) tag = WorkroomMachineAssembly.Tag;
            else tag = item.IsTag(WorkroomComponentParts.CompositionTag) ? WorkroomComponentParts.CompositionTag : null;
        }
        else if (WorkroomComponentTemplates.TryPart(id, out _, out _, out _))
        {
            tag = WorkroomComponentParts.PartTag;
            if (!item.IsTag(tag))
                return WorkroomComponentParts.PartDescription(WorkroomComponentTemplates.Definition(id),
                    id.EndsWith("_broken", System.StringComparison.Ordinal), null);
        }
        else if (ServerRoomMachine.TryDefinition(id, out _) && item.IsTag(WorkroomMachineAssembly.Tag))
            tag = WorkroomMachineAssembly.Tag;
        else return description;

        // IsTag tests modifiedState. Each decoder reads the serialized value from base state.
        var raw = tag == null ? null : item.state.GetTag(tag).valueString;
        if (descriptions.TryGetValue(item, out var saved) && saved.Identity == item.uniqueId &&
            saved.Identifier == id && saved.Tag == tag && saved.Raw == raw && saved.Base == description &&
            saved.Locale == LanguageText.LocaleCode && saved.Ready == LanguageText.Ready) return saved.Text;

        string text;
        if (tag == null)
            text = ComponentItemText.WithDetails(description, spec!, null);
        else if (tag == WorkroomComponentParts.PartTag)
            text = WorkroomComponentParts.PartDescription(WorkroomComponentTemplates.Definition(id),
                id.EndsWith("_broken", System.StringComparison.Ordinal), WorkroomComponentParts.ReadPart(item)!.Intact);
        else if (tag == WorkroomComponentParts.CompositionTag)
        {
            if (ComponentItemText.HasCapacityTitle(spec!))
            {
                // Reuse the same capacity projection as the independently rendered item title.
                var details = ComponentItemText.NativeMemoryText(item, spec!).Details;
                text = details.Length == 0 ? ComponentItemText.WithDetails(description, spec!, null) : description + "\n" + details;
            }
            else text = ComponentItemText.WithDetails(description, spec!, WorkroomComponentParts.ReadComposition(item));
        }
        else if (spec != null)
        {
            var machine = WorkroomMachineAssembly.ReadAssessed(item, out var assessment);
            text = WorkroomMachineAssembly.AssembledDescription(description, machine!, assessment!);
        }
        else text = SpecialHardwareText.TryNativeDescription(item, out var assembled) ? assembled : description;

        descriptions.Remove(item);
        descriptions.Add(item, new SavedDescription(id, item.uniqueId, tag, raw,
            LanguageText.LocaleCode, LanguageText.Ready, description, text));
        return text;
    }

    private static RichTextBuilder AddDescription(RichTextBuilder builder, string description, bool ignoreEmpty,
        Palette color, bool bold, bool italic, bool underline, bool strikethrough, Palette background,
        Palette underlineColor, Palette strikethroughColor, GameItem item)
    {
        if (GalleryCatalog.IsItem(Core.Clean(item.identifier)))
        {
            var firstBreak = description.IndexOf('\n');
            if (item.identifier == GalleryCatalog.BoxId && firstBreak >= 0)
            {
                builder.Add(description.Substring(0, firstBreak), (Palette)0xE0C778, "\n");
                description = description.Substring(firstBreak + 1);
            }
            return builder.Add(description, (Palette)0xFFFFFF, "\n");
        }
        description = DescriptionWithDetails(item, description);
        var hardware = NativeItemInteraction.HasHardwarePresentation(Core.Clean(item.identifier));
        if (!ComputerCase.IsCase(item) || !item.IsTag(WorkroomMachineAssembly.Tag))
        {
            if (!hardware)
                return builder.AddLine(description, ignoreEmpty, color, bold, italic, underline, strikethrough,
                    background, underlineColor, strikethroughColor);

            var previous = HardwareDescriptionPalette.Active;
            HardwareDescriptionPalette.Active = (builder, description);
            try
            {
                return builder.AddLine(description, ignoreEmpty, Palette.White, bold, italic, underline, strikethrough,
                    background, underlineColor, strikethroughColor);
            }
            finally { HardwareDescriptionPalette.Active = previous; }
        }

        if (hardware) color = Palette.White;
        var parts = MachineProfileTooltip.DescriptionParts(description);
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            builder.Add(part.Text, part.Color == Palette.None ? color : part.Color,
                index == parts.Length - 1 ? "\n" : "", bold, italic, underline, strikethrough,
                background, underlineColor, strikethroughColor);
        }
        return builder;
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var nameGetter = AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.GetDisplayName), new[] { typeof(bool) });
        var name = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(TooltipName));
        var getter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.shortDescription));
        var display = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(TooltipDescription));
        var flavorGetter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.flavorText));
        var flavor = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(TooltipFlavor));
        var addLine = AccessTools.DeclaredMethod(typeof(RichTextBuilder), nameof(RichTextBuilder.AddLine));
        var addDescription = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(AddDescription));
        var code = instructions.ToList();
        var argumentCount = addLine.GetParameters().Length;
        for (var index = 0; index < code.Count; index++)
        {
            var operation = code[index];
            if (operation.Calls(nameGetter))
            {
                operation.opcode = OpCodes.Call;
                operation.operand = name;
            }
            else if (operation.Calls(getter))
            {
                operation.opcode = OpCodes.Call;
                operation.operand = display;
            }
            else if (operation.Calls(flavorGetter))
            {
                operation.opcode = OpCodes.Call;
                operation.operand = flavor;
            }
            // The description read pushes the text, followed by the other AddLine arguments.
            if (operation.Calls(addLine) && index >= argumentCount && code[index - argumentCount].Calls(display))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(operation);
                operation.opcode = OpCodes.Call;
                operation.operand = addDescription;
            }
            yield return operation;
        }
    }
}

// Item Details shades matching descriptions before AddLine and reads its final palette
// after AddLine to lay out wrapped text. Preserve that layout and change only our body row.
[HarmonyPatch(typeof(RichTextBuilder), nameof(RichTextBuilder.AddLine))]
internal static class HardwareDescriptionPalette
{
    [System.ThreadStatic] internal static (RichTextBuilder? Builder, string? Text) Active;

    [HarmonyAfter("item_details")]
    private static void Prefix(RichTextBuilder __instance, string __0, ref Palette __2)
    {
        if (ReferenceEquals(Active.Builder, __instance) && ReferenceEquals(Active.Text, __0)) __2 = Palette.White;
    }
}

// The native labeler draws the prefix and profile as a separate tooltip row.
[HarmonyPatch(typeof(LabelerHelper), nameof(LabelerHelper.HandleLine))]
internal static class MachineProfileTooltip
{
    private const Palette TierColor = (Palette)0x91CFFF;
    private const Palette BuyerColor = (Palette)0xFFAC91;
    private const Palette ScoreColor = (Palette)0xFFE082;
    private const Palette LabelColor = (Palette)0xCBB8F2;
    private static Regex? fields;
    private static string? locale;
    private static ConditionalWeakTable<string, (string Text, Palette Color)[]> rendered = new();

    internal static (string Text, Palette Color)[] DescriptionParts(string description)
    {
        if (fields == null || locale != LanguageText.LocaleCode)
        {
            fields = DescriptionFields();
            locale = LanguageText.LocaleCode;
            rendered = new();
        }
        return rendered.GetValue(description, SplitDescription);
    }

    // Match complete lines using the same localized formats that produced the saved plain text.
    private static Regex DescriptionFields()
    {
        const string field = "TOOLTIPFIELD", count = "TOOLTIPCOUNT";
        var tier = Regex.Escape(LanguageText.Get("workroom.machine.tier_display", field)).Replace(field, "[1-5]");
        var contents = Regex.Escape(LanguageText.Get("workroom.machine.contents_info", count, field))
            .Replace(count, "[0-9]+").Replace(field, "(?<tier>" + tier + ")");
        const string scoreDigits = "(?<score>[0-9]+)", limits = "TOOLTIPLIMITS";
        var score = Regex.Escape(LanguageText.Get("benchmark.total", field)).Replace(field, scoreDigits);
        var workloads = Regex.Escape(LanguageText.Get("benchmark.workloads", field, field)).Replace(field, scoreDigits);
        string WorkloadLine(string label) =>
            Regex.Escape(LanguageText.Get("benchmark.workload_detail", label, field, limits))
                .Replace(field, scoreDigits).Replace(limits, @"[^\r\n]+");
        var buyers = Regex.Escape(LanguageText.Get("computer.purchase.interested", field)).Replace(field, @"(?<buyers>[^\r\n]+)");
        var rows = string.Join("|", contents, score, workloads, buyers,
            WorkloadLine(LanguageText.Get("benchmark.gaming")), WorkloadLine(LanguageText.Get("benchmark.rendering")));
        return new Regex("^(?:" + rows + ")$", RegexOptions.Multiline);
    }

    // Native wrapping works on plain slices and applies their palette when rendering.
    private static (string Text, Palette Color)[] SplitDescription(string text)
    {
        var parts = new List<(string, Palette)>();
        var start = 0;
        foreach (Match line in fields!.Matches(text))
        {
            var field = line.Groups["tier"];
            var color = TierColor;
            if (!field.Success) { field = line.Groups["score"]; color = ScoreColor; }
            if (!field.Success) { field = line.Groups["buyers"]; color = BuyerColor; }

            // The compact workload row captures both score numbers in display order.
            foreach (Capture capture in field.Captures)
            {
                if (capture.Index > start)
                    parts.Add((text.Substring(start, capture.Index - start), Palette.None));
                if (color == BuyerColor)
                {
                    var names = capture.Value.Split(new[] { ", " }, System.StringSplitOptions.None);
                    for (var index = 0; index < names.Length; index++)
                    {
                        if (index > 0) parts.Add((", ", Palette.None));
                        parts.Add((names[index], color));
                    }
                }
                else parts.Add((capture.Value, color));
                start = capture.Index + capture.Length;
            }
        }
        if (start < text.Length) parts.Add((text.Substring(start), Palette.None));
        return parts.ToArray();
    }

    private static bool Prefix(RichTextBuilder __0, ItemFeature __1)
    {
        if (__1.identifier != CaseEconomy.MachinePriceFeatureId) return true;
        var prefix = LocHelper.GetLocalizedMechanic("mech_label_tooltip_prefix");
        __0.AddLine($"{prefix} {__1.GetBaseCurrentDisplay()}", color: LabelColor);
        return false;
    }
}
