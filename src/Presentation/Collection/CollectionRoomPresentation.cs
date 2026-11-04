using System;
using System.Collections.Generic;
using System.Text;

namespace PCExpansion.Presentation.Collection;

// Mod supplies each localized line exactly once. No format template is reparsed.
internal static class CollectionRoomPresentation
{
    internal readonly struct StorySection
    {
        internal readonly string Heading, Body;
        internal readonly bool Letter;
        internal StorySection(string heading, string body, bool letter = false)
        { Heading = heading; Body = body; Letter = letter; }
    }

    internal static string Story(IReadOnlyList<StorySection> sections)
    {
        var blocks = new List<string>(sections.Count);
        foreach (var section in sections)
            blocks.Add("<color=#E0C778><size=13><b>" + Plain(section.Heading) + "</b></size></color>\n" +
                "<color=" + (section.Letter ? "#D8C98FB3" : "#EEEADDB3") + "><size=18>" +
                Plain(section.Body) + "</size></color>");
        return string.Join("\n<size=6> </size>\n", blocks);
    }

    private static string Plain(string text)
    {
        // A source </noparse> must not escape into our generated markup.
        var result = new StringBuilder();
        foreach (var character in text ?? "")
            result.Append(character == '<' ? "<noparse><</noparse>" :
                character == '>' ? "<noparse>></noparse>" : character.ToString());
        return result.ToString();
    }

    internal readonly struct CasePosition
    {
        internal readonly float X, Y, Width;
        internal CasePosition(float x, float y, float width) { X = x; Y = y; Width = width; }
    }

    internal readonly struct Frame
    {
        internal readonly float X, Y, Width, Height;
        internal Frame(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
    }

    internal static CasePosition OverviewCase(int slot)
    {
        // Display placement changes no persistent collection slot identity.
        var position = slot switch { 2 => 7, 7 => 2, _ => slot };
        var row = position / 5;
        var width = row == 0 ? 146 : row == 1 ? 166 : 184;
        var x = (row == 0 ? 156 : row == 1 ? 128 : 100) + position % 5 * (row == 0 ? 204 : row == 1 ? 214 : 224);
        var y = row == 0 ? 193 : row == 1 ? 330 : 482;
        return new CasePosition(x, y, width);
    }

    internal static Frame Exhibit(float caseWidth, float spriteWidth, float spriteHeight)
    {
        var unit = caseWidth / 512f;
        var scale = Math.Min(322f * unit / spriteWidth, 230f * unit / spriteHeight);
        var width = spriteWidth * scale;
        var height = spriteHeight * scale;
        return new Frame(104f * unit + (322f * unit - width) / 2f,
            294f * unit - height, width, height);
    }

    internal static Frame Action(int index, int count, bool notice)
    {
        const float width = 192, gap = 22;
        var left = 574 + (618 - (count * width + Math.Max(0, count - 1) * gap)) / 2;
        return new Frame(left + index * (width + gap), notice ? 564 : 550, width, 32);
    }
}
