using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal sealed partial class ComputerManualView
{
    private void BuildHandbookPage(RectTransform area, TMP_FontAsset font, string title, HandbookPage page, int index, int count)
    {
        var section = edition == HandbookIds.Assembly ? "A" : edition == HandbookIds.Server ? "B" : "C";
        Color accent = section == "A" ? new Color32(53,90,112,255) :
            section == "B" ? new Color32(70,100,68,255) : new Color32(130,82,56,255);
        Color ink = new Color32(41,43,40,255);
        Color light = new Color32(170,169,148,255);
        Color cream = new Color32(255,249,233,255);
        var mark = section + (index + 1);
        var scale = area.rect.width / 628f;

        GameObject Box(string name, float x, float y, float w, float h)
        {
            var node = NewRect(name, area, Vector2.zero, Vector2.zero);
            Place(node.GetComponent<RectTransform>(), area, x / 628f, y / 804f, w / 628f, h / 804f);
            return node;
        }
        void Fill(string name, float x, float y, float w, float h, Color color)
        {
            var image = Add<Image>(Box(name, x, y, w, h));
            image.color = color;
            image.raycastTarget = false;
        }
        void Label(string value, float x, float y, float w, float h, float size, Color color,
            bool bold = false, TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft)
        {
            var text = Add<TextMeshProUGUI>(Box("Label", x, y, w, h));
            text.font = font;
            text.fontSharedMaterial = font.material;
            text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            text.color = color;
            text.alignment = alignment;
            text.margin = Vector4.zero;
            text.richText = false;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            text.fontSizeMin = Math.Min(size, Math.Max(14, size * .78f)) * scale;
            text.fontSizeMax = size * scale;
            text.fontSize = text.fontSizeMin;
            text.enableAutoSizing = false;
            text.text = value;
            var frame = text.rectTransform.rect.size;
            var measured = text.GetPreferredValues(value, frame.x, float.PositiveInfinity);
            if (measured.y > frame.y + 1 || measured.x > frame.x + 1)
                throw new InvalidOperationException("Handbook text does not fit " + mark + ": " + value);
            text.fontSize = text.fontSizeMax;
            text.enableAutoSizing = true;
        }
        void Art(string stem, float x, float y, float w, float h)
        {
            var sprite = stem.StartsWith("vanilla:", StringComparison.Ordinal)
                ? ResolveChineseIcon(stem) : ItemSprites.HandbookArtwork(stem);
            if (sprite == null) throw new InvalidOperationException("Handbook artwork missing: " + stem);
            var node = Box(stem, x, y, w, h);
            var rect = node.GetComponent<RectTransform>();
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2((x + w / 2) * area.rect.width / 628f, -(y + h / 2) * area.rect.height / 804f);
            var image = Add<Image>(node);
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }
        void Rule(float y) => Fill("Rule", 78, y, 505, 1, light);
        void Band(string value, float y)
        {
            Fill("Band", 78, y, 505, 32, accent);
            Label(value, 89, y, 483, 32, 17, cream, true, TextAlignmentOptions.Center);
        }

        Label(title, 78, 48, 505, 35, 18, accent, true);
        Rule(85);
        Label(page.Heading, 77, 99, 506, 66, 30, ink, true);
        if (page.Band.Length > 0) Band(page.Band, 169);

        switch (page.Layout)
        {
            case HandbookLayout.Comparison:
                var stems = new[] { "cpu", "gpu", "psu", "motherboard" };
                var parts = new[] { "CPU", "GPU", LanguageText.Get("workroom.machine.psu"), LanguageText.Get("workroom.machine.motherboard") };
                for (var i = 0; i < 2; i++)
                {
                    var y = 215 + i * 175;
                    var row = page.Rows[i];
                    Label(row.Heading, 79, y, 399, 37, 22, ink, true);
                    Label(i == 0 ? "+30%" : "+10%", 476, y, 107, 37, 26, accent, true, TextAlignmentOptions.TopRight);
                    for (var k = 0; k < stems.Length; k++)
                    {
                        var tier = (k < 2) == (i == 0) ? 3 : 2;
                        var x = 78 + k * 127;
                        Art("component_" + stems[k] + "_t" + tier, x + 20, y + 39, 77, 55);
                        Label(parts[k] + " T" + tier, x, y + 97, 120, 36, 15, accent, true, TextAlignmentOptions.Top);
                    }
                    Label(row.Text, 79, y + 131, 502, 41, 17, ink);
                    if (i == 0) Rule(y + 170);
                }
                Band(page.Rows[2].Heading, 570);
                Label(page.Rows[2].Text, 79, 613, 502, 113, 18, ink);
                break;

            case HandbookLayout.Steps:
                var positions = new[] { 216, 339, 468, 617 };
                for (var i = 0; i < page.Rows.Length; i++)
                {
                    var y = positions[i];
                    var row = page.Rows[i];
                    Label("0" + (i + 1), 79, y, 42, 39, 22, accent, true);
                    Label(row.Heading, 129, y, 453, 43, 21, ink, true);
                    Label(row.Text, 130, y + 43, i < 2 ? 320 : 450, i == 2 ? 56 : 76, 17, ink);
                    if (i == 0) Art(row.Art, 464, y + 15, 112, 81);
                    if (i == 1)
                    {
                        Art(row.Art, 463, y + 40, 73, 55);
                        Art("server_room_coin_anchor", 537, y + 53, 41, 41);
                    }
                    if (i < 2) Rule(positions[i + 1] - 9);
                }
                Fill("Warning", 129, 569, 4, 39, accent);
                Label(page.Note, 141, 564, 439, 48, 17, accent, true);
                break;

            case HandbookLayout.Index:
                for (var i = 0; i < page.Rows.Length; i++)
                {
                    var row = page.Rows[i];
                    var y = 214 + i * 102;
                    Art(row.Art, 78, y + 7, 92, 75);
                    Label(row.Heading, 185, y, 347, 38, 19, ink, true);
                    Label("C" + (i + 3), 537, y + 2, 46, 27, 16, accent, true, TextAlignmentOptions.TopRight);
                    Label(row.Text, 185, y + 38, 398, 61, 17, ink);
                    if (i < 4) Rule(y + 99);
                    var targetPage = i + 2;
                    var link = Box("OpenMachinePage", 72, y, 516, 97);
                    Add<Image>(link).color = Color.clear;
                    Add<Button>(link).onClick.AddListener(NativeGameAccess.Action(() => JumpToPage(targetPage)));
                }
                break;

            default:
                foreach (var element in page.Diagram.Elements)
                {
                    var color = element.Ink switch
                    {
                        PageInk.Reverse => cream,
                        PageInk.Rule => light,
                        PageInk.Wash => Color.Lerp(new Color32(203,201,176,255), accent, .12f),
                        PageInk.Body => ink,
                        _ => accent
                    };
                    switch (element.Kind)
                    {
                        case PageMark.Art:
                            Art(element.Value, element.X, element.Y, element.Width, element.Height);
                            break;
                        case PageMark.Fill:
                            Fill("Diagram", element.X, element.Y, element.Width, element.Height, color);
                            break;
                        case PageMark.Text:
                            var alignment = element.Align switch
                            {
                                PageAlign.MiddleCenter => TextAlignmentOptions.Center,
                                PageAlign.Center => TextAlignmentOptions.Top,
                                PageAlign.Right => TextAlignmentOptions.TopRight,
                                _ => TextAlignmentOptions.TopLeft
                            };
                            Label(element.Value, element.X, element.Y, element.Width, element.Height,
                                element.Size, color, element.Ink != PageInk.Body, alignment);
                            break;
                    }
                }
                break;
        }
        Rule(734);

    }
}
