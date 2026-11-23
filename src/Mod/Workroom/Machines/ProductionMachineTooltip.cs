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
    // Native saves retain the old description. Translate only the tooltip read,
    // so loading an existing box record still compares the original saved scalars.
    private static string TooltipDescription(GameItem item) =>
        item.identifier == ProductionCycleMachine.ScannerId
            ? LanguageText.Get("production.component_scanner.description") : item.shortDescription;

    private static RichTextBuilder AddDescription(RichTextBuilder builder, string description, bool ignoreEmpty,
        Palette color, bool bold, bool italic, bool underline, bool strikethrough, Palette background,
        Palette underlineColor, Palette strikethroughColor, GameItem item)
    {
        if (!ComputerCase.IsCase(item) || !item.IsTag(WorkroomMachineAssembly.Tag))
            return builder.AddLine(description, ignoreEmpty, color, bold, italic, underline, strikethrough,
                background, underlineColor, strikethroughColor);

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
        var getter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.shortDescription));
        var display = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(TooltipDescription));
        var addLine = AccessTools.DeclaredMethod(typeof(RichTextBuilder), nameof(RichTextBuilder.AddLine));
        var addDescription = AccessTools.DeclaredMethod(typeof(ProductionMachineTooltip), nameof(AddDescription));
        var code = instructions.ToList();
        var argumentCount = addLine.GetParameters().Length;
        for (var index = 0; index < code.Count; index++)
        {
            var operation = code[index];
            if (operation.Calls(getter))
            {
                operation.opcode = OpCodes.Call;
                operation.operand = display;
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
        var score = Regex.Escape(LanguageText.Get("benchmark.total", field)).Replace(field, "(?<score>[0-9]+)");
        var buyers = Regex.Escape(LanguageText.Get("computer.purchase.interested", field)).Replace(field, @"(?<buyers>[^\r\n]+)");
        return new Regex("^(?:" + contents + "|" + score + "|" + buyers + ")$", RegexOptions.Multiline);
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

            if (field.Index > start)
                parts.Add((text.Substring(start, field.Index - start), Palette.None));
            if (color == BuyerColor)
            {
                var names = field.Value.Split(new[] { ", " }, System.StringSplitOptions.None);
                for (var index = 0; index < names.Length; index++)
                {
                    if (index > 0) parts.Add((", ", Palette.None));
                    parts.Add((names[index], color));
                }
            }
            else parts.Add((field.Value, color));
            start = field.Index + field.Length;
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
